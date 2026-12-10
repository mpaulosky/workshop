// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobCliTests : IDisposable
{
	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku"),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly JobFolders _jobs;
	private readonly JobCli _cli;

	public JobCliTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_issues.AddLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_issues.RemoveLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_cli = new JobCli(_jobs, s_config, _issues, Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon), _output, _error);
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Fact]
	public async Task RunAsync_New_SavesAJobAtIntake()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Title = "Add User search", Stage = JobStage.Intake });
	}

	[Fact]
	public async Task RunAsync_NewForAnExistingJob_IsRefused()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["new", "42", "Again"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Job.AlreadyExists");
	}

	[Fact]
	public async Task RunAsync_MoveLegal_SavesTheMoveWithItsNote()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", "spec", "--note", "accepted"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			History = new[] { new JobEvent(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted") },
		});
	}

	[Theory]
	[InlineData("build", "Job.IllegalMove")]
	[InlineData("nowhere", "Job.UnknownStage")]
	public async Task RunAsync_MoveRefused_LeavesTheJobAsItWas(string stage, string errorCode)
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", stage], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain(errorCode);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
	}

	[Fact]
	public async Task RunAsync_MoveUnknownJob_FailsWithJobNotFound()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["move", "7", "spec"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Job.NotFound");
	}

	[Fact]
	public async Task RunAsync_List_PrintsOneLinePerJob()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);
		await _cli.RunAsync(["new", "7", "Fix sign-out"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["list"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7\tIntake\t0\tFix sign-out{Environment.NewLine}42\tIntake\t0\tAdd User search{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_Show_PrintsTheJobAsJson()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["show", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Contain("\"title\": \"Add User search\"");
	}

	[Theory]
	[InlineData()]
	[InlineData("fly")]
	[InlineData("new", "x", "Title")]
	[InlineData("move", "42")]
	[InlineData("next", "7")]
	[InlineData("queue", "all")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: job");
	}

	[Fact]
	public async Task RunAsync_Queue_PrintsEachQueuedIssueWithItsJobStageOrWaiting()
	{
		// Arrange
		Save(Job.Start(7, "Fix sign-out") with { Stage = JobStage.Build });
		Queue(new QueuedIssue(7, "Fix sign-out"), new QueuedIssue(12, "Add User search"));

		// Act
		int exitCode = await _cli.RunAsync(["queue"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7\tBuild\tFix sign-out{Environment.NewLine}12\twaiting\tAdd User search{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_QueueWithABlockedIssue_MarksItBlockedUnlessItHasAJob()
	{
		// Arrange
		Save(Job.Start(7, "Fix sign-out") with { Stage = JobStage.Build });
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true), new QueuedIssue(12, "Add User search", IsBlocked: true));

		// Act
		int exitCode = await _cli.RunAsync(["queue"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7\tBuild\tFix sign-out{Environment.NewLine}12\tblocked\tAdd User search{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_QueueWhenGitHubFails_IsRefusedWithItsError()
	{
		// Arrange
		_issues.ListQueuedAsync("workshop", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<QueuedIssue>>.Fail("GitHub.Failed", "HTTP 401"));

		// Act
		int exitCode = await _cli.RunAsync(["queue"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("GitHub.Failed: HTTP 401");
	}

	[Fact]
	public async Task RunAsync_Next_StartsTheOldestIssueWithoutAJobAndPrintsIt()
	{
		// Arrange
		Save(Job.Start(3, "Old") with { Stage = JobStage.Merged });
		Queue(new QueuedIssue(3, "Old"), new QueuedIssue(7, "Fix sign-out"), new QueuedIssue(12, "Add User search"));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7{Environment.NewLine}");
		_jobs.For(7).ReadJob().Value.Should().BeEquivalentTo(new { Title = "Fix sign-out", Stage = JobStage.Intake });
		_jobs.For(12).ReadJob().ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task RunAsync_NextWithABlockedOldestIssue_StartsTheOldestUnblockedOne()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true), new QueuedIssue(12, "Add User search"));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"12{Environment.NewLine}");
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
		await _issues.DidNotReceive().RemoveLabelAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_NextWithOnlyBlockedIssues_IsRefusedAsQueueEmptyAndSaysHowManyAreBlocked()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Queue.Empty").And.Contain("1 blocked");
	}

	[Theory]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Escalated)]
	public async Task RunAsync_NextWithAnActiveJobAtConcurrencyOne_IsRefusedAsQueueFull(JobStage stage)
	{
		// Arrange
		Save(Job.Start(3, "Busy") with { Stage = stage });
		Queue(new QueuedIssue(7, "Fix sign-out"));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Queue.Full");
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
	}

	[Theory]
	[InlineData(1, 0)]
	[InlineData(2, 1)]
	public async Task RunAsync_NextAtConcurrencyTwo_StartsAJobOnlyWhileFewerJobsAreActive(int active, int expectedExitCode)
	{
		// Arrange
		for (int issue = 1; issue <= active; issue++)
		{
			Save(Job.Start(issue, "Busy") with { Stage = JobStage.Build });
		}

		Queue(new QueuedIssue(7, "Fix sign-out"));
		JobCli cli = new(
			_jobs, s_config with { Concurrency = 2 }, _issues, Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon),
			_output, _error);

		// Act
		int exitCode = await cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(expectedExitCode);
	}

	[Fact]
	public async Task RunAsync_NextWhileAJobWaitsForInformation_StartsTheNextIssue()
	{
		// Arrange
		Save(Job.Start(3, "Unclear") with { Stage = JobStage.NeedsInfo });
		Queue(new QueuedIssue(3, "Unclear"), new QueuedIssue(7, "Fix sign-out"));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_NextWithNothingWaiting_IsRefusedAsQueueEmpty()
	{
		// Arrange
		Save(Job.Start(3, "Unclear") with { Stage = JobStage.NeedsInfo });
		Queue(new QueuedIssue(3, "Unclear"));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Queue.Empty");
	}

	[Theory]
	[InlineData(JobStage.Rejected, true)]
	[InlineData(JobStage.Merged, true)]
	[InlineData(JobStage.NeedsInfo, false)]
	public async Task RunAsync_NextWithOnlyIssuesThatHaveAJob_NamesThemInQueueEmptyAndSaysToFileAnEndedOneAgain(
		JobStage stage,
		bool ended)
	{
		// Arrange
		Save(Job.Start(500, "Add User search") with { Stage = stage });
		Queue(new QueuedIssue(500, "Add User search"), new QueuedIssue(7, "Fix sign-out", IsBlocked: true));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		string error = _error.ToString();
		error.Should().Contain("Queue.Empty").And.Contain("1 blocked").And.Contain($"1 already has a job (#500 {stage})");
		error.Contains("file it again as a new issue", StringComparison.Ordinal).Should().Be(ended);
	}

	[Fact]
	public async Task RunAsync_NextWithOnlyBlockedIssues_SaysNothingAboutIssuesThatHaveAJob()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().NotContain("already has a job");
	}

	[Theory]
	[InlineData(JobStage.Intake, "needsinfo", "workshop:in-progress", "workshop:needs-info")]
	[InlineData(JobStage.Build, "escalated", "workshop:in-progress", "workshop:needs-human")]
	[InlineData(JobStage.Approve, "escalated", "workshop:in-progress", "workshop:needs-human")]
	[InlineData(JobStage.NeedsInfo, "intake", "workshop:needs-info", "workshop:in-progress")]
	[InlineData(JobStage.Escalated, "build", "workshop:needs-human", "workshop:in-progress")]
	public async Task RunAsync_MoveThatChangesWhoActs_SwapsTheIssuesLabel(
		JobStage from, string stage, string removed, string added)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = from });

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", stage], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _issues.Received(1).RemoveLabelAsync(42, removed, Arg.Any<CancellationToken>());
		await _issues.Received(1).AddLabelAsync(42, added, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_MoveToRejected_ClearsTheInProgressLabel()
	{
		// Arrange
		Save(Job.Start(42, "Add User search"));

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", "rejected"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.DidNotReceiveWithAnyArgs().AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_MoveBetweenWorkingStages_LeavesTheLabelsAlone()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		await _cli.RunAsync(["move", "42", "spec"], TestContext.Current.CancellationToken);

		// Assert
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task RunAsync_MoveWhenLabellingFails_IsRefusedAndLeavesTheJobAsItWas()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);
		_issues.AddLabelAsync(42, "workshop:needs-info", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 403"));

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", "needsinfo"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("GitHub.Failed: HTTP 403");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
	}

	[Fact]
	public async Task RunAsync_Next_SwapsTheQueueLabelForInProgress()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out"));

		// Act
		await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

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
	public async Task RunAsync_NextWhenLabellingFails_IsRefusedAndStartsNoJob(string failing)
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out"));
		Outcome<bool> failed = Outcome<bool>.Fail("GitHub.Failed", "HTTP 403");
		_issues.AddLabelAsync(7, failing, Arg.Any<CancellationToken>()).Returns(failed);
		_issues.RemoveLabelAsync(7, failing, Arg.Any<CancellationToken>()).Returns(failed);

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("GitHub.Failed: HTTP 403");
		_jobs.For(7).ReadJob().ErrorCode.Should().Be("Job.NotFound");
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
}
