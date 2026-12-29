// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text;
using System.Text.Json.Nodes;

using Workshop.Config;
using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobCliTests : IDisposable
{
	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

	private const string Head = "abc123";

	// The full id of the commit a merge is given, which the job's pull request and its gate.json are at.
	private const string MergeHead = "abc123abc123abc123abc123abc123abc123abc1";

	// A full SHA-256 id, as a repository with that object format names its commits.
	private const string Sha256Head = "abc123abc123abc123abc123abc123abc123abc123abc123abc123abc123abc1";

	private const string Unparseable =
		"Question.Unparseable: The question isn't a JSON object of the shape job.cs ask reads.";

	private const string HiddenTextRefusal =
		"Question.HiddenText: The question holds a line break or a hidden character.";

	// Half a character, which JSON can escape and no text can hold.
	private const string LoneSurrogate = "\"\\ud800\"";

	// On one line, so a command that writes the list again changes its bytes.
	private const string OneLesson =
		"""{"lessons":[{"text":"Assert the exact value","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""";

	private const string OutOfRange = "Question.SuggestedOutOfRange: suggested must be a number from 0 to 1.";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly JobFolders _jobs;
	private readonly JobCli _cli;

	public JobCliTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_issues.AddLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_issues.RemoveLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.CloseAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.ListBlockersAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<LinkedIssue>>.Ok([]));
		_issues.ListBlockingAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<LinkedIssue>>.Ok([]));
		_issues.ReadIdAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<long>.Ok(1000 + call.Arg<int>()));
		_issues.AddBlockerAsync(Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.RemoveBlockerAsync(Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.IsOpenIssueAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<PullRequest>>.Ok([]));
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<MergedPull>>.Ok([]));
		_cli = new JobCli(new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon)), _output, _error);
	}

	private string LessonsPath => Path.Combine(_folder.Path, "factory", "jobs", "test-lessons.json");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Theory]
	[InlineData()]
	[InlineData("fly")]
	[InlineData("new", "x", "Title")]
	[InlineData("new", "0", "Title")]
	[InlineData("new", "42", "Title", "--manul")]
	[InlineData("move", "42")]
	[InlineData("move", "42", "spec", "--notes", "x")]
	[InlineData("move", "42", "build", "--note", "x", "--conflict")]
	[InlineData("move", "42", "spec", "--note", "x", "--tests")]
	[InlineData("move", "42", "build", "--tests")]
	[InlineData("show", "-1")]
	[InlineData("merge", "42", "now")]
	[InlineData("next", "7")]
	[InlineData("queue", "all")]
	[InlineData("go-ahead")]
	[InlineData("go-ahead", "x")]
	[InlineData("move", "42", "approve", "--note", "x", "--go-ahead", GoAheadHead)]
	[InlineData("move", "42", "approve", "--go-ahead")]
	[InlineData("pr", "42")]
	[InlineData("pr", "42", "--title", "t")]
	[InlineData("pr", "x", "--title", "t", "--body-file", "f")]
	[InlineData("pr", "42", "--body-file", "f", "--title", "t")]
	[InlineData("move", "42", "rejected", "--replaced-by", "43")]
	[InlineData("move", "42", "rejected", "--note", "x", "--replaced-by")]
	[InlineData("move", "42", "rejected", "--note", "x", "--replaced-by", "x")]
	[InlineData("move", "42", "rejected", "--note", "x", "--replaced-by", "0")]
	[InlineData("move", "42", "spec", "--note", "x", "--replaced-by", "43")]
	[InlineData("move", "42", "rejected", "--replaced-by", "43", "--note", "x")]
	[InlineData("move", "42", "build", "--widen")]
	[InlineData("move", "42", "spec", "--extra-rounds")]
	[InlineData("move", "42", "spec", "--note", "x", "--widen")]
	[InlineData("move", "42", "spec", "--extra-rounds", "--widen")]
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
	public async Task RunAsync_BadArguments_UsageListsTheWideningAndTheExtraRounds()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", "build", "--widen"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("job move <issue> spec --widen [--note <text>]")
			.And.Contain("job move <issue> build --extra-rounds [--note <text>]")
			.And.Contain("job move <issue> spec --widen --extra-rounds [--note <text>]");
	}

	[Fact]
	public async Task RunAsync_New_SavesTheJobAndPrintsNothing()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().BeEmpty();
		_jobs.For(42).ReadJob().Value!.Title.Should().Be("Add User search");
	}

	[Fact]
	public async Task RunAsync_NewManual_SavesAManualJob()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(
			["new", "42", "Rotate the release token", "--manual"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value!.Track.Should().Be(JobTrack.Manual);
		await _issues.Received(1).AddLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_NewWhenLabellingFails_PrintsTheRefusalAndExitsOne()
	{
		// Arrange
		_issues.AddLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 403"));

		// Act
		int exitCode = await _cli.RunAsync(
			["new", "42", "Rotate the release token", "--manual"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("GitHub.Failed");
		_jobs.For(42).ReadJob().ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task RunAsync_ShowManualJob_PrintsItsTrack()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Rotate the release token", "--manual"], TestContext.Current.CancellationToken);

		// Act
		await _cli.RunAsync(["show", "42"], TestContext.Current.CancellationToken);

		// Assert
		_output.ToString().Should().Contain("\"track\": \"Manual\"");
	}

	[Fact]
	public async Task RunAsync_Refused_PrintsCodeAndMessageAndExitsOne()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["new", "42", "Again"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be($"Job.AlreadyExists: There's already a job for issue 42.{Environment.NewLine}");
	}

	[Theory]
	[InlineData("spec", JobStage.Spec)]
	[InlineData("NeedsInfo", JobStage.NeedsInfo)]
	public async Task RunAsync_MoveWithANote_MovesTheJobToTheNamedStageWhateverItsCase(string stage, JobStage expected)
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", stage, "--note", "accepted"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = expected,
			History = new[] { new JobEvent(JobStage.Intake, expected, FixedTime.Noon, "accepted") },
		});
	}

	[Theory]
	[InlineData("move", "42", "build", "--conflict")]
	[InlineData("move", "42", "build", "--conflict", "--note", "conflicts with main")]
	public async Task RunAsync_MoveBackToBuildForAConflict_KeepsTheRound(params string[] args)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Gate, 2, []));

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Build,
			Round = 2,
			History = new[] { new { Conflict = true } },
		});
	}

	[Theory]
	[InlineData(null)]
	[InlineData("tests: 1, 3")]
	public async Task RunAsync_MoveBackToSpecForTests_KeepsTheRoundAndMarksTheMove(string? note)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Review, 2, []));
		string[] args = note is null
			? ["move", "42", "spec", "--tests"]
			: ["move", "42", "spec", "--tests", "--note", note];

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			Round = 2,
			History = new[] { new JobEvent(JobStage.Review, JobStage.Spec, FixedTime.Noon, note, Tests: true) },
		});
	}

	[Theory]
	[InlineData(2, JobStage.Spec, 2, false, null, "move", "42", "spec", "--widen")]
	[InlineData(2, JobStage.Spec, 2, false, "a case", "move", "42", "spec", "--widen", "--note", "a case")]
	[InlineData(3, JobStage.Build, 4, true, null, "move", "42", "build", "--extra-rounds")]
	[InlineData(3, JobStage.Build, 4, true, "a fix", "move", "42", "build", "--extra-rounds", "--note", "a fix")]
	[InlineData(3, JobStage.Spec, 3, true, null, "move", "42", "spec", "--widen", "--extra-rounds")]
	[InlineData(
		3, JobStage.Spec, 3, true, "a case", "move", "42", "spec", "--widen", "--extra-rounds", "--note", "a case")]
	public async Task RunAsync_MoveToWidenOrWithExtraRounds_SavesTheMove(
		int round, JobStage expected, int expectedRound, bool extraRoundsGiven, string? note, params string[] args)
	{
		// Arrange
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, round, [accepted]));

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Should().BeEquivalentTo(new { Stage = expected, Round = expectedRound });
		saved.ExtraRounds.Should().Be(extraRoundsGiven ? 1 : null);
		saved.History[^1].Should().Be(new JobEvent(JobStage.Approve, expected, FixedTime.Noon, note));
	}

	[Theory]
	[InlineData(2, 1, false, "Job.WideningsExhausted", "move", "42", "spec", "--widen")]
	[InlineData(3, 0, false, "Job.RoundsExhausted", "move", "42", "spec", "--widen", "--note", "a case")]
	[InlineData(2, 0, false, "Job.ExtraRoundsNotNeeded", "move", "42", "build", "--extra-rounds")]
	[InlineData(2, 0, false, "Job.ExtraRoundsNotNeeded", "move", "42", "spec", "--widen", "--extra-rounds")]
	[InlineData(4, 0, true, "Job.ExtraRoundsExhausted", "move", "42", "build", "--extra-rounds", "--note", "a fix")]
	[InlineData(4, 0, true, "Job.ExtraRoundsExhausted", "move", "42", "spec", "--widen", "--extra-rounds")]
	public async Task RunAsync_WideningOrExtraRoundsRefused_PrintsTheCodeAndExitsOne(
		int round, int widenings, bool extraRoundsGiven, string errorCode, params string[] args)
	{
		// Arrange
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		JobEvent widening = new(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case");
		Job job = new(42, "Add User search", JobStage.Approve, round, [accepted, .. Enumerable.Repeat(widening, widenings)])
		{
			ExtraRounds = extraRoundsGiven ? 0 : null,
		};
		_jobs.For(42).WriteJob(job);

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith(errorCode + ": ");
		_output.ToString().Should().BeEmpty();
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(job);
	}

	[Theory]
	[InlineData("move", "42", "approve", "--go-ahead", GoAheadHead)]
	[InlineData("move", "42", "approve", "--go-ahead", GoAheadHead, "--note", "merge it when green")]
	public async Task RunAsync_MoveToApproveWithAGoAhead_RecordsTheGoAhead(params string[] args)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Rotate the release token", JobStage.Escalated, 1, [], JobTrack.Manual));

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Approve,
			History = new[] { new { GoAhead = GoAheadHead } },
		});
	}

	[Fact]
	public async Task RunAsync_GoAheadThatHolds_PrintsWhenAndWhyAndExitsZero()
	{
		// Arrange
		JobEvent goAhead = new(
			JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "merge it when green", GoAhead: GoAheadHead);
		_jobs.For(42).WriteJob(new Job(42, "Rotate the release token", JobStage.Approve, 1, [goAhead], JobTrack.Manual));

		// Act
		int exitCode = await _cli.RunAsync(["go-ahead", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Trim().Should().Be($"HOLDS {GoAheadHead} {FixedTime.Noon:O} merge it when green");
	}

	[Fact]
	public async Task RunAsync_GoAheadThatDoesntHold_IsRefusedWithNoGoAhead()
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Rotate the release token", JobStage.Approve, 1, [], JobTrack.Manual));

		// Act
		int exitCode = await _cli.RunAsync(["go-ahead", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Job.NoGoAhead: ");
	}

	[Theory]
	[InlineData("nowhere")]
	[InlineData("3")]
	public async Task RunAsync_MoveToAStageThatDoesntExist_IsRefusedWithUnknownStage(string stage)
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["move", "42", stage], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be($"Job.UnknownStage: There's no stage called '{stage}'.{Environment.NewLine}");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Intake);
	}

	[Fact]
	public async Task RunAsync_List_PrintsOneLinePerJob()
	{
		// Arrange
		await _cli.RunAsync(["new", "42", "Add User search", "--manual"], TestContext.Current.CancellationToken);
		await _cli.RunAsync(["new", "7", "Fix sign-out"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["list"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"7\tIntake\t0\tWorkshop\tFix sign-out{Environment.NewLine}"
				+ $"42\tIntake\t0\tManual\tAdd User search{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_ListWithAStalledJob_PrintsStalledAfterItsStage()
	{
		// Arrange
		DateTimeOffset old = FixedTime.Noon.AddDays(-2);
		SaveAtBuild(7, "Fix sign-out", FixedTime.Noon.AddMinutes(-1), old);
		SaveAtBuild(42, "Add User search", FixedTime.Noon.AddHours(-10), old);
		FixedTime time = new(FixedTime.Noon);
		JobCli cli = new(
			new Pipeline(_jobs, s_config, _issues, _pulls, time), _output, _error,
			stalls: new StallCheck(_jobs, new StallSettings(MarginPercent: 20, FloorMinutes: 5), time));

		// Act
		int exitCode = await cli.RunAsync(["list"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"7\tBuild\t1\tWorkshop\tFix sign-out{Environment.NewLine}"
				+ $"42\tBuild stalled?\t1\tWorkshop\tAdd User search{Environment.NewLine}");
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

	[Fact]
	public async Task RunAsync_ShowUnknownJob_IsRefusedWithJobNotFound()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["show", "7"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Job.NotFound: ");
	}

	[Fact]
	public async Task RunAsync_Queue_PrintsEachQueuedIssueWithItsJobStageBlockedOrWaiting()
	{
		// Arrange
		_jobs.For(7).WriteJob(Job.Start(7, "Fix sign-out") with { Stage = JobStage.Build });
		Queue(
			new QueuedIssue(7, "Fix sign-out", IsBlocked: true),
			new QueuedIssue(12, "Add User search", IsBlocked: true),
			new QueuedIssue(15, "Show Roles"));

		// Act
		int exitCode = await _cli.RunAsync(["queue"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"7\tBuild\tFix sign-out{Environment.NewLine}12\tblocked\tAdd User search{Environment.NewLine}15\twaiting\tShow Roles{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_QueueWithAMilestoneRequired_PrintsNoMilestoneForAnIssueWithoutOne()
	{
		// Arrange
		JobCli cli = new(
			new Pipeline(
				_jobs, s_config with { Queue = new QueueSettings(RequireMilestone: true) }, _issues, _pulls,
				new FixedTime(FixedTime.Noon)),
			_output,
			_error);
		Queue(new QueuedIssue(7, "Fix sign-out", HasMilestone: false), new QueuedIssue(12, "Add User search"));

		// Act
		int exitCode = await cli.RunAsync(["queue"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"7\tno milestone\tFix sign-out{Environment.NewLine}12\twaiting\tAdd User search{Environment.NewLine}");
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
		_error.ToString().Should().Be($"GitHub.Failed: HTTP 401{Environment.NewLine}");
	}

	// The job is rejected whatever GitHub does with its issue, so a close it refuses is a warning, not a refusal.
	[Fact]
	public async Task RunAsync_MoveToRejectedWhenTheCloseFails_PrintsAWarningAndExitsZero()
	{
		// Arrange
		_jobs.For(42).WriteJob(Job.Start(42, "Add User search"));
		_issues.CloseAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		int exitCode = await _cli.RunAsync(
			["move", "42", "rejected", "--note", "out of scope"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Should().Be(
			$"Job 42 is at Rejected, but its issue wasn't closed: GitHub.Failed: HTTP 502{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_MoveToRejectedReplacedByAnotherIssue_ClosesItAsADuplicate()
	{
		// Arrange
		_jobs.For(42).WriteJob(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });

		// Act
		int exitCode = await _cli.RunAsync(
			["move", "42", "rejected", "--note", "refiled as #43", "--replaced-by", "43"],
			TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_error.ToString().Should().BeEmpty();
		await _issues.Received(1).CloseAsync(42, "duplicate", Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CloseAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.Received(1).CommentAsync(
			42, "Workshop: Escalated → Rejected, Round 1: `refiled as #43`. Replaced by #43.", Arg.Any<CancellationToken>());
		await _issues.Received(1).ListBlockersAsync(43, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_Next_PrintsTheStartedIssue()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out"));

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_NextWithNothingToStart_IsRefusedWithQueueEmpty()
	{
		// Arrange
		Queue();

		// Act
		int exitCode = await _cli.RunAsync(["next"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be(
			$"Queue.Empty: No open issue labelled workshop is ready for a job; 0 blocked.{Environment.NewLine}");
	}

	[Theory]
	[InlineData(false, "")]
	[InlineData(true, "Merged, but workshop:in-progress is still on the issue: HTTP 502")]
	public async Task RunAsync_Merge_PrintsTheMergeAndAnyLabelLeftBehind(bool labelFails, string warning)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, []));
		GatePassed(MergeHead);
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(
				[new PullRequest(7, "feature/42-add-search", MergeHead, false, InThisRepository: true)]));
		_pulls.GetBranchHeadAsync("feature/42-add-search", Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok(MergeHead));
		_pulls.ListCheckRunsAsync(MergeHead, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]));
		_pulls.SquashMergeAsync(7, MergeHead, Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		if (labelFails)
		{
			_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42", "--head", MergeHead], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"MERGED 42 PR 7 at {MergeHead}{Environment.NewLine}"
			+ $"NEXT: 1 slot free; run job.cs next (step 1.4){Environment.NewLine}");
		_error.ToString().Should().Be(labelFails ? warning + Environment.NewLine : string.Empty);
	}

	// A merge frees a slot, so the orchestrator is told to fill it before it works another job.
	[Theory]
	[InlineData(2, "MERGED 42 PR 7 at " + MergeHead, "NEXT: 2 slots free; run job.cs next (step 1.4)")]
	[InlineData(3, "MERGED 42 PR 7 at " + MergeHead, "NEXT: 1 slot free; run job.cs next (step 1.4)")]
	[InlineData(4, "MERGED 42 PR 7 at " + MergeHead)]
	public async Task RunAsync_Merge_PrintsTheFreeSlotsAfterTheMerge(int others, params string[] lines)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, []));
		GatePassed(MergeHead);
		for (int other = 1; other <= others; other++)
		{
			_jobs.For(100 + other).WriteJob(new Job(100 + other, "Another job", JobStage.Build, 1, []));
		}

		_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(
				[new PullRequest(7, "feature/42-add-search", MergeHead, false, InThisRepository: true)]));
		_pulls.GetBranchHeadAsync("feature/42-add-search", Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok(MergeHead));
		_pulls.ListCheckRunsAsync(MergeHead, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]));
		_pulls.SquashMergeAsync(7, MergeHead, Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		JobCli cli = CliWithConcurrency(4);

		// Act
		int exitCode = await cli.RunAsync(["merge", "42", "--head", MergeHead], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(Stdout(lines));
		_error.ToString().Should().BeEmpty();
	}

	// One NEXT: line for the whole sync, and only when it freed a slot someone can fill.
	[Theory]
	[InlineData("two ended", "MERGED 7 PR 8", "MERGED 42 PR 9", "NEXT: 2 slots free; run job.cs next (step 1.4)")]
	[InlineData("none ended")]
	[InlineData("still full", "MERGED 7 PR 8")]
	public async Task RunAsync_Sync_PrintsOneNextLineOnlyWhenItEndedAJobAndASlotIsFree(
		string scenario, params string[] lines)
	{
		// Arrange
		DateTimeOffset started = FixedTime.Noon.AddHours(-2);
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, started, null)];
		List<MergedPull> merged = [];
		switch (scenario)
		{
			case "two ended":
				_jobs.For(7).WriteJob(new Job(7, "Fix sign-out", JobStage.Approve, 1, history));
				_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, history));
				merged.Add(new MergedPull(8, "fix/7-sign-out", started.AddHours(1), InThisRepository: true));
				merged.Add(new MergedPull(9, "feature/42-add-search", started.AddHours(1), InThisRepository: true));
				break;
			case "none ended":
				_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Build, 1, history));
				break;
			default:
				_jobs.For(7).WriteJob(new Job(7, "Fix sign-out", JobStage.Approve, 1, history));
				_jobs.For(41).WriteJob(new Job(41, "Add sign-in", JobStage.Build, 1, history));
				_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Build, 1, history));
				merged.Add(new MergedPull(8, "fix/7-sign-out", started.AddHours(1), InThisRepository: true));
				break;
		}

		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<MergedPull>>.Ok(merged));
		JobCli cli = CliWithConcurrency(2);

		// Act
		int exitCode = await cli.RunAsync(["sync"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(Stdout(lines));
		_error.ToString().Should().BeEmpty();
	}

	[Fact]
	public async Task RunAsync_SyncThatFailsPartWay_PrintsTheJobsItEndedThenTheRefusal()
	{
		// Arrange
		DateTimeOffset started = FixedTime.Noon.AddHours(-2);
		_jobs.For(7).WriteJob(new Job(7, "Fix sign-out", JobStage.Escalated, 1, [new JobEvent(JobStage.Intake, JobStage.Spec, started, null)]));
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, [new JobEvent(JobStage.Intake, JobStage.Spec, started, null)]));
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<MergedPull>>.Ok(
		[
			new MergedPull(8, "fix/7-sign-out", started.AddHours(1), InThisRepository: true),
			new MergedPull(9, "feature/42-add-search", started.AddHours(1), InThisRepository: true),
		]));
		_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		int exitCode = await _cli.RunAsync(["sync"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().Be($"MERGED 7 PR 8{Environment.NewLine}");
		_error.ToString().Should().Be($"GitHub.Failed: HTTP 502{Environment.NewLine}");
	}

	[Theory]
	[InlineData(
		"merge", 0, "MERGED 42 PR 7 at " + MergeHead + "\nNEXT: 1 slot free; run job.cs next (step 1.4)", "Job 42", null)]
	[InlineData("sync", 0, "MERGED 7 PR 8\nNEXT: 1 slot free; run job.cs next (step 1.4)", "Job 7", null)]
	[InlineData("sync part-way", 1, "MERGED 7 PR 8", "Job 7", "GitHub.Failed: HTTP 502")]
	public async Task RunAsync_MergeOrSyncWhenTheCommentFails_PrintsTheWarningAndKeepsTheExitCode(
		string scenario, int expectedExit, string printed, string warned, string? refusal)
	{
		// Arrange
		DateTimeOffset started = FixedTime.Noon.AddHours(-2);
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, started, null)];
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		if (scenario == "merge")
		{
			_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, []));
			GatePassed(MergeHead);
			_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
				.Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(
				[new PullRequest(7, "feature/42-add-search", MergeHead, false, InThisRepository: true)]));
			_pulls.GetBranchHeadAsync("feature/42-add-search", Arg.Any<CancellationToken>())
				.Returns(Outcome<string>.Ok(MergeHead));
			_pulls.ListCheckRunsAsync(MergeHead, Arg.Any<CancellationToken>())
				.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]));
			_pulls.SquashMergeAsync(7, MergeHead, Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		}
		else
		{
			_jobs.For(7).WriteJob(new Job(7, "Fix sign-out", JobStage.Escalated, 1, history));
			_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<MergedPull>>.Ok(
			[
				new MergedPull(8, "fix/7-sign-out", started.AddHours(1), InThisRepository: true),
				new MergedPull(9, "feature/42-add-search", started.AddHours(1), InThisRepository: true),
			]));
		}

		if (scenario == "sync part-way")
		{
			_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, history));
			_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		// Act
		string[] args = scenario == "merge" ? ["merge", "42", "--head", MergeHead] : ["sync"];
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(expectedExit);
		_output.ToString().Should().Be($"{printed}{Environment.NewLine}".ReplaceLineEndings());
		string warning = $"{warned} is at Merged, but its issue wasn't commented: GitHub.Failed: HTTP 502";
		_error.ToString().Should().Be(
			warning + Environment.NewLine + (refusal is null ? string.Empty : refusal + Environment.NewLine));
	}

	[Fact]
	public async Task RunAsync_SyncWhoseCostCantBeWritten_PrintsTheMergeAndTheWarning()
	{
		// Arrange
		DateTimeOffset started = FixedTime.Noon.AddHours(-2);
		_jobs.For(7).WriteJob(
			new Job(7, "Fix sign-out", JobStage.Escalated, 1, [new JobEvent(JobStage.Intake, JobStage.Spec, started, null)]));
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<MergedPull>>.Ok(
			[new MergedPull(8, "fix/7-sign-out", started.AddHours(1), InThisRepository: true)]));
		IJobCosts costs = Substitute.For<IJobCosts>();
		costs.WriteAsync(7, Arg.Any<CancellationToken>())
			.Returns(Outcome<JobCost>.Fail("Cost.Unreadable", "transcript locked"));
		JobCli cli = new(
			new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), costs: costs), _output, _error);

		// Act
		int exitCode = await cli.RunAsync(["sync"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"MERGED 7 PR 8{Environment.NewLine}NEXT: 1 slot free; run job.cs next (step 1.4){Environment.NewLine}");
		_error.ToString().Should()
			.Be($"Merged, but its cost.json wasn't written: Cost.Unreadable: transcript locked{Environment.NewLine}");
	}

	[Theory]
	[InlineData(false, "OPENED 7")]
	[InlineData(true, "EXISTS 6")]
	public async Task RunAsync_Pr_OpensThePullRequestWithTheBodyFilesText(bool alreadyOpen, string printed)
	{
		// Arrange
		string body = Path.Combine(_folder.Path, "body.md");
		await File.WriteAllTextAsync(body, "## Summary\n", TestContext.Current.CancellationToken);
		JobCli cli = PullRequestCli(alreadyOpen ? [new BranchPull(6, Open: true, Merged: false, Head)] : []);

		// Act
		int exitCode = await cli.RunAsync(
			["pr", "42", "--title", "feat(a): B", "--body-file", body], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"{printed}{Environment.NewLine}");
		await _pulls.Received(alreadyOpen ? 0 : 1).CreateDraftAsync(
			"feature/42-add-search", "feat(a): B", "## Summary\n", Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_PrWithoutItsBodyFile_RefusesBeforeGitHub()
	{
		// Arrange
		JobCli cli = PullRequestCli([]);
		string missing = Path.Combine(_folder.Path, "missing.md");

		// Act
		int exitCode = await cli.RunAsync(
			["pr", "42", "--title", "feat(a): B", "--body-file", missing], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Job.BodyUnreadable: ");
		await _pulls.DidNotReceiveWithAnyArgs().ListForBranchAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(42, false, "Intake", null, "new", "42", "Add User search")]
	[InlineData(42, false, "Intake", null, "new", "42", "Add User search", "--manual")]
	[InlineData(42, true, "Spec", null, "move", "42", "spec", "--note", "accepted")]
	[InlineData(7, false, "Intake", "7", "next")]
	public async Task RunAsync_WhenTheCommentFails_PrintsAWarningAndExitsZero(
		int issue, bool saved, string stage, string? printed, params string[] args)
	{
		// Arrange
		if (saved)
		{
			_jobs.For(42).WriteJob(Job.Start(42, "Add User search"));
		}

		Queue(new QueuedIssue(7, "Fix sign-out"));
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(printed is null ? string.Empty : printed + Environment.NewLine);
		_error.ToString().Should().Be(
			$"Job {issue} is at {stage}, but its issue wasn't commented: GitHub.Failed: HTTP 502{Environment.NewLine}");
	}

	public static TheoryData<string, string> InvalidQuestions => new()
	{
		{ "not json", Unparseable },
		{ "[1, 2]", Unparseable },
		{ Asked(question: "5"), Unparseable },
		{ Asked(options: "\"go ahead\""), Unparseable },
		{ Asked(suggested: "\"1\""), Unparseable },
		{ Asked(why: "5"), Unparseable },
		{ Asked(options: Options(secondLabel: "5")), Unparseable },
		{ Asked(options: Options(secondSay: "5")), Unparseable },
		{ Asked(question: LoneSurrogate), Unparseable },
		{ Asked(why: LoneSurrogate), Unparseable },
		{ Asked(options: Options(secondLabel: LoneSurrogate)), Unparseable },
		{ Asked(options: Options(secondSay: LoneSurrogate)), Unparseable },
		{ Asked(question: null), "Question.NoText: The question has no text." },
		{ Asked(question: "\"  \""), "Question.NoText: The question has no text." },
		{ Asked(options: null), "Question.NoOptions: The question has no options." },
		{ Asked(options: "[]"), "Question.NoOptions: The question has no options." },
		{ Asked(options: Options(secondSay: null)), "Question.NoSay: Option 2 has no say text." },
		{ Asked(options: Options(secondSay: "\" \"")), "Question.NoSay: Option 2 has no say text." },
		{ Asked(suggested: null), OutOfRange },
		{ Asked(suggested: "-1"), OutOfRange },
		{ Asked(suggested: "2"), OutOfRange },
		{ Asked(suggested: "1.5"), OutOfRange },
	};

	// Valid but for one character between visible letters, as a JSON escape: a raw control character isn't valid JSON.
	public static TheoryData<string> HiddenTextQuestions => new()
	{
		{ Asked(question: Around("\\u202E")) },
		{ Asked(why: Around("\\u202E")) },
		{ Asked(options: Options(firstLabel: Around("\\u202E"))) },
		{ Asked(options: Options(firstSay: Around("\\u202E"))) },
		{ Asked(options: Options(secondLabel: Around("\\u202E"))) },
		{ Asked(options: Options(secondSay: Around("\\u202E"))) },
		{ Asked(options: Options(secondSay: Around("\\u001B"))) },
		{ Asked(options: Options(secondSay: Around("\\u000A"))) },
		{ Asked(options: Options(secondSay: Around("\\u2028"))) },
		{ Asked(options: Options(secondSay: Around("\\u2029"))) },
		{ Asked(options: Options(secondSay: Around("\\u200B"))) },
		{ Asked(options: Options(secondSay: Around("\\uDB40\\uDC41"))) }, // U+E0041
		{ Asked(options: Options(secondSay: Around("\\uFE0F"))) },
		{ Asked(options: Options(secondSay: Around("\\uDB40\\uDD00"))) }, // U+E0100
		{ Asked(options: Options(secondSay: Around("\\u034F"))) },
		{ Asked(options: Options(secondSay: Around("\\u3164"))) },
		{ Asked(options: Options(secondSay: Around("\\uDB40\\uDC00"))) }, // U+E0000, unassigned
	};

	public static TheoryData<string> MarkedHiddenTextQuestions => new()
	{
		{ Asked(question: Around("\\u202E")) },
		{ Asked(why: Around("\\u202E")) },
		{ Asked(options: Options(secondLabel: Around("\\u202E"))) },
		{ Asked(options: Options(secondSay: Around("\\u202E"))) },
	};

	public static TheoryData<string> BlankHiddenTextQuestions => new()
	{
		{ Asked(question: "\"\\n\"") },
		{ Asked(why: "\"\\n\"") },
		{ Asked(options: Options(secondLabel: "\"\\u2028\"")) },
		{ Asked(options: Options(secondSay: "\"\\n\"")) },
	};

	public static TheoryData<string, bool> AskedAgain => new()
	{
		{ Asked(), false },
		{
			"""
			{
			  "why": "The issue was replaced.",
			  "suggested": 1,
			  "options": [
			    { "say": "go ahead with #42", "label": "Go ahead" },
			    { "say": "drop #42, replaced", "label": "Drop it" }
			  ],
			  "question": "Merge #42 now?"
			}
			""",
			false
		},
		{ Asked(question: "\"Merge #42 today?\""), true },
		{ Asked(options: Options(secondLabel: "\"Reject it\"")), true },
		{ Asked(options: Options(secondSay: "\"drop #42, not wanted\"")), true },
		{ Asked(suggested: "0"), true },
		{ Asked(why: "\"It can wait.\""), true },
	};

	[Theory]
	[InlineData("a full question")]
	[InlineData("no label and no why")]
	[InlineData("replacing an earlier question")]
	public async Task RunAsync_AskAValidQuestion_SavesItAndPrintsTheFile(string scenario)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		bool bare = scenario == "no label and no why";
		if (scenario == "replacing an earlier question")
		{
			_jobs.For(42).WriteQuestion(
				new JobQuestion(
					"An earlier question?", [new QuestionOption("Earlier", "earlier words")], 0, "Earlier reason."));
		}

		string asked = bare
			? """{ "question": "Merge #42 now?", "options": [ { "say": "go ahead with #42" }, { "say": "drop #42" } ],"""
				+ """ "suggested": 1 }"""
			: Asked();

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"SAVED question.json{Environment.NewLine}");
		JobQuestion saved = _jobs.For(42).ReadQuestion().Value!;
		saved.Question.Should().Be("Merge #42 now?");
		(string? Label, string Say)[] options = bare
			? [(null, "go ahead with #42"), (null, "drop #42")]
			: [("Go ahead", "go ahead with #42"), ("Drop it", "drop #42, replaced")];
		saved.Options.Select(option => (option.Label, option.Say)).Should().Equal(options);
		saved.Suggested.Should().Be(1);
		saved.Why.Should().Be(bare ? null : "The issue was replaced.");
		(await File.ReadAllTextAsync(QuestionPath(42), TestContext.Current.CancellationToken))
			.Should().NotContain("arlier", "the file holds only the new question");
	}

	[Theory]
	[MemberData(nameof(InvalidQuestions))]
	public async Task RunAsync_AskAnInvalidQuestion_IsRefusedNamingTheProblemAndSavesNothing(string asked, string refusal)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		await AskAsync(Asked());
		byte[] earlier = await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken);

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be(refusal + Environment.NewLine);
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(earlier);
	}

	[Theory]
	[MemberData(nameof(HiddenTextQuestions))]
	public async Task RunAsync_AskAQuestionWithHiddenText_IsRefusedAndSavesNothing(string asked)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		await AskAsync(Asked());
		byte[] earlier = await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken);

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Question.HiddenText: ");
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(earlier);
	}

	[Theory]
	[MemberData(nameof(MarkedHiddenTextQuestions))]
	public async Task RunAsync_AskAQuestionWithHiddenText_PrintsOneFixedLineWithoutTheText(string asked)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be(HiddenTextRefusal + Environment.NewLine);
		_output.ToString().Should().BeEmpty();
	}

	[Theory]
	[MemberData(nameof(BlankHiddenTextQuestions))]
	public async Task RunAsync_AskAQuestionWithBlankHiddenText_IsRefusedWithHiddenText(string asked)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be(HiddenTextRefusal + Environment.NewLine);
		File.Exists(QuestionPath(42)).Should().BeFalse();
	}

	[Theory]
	[InlineData("D\u00E9j\u00E0 vu, se\u00F1or?")]
	[InlineData("cafe\u0301")]
	[InlineData("\u0421\u043B\u0438\u0442\u044C \u0441\u0435\u0439\u0447\u0430\u0441?")]
	[InlineData("\u73B0\u5728\u5408\u5E76\u5417\uFF1F")]
	[InlineData("\u0647\u0644 \u0646\u062F\u0645\u062C \u0627\u0644\u0622\u0646\u061F")]
	[InlineData("ship it \U0001F600")]
	public async Task RunAsync_AskAQuestionInOrdinaryText_SavesItAsWritten(string text)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		string value = $"\"{text}\"";
		string asked = Asked(question: value, why: value, options: Options(secondLabel: value, secondSay: value));

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(0);
		JobQuestion saved = _jobs.For(42).ReadQuestion().Value!;
		(saved.Question, saved.Why).Should().Be((text, text));
		saved.Options.Should().Equal(
			new QuestionOption("Go ahead", "go ahead with #42"), new QuestionOption(text, text));
	}

	[Fact]
	public async Task RunAsync_AskAQuestionWithABlankLabelAndWhy_SavesThemAsMissing()
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		string asked = Asked(why: "\"  \"", options: Options(secondLabel: "\"  \""));

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		exitCode.Should().Be(0);
		JobQuestion saved = _jobs.For(42).ReadQuestion().Value!;
		saved.Why.Should().BeNull();
		saved.Options.Should().Equal(
			new QuestionOption("Go ahead", "go ahead with #42"), new QuestionOption(null, "drop #42, replaced"));
	}

	[Fact]
	public async Task RunAsync_AskWithoutAJob_IsRefusedWithJobNotFound()
	{
		// Arrange

		// Act
		int exitCode = await AskAsync(Asked(), ["ask", "7"]);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Job.NotFound: ");
		Directory.Exists(_jobs.For(7).Path).Should().BeFalse();
	}

	[Theory]
	[InlineData("ask")]
	[InlineData("ask", "x")]
	[InlineData("ask", "42", "extra")]
	public async Task RunAsync_AskBadArguments_PrintsUsageNamingAskAndExitsTwo(params string[] args)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));

		// Act
		int exitCode = await AskAsync(Asked(), args);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Split('\n').Select(line => line.Trim())
			.Should().Contain("job ask <issue>    (the question on stdin)");
		File.Exists(QuestionPath(42)).Should().BeFalse();
	}

	[Theory]
	[InlineData(JobStage.Intake, JobTrack.Workshop, "move", "42", "spec")]
	[InlineData(JobStage.Escalated, JobTrack.Workshop, "move", "42", "rejected", "--note", "no longer wanted")]
	[InlineData(JobStage.Escalated, JobTrack.Manual, "move", "42", "approve", "--go-ahead", GoAheadHead)]
	[InlineData(JobStage.Gate, JobTrack.Workshop, "move", "42", "build", "--conflict")]
	[InlineData(JobStage.Review, JobTrack.Workshop, "move", "42", "spec", "--tests")]
	public async Task RunAsync_Move_DeletesTheJobsQuestion(JobStage from, JobTrack track, params string[] args)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", from, from == JobStage.Intake ? 0 : 1, [], track));
		await AskAsync(Asked());
		bool asked = File.Exists(QuestionPath(42));

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		asked.Should().BeTrue();
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value!.Stage.Should().NotBe(from);
		File.Exists(QuestionPath(42)).Should().BeFalse();
	}

	[Theory]
	[MemberData(nameof(AskedAgain))]
	public async Task RunAsync_AskAgain_KeepsTheQuestionsAgeOnlyWhenNothingChanged(string again, bool changed)
	{
		// Arrange
		DateTime asked = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		await AskAsync(Asked());
		File.SetLastWriteTimeUtc(QuestionPath(42), asked);
		JobQuestion expected = JobQuestion.Read(again).Value!;

		// Act
		int exitCode = await AskAsync(again);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"SAVED question.json{Environment.NewLine}SAVED question.json{Environment.NewLine}");
		JobQuestion saved = _jobs.For(42).ReadQuestion().Value!;
		(saved.Question, saved.Suggested, saved.Why).Should().Be((expected.Question, expected.Suggested, expected.Why));
		saved.Options.Should().Equal(expected.Options);
		DateTime written = File.GetLastWriteTimeUtc(QuestionPath(42));
		if (changed)
		{
			written.Should().BeAfter(asked);
		}
		else
		{
			written.Should().Be(asked);
		}
	}

	[Theory]
	[InlineData("merge", "42")]
	[InlineData("merge", "42", "--head")]
	[InlineData("merge", "42", "--head", "abc123a")]
	[InlineData("merge", "42", "--head", "abc123abc123abc123abc123abc123abc123abc")]
	[InlineData("merge", "42", "--head", "abc123abc123abc123abc123abc123abc123abc1a")]
	[InlineData("merge", "42", "--head", "abc123abc123abc123abc123abc123abc123abcg")]
	[InlineData("merge", "42", "--head", "ABC123ABC123ABC123ABC123ABC123ABC123ABC1")]
	[InlineData("merge", "--head", MergeHead, "42")]
	public async Task RunAsync_MergeWithoutAFullCommitId_PrintsUsageAndChangesNothing(params string[] args)
	{
		// Arrange: a job at Approve that would merge at the full id
		Mergeable(MergeHead);
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: job").And.Contain("job merge <issue> --head <commit>");
		_output.ToString().Should().BeEmpty();
		_pulls.ReceivedCalls().Should().BeEmpty();
		_issues.ReceivedCalls().Should().BeEmpty();
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(before);
	}

	[Fact]
	public async Task RunAsync_MergeWithA64DigitCommitId_MergesThatCommit()
	{
		// Arrange
		Mergeable(Sha256Head);

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42", "--head", Sha256Head], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Split(Environment.NewLine)[0].Should().Be($"MERGED 42 PR 7 at {Sha256Head}");
		_error.ToString().Should().NotContain("usage");
		await _pulls.Received(1).SquashMergeAsync(7, Sha256Head, Arg.Any<CancellationToken>());
		await _pulls.ReceivedWithAnyArgs(1).SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(1, "approver: changes", "move", "42", "build", "--end-go-ahead", "--note", "approver: changes")]
	[InlineData(
		1, "conflicts with main", "move", "42", "build", "--conflict", "--end-go-ahead", "--note", "conflicts with main")]
	[InlineData(
		3, "approver: changes", "move", "42", "build", "--extra-rounds", "--end-go-ahead", "--note", "approver: changes")]
	public async Task RunAsync_GoAheadAfterAMoveThatEndedIt_IsRefusedUntilAPersonGivesANewOne(
		int round, string note, params string[] args)
	{
		// Arrange
		const string newHead = "fedcba9876543210fedcba9876543210fedcba98";
		HeldAtApprove(round);

		// Act
		int moved = await _cli.RunAsync(args, TestContext.Current.CancellationToken);
		Job atBuild = _jobs.For(42).ReadJob().Value!;
		int ended = await _cli.RunAsync(["go-ahead", "42"], TestContext.Current.CancellationToken);
		string refusal = _error.ToString();
		string printedBefore = _output.ToString();
		int escalated = await _cli.RunAsync(
			["move", "42", "escalated", "--note", "needs a new go-ahead"], TestContext.Current.CancellationToken);
		int givenAgain = await _cli.RunAsync(
			["move", "42", "approve", "--go-ahead", newHead, "--note", "go ahead again"],
			TestContext.Current.CancellationToken);
		int holds = await _cli.RunAsync(["go-ahead", "42"], TestContext.Current.CancellationToken);

		// Assert
		moved.Should().Be(0);
		atBuild.Stage.Should().Be(JobStage.Build);
		atBuild.History[^1].Note.Should().Be(note);
		ended.Should().Be(1);
		refusal.Should().StartWith("Job.NoGoAhead: ");
		printedBefore.Should().NotContain("HOLDS");
		escalated.Should().Be(0);
		givenAgain.Should().Be(0);
		holds.Should().Be(0);
		_output.ToString().Should().Contain($"HOLDS {newHead} {FixedTime.Noon:O} go ahead again");
	}

	[Theory]
	[InlineData("move", "42", "spec", "--end-go-ahead")]
	[InlineData("move", "42", "approve", "--end-go-ahead")]
	[InlineData("move", "42", "build", "--note", "approver: changes", "--end-go-ahead")]
	[InlineData("move", "42", "build", "--end-go-ahead", "--conflict")]
	public async Task RunAsync_EndGoAheadOnAnotherMoveOrInAnotherPlace_PrintsUsageAndChangesNothing(params string[] args)
	{
		// Arrange
		HeldAtApprove(1);
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: job")
			.And.Contain("job move <issue> build --end-go-ahead [--note <text>]")
			.And.Contain("job move <issue> build --conflict --end-go-ahead [--note <text>]")
			.And.Contain("job move <issue> build --extra-rounds --end-go-ahead [--note <text>]");
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(before);
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	// A manual job at Approve on its person's go-ahead, in the Round given.
	private void HeldAtApprove(int round)
	{
		JobEvent goAhead = new(
			JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "merge it when green", GoAhead: GoAheadHead);
		_jobs.For(42).WriteJob(
			new Job(42, "Rotate the release token", JobStage.Approve, round, [goAhead], JobTrack.Manual));
	}

	// Job 42 at Approve as a merge at that head needs it: its gate.json passed there, and its one pull request and
	// that branch are at it with a green check.
	private void Mergeable(string head)
	{
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Approve, 1, []));
		GatePassed(head);
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(
				[new PullRequest(7, "feature/42-add-search", head, false, InThisRepository: true)]));
		_pulls.GetBranchHeadAsync("feature/42-add-search", Arg.Any<CancellationToken>()).Returns(Outcome<string>.Ok(head));
		_pulls.ListCheckRunsAsync(head, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]));
		_pulls.SquashMergeAsync(7, head, Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_pulls.ClearReceivedCalls();
	}

	// Job 42's gate.json as the merge gate left it: passed at that head.
	private void GatePassed(string head)
	{
		_jobs.For(42).WriteGate(new GateReport(42, head, true, FixedTime.Noon, [], [], Merge: true), "log", null);
	}

	private string JobPath(int issue)
	{
		return Path.Combine(_jobs.For(issue).Path, "job.json");
	}

	// Each line as JobCli writes it, ending in a newline.
	private static string Stdout(string[] lines)
	{
		return string.Concat(lines.Select(line => line + Environment.NewLine));
	}

	private JobCli CliWithConcurrency(int concurrency)
	{
		return new JobCli(
			new Pipeline(
				_jobs, s_config with { Concurrency = concurrency }, _issues, _pulls, new FixedTime(FixedTime.Noon)),
			_output,
			_error);
	}

	private JobCli PullRequestCli(IReadOnlyList<BranchPull> onBranch)
	{
		_jobs.For(42).WriteJob(new Job(42, "Add search", JobStage.Gate, 1, []));
		IWorktreeBranch branches = Substitute.For<IWorktreeBranch>();
		branches.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("feature/42-add-search"));
		_pulls.ListForBranchAsync("feature/42-add-search", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<BranchPull>>.Ok(onBranch));
		_pulls.CreateDraftAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(0));
		return new JobCli(
			new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), branches: branches),
			_output,
			_error);
	}

	private void Queue(params QueuedIssue[] issues)
	{
		_issues.ListQueuedAsync("workshop", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<QueuedIssue>>.Ok(issues));
	}

	[Fact]
	public async Task RunAsync_ListWithAStoppedJob_PrintsStoppedAfterItsStage()
	{
		// Arrange: job 42 would be stalled, and job 7 was stopped and then rejected
		DateTimeOffset old = FixedTime.Noon.AddDays(-2);
		SaveAtBuild(7, "Fix sign-out", FixedTime.Noon.AddHours(-10), old);
		SaveAtBuild(42, "Add User search", FixedTime.Noon.AddHours(-10), old);
		Job stopped = _jobs.For(42).ReadJob().Value!.Stop(old, "hold on").Value!;
		Job rejected = _jobs.For(7).ReadJob().Value!.Stop(old, "hold on").Value!
			.MoveTo(JobStage.Rejected, 3, old, "replaced by #50").Value!;
		_jobs.For(42).WriteJob(stopped);
		_jobs.For(7).WriteJob(rejected);
		File.SetLastWriteTimeUtc(Path.Combine(_jobs.For(42).Path, "job.json"), old.UtcDateTime);
		File.SetLastWriteTimeUtc(Path.Combine(_jobs.For(7).Path, "job.json"), old.UtcDateTime);
		FixedTime time = new(FixedTime.Noon);
		JobCli cli = new(
			new Pipeline(_jobs, s_config, _issues, _pulls, time), _output, _error,
			stalls: new StallCheck(_jobs, new StallSettings(MarginPercent: 20, FloorMinutes: 5), time));

		// Act
		int exitCode = await cli.RunAsync(["list"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"7\tRejected\t1\tWorkshop\tFix sign-out{Environment.NewLine}"
				+ $"42\tBuild stopped\t1\tWorkshop\tAdd User search{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_StopThenResume_PrintsEachWithItsStage()
	{
		// Arrange
		SaveAtBuild(42, "Add User search", FixedTime.Noon, FixedTime.Noon);

		// Act
		int stopExit = await _cli.RunAsync(["stop", "42", "--note", "hold on"], TestContext.Current.CancellationToken);
		Job stopped = _jobs.For(42).ReadJob().Value!;
		int resumeExit = await _cli.RunAsync(["resume", "42", "--note", "go on"], TestContext.Current.CancellationToken);
		Job resumed = _jobs.For(42).ReadJob().Value!;

		// Assert
		stopExit.Should().Be(0);
		resumeExit.Should().Be(0);
		_output.ToString().Should().Be(
			$"STOPPED 42 at Build{Environment.NewLine}RESUMED 42 at Build{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
		stopped.IsStopped.Should().BeTrue();
		stopped.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 2)]);
		resumed.IsStopped.Should().BeFalse();
		resumed.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 2, FixedTime.Noon, "go on")]);
	}

	[Theory]
	[InlineData("stop", "42")]
	[InlineData("stop", "42", "--note")]
	[InlineData("stop", "x", "--note", "hold on")]
	[InlineData("stop", "0", "--note", "hold on")]
	[InlineData("stop", "42", "--note", "hold on", "extra")]
	[InlineData("resume", "42")]
	[InlineData("resume", "42", "--note")]
	[InlineData("resume", "x", "--note", "go on")]
	[InlineData("resume", "0", "--note", "go on")]
	[InlineData("resume", "42", "--note", "go on", "extra")]
	public async Task RunAsync_StopOrResumeBadArguments_PrintsUsageNamingBothAndExitsTwo(params string[] args)
	{
		// Arrange: a stop's bad arguments meet a running job, and a resume's a stopped one
		ArgumentNullException.ThrowIfNull(args);
		SaveAtBuild(42, "Add User search", FixedTime.Noon, FixedTime.Noon);
		if (args[0] == "resume")
		{
			_jobs.For(42).WriteJob(_jobs.For(42).ReadJob().Value!.Stop(FixedTime.Noon, "hold on").Value!);
		}

		byte[] saved = await File.ReadAllBytesAsync(
			Path.Combine(_jobs.For(42).Path, "job.json"), TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Split('\n').Select(line => line.Trim())
			.Should().Contain(["job stop <issue> --note <text>", "job resume <issue> --note <text>"]);
		(await File.ReadAllBytesAsync(Path.Combine(_jobs.For(42).Path, "job.json"), TestContext.Current.CancellationToken))
			.Should().Equal(saved);
	}

	// Each seven places share a count, and later dates and higher job numbers go with lower counts. The names follow
	// neither the places nor the counts, and the file starts with the lesson left out, Lesson 01.
	[Fact]
	public async Task RunAsync_Lessons_PrintsTheTopTwentyByJobsThenMostRecent()
	{
		// Arrange
		IEnumerable<string> entries = Enumerable.Range(1, 21).OrderBy(place => place * 8 % 21).Select(place =>
		{
			int group = (place - 1) / 7;
			int name = (place * 5 % 21) + 1;
			string jobs = string.Join(", ", Enumerable.Range(1, 3 - group).Select(job => (40 * group) + name + job));
			DateTimeOffset lastAdded = FixedTime.Noon.AddDays(group).AddHours(-place);
			return $$"""{ "text": "Lesson {{name:00}}", "jobs": [{{jobs}}], "lastAdded": "{{lastAdded:O}}" }""";
		});
		await WriteLessonsAsync($$"""{ "lessons": [ {{string.Join(", ", entries)}} ] }""");

		// Act
		int exitCode = await _cli.RunAsync(["lessons"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_error.ToString().Should().BeEmpty();
		_output.ToString().Split(Environment.NewLine).Should().Equal(
			"3\tLesson 06", "3\tLesson 11", "3\tLesson 16", "3\tLesson 21", "3\tLesson 05", "3\tLesson 10", "3\tLesson 15",
			"2\tLesson 20", "2\tLesson 04", "2\tLesson 09", "2\tLesson 14", "2\tLesson 19", "2\tLesson 03", "2\tLesson 08",
			"1\tLesson 13", "1\tLesson 18", "1\tLesson 02", "1\tLesson 07", "1\tLesson 12", "1\tLesson 17", "");
	}

	[Theory]
	[InlineData(null)]
	[InlineData("""{"lessons":[]}""")]
	public async Task RunAsync_LessonsWithNone_SaysThereAreNone(string? list)
	{
		// Arrange
		if (list is not null)
		{
			await WriteLessonsAsync(list);
		}

		// Act
		int exitCode = await _cli.RunAsync(["lessons"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"No test lessons.{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
	}

	[Theory]
	[InlineData("lessons")]
	[InlineData("lessons", "--remove", "Assert the exact value")]
	public async Task RunAsync_LessonsWithAMalformedList_IsRefusedAndKeepsTheFile(params string[] args)
	{
		// Arrange: the lesson named is there, and only the other entry is at fault
		string list = """
			{"lessons":[{"text":"Assert the exact value","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"},null]}
			""";
		await WriteLessonsAsync(list);

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Trim().Should().Match("JobFile.Unreadable: ?*");
		(await ReadLessonsAsync()).Should().Be(list);
	}

	[Theory]
	[InlineData("Assert the exact value")]
	[InlineData("assert the EXACT value")]
	[InlineData("  Assert the exact value  ")]
	public async Task RunAsync_LessonsRemove_RemovesOnlyTheLessonNamed(string text)
	{
		// Arrange
		await WriteLessonsAsync(
			"""
			{ "lessons": [
			  { "text": "Assert the exact value of each field", "jobs": [40, 41], "lastAdded": "2026-12-02T08:00:00+00:00" },
			  { "text": "Assert the exact value", "jobs": [41], "lastAdded": "2026-12-01T08:00:00+00:00" } ] }
			""");

		// Act
		int exitCode = await _cli.RunAsync(["lessons", "--remove", text], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Should().Be($"REMOVED Assert the exact value{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
		Compact(await ReadLessonsAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Assert the exact value of each field", "jobs": [40, 41], "lastAdded": "2026-12-02T08:00:00+00:00" }
			] }
			"""));
	}

	[Theory]
	[InlineData(OneLesson)]
	[InlineData(null)]
	public async Task RunAsync_LessonsRemoveWithNoSuchLesson_IsRefused(string? list)
	{
		// Arrange
		if (list is not null)
		{
			await WriteLessonsAsync(list);
		}

		// Act
		int exitCode = await _cli.RunAsync(
			["lessons", "--remove", "Cover the empty list"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Trim().Should().Match("Lessons.NotFound: ?*");
		(File.Exists(LessonsPath) ? await ReadLessonsAsync() : null).Should().Be(list);
	}

	[Fact]
	public async Task RunAsync_LessonsRemoveDuringASave_KeepsTheSavedLesson()
	{
		// Arrange: the removal finds the lock held, and while it waits job 43's whole save goes through
		_jobs.For(43).WriteJob(new Job(43, "Title", JobStage.Review, 1, []));
		await WriteLessonsAsync(OneLesson);
		string review = """
			{ "issue": 43, "reviewer": "code", "verdict": "pass",
			  "findings": [ { "severity": "advisory", "problem": "x", "lesson": "Cover the empty list" } ] }
			""";
		using FileStream held = HoldLessonsLock();
		int waits = 0;
		JobCli cli = LessonsCli(async () =>
		{
			if (++waits == 1)
			{
				await held.DisposeAsync();
				await new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon))
					.SaveAnswerAsync(43, "code", review, TestContext.Current.CancellationToken);
			}
		});

		// Act
		int exitCode = await cli.RunAsync(
			["lessons", "--remove", "Assert the exact value"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Should().Be($"REMOVED Assert the exact value{Environment.NewLine}");
		Compact(await ReadLessonsAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Cover the empty list", "jobs": [43], "lastAdded": "2026-12-06T12:00:00+00:00" } ] }
			"""));
	}

	// The skill puts every line on stdout in an agent's prompt as a path, so nothing else may be printed there.
	[Theory]
	[InlineData("a list", 0, " b.md \na.md\n", "")]
	[InlineData("no list", 0, "", "")]
	[InlineData("a config that isn't GitHub's", 1, "", "Files.ConfigNotGitHubs: ")]
	[InlineData("first line\nsecond line", 1, "", "Gate.OriginUnverified: first line second line")]
	[InlineData("a\r\u001bb\u2028c\U000E0041d", 1, "", "Gate.OriginUnverified: a  b c d")]
	[InlineData("files x", 2, "", "usage: job new <issue> <title> [--manual]")]
	public async Task RunAsync_Files_PrintsTheListNothingOrTheRefusal(
		string what, int exitCode, string printed, string refusal)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(printed);
		ArgumentNullException.ThrowIfNull(refusal);
		byte[] config = Encoding.UTF8.GetBytes(GitHubsConfig.With(what == "no list" ? null : """[" b.md ", "a.md"]"""));
		await GitHubsConfig.WriteAsync(
			_folder.Path, what == "a config that isn't GitHub's" ? [.. config, (byte)' '] : config);
		FixedOrigin origin = refusal.StartsWith("Gate.OriginUnverified", StringComparison.Ordinal)
			? new FixedOrigin(Outcome<OriginMain>.Fail("Gate.OriginUnverified", what))
			: GitHubsConfig.Origin(config);
		JobCli cli = new(
			new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), origin: origin), _output, _error);

		// Act
		int exited = await cli.RunAsync(
			what == "files x" ? ["files", "x"] : ["files"], TestContext.Current.CancellationToken);

		// Assert
		exited.Should().Be(exitCode);
		_output.ToString().Should().Be(printed.ReplaceLineEndings(Environment.NewLine));
		string error = _error.ToString();
		error.Should().StartWith(refusal);
		switch (exitCode)
		{
			case 0:
				error.Should().BeEmpty();
				break;
			case 1:
				error.TrimEnd('\r', '\n').Should().NotContainAny("\n", "\r");
				break;
			default:
				error.Split('\n').Select(line => line.Trim()).Should().Contain("job files");
				break;
		}

		if (origin.Answer.Value is null)
		{
			error.Should().Be(refusal + Environment.NewLine);
		}

		// GitHub's main is asked for once, about the main checkout and with the caller's own token.
		(string, CancellationToken)[] asked =
			exitCode == 2 ? [] : [(_folder.Path, TestContext.Current.CancellationToken)];
		origin.Calls.Should().Equal(asked);
	}

	[Theory]
	[InlineData("lessons", "x")]
	[InlineData("lessons", "--remove")]
	[InlineData("lessons", "--remove", "a", "b")]
	public async Task RunAsync_LessonsBadArguments_PrintsUsageNamingBothAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Split('\n').Select(line => line.Trim())
			.Should().Contain(["job lessons", "job lessons --remove <text>"]);
	}

	[Theory]
	[InlineData("the lock stays held", "Lessons.Busy")]
	[InlineData("the list can't be written", "Lessons.NotWritten")]
	public async Task RunAsync_LessonsRemoveThatCantLockOrWrite_IsRefusedAndKeepsTheFile(string fault, string code)
	{
		// Arrange
		await WriteLessonsAsync(OneLesson);
		bool locked = fault == "the lock stays held";
		using FileStream? held = locked ? HoldLessonsLock() : null;
		if (!locked)
		{
			// The lock file is there already, so only the list can't be written.
			await HoldLessonsLock().DisposeAsync();
		}

		using ReadOnlyFolder? readOnly = locked ? null : new(_jobs.Root);

		// More waits than the lock is given, so a wait without a limit fails instead of hanging.
		int waits = 0;
		JobCli cli = LessonsCli(() => ++waits > 1000
			? throw new InvalidOperationException("The wait for the lock has no limit.")
			: Task.CompletedTask);

		// Act
		int exitCode = await cli.RunAsync(
			["lessons", "--remove", "Assert the exact value"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Trim().Should().Match($"{code}: ?*");
		(await ReadLessonsAsync()).Should().Be(OneLesson);
	}

	// The commands over a pipeline that calls onWait each time it waits for the lock.
	private JobCli LessonsCli(Func<Task> onWait)
	{
		return new JobCli(
			new Pipeline(
				_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), delay: (_, _) => onWait()),
			_output, _error);
	}

	private async Task WriteLessonsAsync(string text)
	{
		Directory.CreateDirectory(_jobs.Root);
		await File.WriteAllTextAsync(LessonsPath, text, TestContext.Current.CancellationToken);
	}

	private Task<string> ReadLessonsAsync()
	{
		return File.ReadAllTextAsync(LessonsPath, TestContext.Current.CancellationToken);
	}

	private FileStream HoldLessonsLock()
	{
		return new FileStream(
			Path.Combine(_jobs.Root, "test-lessons.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
	}

	// The JSON without the spaces between its values, so only what it says is compared.
	private static string Compact(string json)
	{
		return JsonNode.Parse(json)!.ToJsonString();
	}

	// Saves a job that moved to Build at the given time, its job.json last written long ago.
	private void SaveAtBuild(int issue, string title, DateTimeOffset movedAt, DateTimeOffset written)
	{
		JobFolder folder = _jobs.For(issue);
		folder.WriteJob(new Job(
			issue, title, JobStage.Build, 1,
			[new JobEvent(JobStage.Intake, JobStage.Spec, movedAt.AddMinutes(-2), null),
				new JobEvent(JobStage.Spec, JobStage.Build, movedAt, null)]));
		File.SetLastWriteTimeUtc(Path.Combine(folder.Path, "job.json"), written.UtcDateTime);
	}

	// A full question with two options, as JSON; each argument replaces that field's value, and null leaves it out.
	private static string Asked(
		string? question = "\"Merge #42 now?\"",
		string? options = "",
		string? suggested = "1",
		string? why = "\"The issue was replaced.\"")
	{
		(string Name, string? Value)[] fields =
		[
			("question", question), ("options", options?.Length == 0 ? Options() : options), ("suggested", suggested),
			("why", why),
		];
		return "{ " + string.Join(", ", fields.Where(field => field.Value is not null)
			.Select(field => $"\"{field.Name}\": {field.Value}")) + " }";
	}

	// The full question's two options; each argument replaces that option's field, and null leaves it out.
	private static string Options(
		string? secondLabel = "\"Drop it\"",
		string? secondSay = "\"drop #42, replaced\"",
		string? firstLabel = "\"Go ahead\"",
		string? firstSay = "\"go ahead with #42\"")
	{
		return $"[ {Option(firstLabel, firstSay)}, {Option(secondLabel, secondSay)} ]";
	}

	private static string Option(string? label, string? say)
	{
		(string Name, string? Value)[] fields = [("label", label), ("say", say)];
		return "{ " + string.Join(", ", fields.Where(field => field.Value is not null)
			.Select(field => $"\"{field.Name}\": {field.Value}")) + " }";
	}

	// A JSON text with the escape between visible letters, in a word no refusal may repeat.
	private static string Around(string escape)
	{
		return $"\"mar{escape}ker\"";
	}

	private string QuestionPath(int issue)
	{
		return Path.Combine(_jobs.For(issue).Path, "question.json");
	}

	// Runs `ask 42`, or the arguments given, with the text on standard input.
	private async Task<int> AskAsync(string asked, IReadOnlyList<string>? args = null)
	{
		using StringReader input = new(asked);
		JobCli cli = new(
			new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon)), _output, _error, input);
		return await cli.RunAsync(args ?? ["ask", "42"], TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("move", "Job 42 is at Build, but ")]
	[InlineData("resume", "Job 42 is at Escalated, but ", "RESUMED 42 at Escalated")]
	[InlineData(
		"merge", "Job 42 is at Merged, but ", $"MERGED 42 PR 7 at {MergeHead}",
		"NEXT: 1 slot free; run job.cs next (step 1.4)")]
	[InlineData(
		"sync", "Job 42 is at Merged, but ", "MERGED 42 PR 7", "NEXT: 1 slot free; run job.cs next (step 1.4)")]
	public async Task RunAsync_QuestionThatCantBeDeleted_PrintsOneWarningNamingTheFileAndExitsZero(
		string command, string where, params string[] printed)
	{
		// Arrange
		string[] args = command switch
		{
			"move" => ["move", "42", "build"],
			"resume" => ["resume", "42", "--note", "go on"],
			"merge" => ["merge", "42", "--head", MergeHead],
			_ => ["sync"],
		};
		if (command == "merge")
		{
			Mergeable(MergeHead);
		}
		else
		{
			JobEvent toSpec = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon.AddHours(-1), null);
			Job job = new(42, "Add User search", JobStage.Escalated, 1, [toSpec]);
			_jobs.For(42).WriteJob(command == "resume" ? job.Stop(FixedTime.Noon, "hold on").Value! : job);
		}

		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<MergedPull>>.Ok(
				[new MergedPull(7, "feature/42-add-search", FixedTime.Noon, InThisRepository: true)]));
		Directory.CreateDirectory(QuestionPath(42));

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(Stdout(printed));
		string[] warnings = _error.ToString().Split(Environment.NewLine);
		warnings.Should().HaveCount(2, "one line, which ends in a line break");
		warnings[0].Should().StartWith($"{where}its question.json wasn't deleted: ").And.Contain(QuestionPath(42));
		warnings[1].Should().BeEmpty();
	}

	[Theory]
	[InlineData(UnopenableFile.Folder)]
	[InlineData(UnopenableFile.NoPermission)]
	[InlineData(UnopenableFile.Held)]
	[InlineData("a folder that can't be written")]
	public async Task RunAsync_AskOverAQuestionFileThatCantBeOpened_IsRefusedAndLeavesIt(string fault)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		string folder = _jobs.For(42).Path;
		bool noFile = fault == "a folder that can't be written";
		if (!noFile)
		{
			await File.WriteAllTextAsync(
				QuestionPath(42), Asked(why: "\"An earlier reason.\""), TestContext.Current.CancellationToken);
		}

		string before = noFile || fault == UnopenableFile.Folder
			? "kept" : await File.ReadAllTextAsync(QuestionPath(42), TestContext.Current.CancellationToken);

		// Act
		int exitCode;
		string[] listed;
		using (IDisposable unopenable =
			noFile ? new ReadOnlyFolder(folder) : new UnopenableFile(QuestionPath(42), fault))
		{
			listed = Directory.GetFileSystemEntries(folder);
			exitCode = await AskAsync(Asked());
		}

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().BeEmpty();
		string[] refusal = _error.ToString().Split(Environment.NewLine);
		refusal.Should().HaveCount(2, "one line, which ends in a line break");
		refusal[0].Should().Match($"JobFile.Unwritable: {QuestionPath(42)} can't be written: ?*");
		refusal[1].Should().BeEmpty();
		Directory.GetFileSystemEntries(folder).Should().BeEquivalentTo(listed);
		if (!noFile)
		{
			string kept = fault == UnopenableFile.Folder ? Path.Combine(QuestionPath(42), "kept.txt") : QuestionPath(42);
			(await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Should().Be(before);
		}
	}

	[Theory]
	[InlineData("")]
	[InlineData("{ \"question\": ")]
	public async Task RunAsync_AskOverAQuestionFileThatIsntAValidQuestion_ReplacesIt(string held)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		await File.WriteAllTextAsync(QuestionPath(42), held, TestContext.Current.CancellationToken);

		// Act
		int exitCode = await AskAsync(Asked());

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"SAVED question.json{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
		_jobs.For(42).ReadQuestion().Value!.Question.Should().Be("Merge #42 now?");
	}

	public static TheoryData<string> QuestionsWithAKeyGivenTwice => new()
	{
		"{ \"question\": \"Another?\"," + Asked()[1..],
		"{ \"question\": \"Merge #42 now?\"," + Asked()[1..],
		"{ \"options\": [ { \"say\": \"a\" }, { \"say\": \"b\" } ]," + Asked()[1..],
		"{ \"suggested\": 0," + Asked()[1..],
		"{ \"why\": \"Another reason.\"," + Asked()[1..],
		Asked(options: """[ { "say": "a" }, { "label": "Another", "label": "Drop it", "say": "b" } ]"""),
		Asked(options: """[ { "say": "a" }, { "label": "Drop it", "say": "another", "say": "b" } ]"""),
	};

	[Theory]
	[MemberData(nameof(QuestionsWithAKeyGivenTwice))]
	public async Task RunAsync_AskAQuestionWithAKeyGivenTwice_IsRefusedWithUnparseable(string asked)
	{
		// Arrange
		byte[] earlier = await AskEarlierAsync();

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		await RefusedAsync(exitCode, Unparseable, earlier);
	}

	[Theory]
	[InlineData("question")]
	[InlineData("why")]
	[InlineData("say")]
	[InlineData("label")]
	[InlineData("options")]
	[InlineData("every option's texts")]
	public async Task RunAsync_AskAQuestionAtALimit_SavesItWhole(string limit)
	{
		// Arrange
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		QuestionOption goAhead = new("Go ahead", "go ahead with #42");
		QuestionOption drop = new("Drop it", "drop #42, replaced");
		string say = new('s', 1000);
		string label = new('l', 200);
		JobQuestion expected = new("Merge #42 now?", [goAhead, drop], 1, "The issue was replaced.");
		expected = limit switch
		{
			"question" => expected with { Question = new string('q', 2000) },
			"why" => expected with { Why = new string('w', 1000) },
			"say" => expected with { Options = [goAhead, drop with { Say = say }] },
			"label" => expected with { Options = [goAhead, drop with { Label = label }] },
			"options" => expected with { Options = [.. Enumerable.Repeat(goAhead, 9), drop] },
			_ => expected with { Options = [.. Enumerable.Repeat(new QuestionOption(label, say), 10)] },
		};
		string options = string.Join(
			", ", expected.Options.Select(option => Option($"\"{option.Label}\"", $"\"{option.Say}\"")));

		// Act
		int exitCode = await AskAsync(
			Asked(question: $"\"{expected.Question}\"", options: $"[ {options} ]", why: $"\"{expected.Why}\""));

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Should().Be($"SAVED question.json{Environment.NewLine}");
		JobQuestion saved = _jobs.For(42).ReadQuestion().Value!;
		(saved.Question, saved.Suggested, saved.Why).Should().Be((expected.Question, 1, expected.Why));
		saved.Options.Should().Equal(expected.Options);
	}

	public static TheoryData<string> QuestionsWithATextOverItsLimit => new()
	{
		Asked(question: Text(2001)),
		Asked(why: Text(1001)),
		Asked(options: Options(firstSay: Text(1001))),
		Asked(options: Options(secondSay: Text(1001))),
		Asked(options: Options(firstLabel: Text(201))),
		Asked(options: Options(secondLabel: Text(201))),
	};

	[Theory]
	[MemberData(nameof(QuestionsWithATextOverItsLimit))]
	public async Task RunAsync_AskAQuestionWithATextOverItsLimit_IsRefusedWithTooLong(string asked)
	{
		// Arrange
		byte[] earlier = await AskEarlierAsync();

		// Act
		int exitCode = await AskAsync(asked);

		// Assert
		await RefusedAsync(
			exitCode,
			"Question.TooLong: The question holds a text that's too long: question takes at most 2000 characters, "
			+ "why and say 1000 each, and label 200.",
			earlier);
	}

	[Fact]
	public async Task RunAsync_AskAQuestionWithElevenOptions_IsRefusedWithTooManyOptions()
	{
		// Arrange
		byte[] earlier = await AskEarlierAsync();
		string options = string.Join(", ", Enumerable.Repeat("""{ "say": "go ahead" }""", 11));

		// Act
		int exitCode = await AskAsync(Asked(options: $"[ {options} ]"));

		// Assert
		await RefusedAsync(exitCode, "Question.TooManyOptions: The question has more than 10 options.", earlier);
	}

	// A JSON text of that many letters.
	private static string Text(int length)
	{
		return $"\"{new string('x', length)}\"";
	}

	// Saves a question for job 42, another one than Asked gives, and gives the file's bytes.
	private async Task<byte[]> AskEarlierAsync()
	{
		_jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		_jobs.For(42).WriteQuestion(new JobQuestion("An earlier one?", [new QuestionOption(null, "yes")], 0, null));
		return await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken);
	}

	// The question asked was refused with exactly that line, and the one saved earlier is as it was.
	private async Task RefusedAsync(int exitCode, string refusal, byte[] earlier)
	{
		exitCode.Should().Be(1);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Should().Be(refusal + Environment.NewLine);
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(earlier);
	}
}
