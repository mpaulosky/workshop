// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelineTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text;
using System.Text.Json;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Jobs;

public sealed class PipelineTests : IDisposable
{
	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

	// The head every pull request here is at, which a merge is given and its gate.json passed at.
	private const string MergeHead = "abc123";

	// GitHub's main as the origin check answers it, a later one, and the one gate.json recorded: each another commit.
	private const string OriginMain1 = "1111111111111111111111111111111111111111";
	private const string OriginMain2 = "2222222222222222222222222222222222222222";
	private const string GatesMain = "3333333333333333333333333333333333333333";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly IProtectedPatch _patch = Substitute.For<IProtectedPatch>();
	private readonly FixedOrigin _origin = FixedOrigin.At(OriginMain1);
	private readonly JobFolders _jobs;
	private readonly Pipeline _pipeline;

	public PipelineTests()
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
		_pulls.CloseAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_pipeline = new Pipeline(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), _patch,
			origin: _origin);
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public async Task StartAsync_NewIssue_SavesAJobAtIntake()
	{
		// Arrange

		// Act
		Outcome<Job> started = await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);

		// Assert
		started.Value.Should().BeEquivalentTo(new { Issue = 42, Title = "Add User search", Stage = JobStage.Intake });
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Title = "Add User search", Stage = JobStage.Intake });
	}

	[Fact]
	public async Task StartAsync_IssueWithAJob_FailsWithJobAlreadyExistsAndLeavesTheLabelsAlone()
	{
		// Arrange
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);

		// Act
		_issues.ClearReceivedCalls();
		Outcome<Job> started = await _pipeline.StartAsync(42, "Again", TestContext.Current.CancellationToken);

		// Assert
		started.ErrorCode.Should().Be("Job.AlreadyExists");
		_jobs.For(42).ReadJob().Value!.Title.Should().Be("Add User search");
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	[Theory]
	[InlineData(JobTrack.Workshop)]
	[InlineData(JobTrack.Manual)]
	public async Task StartAsync_NewIssue_AddsTheInProgressLabelAndRemovesNone(JobTrack track)
	{
		// Arrange

		// Act
		await _pipeline.StartAsync(42, "Rotate the release token", TestContext.Current.CancellationToken, track);

		// Assert: a manual job's issue keeps manual-run, so only the in-progress label changes
		await _issues.Received(1).AddLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.DidNotReceiveWithAnyArgs().RemoveLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task StartAsync_WhenLabellingFails_FailsWithItsErrorAndStartsNoJob()
	{
		// Arrange
		_issues.AddLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 403"));

		// Act
		Outcome<Job> started = await _pipeline.StartAsync(
			42, "Rotate the release token", TestContext.Current.CancellationToken, JobTrack.Manual);

		// Assert
		started.ErrorCode.Should().Be("GitHub.Failed");
		started.Message.Should().Be("HTTP 403");
		_jobs.For(42).ReadJob().ErrorCode.Should().Be("Job.NotFound");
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
	public async Task List_Jobs_AreOrderedByIssue()
	{
		// Arrange
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);
		await _pipeline.StartAsync(7, "Fix sign-out", TestContext.Current.CancellationToken);

		// Act
		IReadOnlyList<Job> jobs = _pipeline.List();

		// Assert
		jobs.Select(job => job.Issue).Should().Equal(7, 42);
	}

	[Fact]
	public async Task MoveAsync_Legal_SavesTheMoveWithItsNote()
	{
		// Arrange
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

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
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Build, null, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.IllegalMove");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
	}

	// A move may run while another job's gate does, since it reads and writes only its own job's folder: the gate
	// compares the job it judges with the one it first read, and writes its report there.
	[Theory]
	[InlineData("Review to Build, which files the Round's reviews")]
	[InlineData("a move to Escalated")]
	[InlineData("a move to Rejected")]
	[InlineData("a refused move, Intake to Build")]
	public async Task MoveAsync_AnotherJobAtItsGate_LeavesThatJobsFolderAsItWas(string move)
	{
		// Arrange
		Save(new Job(7, "Sort the Users", JobStage.Gate, 1, []));
		string other = _jobs.For(7).Path;
		// The review answers are the files a move back to Build files away, so the other job has its own too.
		string[] names = ["spec.md", "build.md", "gate.json", "gate.log", "review-code.json", "approval.json"];
		foreach (string name in names)
		{
			await File.WriteAllTextAsync(
				Path.Combine(other, name), $"job 7's {name}", TestContext.Current.CancellationToken);
		}

		JobStage from = move switch
		{
			"Review to Build, which files the Round's reviews" => JobStage.Review,
			"a move to Escalated" => JobStage.Build,
			"a move to Rejected" => JobStage.Escalated,
			_ => JobStage.Intake,
		};
		Save(new Job(42, "Add User search", from, 2, []));
		await File.WriteAllTextAsync(
			Path.Combine(_jobs.For(42).Path, "review-code.json"), """{ "verdict": "changes" }""",
			TestContext.Current.CancellationToken);
		string[] before = FilesUnder(other);

		// Act
		Outcome<Job> moved = move switch
		{
			"Review to Build, which files the Round's reviews" => await _pipeline.MoveAsync(
				42, JobStage.Build, "review findings", TestContext.Current.CancellationToken),
			"a move to Escalated" => await _pipeline.MoveAsync(
				42, JobStage.Escalated, "builder: blocked", TestContext.Current.CancellationToken),
			"a move to Rejected" => await _pipeline.MoveAsync(
				42, JobStage.Rejected, "dropped by a person", TestContext.Current.CancellationToken),
			_ => await _pipeline.MoveAsync(42, JobStage.Build, null, TestContext.Current.CancellationToken),
		};

		// Assert
		FilesUnder(other).Should().Equal(before);
		before.Select(file => file.Split('|')[0])
			.Should().Equal(
				"approval.json", "build.md", "gate.json", "gate.log", "job.json", "review-code.json", "spec.md");
		switch (move)
		{
			case "Review to Build, which files the Round's reviews":
				moved.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 3 });
				_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Build });
				File.Exists(Path.Combine(_jobs.For(42).Path, "rounds", "2", "review-code.json")).Should().BeTrue();
				break;
			case "a move to Escalated":
				moved.ErrorCode.Should().BeNull(moved.Message);
				_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Escalated });
				break;
			case "a move to Rejected":
				moved.ErrorCode.Should().BeNull(moved.Message);
				_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Rejected });
				break;
			default:
				moved.ErrorCode.Should().Be("Job.IllegalMove");
				_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
				break;
		}
	}

	// Every file under a folder, as its path from there and its bytes, in the paths' order.
	private static string[] FilesUnder(string folder)
	{
		return [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
			.Select(file => $"{Path.GetRelativePath(folder, file).Replace('\\', '/')}|"
				+ Convert.ToBase64String(File.ReadAllBytes(file)))
			.Order(StringComparer.Ordinal)];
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

	// A send-back for tests keeps the Round, and so does the build that follows it: the Round's reviews stay where they
	// are, for the same Round's next reviews to replace.
	[Fact]
	public async Task MoveAsync_BuildAfterASendBackForTests_KeepsTheRoundAndFilesNothing()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Review, 2, []));
		string folder = Path.Combine(_folder.Path, "factory", "jobs", "42");
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), """{ "verdict": "changes" }""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> sentBack = await _pipeline.MoveAsync(42, JobStage.Spec, "tests: 1, 3",
			TestContext.Current.CancellationToken, tests: true);
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Build, null, TestContext.Current.CancellationToken);

		// Assert
		sentBack.Value.Should().BeEquivalentTo(new { Stage = JobStage.Spec, Round = 2 });
		moved.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 2 });
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 2 });
		Directory.Exists(Path.Combine(folder, "rounds")).Should().BeFalse();
		File.Exists(Path.Combine(folder, "review-code.json")).Should().BeTrue();
	}

	// A send-back for tests is no second intake: it trusts the protected files the first move to Spec checked, and
	// nothing intake.json says since.
	[Theory]
	[InlineData("""{ "kind": "change", "protectedFiles": [".github/workflows/ci.yml", "global.json"] }""")]
	[InlineData("not json")]
	public async Task MoveAsync_SendBackForTests_CarriesTheEarlierCheckedProtectedFilesForward(string intake)
	{
		// Arrange
		JobEvent spec = new(
			JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted", ProtectedFiles: [".github/workflows/ci.yml"]);
		Save(new Job(42, "Pin the CI image", JobStage.Review, 2, [spec]));
		await File.WriteAllTextAsync(
			Path.Combine(_jobs.For(42).Path, "intake.json"), intake, TestContext.Current.CancellationToken);
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", "admin")));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "tests: 1, 3", TestContext.Current.CancellationToken, tests: true);

		// Assert
		moved.ErrorCode.Should().BeNull();
		moved.Value!.History[^1].ProtectedFiles.Should().Equal(".github/workflows/ci.yml");
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Spec);
		saved.History[^1].Should().BeEquivalentTo(new JobEvent(
			JobStage.Review, JobStage.Spec, FixedTime.Noon, "tests: 1, 3", ProtectedFiles: [".github/workflows/ci.yml"],
			Tests: true));
		saved.TrustedProtectedFiles([".github/workflows/ci.yml", "global.json"]).Should().Equal(".github/workflows/ci.yml");
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MoveAsync_SendBackForTests_SaysSoInTheComment()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Review, Round = 2 });

		// Act
		await _pipeline.MoveAsync(42, JobStage.Spec, "tests: 1, 3", TestContext.Current.CancellationToken, tests: true);

		// Assert
		await _issues.Received(1).CommentAsync(
			42, "Workshop: Review → Spec (tests, Round kept), Round 2: `tests: 1, 3`.", Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	// A widening is no second intake either: what the approver's mustFix names never makes a file trusted.
	[Theory]
	[InlineData("""{ "kind": "change", "protectedFiles": [".github/workflows/ci.yml", "global.json"] }""")]
	[InlineData("not json")]
	public async Task MoveAsync_Widening_CarriesTheEarlierCheckedProtectedFilesForward(string intake)
	{
		// Arrange
		JobEvent spec = new(
			JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted", ProtectedFiles: [".github/workflows/ci.yml"]);
		Save(new Job(42, "Pin the CI image", JobStage.Approve, 2, [spec]));
		await File.WriteAllTextAsync(
			Path.Combine(_jobs.For(42).Path, "intake.json"), intake, TestContext.Current.CancellationToken);
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", "admin")));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "approver: a case", TestContext.Current.CancellationToken, widen: true);

		// Assert
		moved.ErrorCode.Should().BeNull();
		moved.Value!.History[^1].ProtectedFiles.Should().Equal(".github/workflows/ci.yml");
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Should().BeEquivalentTo(new { Stage = JobStage.Spec, Round = 2 });
		saved.History[^1].Should().BeEquivalentTo(new JobEvent(
			JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case",
			ProtectedFiles: [".github/workflows/ci.yml"]));
		saved.TrustedProtectedFiles([".github/workflows/ci.yml", "global.json"]).Should().Equal(".github/workflows/ci.yml");
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
	}

	// The extra Rounds go on counting Rounds, so each Round that ends still files its answers under its own number.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task MoveAsync_ExtraRounds_KeepEachEarlierRoundsAnswersUnderItsRound(bool onAWidening)
	{
		// Arrange
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		Save(new Job(42, "Add User search", JobStage.Approve, 3, []));
		string folder = Path.Combine(_folder.Path, "factory", "jobs", "42");
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), "review of Round 3", cancellationToken);
		await File.WriteAllTextAsync(Path.Combine(folder, "approval.json"), "approval of Round 3", cancellationToken);

		// Act
		if (onAWidening)
		{
			await _pipeline.MoveAsync(
				42, JobStage.Spec, "approver: a case", cancellationToken, widen: true, extraRounds: true);
			await _pipeline.MoveAsync(42, JobStage.Build, "spec ready", cancellationToken);
		}
		else
		{
			await _pipeline.MoveAsync(42, JobStage.Build, "approver: a fix", cancellationToken, extraRounds: true);
		}

		Job fourth = _jobs.For(42).ReadJob().Value!;
		Save(fourth with { Stage = JobStage.Approve });
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), "review of Round 4", cancellationToken);
		await File.WriteAllTextAsync(Path.Combine(folder, "approval.json"), "approval of Round 4", cancellationToken);
		Outcome<Job> fifth = await _pipeline.MoveAsync(42, JobStage.Build, "approver: a fix", cancellationToken);

		// Assert
		fourth.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 4 });
		fifth.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 5 });
		Dictionary<string, string> filed = Directory
			.EnumerateFiles(Path.Combine(folder, "rounds"), "*.json", SearchOption.AllDirectories)
			.ToDictionary(
				file => Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
		filed.Should().BeEquivalentTo(new Dictionary<string, string>
		{
			["rounds/3/review-code.json"] = "review of Round 3",
			["rounds/3/approval.json"] = "approval of Round 3",
			["rounds/4/review-code.json"] = "review of Round 4",
			["rounds/4/approval.json"] = "approval of Round 4",
		});
	}

	[Theory]
	[InlineData(
		3, JobStage.Build, false, true, "Workshop: Approve → Build (extra Rounds), Round 4: `x`.")]
	[InlineData(
		3, JobStage.Spec, true, true, "Workshop: Approve → Spec (widening, extra Rounds), Round 3: `x`.")]
	[InlineData(
		2, JobStage.Spec, true, false, "Workshop: Approve → Spec (widening, Round kept), Round 2: `x`.")]
	public async Task MoveAsync_WideningOrExtraRounds_SaysSoInTheComment(
		int round, JobStage to, bool widen, bool extraRounds, string expected)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Approve, Round = round });

		// Act
		await _pipeline.MoveAsync(
			42, to, "x", TestContext.Current.CancellationToken, widen: widen, extraRounds: extraRounds);

		// Assert
		await _issues.Received(1).CommentAsync(42, expected, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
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
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "out of scope", TestContext.Current.CancellationToken);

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

	// A rejected job's issue is closed with the note as its reason, so every move to Rejected needs one that still says
	// something once the comment's one-line cleaning is done.
	[Theory]
	[InlineData(JobStage.Intake, 0, null)]
	[InlineData(JobStage.Intake, 0, "  ")]
	[InlineData(JobStage.Intake, 0, "\u200B")]
	[InlineData(JobStage.Escalated, 1, null)]
	[InlineData(JobStage.Escalated, 1, "  ")]
	[InlineData(JobStage.Escalated, 1, "\u200B")]
	public async Task MoveAsync_ToRejectedWithoutANote_IsRefusedAndStaysWhereItWas(JobStage from, int round, string? note)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = from, Round = round });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, JobStage.Rejected, note, TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.NoteRequired");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = from });
		_issues.ReceivedCalls().Should().BeEmpty();
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	[Theory]
	[InlineData(JobStage.Intake, 0, "Workshop: Intake → Rejected, Round 0: `out of scope`.")]
	[InlineData(JobStage.Escalated, 1, "Workshop: Escalated → Rejected, Round 1: `out of scope`.")]
	public async Task MoveAsync_ToRejectedWithANote_CommentsOnceThenClosesTheIssueAsNotPlanned(
		JobStage from, int round, string comment)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = from, Round = round });
		JobStage? savedAtTheClose = null;
		_issues.CloseAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				savedAtTheClose = _jobs.For(42).ReadJob().Value?.Stage;
				return Outcome<bool>.Ok(true);
			});

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "out of scope", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Rejected);
		Received.InOrder(() =>
		{
			_issues.CommentAsync(42, comment, Arg.Any<CancellationToken>());
			_issues.CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());
		});
		savedAtTheClose.Should().Be(JobStage.Rejected);
		await _issues.Received(1).CommentAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.ReceivedWithAnyArgs(1).CloseAsync(default, default!, TestContext.Current.CancellationToken);
		_pipeline.CommentWarning.Should().BeNull();
	}

	[Fact]
	public async Task MoveAsync_ToRejectedWithAnOpenPullRequest_CommentsAndClosesItWithoutMerging()
	{
		// Arrange
		Save(Job.Start(42, "Add User search"));
		OpenPulls(
			new PullRequest(7, "feature/42-add-search", "abc", false, true),
			new PullRequest(8, "feature/420-other", "def", false, true));

		// Act
		await _pipeline.MoveAsync(42, JobStage.Rejected, "out of scope", TestContext.Current.CancellationToken);

		// Assert
		Received.InOrder(() =>
		{
			_issues.CommentAsync(7, "Workshop: Intake → Rejected, Round 0: `out of scope`.", Arg.Any<CancellationToken>());
			_pulls.CloseAsync(7, Arg.Any<CancellationToken>());
		});
		await _issues.DidNotReceive().CommentAsync(8, Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.ReceivedWithAnyArgs(1).CloseAsync(default, TestContext.Current.CancellationToken);
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.Received(1).CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());
	}

	// A branch's name is anyone's to pick, a fork's included: only a pull request from this repository is the job's.
	[Fact]
	public async Task MoveAsync_ToRejectedWithAPullRequestFromAnotherRepository_LeavesItOpenAndUncommented()
	{
		// Arrange
		Save(Job.Start(42, "Add User search"));
		OpenPulls(
			new PullRequest(9, "feature/42-add-search", "def", false, InThisRepository: false),
			new PullRequest(7, "feature/42-add-search", "abc", false, InThisRepository: true));

		// Act
		await _pipeline.MoveAsync(42, JobStage.Rejected, "out of scope", TestContext.Current.CancellationToken);

		// Assert
		Received.InOrder(() =>
		{
			_issues.CommentAsync(7, "Workshop: Intake → Rejected, Round 0: `out of scope`.", Arg.Any<CancellationToken>());
			_pulls.CloseAsync(7, Arg.Any<CancellationToken>());
		});
		await _issues.DidNotReceive().CommentAsync(9, Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().CloseAsync(9, Arg.Any<CancellationToken>());
		await _pulls.ReceivedWithAnyArgs(1).CloseAsync(default, TestContext.Current.CancellationToken);
		await _issues.Received(1).CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());
		_pipeline.CommentWarning.Should().BeNull();
	}

	// GitHub only mirrors the job: once job.json says Rejected, a call it refuses is a line for the person to act on.
	[Theory]
	[InlineData("close", "Job 42 is at Rejected, but its issue wasn't closed: GitHub.Failed: HTTP 502")]
	[InlineData(
		"pull comment", "Job 42 is at Rejected, but its pull request #7 wasn't commented: GitHub.Failed: HTTP 502")]
	[InlineData("pull close", "Job 42 is at Rejected, but its pull request #7 wasn't closed: GitHub.Failed: HTTP 502")]
	[InlineData(
		"pull list", "Job 42 is at Rejected, but its open pull requests couldn't be listed: GitHub.Failed: HTTP 502")]
	public async Task MoveAsync_ToRejectedWhenAGitHubCallFails_StaysRejectedAndWarns(string failing, string warning)
	{
		// Arrange
		Save(Job.Start(42, "Add User search"));
		OpenPulls(new PullRequest(7, "feature/42-add-search", "abc", false, true));
		Outcome<bool> failed = Outcome<bool>.Fail("GitHub.Failed", "HTTP 502");
		switch (failing)
		{
			case "close":
				_issues.CloseAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(failed);
				break;
			case "pull comment":
				_issues.CommentAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(failed);
				break;
			case "pull close":
				_pulls.CloseAsync(7, Arg.Any<CancellationToken>()).Returns(failed);
				break;
			default:
				_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
					.Returns(Outcome<IReadOnlyList<PullRequest>>.Fail("GitHub.Failed", "HTTP 502"));
				break;
		}

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "out of scope", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().BeNull();
		moved.Value!.Stage.Should().Be(JobStage.Rejected);
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Rejected);
		_pipeline.CommentWarning.Should().Be(warning);
		await _issues.Received(1).CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());

		// A pull request that couldn't be commented is still closed: only a list that failed names none to close.
		await _pulls.Received(failing == "pull list" ? 0 : 1).CloseAsync(7, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task MoveAsync_ToRejectedReplacedByItsOwnIssue_IsRefused()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled", TestContext.Current.CancellationToken, replacedBy: 42);

		// Assert
		moved.ErrorCode.Should().Be("Job.ReplacedBySelf");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Escalated });
		_issues.ReceivedCalls().Should().BeEmpty();
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	// JobCli refuses such a number as bad arguments, but the rule is the move's: another caller mustn't reach GitHub.
	[Theory]
	[InlineData(0)]
	[InlineData(-1)]
	public async Task MoveAsync_ToRejectedReplacedByANumberBelowOne_IsRefused(int replacedBy)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled", TestContext.Current.CancellationToken, replacedBy: replacedBy);

		// Assert
		moved.ErrorCode.Should().Be("Job.ReplacedByInvalid");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Escalated });
		_issues.ReceivedCalls().Should().BeEmpty();
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	// A closed issue blocks nothing, so what the rejected issue blocks would wait on nothing: #m must be an open issue.
	[Theory]
	[InlineData(null, null, "Job.ReplacedByNotOpen")]
	[InlineData("GitHub.Failed", "gh: Not Found (HTTP 404)", "GitHub.Failed")]
	public async Task MoveAsync_ToRejectedReplacedByAnIssueThatIsNotOpen_IsRefusedAndChangesNothing(
		string? failure, string? message, string errorCode)
	{
		// Arrange
		Job escalated = Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 };
		Save(escalated);
		_issues.IsOpenIssueAsync(43, Arg.Any<CancellationToken>())
			.Returns(failure is null ? Outcome<bool>.Ok(false) : Outcome<bool>.Fail(failure, message!));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled as #43", TestContext.Current.CancellationToken, replacedBy: 43);

		// Assert
		moved.ErrorCode.Should().Be(errorCode);
		moved.Value.Should().BeNull();
		if (message is not null)
		{
			moved.Message.Should().Be(message);
		}

		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Escalated);
		saved.History.Should().BeEquivalentTo(escalated.History, options => options.WithStrictOrdering());
		await _issues.Received(1).IsOpenIssueAsync(43, Arg.Any<CancellationToken>());
		_issues.ReceivedCalls().Should().ContainSingle();
		_pulls.ReceivedCalls().Should().BeEmpty();
		_pipeline.CommentWarning.Should().BeNull();
	}

	[Fact]
	public async Task MoveAsync_ToRejectedReplacedBy_GivesTheReplacementTheBlockersItLacks()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });
		Blockers(42, new LinkedIssue(10, 1010), new LinkedIssue(11, 1011), new LinkedIssue(43, 1043));
		Blockers(43, new LinkedIssue(11, 1011));

		// Act
		await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled as #43", TestContext.Current.CancellationToken, replacedBy: 43);

		// Assert
		await _issues.Received(1).AddBlockerAsync(43, 1010, Arg.Any<CancellationToken>());
		CancellationToken none = TestContext.Current.CancellationToken;
		await _issues.ReceivedWithAnyArgs(1).AddBlockerAsync(default, default, none);
		await _issues.DidNotReceiveWithAnyArgs().RemoveBlockerAsync(default, default, none);
	}

	[Fact]
	public async Task MoveAsync_ToRejectedReplacedBy_MovesWhatTheIssueBlocksToTheReplacement()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });
		_issues.ReadIdAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<long>.Ok(1042));
		_issues.ReadIdAsync(43, Arg.Any<CancellationToken>()).Returns(Outcome<long>.Ok(1043));
		Blocking(42, new LinkedIssue(50, 1050), new LinkedIssue(51, 1051), new LinkedIssue(43, 1043));
		Blocking(43, new LinkedIssue(51, 1051));

		// Act
		await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled as #43", TestContext.Current.CancellationToken, replacedBy: 43);

		// Assert
		await _issues.Received(1).RemoveBlockerAsync(50, 1042, Arg.Any<CancellationToken>());
		await _issues.Received(1).AddBlockerAsync(50, 1043, Arg.Any<CancellationToken>());
		await _issues.Received(1).RemoveBlockerAsync(51, 1042, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).AddBlockerAsync(default, default, TestContext.Current.CancellationToken);
		await _issues.ReceivedWithAnyArgs(2).RemoveBlockerAsync(default, default, TestContext.Current.CancellationToken);
	}

	// A closed blocker blocks nothing, so the issue closes only once what it blocked waits on its replacement.
	[Theory]
	[InlineData(43)]
	[InlineData(null)]
	public async Task MoveAsync_ToRejected_ClosesAsADuplicateOnlyWhenReplacedAndAfterTheLinks(int? replacedBy)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });
		_issues.ReadIdAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<long>.Ok(1042));
		_issues.ReadIdAsync(43, Arg.Any<CancellationToken>()).Returns(Outcome<long>.Ok(1043));
		Blockers(42, new LinkedIssue(10, 1010));
		Blocking(42, new LinkedIssue(50, 1050));

		// Act
		await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled", TestContext.Current.CancellationToken, replacedBy: replacedBy);

		// Assert
		CancellationToken none = TestContext.Current.CancellationToken;
		await _issues.ReceivedWithAnyArgs(1).CloseAsync(default, default!, none);
		if (replacedBy is null)
		{
			await _issues.Received(1).CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());
			await _issues.DidNotReceiveWithAnyArgs().ListBlockersAsync(default, none);
			await _issues.DidNotReceiveWithAnyArgs().ListBlockingAsync(default, none);
			await _issues.DidNotReceiveWithAnyArgs().ReadIdAsync(default, none);
			await _issues.DidNotReceiveWithAnyArgs().AddBlockerAsync(default, default, none);
			await _issues.DidNotReceiveWithAnyArgs().RemoveBlockerAsync(default, default, none);
			await _issues.DidNotReceiveWithAnyArgs().IsOpenIssueAsync(default, none);
			return;
		}

		Received.InOrder(() =>
		{
			_issues.AddBlockerAsync(43, 1010, Arg.Any<CancellationToken>());
			_issues.AddBlockerAsync(50, 1043, Arg.Any<CancellationToken>());
			_issues.RemoveBlockerAsync(50, 1042, Arg.Any<CancellationToken>());
			_issues.CloseAsync(42, "duplicate", Arg.Any<CancellationToken>());
		});
	}

	[Theory]
	[InlineData("add")]
	[InlineData("remove")]
	[InlineData("add to the replacement")]
	[InlineData("list blockers")]
	[InlineData("list its blockers")]
	[InlineData("list blocking")]
	[InlineData("list its blocking")]
	[InlineData("read id")]
	[InlineData("read its id")]
	public async Task MoveAsync_ToRejectedReplacedByWhenALinkChangeFails_StaysRejectedLeavesTheIssueOpenAndWarns(
		string failing)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 });
		Blockers(42, new LinkedIssue(10, 1010));
		Blocking(42, new LinkedIssue(50, 1050));
		Outcome<bool> failed = Outcome<bool>.Fail("GitHub.Failed", "HTTP 502");
		Outcome<IReadOnlyList<LinkedIssue>> noList = Outcome<IReadOnlyList<LinkedIssue>>.Fail("GitHub.Failed", "HTTP 502");
		switch (failing)
		{
			case "add":
				_issues.AddBlockerAsync(50, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(failed);
				break;
			case "add to the replacement":
				_issues.AddBlockerAsync(43, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(failed);
				break;
			case "remove":
				_issues.RemoveBlockerAsync(Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(failed);
				break;
			case "list blockers":
				_issues.ListBlockersAsync(43, Arg.Any<CancellationToken>()).Returns(noList);
				break;
			case "list its blockers":
				_issues.ListBlockersAsync(42, Arg.Any<CancellationToken>()).Returns(noList);
				break;
			case "list blocking":
				_issues.ListBlockingAsync(43, Arg.Any<CancellationToken>()).Returns(noList);
				break;
			case "list its blocking":
				_issues.ListBlockingAsync(42, Arg.Any<CancellationToken>()).Returns(noList);
				break;
			case "read its id":
				_issues.ReadIdAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<long>.Fail("GitHub.Failed", "HTTP 502"));
				break;
			default:
				_issues.ReadIdAsync(43, Arg.Any<CancellationToken>()).Returns(Outcome<long>.Fail("GitHub.Failed", "HTTP 502"));
				break;
		}

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "refiled as #43", TestContext.Current.CancellationToken, replacedBy: 43);

		// Assert
		moved.ErrorCode.Should().BeNull();
		moved.Value!.Stage.Should().Be(JobStage.Rejected);
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Rejected);
		await _issues.DidNotReceiveWithAnyArgs().CloseAsync(default, default!, TestContext.Current.CancellationToken);
		_pipeline.CommentWarning.Should().Be(
			"Job 42 is at Rejected, but its links weren't moved to #43, so its issue was left open: GitHub.Failed: HTTP 502");
	}

	// The Gate lets a job change the protected files intake listed, so only an author who could push them may list them.
	[Theory]
	[InlineData("write")]
	[InlineData("admin")]
	public async Task MoveAsync_ToSpecWithProtectedFilesFromAnAuthorWhoCanWrite_MovesItAndRecordsTheCheckedFiles(
		string permission)
	{
		// Arrange
		IntakeWithProtectedFiles();
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", permission)));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Spec);
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.History[^1].ProtectedFiles.Should().Equal(".github/workflows/ci.yml");
		saved.TrustedProtectedFiles([".github/workflows/ci.yml", "global.json"]).Should().Equal(".github/workflows/ci.yml");
	}

	// An organisation's read-only member has MEMBER as author_association, but no write access.
	[Theory]
	[InlineData("read")]
	[InlineData("none")]
	public async Task MoveAsync_ToSpecWithProtectedFilesFromAnAuthorWhoCantWrite_IsRefusedAndStaysAtIntake(
		string permission)
	{
		// Arrange
		IntakeWithProtectedFiles();
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", permission)));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.UntrustedAuthor");
		moved.Message.Should().Contain($"octo-cat has {permission} permission");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Intake);
	}

	// A person writes a manual job's change, so its protected files don't depend on who opened the issue.
	[Fact]
	public async Task MoveAsync_ManualJobToSpecWithProtectedFiles_DoesntAskWhoOpenedTheIssue()
	{
		// Arrange
		IntakeWithProtectedFiles(JobTrack.Manual);
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", "read")));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Spec);
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MoveAsync_ToSpecWithProtectedFilesWhenGitHubCantTellTheAuthor_IsRefused()
	{
		// Arrange
		IntakeWithProtectedFiles();
		Author(Outcome<IssueAuthor>.Fail("GitHub.Failed", "gh: Bad credentials (HTTP 401)"));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("GitHub.Failed");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Intake);
	}

	[Fact]
	public async Task MoveAsync_ToSpecWithAnIntakeThatCantBeRead_IsRefused()
	{
		// Arrange
		Save(Job.Start(42, "Pin the CI image"));
		await File.WriteAllTextAsync(
			Path.Combine(_jobs.For(42).Path, "intake.json"), "not json", TestContext.Current.CancellationToken);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("JobFile.Unreadable");
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("""{ "kind": "change" }""")]
	[InlineData("""{ "kind": "change", "protectedFiles": [] }""")]
	[InlineData(null)]
	public async Task MoveAsync_ToSpecWithNoProtectedFiles_DoesntAskWhoOpenedTheIssue(string? intake)
	{
		// Arrange
		Save(Job.Start(42, "Add User search"));
		if (intake is not null)
		{
			await File.WriteAllTextAsync(
				Path.Combine(_jobs.For(42).Path, "intake.json"), intake, TestContext.Current.CancellationToken);
		}

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Spec);
		moved.Value.History[^1].ProtectedFiles.Should().BeNull();
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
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
		(await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken)).Value.Should().BeEquivalentTo(
			new { GoAhead = GoAheadHead, Note = "go-ahead from the maintainer" });
	}

	// The go-ahead on a held job is on the protected changes the person saw, so the push and the go-ahead can check them.
	[Fact]
	public async Task MoveAsync_GoAheadOnAHeldJob_RecordsItsProtectedChangesAtTheHead()
	{
		// Arrange
		HeldJob();
		Patch(GoAheadHead, "patch-1");

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.Value!.History[^1].ProtectedPatch.Should().Be("patch-1");
		_jobs.For(42).ReadJob().Value!.GoAhead.Should()
			.BeEquivalentTo(new { GoAhead = GoAheadHead, ProtectedPatch = "patch-1" });
		await _patch.Received(1).ReadAsync(
			_jobs.For(42).Worktree,
			Arg.Any<string>(),
			GoAheadHead,
			Arg.Is<IReadOnlyList<string>>(files => files.Count == 1 && files[0] == ".github/workflows/ci.yml"),
			Arg.Any<CancellationToken>());
	}

	// The checkout's origin/main is the branch's tests' to move, and gate.json is the builder's to write, so the
	// protected changes a go-ahead records are read against the main GitHub answers.
	[Fact]
	public async Task MoveAsync_GoAheadOnAHeldJob_ReadsItsProtectedChangesAgainstGitHubsMain()
	{
		// Arrange
		HeldJob();
		GateNamesItsOwnMain();
		_patch.ReadAsync(
				_jobs.For(42).Worktree,
				OriginMain1,
				GoAheadHead,
				Arg.Is<IReadOnlyList<string>>(files => files.Count == 1 && files[0] == ".github/workflows/ci.yml"),
				Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("patch-1"));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		await _patch.Received(1).ReadAsync(
			_jobs.For(42).Worktree,
			OriginMain1,
			GoAheadHead,
			Arg.Is<IReadOnlyList<string>>(files => files.Count == 1 && files[0] == ".github/workflows/ci.yml"),
			Arg.Any<CancellationToken>());
		await _patch.ReceivedWithAnyArgs(1)
			.ReadAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
		moved.Value!.History[^1].ProtectedPatch.Should().Be("patch-1");
		_jobs.For(42).ReadJob().Value!.GoAhead!.ProtectedPatch.Should().Be("patch-1");
	}

	// A go-ahead on protected changes nobody could read against GitHub's main would pin nothing, so the move is refused.
	[Theory]
	[InlineData("Gate.OriginMismatch")]
	[InlineData("Gate.OriginUnverified")]
	[InlineData(null)]
	public async Task MoveAsync_GoAheadOnAHeldJobWithoutAVerifiedMain_LeavesItEscalated(string? code)
	{
		// Arrange
		HeldJob();
		Patch(GoAheadHead, "patch-1");
		Pipeline pipeline = WithOrigin(code);

		// Act
		Outcome<Job> moved = await pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.ErrorCode.Should().Be(code ?? "Gate.OriginUnverified");
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Escalated);
		saved.History.Should().NotContain(move => move.ProtectedPatch != null);
		await _patch.DidNotReceiveWithAnyArgs()
			.ReadAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	// A manual job's person wrote its protected changes, so its go-ahead holds no patch to check.
	[Fact]
	public async Task MoveAsync_GoAheadOnAManualJobWithProtectedChanges_RecordsNoProtectedPatch()
	{
		// Arrange
		HeldJob(JobTrack.Manual);

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Approve);
		moved.Value.History[^1].ProtectedPatch.Should().BeNull();
		await _patch.DidNotReceiveWithAnyArgs()
			.ReadAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MoveAsync_GoAheadOnAHeldJobWhoseProtectedChangesCantBeRead_LeavesItEscalated()
	{
		// Arrange
		HeldJob();
		_patch.ReadAsync(
				Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(),
				Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Fail("Gate.GitFailed", "bad"));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.ErrorCode.Should().Be("Gate.GitFailed");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	// A clean merge of main keeps the protected changes the person saw, so the go-ahead holds.
	[Fact]
	public async Task FindGoAhead_ProtectedChangesStillTheApprovedOnes_Holds()
	{
		// Arrange
		HeldJob();
		Patch(GoAheadHead, "patch-1");
		await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);
		Patch("HEAD", "patch-1");

		// Act
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.Value.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
	}

	[Theory]
	[InlineData("patch-2")]
	[InlineData(null)]
	public async Task FindGoAhead_ProtectedChangesNotTheApprovedOnes_IsRefusedAsLapsed(string? current)
	{
		// Arrange
		HeldJob();
		Patch(GoAheadHead, "patch-1");
		await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);
		_patch.ReadAsync(
				Arg.Any<string>(), Arg.Any<string>(), "HEAD", Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(current is null ? Outcome<string>.Fail("Gate.GitFailed", "bad") : Outcome<string>.Ok(current));

		// Act
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.ErrorCode.Should().Be("Job.GoAheadLapsed");
	}

	// main moves on between the go-ahead and the merge, so the protected changes are read against GitHub's main as it
	// is now: never the commit the go-ahead's move read, nor the one gate.json names.
	[Fact]
	public async Task FindGoAhead_ProtectedChangesStillTheApprovedOnes_ReadsThemAgainstGitHubsMainNow()
	{
		// Arrange
		HeldJob();
		GateNamesItsOwnMain();
		Patch(GoAheadHead, "patch-1");
		await _pipeline.MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);
		_origin.Answer = FixedOrigin.At(OriginMain2).Answer;
		_patch.ReadAsync(
				Arg.Any<string>(), Arg.Any<string>(), "HEAD", Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("patch-2"));
		_patch.ReadAsync(
				Arg.Any<string>(), OriginMain2, "HEAD", Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("patch-1"));

		// Act
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.Value.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
	}

	// Without GitHub's main there's nothing sure to read the protected changes against, so the go-ahead doesn't hold.
	[Theory]
	[InlineData("Gate.OriginMismatch")]
	[InlineData("Gate.OriginUnverified")]
	[InlineData(null)]
	public async Task FindGoAhead_GitHubsMainNotVerified_IsRefusedAsLapsed(string? code)
	{
		// Arrange
		HeldJob();
		Patch("HEAD", "patch-1");
		if (code is null)
		{
			// A Pipeline without an origin check can't record this go-ahead, so it's saved as one that could wrote it.
			Job held = _jobs.For(42).ReadJob().Value!;
			JobEvent given = new(
				JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "go-ahead", GoAhead: GoAheadHead,
				ProtectedPatch: "patch-1");
			Save(held with { Stage = JobStage.Approve, History = [.. held.History, given] });
		}
		else
		{
			Patch(GoAheadHead, "patch-1");
			await _pipeline.MoveAsync(
				42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);
		}

		_patch.ClearReceivedCalls();
		Pipeline pipeline = WithOrigin(code);

		// Act
		Outcome<JobEvent> found = await pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.ErrorCode.Should().Be("Job.GoAheadLapsed");
		await _patch.DidNotReceiveWithAnyArgs()
			.ReadAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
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
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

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
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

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
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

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
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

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
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.Value.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
	}

	// The move back to Build said the go-ahead ended, so the next Round's passing reviews don't bring it back.
	[Fact]
	public async Task FindGoAhead_EndedByTheMoveBackToBuild_IsRefusedThoughEveryReviewPasses()
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, 3, FixedTime.Noon, "go ahead", goAhead: GoAheadHead).Value!
			.MoveTo(JobStage.Build, 3, FixedTime.Noon, "approver: changes; go-ahead ended").Value!
			.MoveTo(JobStage.Gate, 3, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Review, 3, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Approve, 3, FixedTime.Noon, null).Value!;
		Save(job);
		SaveRoute(Reviewer.Code, Reviewer.Security);
		await WriteReviewAsync("code", """{ "verdict": "pass" }""");
		await WriteReviewAsync("security", """{ "verdict": "pass" }""");

		// Act
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.ErrorCode.Should().Be("Job.NoGoAhead");
		found.Message.Should().Be(
			"Job 42 has no go-ahead that holds: none was given, or it ended when the job escalated, was stopped or moved "
			+ "back to Spec or Build.");
	}

	[Fact]
	public async Task FindGoAhead_JobWithNone_IsRefusedWithNoGoAhead()
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = JobStage.Approve, Round = 1 });

		// Act
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.ErrorCode.Should().Be("Job.NoGoAhead");
	}

	[Fact]
	public async Task FindGoAhead_NoSuchJob_IsRefusedWithNotFound()
	{
		// Arrange

		// Act
		Outcome<JobEvent> found = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public async Task MoveAsync_BetweenWorkingStages_LeavesTheLabelsAlone()
	{
		// Arrange
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);
		_issues.ClearReceivedCalls();

		// Act
		await _pipeline.MoveAsync(42, JobStage.Spec, null, TestContext.Current.CancellationToken);

		// Assert
		await _issues.DidNotReceiveWithAnyArgs().AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.DidNotReceiveWithAnyArgs().RemoveLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MoveAsync_WhenLabellingFails_FailsWithItsErrorAndLeavesTheJobAsItWas()
	{
		// Arrange
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);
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

	// Where releases go by milestone, a pull request without one fails the Milestone check after all the job's work, and
	// the pull request takes its issue's: so an issue without one waits until a person gives it one.
	[Fact]
	public async Task NextAsync_MilestoneRequiredAndOldestHasNone_StartsTheNextOne()
	{
		// Arrange
		Pipeline sut = new(
			_jobs, s_config with { Queue = new QueueSettings(RequireMilestone: true) }, _issues,
			Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		Queue(new QueuedIssue(7, "Fix sign-out", HasMilestone: false), new QueuedIssue(12, "Add User search"));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 12 });
		await _issues.DidNotReceive().AddLabelAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task NextAsync_MilestoneRequiredAndNoIssueHasOne_SaysHowManyWaitForOne()
	{
		// Arrange
		Pipeline sut = new(
			_jobs, s_config with { Queue = new QueueSettings(RequireMilestone: true) }, _issues,
			Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		Queue(
			new QueuedIssue(7, "Fix sign-out", HasMilestone: false),
			new QueuedIssue(12, "Add User search", HasMilestone: false));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().Contain("2 waiting for a milestone");
	}

	[Fact]
	public async Task NextAsync_MilestoneRequiredAndABlockedIssueHasNone_CountsItAsBlocked()
	{
		// Arrange
		Pipeline sut = new(
			_jobs, s_config with { Queue = new QueueSettings(RequireMilestone: true) }, _issues,
			Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		Queue(
			new QueuedIssue(7, "Fix sign-out", IsBlocked: true, HasMilestone: false),
			new QueuedIssue(12, "Add User search", HasMilestone: false));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.ErrorCode.Should().Be("Queue.Empty");
		next.Message.Should().Contain("1 blocked").And.Contain("1 waiting for a milestone");
	}

	[Fact]
	public async Task NextAsync_MilestoneNotRequired_StartsAnIssueWithoutOne()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", HasMilestone: false));

		// Act
		Outcome<Job> next = await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 7 });
	}

	[Fact]
	public async Task QueueAsync_MilestoneRequired_MarksEachIssueWithoutOne()
	{
		// Arrange
		Pipeline sut = new(
			_jobs, s_config with { Queue = new QueueSettings(RequireMilestone: true) }, _issues,
			Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		QueuedIssue fix = new(7, "Fix sign-out", HasMilestone: false);
		QueuedIssue search = new(12, "Add User search");
		Queue(fix, search);

		// Act
		Outcome<IReadOnlyList<QueueEntry>> queue = await sut.QueueAsync(TestContext.Current.CancellationToken);

		// Assert
		queue.Value.Should().BeEquivalentTo(
			[new QueueEntry(fix, null, NeedsMilestone: true), new QueueEntry(search, null)],
			options => options.WithStrictOrdering());
	}

	// Intake decides on an issue that names a protected path: a trusted author's goes on with its protectedFiles.
	[Fact]
	public async Task NextAsync_OldestIssueNamesAProtectedPath_StartsIt()
	{
		// Arrange
		Pipeline sut = Protecting("factory/**", ".github/**");
		Queue(new QueuedIssue(7, "Change .github/workflows/ci.yml"), new QueuedIssue(12, "Add User search"));

		// Act
		Outcome<Job> next = await sut.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		next.Value.Should().BeEquivalentTo(new { Issue = 7 });
	}

	[Theory]
	[InlineData(JobTrack.Workshop, "Workshop: Intake (Round 0, Workshop track).")]
	[InlineData(JobTrack.Manual, "Workshop: Intake (Round 0, Manual track).")]
	public async Task StartAsync_NewIssue_CommentsTheStartWithItsTrack(JobTrack track, string expected)
	{
		// Arrange

		// Act
		await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken, track);

		// Assert
		await _issues.Received(1).CommentAsync(42, expected, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task NextAsync_Queue_CommentsTheStartOnTheStartedIssue()
	{
		// Arrange
		Queue(new QueuedIssue(7, "Fix sign-out", IsBlocked: true), new QueuedIssue(12, "Add User search"));

		// Act
		await _pipeline.NextAsync(TestContext.Current.CancellationToken);

		// Assert
		await _issues.Received(1).CommentAsync(
			12, "Workshop: Intake (Round 0, Workshop track).", Arg.Any<CancellationToken>());
		await _issues.DidNotReceive().CommentAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "accepted", "Workshop: Intake → Spec, Round 0: `accepted`.")]
	[InlineData(JobStage.Spec, 0, JobStage.Build, "go", "Workshop: Spec → Build, Round 1: `go`.")]
	[InlineData(
		JobStage.Review, 2, JobStage.Build, "review findings", "Workshop: Review → Build, Round 3: `review findings`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, null, "Workshop: Intake → Spec, Round 0.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "", "Workshop: Intake → Spec, Round 0.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "  ", "Workshop: Intake → Spec, Round 0.")]
	[InlineData(
		JobStage.Intake, 0, JobStage.Spec, "line one\nline two",
		"Workshop: Intake → Spec, Round 0: `line one line two`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\tb\r\nc", "Workshop: Intake → Spec, Round 0: `a b  c`.")]
	[InlineData(
		JobStage.Intake, 0, JobStage.Spec, "ping @someone", "Workshop: Intake → Spec, Round 0: `ping @someone`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "see #12", "Workshop: Intake → Spec, Round 0: `see #12`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u2028b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u2029b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u202Eb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u200Bb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "use `x`", "Workshop: Intake → Spec, Round 0: `` use `x` ``.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "`x` used", "Workshop: Intake → Spec, Round 0: `` `x` used ``.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a``b", "Workshop: Intake → Spec, Round 0: ```a``b```.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "\u200B\u202E", "Workshop: Intake → Spec, Round 0.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\U000E0041b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(
		JobStage.Intake, 0, JobStage.Spec, "a\U0001F600b", "Workshop: Intake → Spec, Round 0: `a\U0001F600b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\uFE00b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\uFE0Fb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\U000E0100b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\U000E01EFb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\U000E0000b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "e\u0301", "Workshop: Intake → Spec, Round 0: `e\u0301`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u034Fb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u17B4b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u17B5b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u180Bb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u180Cb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u180Db", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u180Fb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u115Fb", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u1160b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u3164b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\uFFA0b", "Workshop: Intake → Spec, Round 0: `a b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u1780b", "Workshop: Intake → Spec, Round 0: `a\u1780b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u1820b", "Workshop: Intake → Spec, Round 0: `a\u1820b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\uAC00b", "Workshop: Intake → Spec, Round 0: `a\uAC00b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u1161b", "Workshop: Intake → Spec, Round 0: `a\u1161b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u17B3b", "Workshop: Intake → Spec, Round 0: `a\u17B3b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u17B6b", "Workshop: Intake → Spec, Round 0: `a\u17B6b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u180Ab", "Workshop: Intake → Spec, Round 0: `a\u180Ab`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u1810b", "Workshop: Intake → Spec, Round 0: `a\u1810b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\u3165b", "Workshop: Intake → Spec, Round 0: `a\u3165b`.")]
	[InlineData(JobStage.Intake, 0, JobStage.Spec, "a\uFFA1b", "Workshop: Intake → Spec, Round 0: `a\uFFA1b`.")]
	public async Task MoveAsync_SavedMove_CommentsWhereTheJobWentAndWhy(
		JobStage from, int round, JobStage to, string? note, string expected)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = from, Round = round });

		// Act
		await _pipeline.MoveAsync(42, to, note, TestContext.Current.CancellationToken);

		// Assert
		await _issues.Received(1).CommentAsync(42, expected, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(
		JobTrack.Manual, JobStage.Escalated, 1, JobStage.Approve, false, GoAheadHead, "merge it when green",
		"Workshop: Escalated → Approve at 0123456, Round 1: `merge it when green`.")]
	[InlineData(
		JobTrack.Workshop, JobStage.Approve, 2, JobStage.Build, true, null, "conflicts with main",
		"Workshop: Approve → Build (conflict, Round kept), Round 2: `conflicts with main`.")]
	public async Task MoveAsync_GoAheadOrConflict_SaysSoInTheComment(
		JobTrack track, JobStage from, int round, JobStage to, bool conflict, string? goAhead, string note, string expected)
	{
		// Arrange
		Save(Job.Start(42, "Rotate the release token", track) with { Stage = from, Round = round });

		// Act
		await _pipeline.MoveAsync(42, to, note, TestContext.Current.CancellationToken, conflict, goAhead);

		// Assert
		await _issues.Received(1).CommentAsync(42, expected, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("new", "Intake")]
	[InlineData("next", "Intake")]
	[InlineData("move", "Spec")]
	public async Task CommentAsync_WhenPosted_TheJobIsAlreadySaved(string command, string expected)
	{
		// Arrange
		string? saved = null;
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				Outcome<Job> read = _jobs.For(call.Arg<int>()).ReadJob();
				saved = read.Value?.Stage.ToString() ?? read.ErrorCode;
				return Outcome<bool>.Ok(true);
			});

		// Act
		await StartOrMoveAsync(command);

		// Assert
		saved.Should().Be(expected);
	}

	[Theory]
	[InlineData("new", JobStage.Intake)]
	[InlineData("next", JobStage.Intake)]
	[InlineData("move", JobStage.Spec)]
	public async Task CommentAsync_WhenItFails_TheStartOrMoveStillSucceedsAndIsntRetried(
		string command, JobStage expected)
	{
		// Arrange
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<Job> outcome = await StartOrMoveAsync(command);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.Stage.Should().Be(expected);
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(expected);
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(JobStage.Review, 3, JobStage.Build, "Job.RoundsExhausted")]
	[InlineData(JobStage.Intake, 0, JobStage.NeedsInfo, "GitHub.Failed")]
	public async Task MoveAsync_Refused_CommentsNothing(JobStage from, int round, JobStage to, string errorCode)
	{
		// Arrange
		Save(Job.Start(42, "Add User search") with { Stage = from, Round = round });
		_issues.AddLabelAsync(42, "workshop:needs-info", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 403"));

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, to, "why", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be(errorCode);
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	// The warning is the last call's alone: a refused start or move after it must not repeat it.
	[Theory]
	[InlineData("new", "Job.AlreadyExists")]
	[InlineData("next", "Queue.Full")]
	[InlineData("move", "Job.IllegalMove")]
	public async Task CommentWarning_AfterAFailedCommentThenARefusedCall_IsCleared(string refused, string errorCode)
	{
		// Arrange
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		await StartOrMoveAsync("next");
		string? warned = _pipeline.CommentWarning;

		// Act
		Outcome<Job> outcome = refused switch
		{
			"new" => await _pipeline.StartAsync(42, "Again", TestContext.Current.CancellationToken),
			"next" => await _pipeline.NextAsync(TestContext.Current.CancellationToken),
			_ => await _pipeline.MoveAsync(42, JobStage.Merged, null, TestContext.Current.CancellationToken),
		};

		// Assert
		warned.Should().Be("Job 42 is at Intake, but its issue wasn't commented: GitHub.Failed: HTTP 502");
		outcome.ErrorCode.Should().Be(errorCode);
		_pipeline.CommentWarning.Should().BeNull();
	}

	[Theory]
	[InlineData(2, true)]
	[InlineData(3, false)]
	public void SaveAnswer_FindingRepeatsAgainstTheJobsRound_SavesOnlyAnEarlierRound(int repeats, bool saved)
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Review, 3, []));
		string answer = $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [ { "severity": "critical", "problem": "x",
			      "specForbidsFix": false, "needsSpec": false, "repeats": {{repeats}} } ] }
			""";
		string file = Path.Combine(_folder.Path, "factory", "jobs", "42", "review-code.json");

		// Act
		Outcome<string> outcome = _pipeline.SaveAnswer(42, "code", answer);

		// Assert
		if (saved)
		{
			outcome.Value.Should().Be("review-code.json");
			File.ReadAllText(file).Should().Be(answer);
		}
		else
		{
			outcome.ErrorCode.Should().Be("Answer.MalformedFinding");
			File.Exists(file).Should().BeFalse();
		}
	}

	[Theory]
	[InlineData(4, true)]
	[InlineData(5, false)]
	public void SaveAnswer_JobAtAnotherRound_ChecksRepeatsAgainstThatRound(int repeats, bool saved)
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Review, 5, []));
		string answer = $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [ { "severity": "critical", "problem": "x",
			      "specForbidsFix": false, "needsSpec": false, "repeats": {{repeats}} } ] }
			""";

		// Act
		Outcome<string> outcome = _pipeline.SaveAnswer(42, "code", answer);

		// Assert
		(outcome.Value is not null).Should().Be(saved);
		outcome.ErrorCode.Should().Be(saved ? null : "Answer.MalformedFinding");
	}

	// The questions are checked against the repository's own dependency files, never anything in the jobs folder,
	// which agents write, and a set that fails the check leaves no file for the researcher to be handed.
	[Fact]
	public void SaveResearch_Questions_SavesOnlyAPassingSetInTheJobsFolder()
	{
		// Arrange
		DependOnFluentAssertions();
		Save(new Job(42, "Add User search", JobStage.Spec, 0, []));
		Save(new Job(43, "Add User sort", JobStage.Spec, 0, []));
		const string Passing = """
			{ "questions": [ { "package": "FluentAssertions", "version": "8.11.0", "question": "Does it compare order?",
			  "note": "left out" } ] }
			""";
		const string Unknown = """
			{ "questions": [ { "package": "Unknown.Package", "version": "1.0.0", "question": "Does it compare order?" } ] }
			""";
		string saved = Path.Combine(_folder.Path, "factory", "jobs", "42", "research-questions.json");

		// Act
		Outcome<string> passed = _pipeline.SaveResearch(42, Passing);
		Outcome<string> refused = _pipeline.SaveResearch(43, Unknown);

		// Assert
		passed.Value.Should().Be("research-questions.json");
		using JsonDocument document = JsonDocument.Parse(File.ReadAllText(saved));
		JsonElement question =
			document.RootElement.GetProperty("questions").EnumerateArray().Should().ContainSingle().Subject;
		question.EnumerateObject().Select(property => property.Name).Should().Equal("package", "version", "question");
		question.GetProperty("package").GetString().Should().Be("FluentAssertions");
		question.GetProperty("version").GetString().Should().Be("8.11.0");
		question.GetProperty("question").GetString().Should().Be("Does it compare order?");

		// The orchestrator has the saved text checked once more before the researcher gets it, so the file's own text
		// must pass and save the same bytes, and a file changed since must be refused as any other set is.
		string text = File.ReadAllText(saved);
		_pipeline.SaveResearch(42, text).Value.Should().Be("research-questions.json");
		File.ReadAllText(saved).Should().Be(text);
		_pipeline.SaveResearch(42, text.Replace("FluentAssertions", "Unknown.Package", StringComparison.Ordinal))
			.ErrorCode.Should().Be("Research.UnknownPackage");
		refused.ErrorCode.Should().Be("Research.UnknownPackage");
		refused.Value.Should().BeNull();
		Directory.EnumerateFiles(Path.Combine(_folder.Path, "factory", "jobs", "43")).Select(Path.GetFileName)
			.Should().Equal("job.json");
	}

	[Fact]
	public void SaveResearch_NoSuchJob_FailsWithJobNotFoundAndWritesNothing()
	{
		// Arrange
		DependOnFluentAssertions();
		const string Questions = """
			{ "questions": [ { "package": "FluentAssertions", "version": "8.11.0", "question": "Does it compare order?" } ] }
			""";

		// Act
		Outcome<string> outcome = _pipeline.SaveResearch(42, Questions);

		// Assert
		outcome.ErrorCode.Should().Be("Job.NotFound");
		outcome.Value.Should().BeNull();
		Directory.Exists(Path.Combine(_folder.Path, "factory", "jobs", "42")).Should().BeFalse();
	}

	[Theory]
	[InlineData("an illegal move")]
	[InlineData("a label change GitHub refuses")]
	public async Task MoveAsync_Refused_KeepsTheJobsQuestion(string scenario)
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Spec, 0, []));
		byte[] asked = Ask(42);
		_issues.AddLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		JobStage to = scenario == "an illegal move" ? JobStage.Merged : JobStage.Escalated;

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, to, "why", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be(scenario == "an illegal move" ? "Job.IllegalMove" : "GitHub.Failed");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Spec);
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(asked);
	}

	[Theory]
	[InlineData("merge")]
	[InlineData("sync")]
	public async Task MergeOrSyncAsync_ThatEndsTheJob_DeletesItsQuestion(string command)
	{
		// Arrange
		Waiting(command == "merge" ? JobStage.Approve : JobStage.Escalated);
		byte[] asked = Ask(42);
		if (command == "merge")
		{
			OpenPulls(new PullRequest(7, "feature/42-add-search", "abc123", false, InThisRepository: true));
			Checks("success");
			GatePassed();
		}
		else
		{
			_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(
				Outcome<IReadOnlyList<MergedPull>>.Ok(
					[new MergedPull(7, "feature/42-add-search", FixedTime.Noon, InThisRepository: true)]));
		}

		// Act
		string? errorCode = command == "merge"
			? (await _pipeline.MergeAsync(42, MergeHead, TestContext.Current.CancellationToken)).ErrorCode
			: (await _pipeline.SyncAsync(TestContext.Current.CancellationToken)).ErrorCode;

		// Assert
		asked.Should().NotBeEmpty();
		errorCode.Should().BeNull();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		File.Exists(QuestionPath(42)).Should().BeFalse();
	}

	[Theory]
	[InlineData("a merge refused for a failed check")]
	[InlineData("a sync while the pull request is still open")]
	public async Task MergeOrSyncAsync_ThatDoesntEndTheJob_KeepsItsQuestion(string scenario)
	{
		// Arrange
		bool merge = scenario == "a merge refused for a failed check";
		Waiting(merge ? JobStage.Approve : JobStage.Escalated);
		byte[] asked = Ask(42);
		OpenPulls(new PullRequest(7, "feature/42-add-search", "abc123", false, InThisRepository: true));
		Checks("failure");
		if (merge)
		{
			GatePassed();
		}

		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<MergedPull>>.Ok(
				[new MergedPull(6, "feature/42-first-half", FixedTime.Noon, InThisRepository: true)]));

		// Act
		string? errorCode = merge
			? (await _pipeline.MergeAsync(42, MergeHead, TestContext.Current.CancellationToken)).ErrorCode
			: (await _pipeline.SyncAsync(TestContext.Current.CancellationToken)).ErrorCode;

		// Assert
		errorCode.Should().Be(merge ? "Merge.ChecksFailed" : null);
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(merge ? JobStage.Approve : JobStage.Escalated);
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(asked);
	}

	[Theory]
	[InlineData(JobStage.Intake)]
	[InlineData(JobStage.NeedsInfo)]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	[InlineData(JobStage.Escalated)]
	public async Task StopAsync_UnfinishedJob_SavesTheMarkAndKeepsItsStage(JobStage stage)
	{
		// Arrange
		JobEvent[] history = [new(JobStage.Intake, stage, FixedTime.Noon.AddHours(-1), "how it got here")];
		Save(new Job(42, "Add User search", stage, 1, history));

		// Act
		Outcome<Job> stopped = await _pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken);

		// Assert
		stopped.ErrorCode.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		foreach (Job job in new[] { stopped.Value!, saved })
		{
			job.Should().BeEquivalentTo(new { Stage = stage, Round = 1, IsStopped = true });
			job.History.Should().BeEquivalentTo(history);
			job.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 1)]);
		}

		_issues.ReceivedCalls().Should().BeEmpty();
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task FindGoAhead_GivenBeforeAStop_NeverHoldsAgain()
	{
		// Arrange
		Job escalated = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		Save(escalated.MoveTo(JobStage.Approve, 3, FixedTime.Noon, "go ahead", goAhead: GoAheadHead).Value!);
		SaveRoute(Reviewer.Code);
		Outcome<JobEvent> beforeTheStop = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Act
		await _pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken);
		Outcome<JobEvent> whileStopped = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);
		await _pipeline.ResumeAsync(42, "go on", TestContext.Current.CancellationToken);
		Outcome<JobEvent> onceResumed = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);
		foreach (JobStage stage in new[] { JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve })
		{
			(await _pipeline.MoveAsync(42, stage, "checks failed", TestContext.Current.CancellationToken))
				.ErrorCode.Should().BeNull();
		}

		await WriteReviewAsync("code", """{ "verdict": "pass" }""");
		Outcome<JobEvent> afterAPassingReview = await _pipeline.FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		beforeTheStop.Value.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
		whileStopped.ErrorCode.Should().Be("Job.NoGoAhead");
		onceResumed.ErrorCode.Should().Be("Job.NoGoAhead");
		afterAPassingReview.ErrorCode.Should().Be("Job.NoGoAhead");
		afterAPassingReview.Message.Should().Contain("stopped");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Approve);
	}

	[Theory]
	[InlineData(JobStage.Spec, JobStage.Build)]
	[InlineData(JobStage.Intake, JobStage.Spec)]
	[InlineData(JobStage.NeedsInfo, JobStage.Intake)]
	public async Task ResumeAsync_StoppedJob_GoesOnFromItsStage(JobStage stage, JobStage next)
	{
		// Arrange: a job at Spec has no spec.md here, so nothing but the mark says where it stands
		Save(new Job(42, "Add User search", stage, 0, []));
		await _pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken);
		Ask(42);
		_issues.ClearReceivedCalls();

		// Act
		Outcome<Job> resumed = await _pipeline.ResumeAsync(42, "go on", TestContext.Current.CancellationToken);
		Job saved = _jobs.For(42).ReadJob().Value!;
		bool questionLeft = File.Exists(QuestionPath(42));
		int gitHubCalls = _issues.ReceivedCalls().Count();
		Outcome<Job> moved = await _pipeline.MoveAsync(42, next, "on it goes", TestContext.Current.CancellationToken);

		// Assert
		resumed.ErrorCode.Should().BeNull();
		foreach (Job job in new[] { resumed.Value!, saved })
		{
			job.Should().BeEquivalentTo(new { Stage = stage, Round = 0, IsStopped = false });
			job.History.Should().BeEmpty();
			job.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 0, FixedTime.Noon, "go on")]);
		}

		questionLeft.Should().BeFalse();
		gitHubCalls.Should().Be(0);
		moved.ErrorCode.Should().BeNull();
		moved.Value!.Stage.Should().Be(next);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task MoveAsync_StoppedWhileItWaitsOnGitHub_IsRefusedAndKeepsTheMark(bool gitHubRefusesThePutBack)
	{
		// Arrange: a second Pipeline saves the stop during the move's label call
		Save(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		_issues.RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>()).Returns(async _ =>
		{
			await StopAsync(resume: false);
			return Outcome<bool>.Ok(true);
		});
		if (gitHubRefusesThePutBack)
		{
			_issues.AddLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "merge it when green", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.ErrorCode.Should().Be("Job.Stopped");
		moved.Value.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Should().BeEquivalentTo(new { Stage = JobStage.Escalated, IsStopped = true });
		saved.History.Should().BeEmpty();
		saved.GoAhead.Should().BeNull();
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.Received(1).AddLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>());
		if (gitHubRefusesThePutBack)
		{
			_pipeline.CommentWarning.Should().Contain("GitHub.Failed: HTTP 502");
		}
		else
		{
			_pipeline.CommentWarning.Should().BeNull();
		}
	}

	[Theory]
	[InlineData(JobStage.Escalated, JobStage.Approve, "workshop:needs-human")]
	[InlineData(JobStage.NeedsInfo, JobStage.Intake, "workshop:needs-info")]
	public async Task MoveAsync_StoppedAndResumedWhileItWaitsOnGitHub_IsRefused(JobStage from, JobStage to, string label)
	{
		// Arrange: a second Pipeline saves the stop and the resume during the move's label call
		JobEvent[] history = [new(JobStage.Intake, from, FixedTime.Noon.AddHours(-1), "how it got here")];
		Save(new Job(42, "Add User search", from, 1, history));
		_issues.RemoveLabelAsync(42, label, Arg.Any<CancellationToken>()).Returns(async _ =>
		{
			await StopAsync(resume: true);
			return Outcome<bool>.Ok(true);
		});

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, to, "on it goes", TestContext.Current.CancellationToken,
			goAhead: to == JobStage.Approve ? GoAheadHead : null);

		// Assert
		moved.ErrorCode.Should().Be("Job.Stopped");
		moved.Value.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Should().BeEquivalentTo(new { Stage = from, IsStopped = false });
		saved.History.Should().BeEquivalentTo(history);
		saved.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 1, FixedTime.Noon, "go on")]);
		saved.GoAhead.Should().BeNull();
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.Received(1).AddLabelAsync(42, label, Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("move to escalated")]
	[InlineData("sync")]
	[InlineData("merge")]
	[InlineData("pr")]
	public async Task Save_StoppedWhileACommandWaitsOnGitHub_KeepsTheStop(string command)
	{
		// Arrange: a second Pipeline saves the stop during the command's own call to GitHub
		IWorktreeBranch branches = Substitute.For<IWorktreeBranch>();
		Pipeline pipeline = new(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), branches: branches);
		Func<Task<string?>> run;
		switch (command)
		{
			case "move to escalated":
				Waiting(JobStage.Build);
				_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
					.Returns(_ => StoppedMeanwhileAsync(Outcome<bool>.Ok(true)));
				run = async () =>
					(await pipeline.MoveAsync(42, JobStage.Escalated, "needs a person", TestContext.Current.CancellationToken))
					.ErrorCode;
				break;
			case "sync":
				Waiting(JobStage.Escalated);
				_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(
					Outcome<IReadOnlyList<MergedPull>>.Ok(
						[new MergedPull(7, "feature/42-add-search", FixedTime.Noon, InThisRepository: true)]));
				_issues.RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>())
					.Returns(_ => StoppedMeanwhileAsync(Outcome<bool>.Ok(true)));
				run = async () => (await pipeline.SyncAsync(TestContext.Current.CancellationToken)).ErrorCode;
				break;
			case "merge":
				Waiting(JobStage.Approve);
				OpenPulls(new PullRequest(7, "feature/42-add-search", "abc123", false, InThisRepository: true));
				Checks("success");
				GatePassed();
				_pulls.SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
					.Returns(_ => StoppedMeanwhileAsync(Outcome<bool>.Ok(true)));
				run = async () => (await pipeline.MergeAsync(42, MergeHead, TestContext.Current.CancellationToken)).ErrorCode;
				break;
			default:
				Waiting(JobStage.Gate);
				branches.ReadAsync(_jobs.For(42).Worktree, Arg.Any<CancellationToken>())
					.Returns(Outcome<string>.Ok("feature/42-add-search"));
				_pulls.ListForBranchAsync("feature/42-add-search", Arg.Any<CancellationToken>())
					.Returns(Outcome<IReadOnlyList<BranchPull>>.Ok([]));
				_pulls.CreateDraftAsync("feature/42-add-search", "feat(a): B", "body", Arg.Any<CancellationToken>())
					.Returns(_ => StoppedMeanwhileAsync(Outcome<int>.Ok(7)));
				_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(0));
				run = async () =>
					(await pipeline.OpenPullRequestAsync(42, "feat(a): B", "body", TestContext.Current.CancellationToken))
					.ErrorCode;
				break;
		}

		// Act
		string? errorCode = await run();

		// Assert
		errorCode.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 1)]);
		saved.Should().BeEquivalentTo(command switch
		{
			"move to escalated" => new { Stage = JobStage.Escalated, PullRequest = (int?)null, IsStopped = true },
			"pr" => new { Stage = JobStage.Gate, PullRequest = (int?)7, IsStopped = true },
			_ => new { Stage = JobStage.Merged, PullRequest = (int?)null, IsStopped = false },
		});
	}

	[Fact]
	public async Task MoveAsync_StopSavedWhileItWaitsForTheLock_IsRefusedAndFilesNothing()
	{
		// Arrange: another job.cs holds the lock, saves a stop and lets go while the move waits
		Job reviewed = new(42, "Add User search", JobStage.Review, 2, []);
		Save(reviewed);
		string folder = _jobs.For(42).Path;
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), """{ "verdict": "changes" }""",
			TestContext.Current.CancellationToken);
		await using FileStream held = HoldLock();
		List<TimeSpan> waits = [];
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: async (wait, _) =>
			{
				waits.Add(wait);
				Save(reviewed.Stop(FixedTime.Noon, "hold on").Value!);
				await held.DisposeAsync();
			});

		// Act
		Outcome<Job> moved = await pipeline.MoveAsync(
			42, JobStage.Build, "review findings", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.Stopped");
		waits.Should().Equal(TimeSpan.FromMilliseconds(100));
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Review, Round = 2, IsStopped = true });
		File.Exists(Path.Combine(folder, "review-code.json")).Should().BeTrue();
		Directory.Exists(Path.Combine(folder, "rounds")).Should().BeFalse();
	}

	// A stop isn't the only thing another command can save meanwhile: a job escalated, dropped or moved is no longer
	// the one this merge was asked for.
	[Theory]
	[InlineData("escalated", JobStage.Escalated)]
	[InlineData("dropped", JobStage.Rejected)]
	[InlineData("moved to Build", JobStage.Build)]
	[InlineData("moved away and back", JobStage.Approve)]
	public async Task MergeAsync_JobMovedWhileItReadsTheChecks_MergesNothing(string how, JobStage now)
	{
		// Arrange: another job.cs run saves the job, with no stop, while the merge reads the check runs
		Waiting(JobStage.Approve);
		OpenPulls(new PullRequest(7, "feature/42-add-search", MergeHead, false, InThisRepository: true));
		Checks("success");
		GatePassed();
		byte[] savedMeanwhile = [];
		_pulls.ListCheckRunsAsync(MergeHead, Arg.Any<CancellationToken>()).Returns(_ =>
		{
			savedMeanwhile = MovedMeanwhile(how);
			return Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]);
		});

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, MergeHead, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Job.MovedMeanwhile");
		merged.Value.Should().BeNull();
		savedMeanwhile.Should().NotBeEmpty();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(now);
		saved.Stops.Should().BeNull();
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(savedMeanwhile);
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MoveAsync_ToApproveWhileTheJobIsDropped_KeepsTheDrop()
	{
		// Arrange: the person drops the escalated job during the label calls of the go-ahead's move
		Save(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		_issues.RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>()).Returns(_ =>
		{
			MovedMeanwhile("dropped");
			return Outcome<bool>.Ok(true);
		});

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "merge it when green", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.ErrorCode.Should().Be("Job.MovedMeanwhile");
		moved.Value.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Rejected);
		saved.History.Should().ContainSingle().Which.Should().BeEquivalentTo(
			new { From = JobStage.Escalated, To = JobStage.Rejected, Note = "replaced by #50" });
		saved.GoAhead.Should().BeNull();
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(JobStage.Review, JobStage.Approve, "escalated", JobStage.Escalated)]
	[InlineData(JobStage.Review, JobStage.Build, "dropped", JobStage.Rejected)]
	[InlineData(JobStage.Build, JobStage.Gate, "moved away and back", JobStage.Build)]
	public async Task MoveAsync_JobMovedWhileItWaitsForTheLock_IsRefusedAndFilesNothing(
		JobStage from, JobStage to, string how, JobStage now)
	{
		// Arrange: another job.cs holds the lock, saves its own move of the job, with no stop, and lets go
		Save(new Job(42, "Add User search", from, 2, []));
		string folder = _jobs.For(42).Path;
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), """{ "verdict": "changes" }""",
			TestContext.Current.CancellationToken);
		await using FileStream held = HoldLock();
		byte[] savedMeanwhile = [];
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: async (_, _) =>
			{
				savedMeanwhile = MovedMeanwhile(how);
				await held.DisposeAsync();
			});

		// Act
		Outcome<Job> moved = await pipeline.MoveAsync(42, to, "on it goes", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("Job.MovedMeanwhile");
		moved.Value.Should().BeNull();
		savedMeanwhile.Should().NotBeEmpty();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Should().BeEquivalentTo(new { Stage = now, Round = 2, IsStopped = false });
		saved.Stops.Should().BeNull();
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(savedMeanwhile);
		File.Exists(Path.Combine(folder, "review-code.json")).Should().BeTrue();
		Directory.Exists(Path.Combine(folder, "rounds")).Should().BeFalse();
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	// Two reads of an unchanged job.json give two lists of protected files, which are equal only by their content.
	[Theory]
	[InlineData("merge")]
	[InlineData("move")]
	public async Task MergeOrMoveAsync_UnchangedJobWithListedProtectedFiles_IsSaved(string command)
	{
		// Arrange
		JobEvent toSpec = new(
			JobStage.Intake, JobStage.Spec, FixedTime.Noon.AddHours(-1), "accepted",
			ProtectedFiles: [".github/workflows/ci.yml", "global.json"]);
		Save(new Job(42, "Pin the CI image", command == "merge" ? JobStage.Approve : JobStage.Review, 1, [toSpec]));
		OpenPulls(new PullRequest(7, "feature/42-pin-the-ci-image", MergeHead, false, InThisRepository: true));
		Checks("success");
		GatePassed();

		// Act
		string? errorCode = command == "merge"
			? (await _pipeline.MergeAsync(42, MergeHead, TestContext.Current.CancellationToken)).ErrorCode
			: (await _pipeline.MoveAsync(42, JobStage.Approve, "reviews passed", TestContext.Current.CancellationToken))
			.ErrorCode;

		// Assert
		errorCode.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(command == "merge" ? JobStage.Merged : JobStage.Approve);
		saved.History.Should().HaveCount(2);
		saved.History[0].ProtectedFiles.Should().Equal(".github/workflows/ci.yml", "global.json");
	}

	[Theory]
	[InlineData("dropped")]
	[InlineData("moved to Build")]
	public async Task MoveAsync_RefusedForAMoveMeanwhile_LeavesTheIssueTheLabelOfItsStageNow(string how)
	{
		// Arrange: another job.cs run moves the escalated job during the label calls of the go-ahead's move
		Save(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		_issues.RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>()).Returns(_ =>
		{
			MovedMeanwhile(how);
			return Outcome<bool>.Ok(true);
		});

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Approve, "merge it when green", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert: the move put workshop:in-progress on before its save was refused
		moved.ErrorCode.Should().Be("Job.MovedMeanwhile");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(how == "dropped" ? JobStage.Rejected : JobStage.Build);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>());
		await _issues.Received(1).AddLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.Received(how == "dropped" ? 1 : 0)
			.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.DidNotReceive().AddLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>());
		_pipeline.CommentWarning.Should().BeNull();
	}

	// A move to Escalated or Rejected is a person's or the orchestrator's last word on a job, so it's saved whatever
	// another command made of the job meanwhile, as it is over a stop.
	[Theory]
	[InlineData(JobStage.Review, JobStage.Escalated, "moved to Approve")]
	[InlineData(JobStage.Escalated, JobStage.Rejected, "moved to Build")]
	public async Task MoveAsync_ToEscalatedOrRejectedOverAJobMovedMeanwhile_IsSaved(
		JobStage from, JobStage to, string how)
	{
		// Arrange: another job.cs holds the lock, saves its own move of the job, with no stop, and lets go
		Save(new Job(42, "Add User search", from, 2, []));
		await using FileStream held = HoldLock();
		byte[] savedMeanwhile = [];
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: async (_, _) =>
			{
				savedMeanwhile = MovedMeanwhile(how);
				await held.DisposeAsync();
			});

		// Act
		Outcome<Job> moved = await pipeline.MoveAsync(42, to, "the last word", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().BeNull(moved.Message);
		savedMeanwhile.Should().NotBeEmpty();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(to);
		saved.Stops.Should().BeNull();
		saved.History[^1].Should().BeEquivalentTo(new { From = from, To = to, Note = "the last word" });
	}

	// The stop is the person's own word, so it's the answer though the job was moved too.
	[Theory]
	[InlineData("merge", "stopped and dropped")]
	[InlineData("merge", "stopped, resumed and moved to Build")]
	[InlineData("move", "stopped and dropped")]
	[InlineData("move", "stopped, resumed and moved to Build")]
	public async Task MergeOrMoveAsync_JobStoppedAndMovedMeanwhile_IsRefusedAsStopped(string command, string how)
	{
		// Arrange: other job.cs runs stop the job and then move it, while the merge reads the check runs or the move
		// waits for the lock
		Waiting(command == "merge" ? JobStage.Approve : JobStage.Review);
		OpenPulls(new PullRequest(7, "feature/42-add-search", MergeHead, false, InThisRepository: true));
		Checks("success");
		GatePassed();
		byte[] savedMeanwhile = [];
		_pulls.ListCheckRunsAsync(MergeHead, Arg.Any<CancellationToken>()).Returns(_ =>
		{
			savedMeanwhile = StoppedAndMovedMeanwhile(how);
			return Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]);
		});
		await using FileStream held = HoldLock();
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: async (_, _) =>
			{
				savedMeanwhile = StoppedAndMovedMeanwhile(how);
				await held.DisposeAsync();
			});

		// Act
		string? errorCode = command == "merge"
			? (await pipeline.MergeAsync(42, MergeHead, TestContext.Current.CancellationToken)).ErrorCode
			: (await pipeline.MoveAsync(42, JobStage.Approve, "reviews passed", TestContext.Current.CancellationToken))
			.ErrorCode;

		// Assert
		errorCode.Should().Be("Job.Stopped");
		savedMeanwhile.Should().NotBeEmpty();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(how == "stopped and dropped" ? JobStage.Rejected : JobStage.Build);
		saved.Stops.Should().ContainSingle();
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(savedMeanwhile);
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task StopAsync_LockNeverFreed_IsRefusedAsBusy()
	{
		// Arrange
		Waiting(JobStage.Build);
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		await using FileStream held = HoldLock();
		List<TimeSpan> waits = [];
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: (wait, _) =>
			{
				waits.Add(wait);
				return Task.CompletedTask;
			});

		// Act
		Outcome<Job> stopped = await pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken);

		// Assert
		stopped.ErrorCode.Should().Be("Job.Busy");
		stopped.Value.Should().BeNull();
		waits.Should().HaveCount(100).And.OnlyContain(wait => wait == TimeSpan.FromMilliseconds(100));
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(before);
	}

	[Theory]
	[InlineData("stop", "no job")]
	[InlineData("resume", "no job")]
	[InlineData("stop", "an unreadable job.json")]
	[InlineData("resume", "an unreadable job.json")]
	[InlineData("stop", "a job.json that turns unreadable while it waits for the lock")]
	[InlineData("resume", "a job.json that turns unreadable while it waits for the lock")]
	public async Task StopOrResume_JobMissingOrUnreadable_IsRefusedAndWritesNothing(string command, string scenario)
	{
		// Arrange
		string folder = _jobs.For(42).Path;
		List<TimeSpan> waits = [];
		bool turnsUnreadable = false;
		switch (scenario)
		{
			case "no job":
				break;
			case "an unreadable job.json":
				Directory.CreateDirectory(folder);
				await File.WriteAllTextAsync(JobPath(42), "not a job", TestContext.Current.CancellationToken);
				break;
			default:
				Job job = new(42, "Add User search", JobStage.Build, 1, []);
				Save(command == "stop" ? job : job.Stop(FixedTime.Noon, "hold on").Value!);
				turnsUnreadable = true;
				break;
		}

		await using FileStream? held = turnsUnreadable ? HoldLock() : null;
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: async (wait, cancellationToken) =>
			{
				waits.Add(wait);
				await File.WriteAllTextAsync(JobPath(42), "not a job", cancellationToken);
				if (held is not null)
				{
					await held.DisposeAsync();
				}
			});

		// Act
		Outcome<Job> outcome = command == "stop"
			? await pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken)
			: await pipeline.ResumeAsync(42, "go on", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		if (scenario == "no job")
		{
			outcome.ErrorCode.Should().Be("Job.NotFound");
			waits.Should().BeEmpty();
			Directory.Exists(folder).Should().BeFalse();
			return;
		}

		outcome.ErrorCode.Should().Be("JobFile.Unreadable");
		(await File.ReadAllTextAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Be("not a job");
		if (scenario == "an unreadable job.json")
		{
			waits.Should().BeEmpty();
			File.Exists(Path.Combine(folder, "job.lock")).Should().BeFalse();
		}
		else
		{
			waits.Should().ContainSingle();
		}
	}

	[Theory]
	[InlineData("Job.Busy")]
	[InlineData("JobFile.Unreadable")]
	[InlineData("Job.LockDenied")]
	public async Task MoveAsync_SaveCantBeMade_IsRefusedAndPutsTheLabelBack(string code)
	{
		// Arrange: the lock never frees or can't be opened for lack of permission, or job.json turns unreadable during
		// the move's label call
		Save(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		byte[] asked = Ask(42);
		byte[] atTheSave = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		Assert.SkipWhen(code == "Job.LockDenied" && !DenyLock(), LockStaysOpen);
		await using FileStream? held = code == "Job.Busy" ? HoldLock() : null;
		if (code == "JobFile.Unreadable")
		{
			atTheSave = Encoding.UTF8.GetBytes("not a job");
			_issues.RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>()).Returns(_ =>
			{
				File.WriteAllBytes(JobPath(42), atTheSave);
				return Outcome<bool>.Ok(true);
			});
		}

		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), delay: (_, _) => Task.CompletedTask);

		// Act
		Outcome<Job> moved = await pipeline.MoveAsync(
			42, JobStage.Approve, "merge it when green", TestContext.Current.CancellationToken, goAhead: GoAheadHead);
		byte[] after = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be(code);
		moved.Value.Should().BeNull();
		after.Should().Equal(atTheSave);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.Received(1).AddLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>());
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(asked);
	}

	[Theory]
	[InlineData("sync")]
	[InlineData("pr")]
	public async Task SyncOrPullRequest_LockNeverFreed_LeavesTheJobUnwritten(string command)
	{
		// Arrange
		IWorktreeBranch branches = Substitute.For<IWorktreeBranch>();
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), branches: branches,
			delay: (_, _) => Task.CompletedTask);
		Waiting(command == "sync" ? JobStage.Escalated : JobStage.Gate);
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<MergedPull>>.Ok(
				[new MergedPull(7, "feature/42-add-search", FixedTime.Noon, InThisRepository: true)]));
		branches.ReadAsync(_jobs.For(42).Worktree, Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("feature/42-add-search"));
		_pulls.ListForBranchAsync("feature/42-add-search", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<BranchPull>>.Ok([]));
		_pulls.CreateDraftAsync("feature/42-add-search", "feat(a): B", "body", Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(3));
		_pulls.SetMilestoneAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		await using FileStream held = HoldLock();

		// Act
		SyncResult? synced = null;
		Outcome<OpenedPull>? opened = null;
		if (command == "sync")
		{
			synced = await pipeline.SyncAsync(TestContext.Current.CancellationToken);
		}
		else
		{
			opened = await pipeline.OpenPullRequestAsync(42, "feat(a): B", "body", TestContext.Current.CancellationToken);
		}

		byte[] whileHeld = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		await held.DisposeAsync();
		SyncResult? syncedAgain =
			command == "sync" ? await pipeline.SyncAsync(TestContext.Current.CancellationToken) : null;

		// Assert
		whileHeld.Should().Equal(before);
		if (command == "sync")
		{
			synced!.ErrorCode.Should().Be("Job.Busy");
			synced.Ended.Should().BeEmpty();
			syncedAgain!.ErrorCode.Should().BeNull();
			syncedAgain.Ended.Should().ContainSingle().Which.PullRequest.Should().Be(7);
			_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		}
		else
		{
			opened!.Value.Should().Be(new OpenedPull(7, Created: true));
			await _pulls.Received(1).SetMilestoneAsync(7, 3, Arg.Any<CancellationToken>());
			_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Gate, PullRequest = (int?)null });
		}
	}

	// The last row's repository folder has a line break and a terminal escape in its name, which the message shows as
	// spaces.
	[Theory]
	[InlineData(true, "repository", "repository")]
	[InlineData(false, "repository", "repository")]
	[InlineData(false, "a\nb\u001bc", "a b c")]
	public async Task StopAsync_LinkAtTheLocksName_IsRefusedAtOnceAndLeavesItsTarget(
		bool targetExists, string repository, string shown)
	{
		// Arrange
		JobFolder job = new JobFolders(Path.Combine(_folder.Path, repository)).For(42);
		job.WriteJob(new Job(42, "Add User search", JobStage.Build, 1, []));
		string saved = Path.Combine(job.Path, "job.json");
		byte[] before = await File.ReadAllBytesAsync(saved, TestContext.Current.CancellationToken);
		PlantedLink link = new(
			Path.Combine(job.Path, "job.lock"), Path.Combine(_folder.Path, "other.txt"), targetExists);
		List<TimeSpan> waits = [];
		Pipeline pipeline = new(
			new JobFolders(Path.Combine(_folder.Path, repository)), s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: (wait, _) =>
			{
				waits.Add(wait);
				return Task.CompletedTask;
			});

		// Act
		Outcome<Job> outcome = await pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Job.LockDenied");
		outcome.Message.Should().Contain($"{_folder.Path}/{shown}/factory/jobs/42/job.lock is a link");
		outcome.Message.Should().NotContainAny("permission", "\n", "\u001b");
		waits.Should().BeEmpty();
		(await File.ReadAllBytesAsync(saved, TestContext.Current.CancellationToken)).Should().Equal(before);
		link.ShouldBeLeftWithItsTarget();
	}

	[Theory]
	[InlineData("stop")]
	[InlineData("resume")]
	public async Task StopOrResume_LockDenied_IsRefusedAtOnceAndWritesNothing(string command)
	{
		// Arrange
		Waiting(JobStage.Build);
		if (command == "resume")
		{
			await StopAsync(resume: false);
		}

		byte[] asked = Ask(42);
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		Assert.SkipUnless(DenyLock(), LockStaysOpen);
		List<TimeSpan> waits = [];
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: (wait, _) =>
			{
				waits.Add(wait);
				return Task.CompletedTask;
			});

		// Act
		Outcome<Job> outcome = command == "stop"
			? await pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken)
			: await pipeline.ResumeAsync(42, "go on", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Job.LockDenied");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Contain("job.lock");
		waits.Should().BeEmpty();
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(before);
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(asked);
	}

	[Theory]
	[InlineData("sync")]
	[InlineData("pr")]
	public async Task SyncOrPullRequest_LockDenied_LeavesTheJobUnwritten(string command)
	{
		// Arrange
		IWorktreeBranch branches = Substitute.For<IWorktreeBranch>();
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), branches: branches,
			delay: (_, _) => Task.CompletedTask);
		Waiting(command == "sync" ? JobStage.Escalated : JobStage.Gate);
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<MergedPull>>.Ok(
				[new MergedPull(7, "feature/42-add-search", FixedTime.Noon, InThisRepository: true)]));
		branches.ReadAsync(_jobs.For(42).Worktree, Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("feature/42-add-search"));
		_pulls.ListForBranchAsync("feature/42-add-search", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<BranchPull>>.Ok([]));
		_pulls.CreateDraftAsync("feature/42-add-search", "feat(a): B", "body", Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(3));
		_pulls.SetMilestoneAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		Assert.SkipUnless(DenyLock(), LockStaysOpen);

		// Act
		SyncResult? synced = null;
		Outcome<OpenedPull>? opened = null;
		if (command == "sync")
		{
			synced = await pipeline.SyncAsync(TestContext.Current.CancellationToken);
		}
		else
		{
			opened = await pipeline.OpenPullRequestAsync(42, "feat(a): B", "body", TestContext.Current.CancellationToken);
		}

		byte[] whileDenied = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		AllowLock();
		SyncResult? syncedAgain =
			command == "sync" ? await pipeline.SyncAsync(TestContext.Current.CancellationToken) : null;

		// Assert
		whileDenied.Should().Equal(before);
		if (command == "sync")
		{
			synced!.ErrorCode.Should().Be("Job.LockDenied");
			synced.Ended.Should().BeEmpty();
			syncedAgain!.ErrorCode.Should().BeNull();
			syncedAgain.Ended.Should().ContainSingle().Which.PullRequest.Should().Be(7);
			_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		}
		else
		{
			opened!.Value.Should().Be(new OpenedPull(7, Created: true));
			await _pulls.Received(1).SetMilestoneAsync(7, 3, Arg.Any<CancellationToken>());
			_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Gate, PullRequest = (int?)null });
		}
	}

	[Theory]
	[InlineData(JobStage.NeedsInfo)]
	[InlineData(JobStage.Build)]
	public async Task MoveAsync_RejectedWhileStopped_SavesItAsRejected(JobStage stage)
	{
		// Arrange: neither Stage can move to Rejected unless the job is stopped
		JobEvent arrived = new(JobStage.Intake, stage, FixedTime.Noon.AddHours(-1), "how it got here");
		Save(new Job(42, "Add User search", stage, 1, [arrived]));
		await _pipeline.StopAsync(42, "hold on", TestContext.Current.CancellationToken);
		_issues.ClearReceivedCalls();

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(
			42, JobStage.Rejected, "not needed any more", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Rejected);
		saved.History.Should().HaveCount(2);
		saved.History[^1].Should().BeEquivalentTo(
			new { From = stage, To = JobStage.Rejected, Note = "not needed any more" });
		saved.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 1)]);
		await _issues.Received(1).CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("a blank note", "Job.NoteRequired")]
	[InlineData("a job that isn't stopped", "Job.NotStopped")]
	[InlineData("a job.lock that never frees", "Job.Busy")]
	public async Task ResumeAsync_Refused_KeepsTheJobsQuestion(string scenario, string code)
	{
		// Arrange
		Waiting(JobStage.Build);
		if (scenario != "a job that isn't stopped")
		{
			await StopAsync(resume: false);
		}

		byte[] asked = Ask(42);
		byte[] before = await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken);
		await using FileStream? held = scenario == "a job.lock that never frees" ? HoldLock() : null;
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), delay: (_, _) => Task.CompletedTask);

		// Act
		Outcome<Job> resumed = await pipeline.ResumeAsync(
			42, scenario == "a blank note" ? "  " : "go on", TestContext.Current.CancellationToken);

		// Assert
		resumed.ErrorCode.Should().Be(code);
		resumed.Value.Should().BeNull();
		(await File.ReadAllBytesAsync(QuestionPath(42), TestContext.Current.CancellationToken)).Should().Equal(asked);
		(await File.ReadAllBytesAsync(JobPath(42), TestContext.Current.CancellationToken)).Should().Equal(before);
	}

	[Theory]
	[InlineData("factory")]
	[InlineData("factory/jobs")]
	[InlineData("factory/jobs/42")]
	public async Task StopAsync_LinkedJobFolder_IsRefusedAtOnceAndMakesNoLock(string linked)
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Build, 1, []));
		string folder = LinkTheFolder(linked);
		string[] before = LinkedFolder.Contents(_folder.Path);
		List<TimeSpan> waits = [];

		// Act
		Outcome<Job> outcome = await CountingWaits(waits)
			.StopAsync(42, "hold on", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unwritable");
		outcome.Message.Should().Contain($"{folder} is a link");
		waits.Should().BeEmpty();
		LinkedFolder.Contents(_folder.Path).Should().Equal(before);
	}

	// Only the move from Escalated changes the issue's labels, before the save that's refused.
	[Theory]
	[InlineData(JobStage.Review, "rounds")]
	[InlineData(JobStage.Review, "rounds/1")]
	[InlineData(JobStage.Escalated, "rounds")]
	public async Task MoveAsync_LinkedRoundsFolder_IsRefusedAndMovesNoReview(JobStage from, string linked)
	{
		// Arrange
		Save(new Job(42, "Add User search", from, 1, []));
		await WriteReviewAsync("code", "the code review");
		await WriteReviewAsync("security", "the security review");
		await File.WriteAllTextAsync(
			Path.Combine(_jobs.For(42).Path, "approval.json"), "the approval", TestContext.Current.CancellationToken);
		string folder = LinkTheFolder($"factory/jobs/42/{linked}");
		string[] before = LinkedFolder.Contents(_folder.Path);
		List<TimeSpan> waits = [];

		// Act
		Outcome<Job> moved = await CountingWaits(waits).MoveAsync(
			42, JobStage.Build, "review findings", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("JobFile.Unwritable");
		moved.Message.Should().Contain($"{folder} is a link");
		waits.Should().BeEmpty();
		LinkedFolder.Contents(_folder.Path).Where(entry => !entry.StartsWith(LockEntry, StringComparison.Ordinal))
			.Should().Equal(before);
		int changes = from == JobStage.Escalated ? 1 : 0;
		await _issues.Received(changes).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _issues.Received(changes).AddLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(2 * changes)
			.AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.ReceivedWithAnyArgs(2 * changes)
			.RemoveLabelAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("new", "factory", true)]
	[InlineData("new", "factory/jobs", true)]
	[InlineData("new", "factory/jobs/42", true)]
	[InlineData("new", "factory/jobs/42", false)]
	[InlineData("next", "factory", true)]
	[InlineData("next", "factory/jobs", true)]
	[InlineData("next", "factory/jobs/42", true)]
	[InlineData("next", "factory/jobs/42", false)]
	public async Task StartAsync_LinkedJobFolder_IsRefusedBeforeGitHubChanges(
		string command, string linked, bool targetExists)
	{
		// Arrange
		string folder = LinkTheFolder(linked, targetExists);
		string[] before = LinkedFolder.Contents(_folder.Path);

		// Act
		Outcome<Job> outcome = await StartOrMoveAsync(command);

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unwritable");
		outcome.Message.Should().Contain($"{folder} is a link");
		LinkedFolder.Contents(_folder.Path).Should().Equal(before);
		await _issues.DidNotReceiveWithAnyArgs().AddLabelAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.DidNotReceiveWithAnyArgs()
			.RemoveLabelAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	/// Each save of an answer, a set of research questions or a question, and a folder above its file that is a link.
	public static TheoryData<string, string> LinkedSaves
	{
		get
		{
			TheoryData<string, string> rows = [];
			foreach (string save in (string[])["SaveAnswer", "SaveAnswerAsync", "SaveResearch", "SaveQuestion"])
			{
				rows.Add(save, "factory");
				rows.Add(save, "factory/jobs");
				rows.Add(save, "factory/jobs/42");
			}

			return rows;
		}
	}

	// The review holds a lesson, which SaveAnswerAsync adds to the list every job shares.
	[Theory]
	[MemberData(nameof(LinkedSaves))]
	public async Task Save_LinkedJobFolder_FailsWithUnwritableAndChangesNothing(string save, string linked)
	{
		// Arrange
		DependOnFluentAssertions();
		Save(new Job(42, "Add User search", JobStage.Review, 1, []));
		foreach (string name in (string[])["review-code.json", "research-questions.json", "question.json"])
		{
			await File.WriteAllTextAsync(
				Path.Combine(_jobs.For(42).Path, name), "the earlier text", TestContext.Current.CancellationToken);
		}

		string folder = LinkTheFolder(linked);
		string[] before = LinkedFolder.Contents(_folder.Path);
		const string Review = """
			{ "issue": 42, "reviewer": "code", "verdict": "pass",
			  "findings": [ { "severity": "advisory", "problem": "x", "lesson": "Assert the exact value" } ] }
			""";
		const string Questions = """
			{ "questions": [ { "package": "FluentAssertions", "version": "8.11.0", "question": "Does it compare order?" } ] }
			""";
		const string Question =
			"""{ "question": "Merge it now?", "options": [ { "label": "Go ahead", "say": "go ahead" } ], "suggested": 0 }""";

		// Act
		Outcome<string> outcome = save switch
		{
			"SaveAnswer" => _pipeline.SaveAnswer(42, "code", Review),
			"SaveAnswerAsync" =>
				await _pipeline.SaveAnswerAsync(42, "code", Review, TestContext.Current.CancellationToken),
			"SaveResearch" => _pipeline.SaveResearch(42, Questions),
			_ => _pipeline.SaveQuestion(42, Question),
		};

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unwritable");
		outcome.Message.Should().Contain($"{folder} is a link");
		LinkedFolder.Contents(_folder.Path).Should().Equal(before);
		_pipeline.LessonsWarning.Should().BeNull();
	}

	// Puts a link to a folder elsewhere, which gets what the folder held, in this one's place, and gives its path.
	private string LinkTheFolder(string linked, bool targetExists = true)
	{
		string folder = Path.Combine(_folder.Path, linked);
		_ = new LinkedFolder(folder, Path.Combine(_folder.Path, "elsewhere"), targetExists);
		return folder;
	}

	private Pipeline CountingWaits(List<TimeSpan> waits)
	{
		return new Pipeline(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon),
			delay: (wait, _) =>
			{
				waits.Add(wait);
				return Task.CompletedTask;
			});
	}

	// How LinkedFolder.Contents starts the entry of the lock a save in a real job folder leaves behind.
	private string LockEntry => Path.Combine(_jobs.For(42).Path, "job.lock:");

	// Stops job 42 through a second Pipeline, as another job.cs run would, and resumes it when asked.
	private async Task StopAsync(bool resume)
	{
		Pipeline other = new(
			_jobs, s_config, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		(await other.StopAsync(42, "hold on", TestContext.Current.CancellationToken)).ErrorCode.Should().BeNull();
		if (resume)
		{
			(await other.ResumeAsync(42, "go on", TestContext.Current.CancellationToken)).ErrorCode.Should().BeNull();
		}
	}

	// Answers a call to GitHub once a second Pipeline has stopped job 42, as a stop made during that call would.
	private async Task<Outcome<T>> StoppedMeanwhileAsync<T>(Outcome<T> answer)
	{
		await StopAsync(resume: false);
		return answer;
	}

	// Holds job 42's lock as another job.cs run would while it saves.
	private FileStream HoldLock()
	{
		return new FileStream(
			Path.Combine(_jobs.For(42).Path, "job.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
	}

	private const string LockStaysOpen =
		"Unix file modes keep job.lock from being opened, unless the user opens any file.";

	// Leaves job 42's lock where its user has no permission to open it; false when this user opens it all the same.
	private bool DenyLock()
	{
		string path = Path.Combine(_jobs.For(42).Path, "job.lock");
		File.WriteAllBytes(path, []);
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path, UnixFileMode.None);
		}

		try
		{
			using FileStream opened = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return true;
		}
	}

	// Gives job 42's lock back the permissions a save made it with.
	private void AllowLock()
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(
				Path.Combine(_jobs.For(42).Path, "job.lock"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
		}
	}

	private string JobPath(int issue)
	{
		return Path.Combine(_jobs.For(issue).Path, "job.json");
	}

	// Gives the repository the one dependency file the research questions are checked against.
	private void DependOnFluentAssertions()
	{
		File.WriteAllText(
			Path.Combine(_folder.Path, "Directory.Packages.props"),
			"""<Project><ItemGroup><PackageVersion Include="FluentAssertions" Version="8.11.0" /></ItemGroup></Project>""");
	}

	// Starts issue 42's job with `new` or `next`, or moves it from Intake to Spec.
	private async Task<Outcome<Job>> StartOrMoveAsync(string command)
	{
		switch (command)
		{
			case "new":
				return await _pipeline.StartAsync(42, "Add User search", TestContext.Current.CancellationToken);
			case "next":
				Queue(new QueuedIssue(42, "Add User search"));
				return await _pipeline.NextAsync(TestContext.Current.CancellationToken);
			default:
				Save(Job.Start(42, "Add User search"));
				return await _pipeline.MoveAsync(42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);
		}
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

	private void OpenPulls(params PullRequest[] open)
	{
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(open));
	}

	private void Blockers(int issue, params LinkedIssue[] blockers)
	{
		_issues.ListBlockersAsync(issue, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<LinkedIssue>>.Ok(blockers));
	}

	private void Blocking(int issue, params LinkedIssue[] blocked)
	{
		_issues.ListBlockingAsync(issue, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<LinkedIssue>>.Ok(blocked));
	}

	private void Save(Job job)
	{
		_jobs.For(job.Issue).WriteJob(job);
	}

	// A job at Intake whose intake.json lists a protected file.
	private void IntakeWithProtectedFiles(JobTrack track = JobTrack.Workshop)
	{
		Save(Job.Start(42, "Pin the CI image", track));
		File.WriteAllText(
			Path.Combine(_jobs.For(42).Path, "intake.json"),
			"""{ "kind": "change", "protectedFiles": [".github/workflows/ci.yml"] }""");
	}

	private void Author(Outcome<IssueAuthor> author)
	{
		_issues.ReadAuthorAsync(42, Arg.Any<CancellationToken>()).Returns(author);
	}

	// An escalated Workshop job whose Gate held its push on the protected file intake listed.
	private void HeldJob(JobTrack track = JobTrack.Workshop)
	{
		Job started = Job.Start(42, "Pin the CI image", track);
		JobEvent spec = new(
			JobStage.Intake, JobStage.Spec, FixedTime.Noon, null, ProtectedFiles: [".github/workflows/ci.yml"]);
		Save(started with { Stage = JobStage.Escalated, Round = 1, History = [.. started.History, spec] });
		JobFolder folder = _jobs.For(42);
		Directory.CreateDirectory(folder.Path);
		File.WriteAllText(
			Path.Combine(folder.Path, "intake.json"),
			"""{ "kind": "change", "protectedFiles": [".github/workflows/ci.yml"] }""");
		folder.WriteGate(
			new GateReport(42, GoAheadHead, true, FixedTime.Noon, [], [], [".github/workflows/ci.yml"], Held: true),
			"log",
			null);
	}

	// The held job's gate.json naming a main of its own, which no read of the protected changes may use.
	private void GateNamesItsOwnMain()
	{
		JobFolder folder = _jobs.For(42);
		folder.WriteGate(folder.ReadGate().Value! with { Main = GatesMain }, "log", null);
	}

	private void Patch(string head, string id)
	{
		_patch.ReadAsync(
				Arg.Any<string>(), Arg.Any<string>(), head, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok(id));
	}

	// A Pipeline whose origin check fails with that code, or one built without an origin check when there's none.
	private Pipeline WithOrigin(string? code)
	{
		IPullRequests pulls = Substitute.For<IPullRequests>();
		return code is null
			? new Pipeline(_jobs, s_config, _issues, pulls, new FixedTime(FixedTime.Noon), _patch)
			: new Pipeline(
				_jobs, s_config, _issues, pulls, new FixedTime(FixedTime.Noon), _patch,
				origin: new FixedOrigin(Outcome<OriginMain>.Fail(code, "not GitHub's main")));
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

	// Job 42, started an hour before noon and now waiting at the stage.
	private void Waiting(JobStage stage)
	{
		JobEvent toSpec = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon.AddHours(-1), null);
		Save(new Job(42, "Add User search", stage, 1, [toSpec]));
	}

	// The checks of the head every pull request here is at, each with the one conclusion.
	private void Checks(string conclusion)
	{
		_pulls.GetBranchHeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<string>.Ok("abc123"));
		_pulls.ListCheckRunsAsync("abc123", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", conclusion)]));
		_pulls.SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
	}

	// Job 42's gate.json as the merge gate left it: passed at the head its pull request is at.
	private void GatePassed()
	{
		_jobs.For(42).WriteGate(new GateReport(42, MergeHead, true, FixedTime.Noon, [], [], Merge: true), "log", null);
	}

	// Saves what another job.cs run made of job 42 meanwhile, with no stop: it escalated it, dropped it, sent it to
	// Build, or moved it away and back to the Stage it was at, so only its history differs. Gives job.json's bytes.
	private byte[] MovedMeanwhile(string how)
	{
		Job job = _jobs.For(42).ReadJob().Value!;
		DateTimeOffset at = FixedTime.Noon.AddMinutes(1);
		Job Move(Job from, JobStage to, string note, string? goAhead = null, bool tests = false)
		{
			Outcome<Job> moved = from.MoveTo(to, 3, at, note, goAhead: goAhead, tests: tests);
			moved.ErrorCode.Should().BeNull(moved.Message);
			return moved.Value!;
		}

		Job escalated = job.Stage == JobStage.Escalated ? job : Move(job, JobStage.Escalated, "needs a person");
		Save(how switch
		{
			"escalated" => escalated,
			"dropped" => Move(escalated, JobStage.Rejected, "replaced by #50"),
			"moved to Build" => Move(job, JobStage.Build, "back to the builder"),
			"moved to Approve" => Move(job, JobStage.Approve, "reviews passed"),
			_ when job.Stage == JobStage.Build => Move(
				Move(job, JobStage.Spec, "a case the spec doesn't name", tests: true), JobStage.Build, "spec fixed"),
			_ => Move(escalated, job.Stage, "go on", goAhead: GoAheadHead),
		});
		return File.ReadAllBytes(JobPath(42));
	}

	// Saves what other job.cs runs made of job 42 meanwhile: a stop, and then a drop with the stop never resumed, or
	// a resume and a move back to Build. Gives job.json's bytes.
	private byte[] StoppedAndMovedMeanwhile(string how)
	{
		Job stopped = _jobs.For(42).ReadJob().Value!.Stop(FixedTime.Noon, "hold on").Value!;
		Save(how == "stopped and dropped" ? stopped : stopped.Resume(FixedTime.Noon, "go on").Value!);
		return MovedMeanwhile(how == "stopped and dropped" ? "dropped" : "moved to Build");
	}

	[Theory]
	[InlineData(JobStage.Build, false)]
	[InlineData(JobStage.Rejected, false)]
	[InlineData(JobStage.Build, true)]
	public async Task MoveAsync_QuestionThatCantBeDeleted_FinishesTheMoveAndWarnsOnce(JobStage to, bool commentRefused)
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		string kept = QuestionAsAFolder(42);
		if (commentRefused)
		{
			_issues.CommentAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		// Act
		Outcome<Job> moved = await _pipeline.MoveAsync(42, to, "why", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(to);
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(to);
		await _issues.Received(1).CommentAsync(
			42, Arg.Is<string>(comment => comment.StartsWith($"Workshop: Escalated → {to}, ")), Arg.Any<CancellationToken>());
		await _issues.Received(to == JobStage.Rejected ? 1 : 0)
			.CloseAsync(42, "not_planned", Arg.Any<CancellationToken>());
		string[] warnings = _pipeline.CommentWarning!.Split(Environment.NewLine);
		warnings.Should().HaveCount(commentRefused ? 2 : 1);
		warnings[0].Should().StartWith($"Job 42 is at {to}, but its question.json wasn't deleted: ")
			.And.Contain(QuestionPath(42));
		warnings.Skip(1).Should().OnlyContain(
			line => line == $"Job 42 is at {to}, but its issue wasn't commented: GitHub.Failed: HTTP 502");
		(await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Should().Be("kept");
	}

	[Fact]
	public async Task ResumeAsync_QuestionThatCantBeDeleted_ResumesAndWarnsOnce()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Build, 1, []).Stop(FixedTime.Noon, "hold on").Value!);
		string kept = QuestionAsAFolder(42);

		// Act
		Outcome<Job> resumed = await _pipeline.ResumeAsync(42, "go on", TestContext.Current.CancellationToken);

		// Assert
		resumed.Value!.IsStopped.Should().BeFalse();
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, IsStopped = false });
		_pipeline.CommentWarning!.Split(Environment.NewLine).Should().ContainSingle()
			.Which.Should().StartWith("Job 42 is at Build, but its question.json wasn't deleted: ")
			.And.Contain(QuestionPath(42));
		(await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Should().Be("kept");
	}

	[Fact]
	public async Task CommentWarning_AfterAWarnedMoveThenAResume_IsCleared()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Spec, 0, []));
		_issues.CommentAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		await _pipeline.MoveAsync(42, JobStage.Build, "why", TestContext.Current.CancellationToken);
		string? afterTheMove = _pipeline.CommentWarning;
		Save(_jobs.For(42).ReadJob().Value!.Stop(FixedTime.Noon, "hold on").Value!);

		// Act
		Outcome<Job> resumed = await _pipeline.ResumeAsync(42, "go on", TestContext.Current.CancellationToken);

		// Assert
		afterTheMove.Should().Be("Job 42 is at Build, but its issue wasn't commented: GitHub.Failed: HTTP 502");
		resumed.ErrorCode.Should().BeNull();
		_pipeline.CommentWarning.Should().BeNull();
	}

	// The go-ahead's patch covers the files the job added beside the ones intake listed, in the order the Gate reads
	// them in, or the Gate would hold the very changes the person approved.
	[Theory]
	[InlineData("", "global.json", "global.json@1")]
	[InlineData(
		".github/workflows/ci.yml", "global.json,factory/notes.md",
		".github/workflows/ci.yml@1|global.json@1|factory/notes.md@1")]
	public async Task MoveAsync_GoAheadOnAHeldJobWithAddedFiles_RecordsThemInTheProtectedPatch(
		string listed, string added, string patch)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(listed);
		ArgumentNullException.ThrowIfNull(added);
		HeldJobWithAddedFiles(listed, added);
		PatchByFiles(GoAheadHead);

		// Act
		Outcome<Job> moved = await Adding().MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);

		// Assert
		moved.ErrorCode.Should().BeNull(moved.Message);
		_jobs.For(42).ReadJob().Value!.GoAhead!.ProtectedPatch.Should().Be(patch);
	}

	[Theory]
	[InlineData("unchanged", null)]
	[InlineData("changed", "Job.GoAheadLapsed")]
	[InlineData("missing from gate.json", "Job.GoAheadLapsed")]
	public async Task FindGoAhead_AddedFileChangedSinceTheGoAhead_IsRefusedAsLapsed(string since, string? code)
	{
		// Arrange
		HeldJobWithAddedFiles(".github/workflows/ci.yml", "global.json");
		PatchByFiles(GoAheadHead);
		await Adding().MoveAsync(
			42, JobStage.Approve, "go-ahead", TestContext.Current.CancellationToken, goAhead: GoAheadHead);
		PatchByFiles("HEAD", changedSince: since == "changed" ? "global.json" : null);
		if (since == "missing from gate.json")
		{
			JobFolder folder = _jobs.For(42);
			folder.WriteGate(folder.ReadGate().Value! with { AddedFiles = null }, "log", null);
		}

		// Act
		Outcome<JobEvent> found = await Adding().FindGoAheadAsync(42, TestContext.Current.CancellationToken);

		// Assert
		found.ErrorCode.Should().Be(code);
		(found.Value?.GoAhead).Should().Be(code is null ? GoAheadHead : null);
	}

	// Where a job may add protected files, whether its issue's author can write is asked though intake lists none. The
	// answer this move saves is only a record: the Gate asks again.
	[Theory]
	[InlineData(null, "admin")]
	[InlineData(null, "write")]
	[InlineData("""{ "kind": "change" }""", "admin")]
	[InlineData("""{ "kind": "change" }""", "write")]
	[InlineData("""{ "kind": "change", "protectedFiles": [] }""", "admin")]
	[InlineData("""{ "kind": "change", "protectedFiles": [] }""", "write")]
	[InlineData(TwoListedFiles, "admin")]
	[InlineData(TwoListedFiles, "write")]
	public async Task MoveAsync_ToSpecWhereJobsMayAddFiles_RecordsThatTheAuthorCanWrite(
		string? intake, string permission)
	{
		// Arrange
		AtIntake(intake);
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", permission)));

		// Act
		Outcome<Job> moved = await Adding().MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Spec);
		JobEvent saved = _jobs.For(42).ReadJob().Value!.History[^1];
		saved.AuthorCanWrite.Should().BeTrue();
		saved.ProtectedFiles.Should().BeEquivalentTo(
			intake == TwoListedFiles ? [".github/workflows/ci.yml", "global.json"] : (string[]?)null);
		(await SavedJobAsync()).Should().Contain("\"authorCanWrite\": true");
	}

	// Such a job may need no protected file at all, so it goes on, and the Gate refuses any it changes.
	[Theory]
	[InlineData("read")]
	[InlineData("triage")]
	[InlineData("none")]
	[InlineData(null)]
	public async Task MoveAsync_ToSpecWhereJobsMayAddFilesByAnAuthorWhoCantWrite_MovesItUnmarked(string? permission)
	{
		// Arrange
		AtIntake("""{ "kind": "change" }""");
		Author(AnswerOf(permission));

		// Act
		Outcome<Job> moved = await Adding().MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().BeNull(moved.Message);
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Spec);
		saved.History[^1].Should().BeEquivalentTo(
			new JobEvent(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted"));
		await _issues.Received(1).ReadAuthorAsync(42, Arg.Any<CancellationToken>());
	}

	// The Gate asks again before the job adds a file, and the person hears now that GitHub couldn't be asked. When the
	// comment on the issue fails too, both lines stay. An author who can't write is no failure, a move that isn't saved
	// leaves nothing to warn of, and a cancel is no failed call: it's thrown on, and nothing moves.
	[Theory]
	[InlineData(null, "answers",
		"Job 42 is at Spec, but its author's write access couldn't be read, so the Gate has to ask again before this job "
		+ "adds a protected file: GitHub.Failed: gh: Bad credentials (HTTP 401)")]
	[InlineData(null, "answers, and the comment fails",
		"Job 42 is at Spec, but its author's write access couldn't be read, so the Gate has to ask again before this job "
		+ "adds a protected file: GitHub.Failed: gh: Bad credentials (HTTP 401)\n"
		+ "Job 42 is at Spec, but its issue wasn't commented: GitHub.Failed: HTTP 502")]
	[InlineData("read", "answers", null)]
	[InlineData("write", "answers", null)]
	[InlineData(null, "answers after a person stopped the job", null)]
	[InlineData(null, "is cancelled", null)]
	public async Task MoveAsync_ToSpecWhereJobsMayAddFilesAndTheAuthorCantBeRead_WarnsOfIt(
		string? permission, string lookup, string? warning)
	{
		// Arrange
		AtIntake("""{ "kind": "change" }""");
		Author(AnswerOf(permission));
		Pipeline sut = Adding();
		bool stopped = lookup == "answers after a person stopped the job";
		if (lookup == "is cancelled")
		{
			_issues.ReadAuthorAsync(42, Arg.Any<CancellationToken>())
				.Returns(Task.FromException<Outcome<IssueAuthor>>(new OperationCanceledException()));
		}
		else if (stopped)
		{
			_issues.ReadAuthorAsync(42, Arg.Any<CancellationToken>()).Returns(_ =>
			{
				Job now = _jobs.For(42).ReadJob().Value!;
				_jobs.For(42).WriteJob(now.Stop(FixedTime.Noon, "hold on").Value!);
				return AnswerOf(permission);
			});
		}
		else if (lookup == "answers, and the comment fails")
		{
			_issues.CommentAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		// Act
		Task<Outcome<Job>> moving = sut.MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		if (lookup == "is cancelled")
		{
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => moving);
			_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Intake);
		}
		else
		{
			(await moving).ErrorCode.Should().Be(stopped ? "Job.Stopped" : null);
			_jobs.For(42).ReadJob().Value!.Stage.Should().Be(stopped ? JobStage.Intake : JobStage.Spec);
		}

		sut.CommentWarning.Should().Be(warning?.Replace("\n", Environment.NewLine, StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("read", "Job.UntrustedAuthor")]
	[InlineData("none", "Job.UntrustedAuthor")]
	[InlineData(null, "GitHub.Failed")]
	public async Task MoveAsync_ToSpecWithListedFilesWhereJobsMayAddFiles_StillRefusesAnAuthorWhoCantWrite(
		string? permission, string code)
	{
		// Arrange
		AtIntake(TwoListedFiles);
		Author(AnswerOf(permission));

		// Act
		Outcome<Job> moved = await Adding().MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be(code);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(Job.Start(42, "Pin the CI image"));
	}

	// Neither is a second intake, so what the latest intake's move learned of the author stands, whoever the author is by
	// now and whatever an earlier one learned.
	[Theory]
	[InlineData(true, true)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(false, false)]
	public async Task MoveAsync_SendBackToSpecWhereJobsMayAddFiles_KeepsTheAuthorsMark(bool tests, bool marked)
	{
		// Arrange
		JobEvent spec = new JobEvent(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted") with
		{
			AuthorCanWrite = marked,
		};
		JobEvent earlier = spec with { AuthorCanWrite = !marked };
		Save(new Job(42, "Pin the CI image", tests ? JobStage.Review : JobStage.Approve, 2, [earlier, spec]));
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", marked ? "read" : "admin")));

		// Act
		Outcome<Job> moved = await Adding().MoveAsync(
			42, JobStage.Spec, "a case", TestContext.Current.CancellationToken, tests: tests, widen: !tests);

		// Assert
		moved.ErrorCode.Should().BeNull(moved.Message);
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.History.Should().HaveCount(3);
		saved.History[^1].To.Should().Be(JobStage.Spec);
		saved.History[^1].AuthorCanWrite.Should().Be(marked);
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(JobTrack.Manual, true)]
	[InlineData(JobTrack.Workshop, false)]
	[InlineData(JobTrack.Workshop, null)]
	public async Task MoveAsync_ToSpecOfAManualJobOrWithJobsMayAddFilesOff_DoesntAskWhoOpenedTheIssue(
		JobTrack track, bool? mayAdd)
	{
		// Arrange
		AtIntake("""{ "kind": "change" }""", track);
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", "admin")));

		// Act
		Outcome<Job> moved = await Adding(mayAdd).MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.Value!.Stage.Should().Be(JobStage.Spec);
		await _issues.DidNotReceiveWithAnyArgs().ReadAuthorAsync(default, TestContext.Current.CancellationToken);
		(await SavedJobAsync()).Should().Contain("accepted").And.NotContainEquivalentOf("authorCanWrite");
	}

	// Listed files have GitHub asked about the author whatever the setting. The mark is only for a repository whose jobs
	// may add files, so it's left out though the author can write.
	[Theory]
	[InlineData(false)]
	[InlineData(null)]
	public async Task MoveAsync_ToSpecWithListedFilesAndJobsMayAddFilesOff_RecordsTheFilesWithoutTheMark(bool? mayAdd)
	{
		// Arrange
		AtIntake(TwoListedFiles);
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", "admin")));

		// Act
		Outcome<Job> moved = await Adding(mayAdd).MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().BeNull(moved.Message);
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Spec);
		saved.History[^1].ProtectedFiles.Should().BeEquivalentTo(".github/workflows/ci.yml", "global.json");
		(await SavedJobAsync()).Should().Contain("accepted").And.NotContainEquivalentOf("authorCanWrite");
	}

	[Fact]
	public async Task MoveAsync_ToSpecWithAnUnreadableIntakeWhereJobsMayAddFiles_IsRefused()
	{
		// Arrange
		AtIntake("not json");
		Author(Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", "write")));

		// Act
		Outcome<Job> moved = await Adding().MoveAsync(
			42, JobStage.Spec, "accepted", TestContext.Current.CancellationToken);

		// Assert
		moved.ErrorCode.Should().Be("JobFile.Unreadable");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Intake);
	}

	private const string TwoListedFiles =
		"""{ "kind": "change", "protectedFiles": [".github/workflows/ci.yml", "global.json"] }""";

	// The Pipeline of a repository with this gate.jobsMayAddFiles, or with no gate settings at all.
	private Pipeline Adding(bool? mayAdd = true)
	{
		WorkshopConfig config = s_config with
		{
			Gate = mayAdd is bool on ? new GateSettings { JobsMayAddFiles = on } : null,
		};
		return new Pipeline(
			_jobs, config, _issues, _pulls, new FixedTime(FixedTime.Noon), _patch, origin: _origin);
	}

	// A job at Intake with this intake.json, or with none.
	private void AtIntake(string? intake, JobTrack track = JobTrack.Workshop)
	{
		Save(Job.Start(42, "Pin the CI image", track));
		if (intake is not null)
		{
			File.WriteAllText(Path.Combine(_jobs.For(42).Path, "intake.json"), intake);
		}
	}

	// GitHub's answer for an author with this permission, or a call that failed.
	private static Outcome<IssueAuthor> AnswerOf(string? permission)
	{
		return permission is null
			? Outcome<IssueAuthor>.Fail("GitHub.Failed", "gh: Bad credentials (HTTP 401)")
			: Outcome<IssueAuthor>.Ok(new IssueAuthor("octo-cat", permission));
	}

	// The held job, whose move to Spec checked the listed files and whose Gate listed the added ones too, each a list
	// with commas between its entries.
	private void HeldJobWithAddedFiles(string listed, string added)
	{
		HeldJob();
		string[] files = listed.Split(',', StringSplitOptions.RemoveEmptyEntries);
		string[] more = added.Split(',');
		JobFolder folder = _jobs.For(42);
		Job job = folder.ReadJob().Value!;
		JobEvent spec = job.History[^1] with { ProtectedFiles = files.Length == 0 ? null : files, AuthorCanWrite = true };
		folder.WriteJob(job with { History = [spec] });
		folder.WriteGate(
			folder.ReadGate().Value! with { ProtectedChanged = [.. more, .. files], AddedFiles = more }, "log", null);
	}

	// The protected changes' id at a head as the files it was asked for, each with its version, so a file left out, or a
	// change to one, gives another id.
	private void PatchByFiles(string head, string? changedSince = null)
	{
		_patch.ReadAsync(
				Arg.Any<string>(), Arg.Any<string>(), head, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<string>.Ok(string.Join(
				'|', call.Arg<IReadOnlyList<string>>().Select(file => $"{file}@{(file == changedSince ? 2 : 1)}"))));
	}

	// job.json as it was saved, since a field that's left out reads back the same as one that's false.
	private Task<string> SavedJobAsync()
	{
		return File.ReadAllTextAsync(JobPath(42), TestContext.Current.CancellationToken);
	}

	// Puts a folder with a file in it where the job's question.json goes, which no delete of a file removes, and gives
	// that file's path.
	private string QuestionAsAFolder(int issue)
	{
		Directory.CreateDirectory(QuestionPath(issue));
		string kept = Path.Combine(QuestionPath(issue), "kept.txt");
		File.WriteAllText(kept, "kept");
		return kept;
	}

	private string QuestionPath(int issue)
	{
		return Path.Combine(_jobs.For(issue).Path, "question.json");
	}

	// Saves a question for the job, and gives the file's bytes.
	private byte[] Ask(int issue)
	{
		_jobs.For(issue).WriteQuestion(new JobQuestion(
			"Merge it now?", [new QuestionOption("Go ahead", "go ahead"), new QuestionOption("Drop it", "drop it")], 0,
			"The gate passed."));
		return File.ReadAllBytes(QuestionPath(issue));
	}
}
