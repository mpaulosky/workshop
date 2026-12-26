// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardJobsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Config;
using Workshop.Dashboards;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;
using Workshop.Tests.Unit.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardJobsTests : IDisposable
{
	private const string TwoCriteria =
		"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n2. Two.\n   Test: B\n";

	private const string ProvingBoth =
		"# Build\n\n## Fails if\n\n| Criterion | Test | Mutation | Failed |\n| --- | --- | --- | --- |\n"
		+ "| 1 | `A` | Break one | 1 |\n| 2 | `B` | Break two | 2 |\n";

	private static readonly DateTimeOffset s_start = new(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);

	private static readonly JobStage[] s_toReview = [JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review];

	private readonly TempDirectory _root = new();

	private JobFolders Folders => new(_root.Path);

	private string Folder => Path.Combine(_root.Path, "factory", "jobs", "42");

	public static TheoryData<JobStage, JobIndicator[], JobAnswer[]> Stages => new()
	{
		{
			JobStage.Build,
			[
				new("round", "round 1", IndicatorTone.Waiting),
				new("proven", "proven: 2/2", IndicatorTone.Done),
				new("built", "built", IndicatorTone.Done),
			],
			[]
		},
		{ JobStage.Review, [new("review-code", "code: pass", IndicatorTone.Done)], [] },
		{ JobStage.Approve, [new("approval", "approved", IndicatorTone.Done)], [] },
	};

	public static TheoryData<string, JobIndicator[], JobAnswer[]> Left => new()
	{
		{ "escalated from gate", [new("gate", "gate failed: Gate.LongLine", IndicatorTone.Failed)], [] },
		{ "needs info from intake", [new("intake", "intake: fix · low", IndicatorTone.Done)], [] },
		{ "escalated from review", [new("review-code", "code: changes", IndicatorTone.Failed)], [] },
		{
			"merged from approve",
			[
				new("sync", "synced", IndicatorTone.Done),
				new("approval", "manual approved", IndicatorTone.Done),
				new("checks", "checks passed", IndicatorTone.Done),
			],
			[]
		},
		{ "merged from review", [], [] },
		{ "rejected from intake", [], [] },
		{ "delivered from build", [], [] },
	};

	public static TheoryData<string, JobIndicator[]> NotStalled => new()
	{
		{ "moved to build moments ago", [new("round", "round 1", IndicatorTone.Waiting)] },
		{ "manual at build long ago", [new("round", "round 1", IndicatorTone.Waiting)] },
		{
			"merged from approve long ago",
			[
				new("sync", "synced", IndicatorTone.Done),
				new("approval", "manual approved", IndicatorTone.Done),
				new("checks", "checks passed", IndicatorTone.Done),
			]
		},
		{ "escalated from build long ago", [new("round", "round 1", IndicatorTone.Waiting)] },
	};

	public DashboardJobsTests()
	{
		Folders.For(42).WriteJob(Job.Start(42, "Add User search"));
	}

	public void Dispose()
	{
		_root.Dispose();
	}

	[Fact]
	public void Load_JobFolder_ReadsItsAnswersButNotTheDiffLogShotsOrJobFile()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "spec.md"), "# Spec");
		File.WriteAllText(Path.Combine(Folder, "gate.json"), "{}");
		File.WriteAllText(Path.Combine(Folder, "review.diff"), "diff");
		File.WriteAllText(Path.Combine(Folder, "gate.log"), "log");
		Directory.CreateDirectory(Path.Combine(Folder, "shots"));
		File.WriteAllText(Path.Combine(Folder, "shots", "home.json"), "{}");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Files.Select(file => file.Name).Should().Equal("gate.json", "spec.md");
		jobs[0].Files.Single(file => file.Name == "spec.md").Text.Should().Be("# Spec");
	}

	[Fact]
	public void Load_FileTooBigForThePage_CutsIt()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "spec.md"), new string('x', 100_001));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Files.Single().Text.Should().Be($"{new string('x', 100_000)}\n… (cut)");
	}

	[Fact]
	public void Load_UnreadableCost_LeavesTheJobWithoutOne()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "cost.json"), "not json");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Cost.Should().BeNull();
		jobs[0].Answers.Should().Equal(new JobAnswer("cost", "cost", null));
	}

	[Fact]
	public void Load_JobAtReview_ShowsOnlyEachReviewersVerdict()
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), s_toReview));
		File.WriteAllText(Path.Combine(Folder, "approval.json"), """{ "decision": "approve" }""");
		File.WriteAllText(Path.Combine(Folder, "review-security.json"), """{ "verdict": "changes" }""");
		File.WriteAllText(Path.Combine(Folder, "review-code.json"), "not json");
		File.WriteAllText(
			Path.Combine(Folder, "gate.json"),
			JsonSerializer.Serialize(new GateReport(42, "abc123", true, FixedTime.Noon, [], []), WorkshopJson.Default.GateReport));
		Folders.For(42).WriteRoute(Route(Reviewer.Code));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("review-security", "security: changes", IndicatorTone.Failed));
		jobs[0].Answers.Should().Equal(new JobAnswer("review-code", "code", null));
	}

	[Fact]
	public void Load_JobAtReview_RoutedReviewers_ShowsEachOnesVerdictOrReviewing()
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), s_toReview));
		Folders.For(42).WriteRoute(Route(Reviewer.Code, Reviewer.Security));
		// The move to Review was at 01:20.
		Write("review-code.json", """{ "verdict": "pass" }""", 21);
		Write("review-security.json", """{ "verdict": "pass" }""", 19);

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("review-code", "code: pass", IndicatorTone.Done),
			new JobIndicator("review-security", "security: reviewing", IndicatorTone.Waiting));
		jobs[0].Answers.Should().BeEmpty();
	}

	[Theory]
	[InlineData("pass", "code: pass", IndicatorTone.Done)]
	[InlineData("changes", "code: changes", IndicatorTone.Failed)]
	[InlineData("escalate", "code: escalate", IndicatorTone.Failed)]
	public void Load_JobAtReview_ReviewersVerdict_ShowsItsWordInItsTone(string verdict, string text, IndicatorTone tone)
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), s_toReview));
		Folders.For(42).WriteRoute(Route(Reviewer.Code));
		Write("review-code.json", $$"""{ "verdict": "{{verdict}}" }""", 21);

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(new JobIndicator("review-code", text, tone));
	}

	[Theory]
	[InlineData("no worktree")]
	[InlineData("head")]
	[InlineData("branch")]
	[InlineData("files")]
	public async Task LoadAsync_WorktreeGitCantRead_ShowsTheBuildChipsFromTheJobsFiles(string failure)
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build));
		Write("intake.json", """{ "issue": 42, "kind": "change", "risk": "medium" }""", 1);
		Write("spec.md", TwoCriteria, 6);
		Write("build.md", ProvingBoth, 11);
		string worktree = Folders.For(42).Worktree;
		if (failure != "no worktree")
		{
			Directory.CreateDirectory(worktree);
		}

		// Everything but the failure answers, with tests committed before code, so only the failure hides those chips.
		ICommandRunner git = Substitute.For<ICommandRunner>();
		git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(call => call.Arg<IReadOnlyList<string>>() switch
			{
				[.., "rev-parse", "HEAD"] when failure == "head" =>
					new CommandResult(128, string.Empty, "fatal: not a git repository"),
				[.., "rev-parse", "HEAD"] => new CommandResult(0, "1111111111111111111111111111111111111111\n", string.Empty),
				// A failed read's commits are still in its output.
				[.., "origin/main..HEAD"] when failure == "branch" => new CommandResult(128, "a\nb\n", "fatal: bad object"),
				[.., "origin/main..HEAD"] => new CommandResult(0, "a\nb\n", string.Empty),
				[.., "a"] => new CommandResult(0, "tests/ATests.cs\0", string.Empty),
				[.., "b"] when failure != "files" => new CommandResult(0, "src/A.cs\0", string.Empty),
				_ => new CommandResult(128, string.Empty, "fatal: unable to read tree"),
			});
		LiveBuildProbe probe = new(Folders, git, GateSettings.Default, new FixedTime(FixedTime.Noon));

		// Act
		IReadOnlyList<DashboardJob> jobs =
			await DashboardJobs.LoadAsync(Folders, null, probe, TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("round", "round 1", IndicatorTone.Waiting),
			new JobIndicator("proven", "proven: 2/2", IndicatorTone.Done),
			new JobIndicator("built", "built", IndicatorTone.Done));
	}

	[Fact]
	public async Task LoadAsync_JobsWhoseCardShowsBuild_AreTheOnlyOnesTheBuildProbeAsks()
	{
		// Arrange
		Job start = Job.Start(42, "Add User search");
		Folders.For(42).WriteJob(Moved(start, JobStage.Spec, JobStage.Build));
		Folders.For(43).WriteJob(Moved(start, JobStage.Spec, JobStage.Build, JobStage.Escalated) with { Issue = 43 });
		Folders.For(44).WriteJob(Moved(start, JobStage.Spec, JobStage.Build, JobStage.Gate) with { Issue = 44 });
		IBuildProbe probe = Substitute.For<IBuildProbe>();
		probe.ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>()).Returns(new BuildSignals(true, true));

		// Act
		IReadOnlyList<DashboardJob> jobs = await DashboardJobs.LoadAsync(
			Folders, Substitute.For<IApproveProbe>(), probe, TestContext.Current.CancellationToken);

		// Assert
		await probe.Received(1).ReadAsync(Arg.Is<Job>(job => job.Issue == 42), Arg.Any<CancellationToken>());
		await probe.Received(1).ReadAsync(Arg.Is<Job>(job => job.Issue == 43), Arg.Any<CancellationToken>());
		await probe.DidNotReceive().ReadAsync(Arg.Is<Job>(job => job.Issue == 44), Arg.Any<CancellationToken>());
		jobs.Single(job => job.Job.Issue == 42).Indicators.Select(indicator => indicator.Key)
			.Should().Contain(["tests", "code"]);
	}

	[Fact]
	public void Load_EscalationWithRisks_CarriesThemOnTheJob()
	{
		// Arrange
		File.WriteAllText(
			Path.Combine(Folder, "approval.json"), """{ "decision": "escalate", "risks": ["src/A.cs: keeps access"] }""");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Risks.Should().Equal("src/A.cs: keeps access");
	}

	[Fact]
	public void Load_UnreadableGateAtGate_ShowsGating()
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build, JobStage.Gate));
		File.WriteAllText(Path.Combine(Folder, "gate.json"), "not json");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("gate", "gating", IndicatorTone.Waiting));
		jobs[0].Answers.Should().BeEmpty();
	}

	[Fact]
	public void Load_JobAtIntakeWithoutIntake_ShowsReading()
	{
		// Arrange

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("intake", "reading", IndicatorTone.Waiting));
	}

	[Fact]
	public void Load_ApprovedAtApprove_ShowsItApprovedInsteadOfTheApproverChip()
	{
		// Arrange
		Folders.For(42).WriteJob(AtApprove());
		File.WriteAllText(Path.Combine(Folder, "approval.json"), """{ "decision": "approve" }""");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("approval", "approved", IndicatorTone.Done));
		jobs[0].Answers.Should().NotContain(answer => answer.Key == "approval");
	}

	[Fact]
	public void Load_ApprovalWrittenBeforeTheLatestMoveToApprove_StillAwaitsApproval()
	{
		// Arrange
		Job job = AtApprove();
		Folders.For(42).WriteJob(job);
		string approval = Path.Combine(Folder, "approval.json");
		File.WriteAllText(approval, """{ "decision": "approve" }""");
		File.SetLastWriteTimeUtc(approval, job.History[^1].At.UtcDateTime.AddMinutes(-1));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting));
	}

	[Fact]
	public void Load_ApproverAskedForChanges_KeepsItsChip()
	{
		// Arrange
		Folders.For(42).WriteJob(AtApprove());
		File.WriteAllText(Path.Combine(Folder, "approval.json"), """{ "decision": "changes" }""");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Answers.Should().Contain(new JobAnswer("approval", "approver", "changes"));
	}

	[Fact]
	public async Task LoadAsync_JobAtApprove_AsksTheProbe()
	{
		// Arrange
		Job job = AtApprove();
		Folders.For(42).WriteJob(job);
		IApproveProbe probe = Substitute.For<IApproveProbe>();
		probe.ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
			.Returns(new ApproveSignals(false, ChecksState.Pending));

		// Act
		IReadOnlyList<DashboardJob> jobs =
			await DashboardJobs.LoadAsync(Folders, probe, TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("sync", "awaiting sync", IndicatorTone.Waiting),
			new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting),
			new JobIndicator("checks", "awaiting checks", IndicatorTone.Waiting));
		await probe.Received(1)
			.ReadAsync(Arg.Is<Job>(read => read.Issue == 42 && read.Stage == JobStage.Approve), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task LoadAsync_JobsNotAtApprove_AreNotProbed()
	{
		// Arrange
		Job merged = AtApprove().MoveTo(JobStage.Merged, 3, s_start.AddHours(1), "Squash-merged PR #9").Value!;
		Folders.For(43).WriteJob(merged with { Issue = 43 });
		IApproveProbe probe = Substitute.For<IApproveProbe>();

		// Act
		IReadOnlyList<DashboardJob> jobs =
			await DashboardJobs.LoadAsync(Folders, probe, TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().HaveCount(2);
		jobs[0].Indicators.Should().Equal(new JobIndicator("intake", "reading", IndicatorTone.Waiting));
		jobs[1].Indicators.Should().HaveCount(3).And.OnlyContain(indicator => indicator.Tone == IndicatorTone.Done);
		await probe.DidNotReceive().ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("Spec", 0, 0)]
	[InlineData("Spec Build", 1, 1)]
	[InlineData("Spec Build Gate Review", 1, 1)]
	[InlineData("Spec Build Gate Build", 2, 2)]
	[InlineData("Spec Build Gate Review Build", 2, 2)]
	[InlineData("Spec Build Gate Review Approve Build", 2, 2)]
	[InlineData("Spec Build Gate Build Spec:tests Build", 3, 2)]
	[InlineData("Spec Build Gate Review Approve Spec:widen Build", 2, 1)]
	[InlineData("Spec Build Gate Build:conflict", 2, 1)]
	[InlineData("Spec Build Gate Review Approve Build:end", 2, 2)]
	[InlineData("Spec Build Gate Build Gate Build Gate Review Build:extra", 4, 4)]
	[InlineData("Spec Build Escalated Build", 2, 2)]
	public void Load_JobHistory_CountsEveryMoveToBuild(string moves, int builds, int round)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(moves);
		Folders.For(42).WriteJob(MovedWithFlags(Job.Start(42, "Add User search"), moves));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		DashboardJob job = jobs.Should().ContainSingle().Which;
		job.Builds.Should().Be(builds);
		job.Job.Round.Should().Be(round);
	}

	[Theory]
	[MemberData(nameof(Stages))]
	public void Load_JobAtAStage_ShowsOnlyThatStagesChips(
		JobStage stage, JobIndicator[] indicators, JobAnswer[] answers)
	{
		// Arrange
		JobStage[] path = [JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve];
		Folders.For(42).WriteJob(
			Moved(Job.Start(42, "Add User search"), [.. path.TakeWhile(step => step != stage), stage]));
		Write("intake.json", """{ "issue": 42, "kind": "change", "risk": "medium" }""", 1);
		Write("spec.md", TwoCriteria, 6);
		Write("build.md", ProvingBoth, 11);
		Write("gate.json", Report(true), 16);
		Write("review-code.json", """{ "verdict": "pass" }""", 21);
		Write("approval.json", """{ "decision": "approve" }""", 26);

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(indicators);
		jobs[0].Answers.Should().Equal(answers);
	}

	[Theory]
	[MemberData(nameof(Left))]
	public void Load_JobWaitingOrFinished_ShowsTheChipsOfTheStageItLeft(
		string state, JobIndicator[] indicators, JobAnswer[] answers)
	{
		// Arrange
		Job start = Job.Start(42, "Add User search");
		Job job = state switch
		{
			"escalated from gate" => Moved(start, JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Escalated),
			"needs info from intake" => Moved(start, JobStage.NeedsInfo),
			"escalated from review" => Moved(start, [.. s_toReview, JobStage.Escalated]),
			"merged from approve" => Moved(start, [.. s_toReview, JobStage.Approve, JobStage.Merged]),
			"merged from review" => Moved(start, s_toReview).RecordMerge(s_start.AddHours(1), "Merged by hand"),
			"rejected from intake" => Moved(start, JobStage.Rejected),
			_ => Moved(Job.Start(42, "Add User search", JobTrack.Manual), JobStage.Spec, JobStage.Build)
				.MoveTo(JobStage.Delivered, 3, s_start.AddHours(1), "PR #9").Value!,
		};
		Folders.For(42).WriteJob(job);
		Write("intake.json", """{ "issue": 42, "kind": "fix", "risk": "low" }""", 1);
		Write("build.md", "# Build", 11);
		Write("gate.json", Report(false), 16);
		string verdict = state == "escalated from review" ? "changes" : "pass";
		Write("review-code.json", $$"""{ "verdict": "{{verdict}}" }""", 21);

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(indicators);
		jobs[0].Answers.Should().Equal(answers);
	}

	[Fact]
	public void Load_StalledJob_ShowsAnAmberStalledChipAfterItsStagesChips()
	{
		// Arrange
		Quiet(FixedTime.Noon.AddHours(-1));
		StallCheck stalls =
			new(Folders, new StallSettings(MarginPercent: 20, FloorMinutes: 5), new FixedTime(FixedTime.Noon));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders, stalls);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("intake", "reading", IndicatorTone.Waiting),
			new JobIndicator("stalled", "stalled?", IndicatorTone.Waiting));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void Load_StoppedJob_ShowsAnAmberStoppedChipAfterItsStagesChips(bool withAStallCheck)
	{
		// Arrange: job 42 would be stalled, and job 7 was stopped and then rejected
		DateTimeOffset old = FixedTime.Noon.AddHours(-1);
		Folders.For(42).WriteJob(Job.Start(42, "Add User search").Stop(old, "hold on").Value!);
		Folders.For(7).WriteJob(
			Job.Start(7, "Fix sign-out").Stop(old, "hold on").Value!.MoveTo(JobStage.Rejected, 3, old, "dropped").Value!);
		Quiet(old);
		StallCheck? stalls = withAStallCheck
			? new(Folders, new StallSettings(MarginPercent: 20, FloorMinutes: 5), new FixedTime(FixedTime.Noon))
			: null;

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders, stalls);

		// Assert
		jobs.Select(job => job.Job.Issue).Should().Equal(7, 42);
		jobs[0].Indicators.Should().BeEmpty();
		jobs[1].Indicators.Should().Equal(
			new JobIndicator("intake", "reading", IndicatorTone.Waiting),
			new JobIndicator("stopped", "stopped", IndicatorTone.Waiting));
	}

	[Theory]
	[MemberData(nameof(NotStalled))]
	public void Load_JobNotStalled_ShowsNoStalledChip(string state, JobIndicator[] indicators)
	{
		// Arrange
		Job start = Job.Start(42, "Add User search");
		Job job = state switch
		{
			"moved to build moments ago" => Moved(start, JobStage.Spec, JobStage.Build),
			"manual at build long ago" =>
				Moved(Job.Start(42, "Add User search", JobTrack.Manual), JobStage.Spec, JobStage.Build),
			"merged from approve long ago" => Moved(start, [.. s_toReview, JobStage.Approve, JobStage.Merged]),
			_ => Moved(start, JobStage.Spec, JobStage.Build, JobStage.Escalated),
		};
		Folders.For(42).WriteJob(job);
		// The first case's clock reads a minute after its move to Build; every other's a day after its last move.
		DateTimeOffset now = state == "moved to build moments ago"
			? job.History[^1].At.AddMinutes(1)
			: job.History[^1].At.AddDays(1);
		if (state != "moved to build moments ago")
		{
			Quiet(s_start);
		}

		StallCheck stalls = new(Folders, new StallSettings(MarginPercent: 20, FloorMinutes: 5), new FixedTime(now));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders, stalls);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(indicators);
	}

	[Fact]
	public void Load_StallCheckCantReadAJob_ShowsTheCardWithoutTheStalledChip()
	{
		// Arrange
		Quiet(FixedTime.Noon.AddHours(-1));
		using TempDirectory other = new();
		JobFolders broken = new(other.Path);
		Directory.CreateDirectory(broken.For(7).Path);
		File.WriteAllText(Path.Combine(broken.For(7).Path, "job.json"), "not a job");
		StallCheck stalls =
			new(broken, new StallSettings(MarginPercent: 20, FloorMinutes: 5), new FixedTime(FixedTime.Noon));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders, stalls);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("intake", "reading", IndicatorTone.Waiting));
	}

	[Fact]
	public void Load_StallCheckThrowsIOException_ShowsTheCardWithoutTheStalledChip()
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build));
		StallCheck stalls = new(Folders, new StallSettings(MarginPercent: 20, FloorMinutes: 5), new FailingTime());

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders, stalls);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("round", "round 1", IndicatorTone.Waiting));
	}

	[Theory]
	[InlineData(JobStage.Intake)]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Escalated)]
	public void Load_JobWithAQuestion_ReadsItAndWhenItWasAsked(JobStage stage)
	{
		// Arrange
		DateTimeOffset asked = s_start.AddHours(3).AddSeconds(7);
		Job job = stage switch
		{
			JobStage.Intake => Job.Start(42, "Add User search"),
			JobStage.Build => Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build),
			_ => Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Escalated),
		};
		Folders.For(42).WriteJob(job);
		Ask(42, "Merge #42 now?", asked);

		// Act
		DashboardJob loaded = DashboardJobs.Load(Folders).Should().ContainSingle().Subject;

		// Assert
		loaded.Job.Stage.Should().Be(stage);
		loaded.AskedAt.Should().Be(asked);
		JobQuestion question = loaded.Question!;
		(question.Question, question.Suggested, question.Why).Should().Be(("Merge #42 now?", 1, "The gate passed."));
		question.Options.Should().Equal(
			new QuestionOption("Go ahead", "go ahead"), new QuestionOption("Drop it", "drop it"));
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("""{ "question": "Merge?", "options": [ { "say": "a" }, { "say": "b" } ], "suggested": 2 }""")]
	[InlineData("""{ "question": "\ud800", "options": [ { "say": "a" } ], "suggested": 0 }""")]
	[InlineData("""{ "question": "Merge?", "options": [ { "say": "go \u202Eahead" } ], "suggested": 0 }""")]
	public void Load_UnreadableQuestion_LeavesTheJobWithoutOneAndLoadsTheRest(string text)
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Escalated));
		File.WriteAllText(Path.Combine(Folder, "question.json"), text);
		Folders.For(43).WriteJob(Moved(Job.Start(43, "Sign out"), JobStage.Spec, JobStage.Escalated));
		Ask(43, "Merge #43 now?", s_start.AddHours(3));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		(int Issue, string? Question, DateTimeOffset? AskedAt)[] loaded =
			[(42, null, null), (43, "Merge #43 now?", s_start.AddHours(3))];
		jobs.Select(job => (job.Job.Issue, job.Question?.Question, job.AskedAt)).Should().Equal(loaded);
	}

	[Theory]
	[InlineData(JobStage.Merged)]
	[InlineData(JobStage.Rejected)]
	[InlineData(JobStage.Delivered)]
	public void Load_FinishedJobWithAQuestion_HasNone(JobStage stage)
	{
		// Arrange
		Folders.For(42).WriteJob(new Job(42, "Add User search", stage, 1, []));
		Ask(42, "Merge #42 now?", s_start.AddHours(3));

		// Act
		DashboardJob loaded = DashboardJobs.Load(Folders).Should().ContainSingle().Subject;

		// Assert
		loaded.Job.Stage.Should().Be(stage);
		loaded.Question.Should().BeNull();
		loaded.AskedAt.Should().BeNull();
	}

	[Theory]
	[InlineData(UnopenableFile.Folder)]
	[InlineData(UnopenableFile.NoPermission)]
	[InlineData(UnopenableFile.Held)]
	public void Load_QuestionFileThatCantBeOpened_ShowsTheJobWithoutAQuestion(string fault)
	{
		// Arrange
		Folders.For(42).WriteJob(Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Escalated));
		Write("build.md", "# Build", 5);
		Write("spec.md", "# Spec", 5);
		Ask(42, "Merge #42 now?", s_start.AddHours(3));
		Folders.For(43).WriteJob(Moved(Job.Start(43, "Sign out"), JobStage.Spec, JobStage.Escalated));
		Ask(43, "Merge #43 now?", s_start.AddHours(3));
		using UnopenableFile unopenable = new(Path.Combine(Folder, "question.json"), fault);

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		(int Issue, string? Question, DateTimeOffset? AskedAt)[] loaded =
			[(42, null, null), (43, "Merge #43 now?", s_start.AddHours(3))];
		jobs.Select(job => (job.Job.Issue, job.Question?.Question, job.AskedAt)).Should().Equal(loaded);
		jobs[0].Files.Should().Equal(new JobFile("build.md", "# Build"), new JobFile("spec.md", "# Spec"));
	}

	private static JobRoute Route(params Reviewer[] reviewers)
	{
		return new JobRoute(42, "sonnet", [.. reviewers.Select(reviewer => new ReviewerAssignment(reviewer, "sonnet"))]);
	}

	private static string Report(bool passed)
	{
		GateFailure[] failures =
			passed ? [] : [new("Gate.LongLine", "Too long."), new("Gate.NoFailsIfRow", "No row.")];
		return JsonSerializer.Serialize(
			new GateReport(42, "abc123", passed, FixedTime.Noon, failures, []), WorkshopJson.Default.GateReport);
	}

	private static Job Moved(Job job, params JobStage[] stages)
	{
		return MovedWithFlags(job, string.Join(' ', stages));
	}

	// Moves the job through the Stages named, each with the flag after its colon, such as "Spec:tests".
	private static Job MovedWithFlags(Job job, string moves)
	{
		DateTimeOffset at = s_start;
		foreach (string move in moves.Split(' '))
		{
			string[] parts = move.Split(':');
			string? flag = parts.ElementAtOrDefault(1);
			at = at.AddMinutes(5);
			job = job.MoveTo(
				Enum.Parse<JobStage>(parts[0]), 3, at, null,
				conflict: flag == "conflict", tests: flag == "tests", widen: flag == "widen",
				extraRounds: flag == "extra", endGoAhead: flag == "end").Value!;
		}

		return job;
	}

	// Saves a question with two options for the job, last written at the given time.
	private void Ask(int issue, string question, DateTimeOffset at)
	{
		JobFolder folder = Folders.For(issue);
		folder.WriteQuestion(new JobQuestion(
			question, [new QuestionOption("Go ahead", "go ahead"), new QuestionOption("Drop it", "drop it")], 1,
			"The gate passed."));
		File.SetLastWriteTimeUtc(Path.Combine(folder.Path, "question.json"), at.UtcDateTime);
	}

	// Writes a file of the job's folder, last written the given minutes after the first move's start.
	private void Write(string name, string text, int minutes)
	{
		string path = Path.Combine(Folder, name);
		File.WriteAllText(path, text);
		File.SetLastWriteTimeUtc(path, s_start.AddMinutes(minutes).UtcDateTime);
	}

	// Sets every file in job 42's folder last written at the given time, so none counts as recent work.
	private void Quiet(DateTimeOffset at)
	{
		foreach (string file in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories))
		{
			File.SetLastWriteTimeUtc(file, at.UtcDateTime);
		}
	}

	private static Job AtApprove()
	{
		Job job = Job.Start(42, "Add User search");
		DateTimeOffset at = s_start;
		JobStage[] stages = [JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve];
		foreach (JobStage stage in stages)
		{
			at = at.AddMinutes(5);
			job = job.MoveTo(stage, 3, at, null).Value!;
		}

		return job;
	}

	// Stands in for a folder deleted while the stall check walks it: the check reads the clock just before the walk.
	private sealed class FailingTime : TimeProvider
	{
		public override DateTimeOffset GetUtcNow()
		{
			throw new IOException("The folder was deleted during the walk.");
		}
	}
}
