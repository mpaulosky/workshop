// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelineTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;

namespace Workshop.Tests.Unit.Jobs;

public sealed class PipelineTests : IDisposable
{
	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly JobFolders _jobs;
	private readonly Pipeline _pipeline;

	public PipelineTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_issues.AddLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_issues.RemoveLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_pipeline = new Pipeline(_jobs, s_config, _issues, Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public void Start_NewIssue_SavesAJobAtIntake()
	{
		// Arrange

		// Act
		Outcome<Job> started = _pipeline.Start(42, "Add User search");

		// Assert
		started.Value.Should().BeEquivalentTo(new { Issue = 42, Title = "Add User search", Stage = JobStage.Intake });
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Title = "Add User search", Stage = JobStage.Intake });
	}

	[Fact]
	public void Start_IssueWithAJob_FailsWithJobAlreadyExists()
	{
		// Arrange
		_pipeline.Start(42, "Add User search");

		// Act
		Outcome<Job> started = _pipeline.Start(42, "Again");

		// Assert
		started.ErrorCode.Should().Be("Job.AlreadyExists");
		_jobs.For(42).ReadJob().Value!.Title.Should().Be("Add User search");
	}

	[Fact]
	public void Find_UnknownJob_FailsWithJobNotFound()
	{
		// Arrange

		// Act
		Outcome<Job> found = _pipeline.Find(7);

		// Assert
		found.ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public void List_Jobs_AreOrderedByIssue()
	{
		// Arrange
		_pipeline.Start(42, "Add User search");
		_pipeline.Start(7, "Fix sign-out");

		// Act
		IReadOnlyList<Job> jobs = _pipeline.List();

		// Assert
		jobs.Select(job => job.Issue).Should().Equal(7, 42);
	}

	[Fact]
	public async Task MoveAsync_Legal_SavesTheMoveWithItsNote()
	{
		// Arrange
		_pipeline.Start(42, "Add User search");

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.Value.Should().BeEquivalentTo(new { Stage = JobStage.Spec });
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			History = new[] { new JobEvent(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted") },
		});
	}

	[Fact]
	public async Task MoveAsync_Illegal_FailsAndLeavesTheJobAsItWas()
	{
		// Arrange
		_pipeline.Start(42, "Add User search");

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Build, null, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.IllegalMove");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
	}

	[Theory]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	[InlineData(JobStage.Escalated)]
	public async Task MoveAsync_BackToBuild_FilesTheLastRoundsReviewsAndApprovalUnderItsRound(JobStage from)
	{
		// Arrange
		Save(new Job(42, "Add User search", from, 2, []));
		string folder = Path.Combine(_folder.Path, "factory", "jobs", "42");
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), """{ "verdict": "changes" }""",
			TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(Path.Combine(folder, "approval.json"), """{ "decision": "changes" }""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Build, "review findings",
			TestContext.Current.CancellationToken);

		// Assert
		moved.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 3 });
		Directory.EnumerateFiles(Path.Combine(folder, "rounds", "2")).Select(Path.GetFileName)
			.Order(StringComparer.Ordinal).Should().Equal("approval.json", "review-code.json");
		_jobs.For(42).ReadReviews().Should().BeEmpty();
		_jobs.For(42).ReadApproval().ErrorCode.Should().Be("JobFile.Missing");
	}

	[Fact]
	public async Task MoveAsync_BackToBuildForAConflict_KeepsTheRoundAndFilesNothing()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Approve, 2, []));
		string folder = Path.Combine(_folder.Path, "factory", "jobs", "42");
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), """{ "verdict": "pass" }""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Build, "conflicts with main",
			TestContext.Current.CancellationToken, conflict: true);

		// Assert
		moved.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 2 });
		_jobs.For(42).ReadJob().Value!.History.Should().ContainSingle().Which.Conflict.Should().BeTrue();
		Directory.Exists(Path.Combine(folder, "rounds")).Should().BeFalse();
	}

	[Fact]
	public async Task MoveAsync_IllegalMoveToBuild_FilesNothing()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Merged, 1, []));
		string folder = Path.Combine(_folder.Path, "factory", "jobs", "42");
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), """{ "verdict": "pass" }""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Build, null, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.IllegalMove");
		_jobs.For(42).ReadReviews().Should().ContainSingle();
		Directory.Exists(Path.Combine(folder, "rounds")).Should().BeFalse();
	}

	[Fact]
	public async Task MoveAsync_UnknownJob_FailsWithJobNotFound()
	{
		// Arrange

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(7, JobStage.Spec, null, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.NotFound");
	}

	[Theory]
	[InlineData(JobStage.Intake, JobStage.NeedsInfo, "workshop:in-progress", "workshop:needs-info")]
	[InlineData(JobStage.Build, JobStage.Escalated, "workshop:in-progress", "workshop:needs-human")]
	[InlineData(JobStage.Approve, JobStage.Escalated, "workshop:in-progress", "workshop:needs-human")]
	[InlineData(JobStage.NeedsInfo, JobStage.Intake, "workshop:needs-info", "workshop:in-progress")]
	[InlineData(JobStage.Escalated, JobStage.Build, "workshop:needs-human", "workshop:in-progress")]
	public async Task MoveAsync_ThatChangesWhoActs_SwapsTheIssuesLabel(
		JobStage from, JobStage to, string removed, string added)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = from });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, to, null, TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(to);
		await _issues.Received(1).RemoveLabelAsync(42, removed, Arg.Any<CancellationToken>());
		await _issues.Received(1).AddLabelAsync(42, added, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task MoveAsync_ToRejected_ClearsTheInProgressLabel()
	{
		// Arrange
		Save(Job.Start(42, "Add User search"));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Rejected, null, TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Rejected);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.DidNotReceiveWithAnyArgs().AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(JobStage.Build, "workshop:in-progress")]
	[InlineData(JobStage.Escalated, "workshop:needs-human")]
	public async Task MoveAsync_ManualJobToDelivered_ClearsItsLabel(JobStage from, string removed)
	{
		// Arrange
		Save(Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = from, Round = 1 });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Delivered, "delivered by the reapply", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Delivered);
		await _issues.Received(1).RemoveLabelAsync(42, removed, Arg.Any<CancellationToken>());
		await _issues.DidNotReceiveWithAnyArgs().AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MoveAsync_EscalatedJobToRejected_EndsItAndClearsItsLabel()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "replaced by #43", TestContext.Current.CancellationToken);

		// Assert
		moved.Value.Should().BeEquivalentTo(new { Stage = JobStage.Rejected, IsActive = false });
		moved.Value!.History[^1].Note.Should().Be("replaced by #43");
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>());
		await _issues.DidNotReceiveWithAnyArgs().AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("  ")]
	public async Task MoveAsync_EscalatedJobToRejectedWithoutANote_IsRefusedAndStaysEscalated(string? note)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Rejected, note, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.NoteRequired");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Escalated });
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task MoveAsync_EscalatedJobToApproveWithAGoAhead_SavesTheGoAhead()
	{
		// Arrange
		Save(Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Escalated, Round = 1 });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42,
			JobStage.Approve,
			"go-ahead from the maintainer",
			TestContext.Current.CancellationToken,
			goAhead: GoAheadHead);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Approve);
		_pipeline.FindGoAhead(42).Value.Should().BeEquivalentTo(
			new { GoAhead = GoAheadHead, Note = "go-ahead from the maintainer" });
	}

	[Theory]
	[InlineData("""{ "verdict": "changes" }""")]
	[InlineData("""{ "findings": [] }""")]
	[InlineData("not json")]
	public async Task FindGoAhead_AReviewSinceTheGoAheadThatDoesntPass_IsRefusedAsLapsed(string answer)
	{
		// Arrange
		Save(ReviewedSinceTheGoAhead());
		SaveRoute(Reviewer.Code, Reviewer.Security);
		await WriteReviewAsync("security", answer);
		await WriteReviewAsync("code", """{ "verdict": "pass" }""");

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.ErrorCode.Should().Be("Job.GoAheadLapsed");
		found.Message.Should().Contain("security");
	}

	[Fact]
	public async Task FindGoAhead_EveryReviewSinceTheGoAheadPasses_Holds()
	{
		// Arrange
		Save(ReviewedSinceTheGoAhead());
		SaveRoute(Reviewer.Code);
		await WriteReviewAsync("code", """{ "verdict": "pass" }""");

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.Value.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
	}

	[Fact]
	public async Task FindGoAhead_AListedReviewerWithNoAnswerSinceTheGoAhead_IsRefusedAsLapsed()
	{
		// Arrange
		Save(ReviewedSinceTheGoAhead());
		SaveRoute(Reviewer.Code, Reviewer.Security);
		await WriteReviewAsync("code", """{ "verdict": "pass" }""");

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.ErrorCode.Should().Be("Job.GoAheadLapsed");
		found.Message.Should().Contain("security");
	}

	[Fact]
	public async Task FindGoAhead_NoRouteSinceTheGoAhead_IsRefusedAsLapsed()
	{
		// Arrange
		Save(ReviewedSinceTheGoAhead());
		await WriteReviewAsync("code", """{ "verdict": "pass" }""");

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.ErrorCode.Should().Be("Job.GoAheadLapsed");
	}

	[Fact]
	public async Task FindGoAhead_TheReviewsThePersonGaveTheGoAheadOver_StillHolds()
	{
		// Arrange
		Job escalated = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		Save(escalated.MoveTo(JobStage.Approve, 3, FixedTime.Noon, "go ahead", goAhead: GoAheadHead).Value!);
		await WriteReviewAsync("security", """{ "verdict": "changes" }""");

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.Value.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
	}

	[Fact]
	public void FindGoAhead_JobWithNone_IsRefusedWithNoGoAhead()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Approve, Round = 1 });

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.ErrorCode.Should().Be("Job.NoGoAhead");
	}

	[Fact]
	public void FindGoAhead_NoSuchJob_IsRefusedWithNotFound()
	{
		// Arrange

		// Act
		Outcome<JobEvent> found = _pipeline.FindGoAhead(42);

		// Assert
		found.ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task MoveAsync_BetweenWorkingStages_LeavesTheLabelsAlone()
	{
		// Arrange
		_pipeline.Start(42, "Add User search");

		// Act
		await _pipeline.MoveAsync(42, JobStage.Spec, null, TestContext.Current.CancellationToken);

		// Assert
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task MoveAsync_WhenLabellingFails_FailsWithItsErrorAndLeavesTheJobAsItWas()
	{
		// Arrange
		_pipeline.Start(42, "Add User search");
		_issues.AddLabelAsync(42, "workshop:needs-info", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 403"));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.NeedsInfo, null, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("GitHub.Failed");
		moved.Message.Should().Be("HTTP 403");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
	}

	[Fact]
	public async Task QueueAsync_QueuedIssues_PairsEachWithItsJob()
	{
		// Arrange
		Job building = Job.Start(7, "Fix sign-out") with { Stage = JobStage.Build };
		Save(building);
		QueuedIssue fix = new(7, "Fix sign-out");
		QueuedIssue search = new(12, "Add User search", IsBlocked: true);
		Queue(fix, search);

		// Act
		Outcome<IReadOnlyList<QueueEntry>> queue = await _pipeline.QueueAsync(TestContext.Current.CancellationToken);

		// Assert
		queue.Value.Should().BeEquivalentTo(
			[new QueueEntry(fix, building), new QueueEntry(search, null)], options => options.WithStrictOrdering());
	}

	[Fact]
	public async Task QueueAsync_WhenGitHubFails_FailsWithItsError()
	{
		// Arrange
		_issues.ListQueuedAsync("workshop", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<QueuedIssue>>.Fail("GitHub.Failed", "HTTP 401"));

		// Act
		Outcome<IReadOnlyList<QueueEntry>> queue = await _pipeline.QueueAsync(TestContext.Current.CancellationToken);

		// Assert
		queue.ErrorCode.Should().Be("GitHub.Failed");
		queue.Message.Should().Be("HTTP 401");
	}

	[Fact]
	public async Task NextAsync_Queue_StartsTheOldestIssueWithoutAJob()
	{
		// Arrange
		Save(Job.Start(3, "Old") with { Stage = JobStage.Merged });
		Queue(new QueuedIssue(3, "Old"), new QueuedIssue(7, "Fix sign-out"), new QueuedIssue(12, "Add User search"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 7, Title = "Fix sign-out", Stage = JobStage.Intake });
		_jobs.For(7).ReadJob().Value.Should().BeEquivalentTo(new { Title = "Fix sign-out", Stage = JobStage.Intake });
		_jobs.For(12).ReadJob().ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task NextAsync_BlockedOldestIssue_StartsTheOldestUnblockedOne()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true), new QueuedIssue(12, "Add User search"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value!.Issue.Should().Be(12);
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
		await _issues.DidNotReceive().RemoveLabelAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NextAsync_OnlyBlockedIssues_FailsWithQueueEmptySayingHowManyAreBlocked()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().Contain("1 blocked").And.NotContain("already has a job");
	}

	[Theory]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Escalated)]
	public async Task NextAsync_ActiveJobAtConcurrencyOne_FailsWithQueueFull(JobStage stage)
	{
		// Arrange
		Save(Job.Start(3, "Busy") with { Stage = stage });
		Queue(new QueuedIssue(7, "Fix sign-out"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Full");
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task NextAsync_ManualJobParkedAtBuildAtConcurrencyOne_FailsWithQueueFull()
	{
		// Arrange
		Save(Job.Start(3, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Build, Round = 1 });
		Queue(new QueuedIssue(7, "Fix sign-out"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Full");
	}

	[Fact]
	public async Task NextAsync_QueuedIssueWithAFinishedManualJob_NeverStartsIt()
	{
		// Arrange
		Save(Job.Start(3, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Merged });
		Queue(new QueuedIssue(3, "Rotate the release token"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		_jobs.For(3).ReadJob().Value!.Track.Should().Be(JobTrack.Manual);
	}

	[Theory]
	[InlineData(1, null)]
	[InlineData(2, "Queue.Full")]
	public async Task NextAsync_ConcurrencyTwo_StartsAJobOnlyWhileFewerJobsAreActive(int active, string? errorCode)
	{
		// Arrange
		for (int issue = 1; issue <= active; issue++)
		{
			Save(Job.Start(issue, "Busy") with { Stage = JobStage.Build });
		}

		Queue(new QueuedIssue(7, "Fix sign-out"));
		Pipeline pipeline = new(
			_jobs, s_config with { Concurrency = 2 }, _issues, Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));

		// Act
		Outcome<Job> next = await pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be(errorCode);
	}

	[Fact]
	public async Task NextAsync_WhileAJobWaitsForInformation_StartsTheNextIssue()
	{
		// Arrange
		Save(Job.Start(3, "Unclear") with { Stage = JobStage.NeedsInfo });
		Queue(new QueuedIssue(3, "Unclear"), new QueuedIssue(7, "Fix sign-out"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value!.Issue.Should().Be(7);
	}

	[Theory]
	[InlineData(JobStage.Rejected, true)]
	[InlineData(JobStage.Merged, true)]
	[InlineData(JobStage.Delivered, true)]
	[InlineData(JobStage.NeedsInfo, false)]
	public async Task NextAsync_OnlyIssuesThatHaveAJob_NamesThemInQueueEmptyAndSaysToFileAnEndedOneAgain(
		JobStage stage,
		bool ended)
	{
		// Arrange
		Save(Job.Start(500, "Add User search") with { Stage = stage });
		Queue(new QueuedIssue(500, "Add User search"), new QueuedIssue(7, "Fix sign-out", IsBlocked: true));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().Contain("1 blocked").And.Contain($"1 already has a job (#500 {stage})");
		next.Message!.Contains("file it again as a new issue", StringComparison.Ordinal).Should().Be(ended);
	}

	[Fact]
	public async Task NextAsync_Queue_SwapsTheQueueLabelForInProgress()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out"));

		// Act
		await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert: added first, so a failure between the two never leaves the issue with neither label
		Received.InOrder(() =>
		{
			_issues.AddLabelAsync(7, "workshop:in-progress", Arg.Any<CancellationToken>());
			_issues.RemoveLabelAsync(7, "workshop", Arg.Any<CancellationToken>());
		});
	}

	[Theory]
	[InlineData("workshop:in-progress")]
	[InlineData("workshop")]
	public async Task NextAsync_WhenLabellingFails_FailsWithItsErrorAndStartsNoJob(string failing)
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out"));
		Outcome<bool> failed = Outcome<bool>.Fail("GitHub.Failed", "HTTP 403");
		_issues.AddLabelAsync(7, failing, Arg.Any<CancellationToken>()).Returns(failed);
		_issues.RemoveLabelAsync(7, failing, Arg.Any<CancellationToken>()).Returns(failed);

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("GitHub.Failed");
		next.Message.Should().Be("HTTP 403");
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task NextAsync_WhenGitHubCantListTheQueue_FailsWithItsError()
	{
		// Arrange
		_issues.ListQueuedAsync("workshop", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<QueuedIssue>>.Fail("GitHub.Failed", "HTTP 401"));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("GitHub.Failed");
	}

	// The issue's own labels decide, as GitHub returned them with the queue, so no second listing can miss one past its
	// first page. GitHub's label names don't depend on case.
	[Theory]
	[InlineData("Sandcastle")]
	[InlineData("sandcastle")]
	public async Task NextAsync_OldestIssueAlsoHasAnExcludedLabel_StartsTheNextOne(string label)
	{
		// Arrange
		Pipeline sut = new(
			_jobs, s_config with { Labels = s_config.Labels with { Exclusive = ["Sandcastle"] } }, _issues,
			Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		Queue(
			new QueuedIssue(7, "Fix sign-out", Labels: ["workshop", label]),
			new QueuedIssue(12, "Add User search", Labels: ["workshop", "Sandcastle-ish"]));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 12 });
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
		await _issues.DidNotReceive().AddLabelAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NextAsync_EveryIssueHasAnExcludedLabel_SaysHowManyWereSkippedAndWhy()
	{
		// Arrange
		Pipeline sut = new(
			_jobs, s_config with { Labels = s_config.Labels with { Exclusive = ["Sandcastle", "needs-triage"] } }, _issues,
			Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		Queue(
			new QueuedIssue(7, "Fix sign-out", Labels: ["workshop", "Sandcastle"]),
			new QueuedIssue(12, "Add User search", Labels: ["needs-triage", "workshop"]));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().Contain("0 blocked").And.Contain("2 skipped for carrying Sandcastle or needs-triage");
	}

	[Fact]
	public async Task NextAsync_NoIssueHasAnExcludedLabel_SaysNothingWasSkipped()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true, Labels: ["workshop"]));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().NotContain("skipped");
	}

	// Intake rejects a job whose issue names a protected path, and an issue gets one job, ever: don't spend it.
	[Fact]
	public async Task NextAsync_OldestIssueNamesAProtectedPath_StartsTheNextOne()
	{
		// Arrange
		Pipeline sut = Protecting("factory/**", ".github/**");
		Queue(
			new QueuedIssue(7, "Fix sign-out", Body: "Change `factory/checks.sh`."),
			new QueuedIssue(12, "Add User search", Body: "Add a search box to src/UI/Users.razor."));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 12 });
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
		await _issues.DidNotReceive().AddLabelAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NextAsync_EveryIssueNamesAProtectedPath_NamesEachWithItsPathsInQueueEmpty()
	{
		// Arrange
		Pipeline sut = Protecting("factory/**", ".github/**");
		Queue(
			new QueuedIssue(7, "Fix factory/checks.sh", Body: """
				```yaml
				# .github/workflows/ci.yml
				```
				"""),
			new QueuedIssue(12, "Add User search", IsBlocked: true, Body: "See `.github/labels.yml`."));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().Contain("0 blocked")
			.And.Contain("2 skipped for naming a protected path (#7: factory/checks.sh, .github/workflows/ci.yml; "
				+ "#12: .github/labels.yml)")
			.And.Contain("manual-run");
		_jobs.ListJobs().Should().BeEmpty();
		await _issues.DidNotReceive().AddLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NextAsync_IssueNamesNoProtectedPath_StartsItAndSaysNothingWasSkipped()
	{
		// Arrange
		Pipeline sut = Protecting("factory/**");
		Queue(new QueuedIssue(7, "Fix sign-out", Body: "The factory's sign-out is in `src/UI/SignOut.razor`."));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 7 });
	}

	private Pipeline Protecting(params string[] paths)
	{
		return new Pipeline(
			_jobs, s_config with { ProtectedPaths = paths }, _issues, Substitute.For<IPullRequests>(),
			new FixedTime(FixedTime.Noon));
	}

	private void Queue(params QueuedIssue[] issues)
	{
		_issues.ListQueuedAsync("workshop", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<QueuedIssue>>.Ok(issues));
	}

	private void Save(Job job)
	{
		_jobs.For(job.Issue).WriteJob(job);
	}

	// An escalated job given a go-ahead, sent back to Build by a failed check, and through the Gate and Review again.
	private static Job ReviewedSinceTheGoAhead()
	{
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, 3, FixedTime.Noon, "go ahead", goAhead: GoAheadHead).Value!;
		foreach (JobStage stage in new[] { JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve })
		{
			job = job.MoveTo(stage, 3, FixedTime.Noon, "checks failed").Value!;
		}

		return job;
	}

	private void SaveRoute(params Reviewer[] reviewers)
	{
		ReviewerAssignment[] assignments = [.. reviewers.Select(reviewer => new ReviewerAssignment(reviewer, "sonnet"))];
		_jobs.For(42).WriteRoute(new JobRoute(42, "opus", assignments));
	}

	private async Task WriteReviewAsync(string reviewer, string answer)
	{
		string folder = Path.Combine(_folder.Path, "factory", "jobs", "42");
		Directory.CreateDirectory(folder);
		await File.WriteAllTextAsync(Path.Combine(folder, $"review-{reviewer}.json"), answer,
			TestContext.Current.CancellationToken);
	}
}
