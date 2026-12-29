// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFoldersTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using Workshop.Config;
using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;
using Workshop.Shots;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobFoldersTests : IDisposable
{
	private static readonly JobQuestion s_earlier =
		new("Merge it now?", [new QuestionOption("Go ahead", "go ahead")], 0, null);

	private static readonly JobQuestion s_new =
		new("Drop the job?", [new QuestionOption("Drop it", "drop it")], 0, null);

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(
			new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue"]));

	private readonly TempDirectory _root = new();

	/// What can stand in question.json's place and isn't a plain file.
	public static TheoryData<string> NotPlainFiles =>
	[
		"pipe", "pipe of mode 0444", "link to a pipe", "link to a link to a pipe", "link to a pipe of mode 0444",
		"link to itself", "link to a missing file", "socket", "link to a socket",
	];

	/// The same and a device, which a read takes for an empty file.
	public static TheoryData<string> NotPlainFilesOrADevice =>
		[.. NotPlainFiles.Select(row => row.Data), "link to a device"];

	/// Each read that isn't of a JSON value, the file it reads, and what stands in that file's place: a named pipe,
	/// itself or behind a link, that its user may write or not, or something no open succeeds on.
	public static TheoryData<string, string, string> PipesByRead
	{
		get
		{
			TheoryData<string, string, string> rows = [];
			foreach (string what in (string[])
				[
					"pipe", "pipe of mode 0444", "link to a pipe", "link to a pipe of mode 0444", "socket", "link to a socket",
					"link to itself",
				])
			{
				rows.Add("IntakeFingerprint", "intake.json", what);
				rows.Add("ReadSpec", "spec.md", what);
				rows.Add("ReadBuildNotes", "build.md", what);
				rows.Add("ReadTextFiles", "spec.md", what);
				rows.Add("ReadTextFiles", "approval.json", what);
			}

			return rows;
		}
	}

	/// A plain question.json its user may read, in the ways it differs from the one a job saves.
	public static TheoryData<string> PlainFiles =>
		["file of mode 0444", "link to a file", "link to a file of mode 0444"];

	/// Each of the Gate's three inputs, the file it's in, what is a link, and whether the link leads to anything.
	public static TheoryData<string, string, string, bool> LinkedGateInputs
	{
		get
		{
			TheoryData<string, string, string, bool> rows = [];
			foreach ((string read, string file, string[] folders) in GateInputs)
			{
				rows.Add(read, file, file, true);
				rows.Add(read, file, file, false);
				foreach (string folder in folders)
				{
					rows.Add(read, file, folder, true);
				}
			}

			return rows;
		}
	}

	private static readonly (string Read, string File, string[] Folders)[] GateInputs =
	[
		("ReadGateLog", "factory/jobs/42/gate.log", ["factory", "factory/jobs", "factory/jobs/42"]),
		(
			"ReadChecksSummary", ".worktrees/42/TestResults/summary.md",
			[".worktrees", ".worktrees/42", ".worktrees/42/TestResults"]),
		(
			"ReadFlakyTests", ".worktrees/42/TestResults/flaky.tsv",
			[".worktrees", ".worktrees/42", ".worktrees/42/TestResults"]),
	];

	/// Each write and move of a job's files but ClearShots, a folder above what it changes that is a link, and whether
	/// the link leads to anything.
	public static TheoryData<string, string, bool> LinkedWrites
	{
		get
		{
			TheoryData<string, string, bool> rows = [];
			foreach (string write in (string[])
				[
					"WriteJob", "WriteAnswer", "WriteResearchQuestions", "WriteQuestion", "WriteQuestion again",
					"DeleteQuestion", "WriteRoute", "WriteCost", "ArchiveRound", "ShotPath", "WriteShots", "WriteBaseline",
				])
			{
				rows.Add(write, "factory", true);
				rows.Add(write, "factory/jobs", true);
				if (write != "WriteBaseline")
				{
					rows.Add(write, "factory/jobs/42", true);
				}
			}

			rows.Add("ArchiveRound", "factory/jobs/42/rounds", true);
			rows.Add("ArchiveRound", "factory/jobs/42/rounds/1", true);
			rows.Add("ShotPath", "factory/jobs/42/shots", true);
			rows.Add("WriteShots", "factory/jobs/42/shots", true);
			rows.Add("WriteJob", "factory/jobs/42", false);
			rows.Add("WriteAnswer", "factory/jobs/42", false);
			rows.Add("ArchiveRound", "factory/jobs/42/rounds", false);
			rows.Add("ShotPath", "factory/jobs/42/shots", false);
			rows.Add("WriteBaseline", "factory/jobs", false);
			return rows;
		}
	}

	private string QuestionPath => Path.Combine(JobsFolder, "42", "question.json");

	private JobFolders Folders => new(_root.Path);

	private string JobsFolder => Path.Combine(_root.Path, "factory", "jobs");

	public void Dispose()
	{
		_root.Dispose();
	}

	[Fact]
	public void For_Issue_KeepsItsFilesInFactoryJobsAndItsCodeInWorktrees()
	{
		// Arrange

		// Act
		JobFolder folder = Folders.For(42);

		// Assert
		folder.Should().BeEquivalentTo(new
		{
			Issue = 42,
			Path = Path.Combine(JobsFolder, "42"),
			Worktree = Path.Combine(_root.Path, ".worktrees", "42"),
			ShotsFolder = Path.Combine(JobsFolder, "42", "shots"),
			GateLogPath = Path.Combine(JobsFolder, "42", "gate.log"),
			GateSummaryPath = Path.Combine(JobsFolder, "42", "gate.md"),
		});
	}

	[Fact]
	public void Folders_RepositoryRoot_KeepTheWorkshopsOwnFilesBesideTheJobs()
	{
		// Arrange

		// Act
		JobFolders folders = Folders;

		// Assert
		folders.Should().BeEquivalentTo(new
		{
			Root = JobsFolder,
			WorktreesFolder = Path.Combine(_root.Path, ".worktrees"),
			BaselinePath = Path.Combine(JobsFolder, "main-tests.json"),
			DashboardPath = Path.Combine(JobsFolder, "dashboard.html"),
		});
	}

	[Fact]
	public void ReadJob_WrittenJob_ReturnsTheSameJob()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Gate,
			Round = 2,
			History = [new JobEvent(JobStage.Build, JobStage.Gate, FixedTime.Noon, "built")],
		};
		Folders.For(42).WriteJob(job);

		// Act
		Outcome<Job> outcome = Folders.For(42).ReadJob();

		// Assert
		outcome.Value.Should().BeEquivalentTo(job);
	}

	[Fact]
	public void WriteJob_Job_WritesJobJsonInTheIssuesFolder()
	{
		// Arrange

		// Act
		Folders.For(42).WriteJob(Job.Start(42, "Add User search"));

		// Assert
		File.ReadAllText(Path.Combine(JobsFolder, "42", "job.json")).Should().Contain("\"stage\": \"Intake\"");
	}

	[Fact]
	public void WriteJob_AnotherIssuesJob_Throws()
	{
		// Arrange
		JobFolder folder = Folders.For(42);

		// Act
		Action write = () => folder.WriteJob(Job.Start(7, "Fix sign-out"));

		// Assert
		write.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void ReadJob_NoJob_FailsWithJobNotFound()
	{
		// Arrange

		// Act
		Outcome<Job> outcome = Folders.For(7).ReadJob();

		// Assert
		outcome.ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public void ReadJob_WrittenBeforeJobsHadATrack_IsAWorkshopJob()
	{
		// Arrange
		WriteFile(
			"job.json", """{ "issue": 42, "title": "Add User search", "stage": "Build", "round": 1, "history": [] }""");

		// Act
		Outcome<Job> outcome = Folders.For(42).ReadJob();

		// Assert
		outcome.Value!.Track.Should().Be(JobTrack.Workshop);
	}

	[Fact]
	public void ReadJob_ManualJob_KeepsItsTrack()
	{
		// Arrange
		Folders.For(42).WriteJob(Job.Start(42, "Rotate the release token", JobTrack.Manual));

		// Act
		Outcome<Job> outcome = Folders.For(42).ReadJob();

		// Assert
		outcome.Value!.Track.Should().Be(JobTrack.Manual);
		File.ReadAllText(Path.Combine(JobsFolder, "42", "job.json")).Should().Contain("\"track\": \"Manual\"");
	}

	[Fact]
	public void ListJobs_WrittenJobs_ReturnsThemByIssueNumber()
	{
		// Arrange
		Folders.For(30).WriteJob(Job.Start(30, "Later"));
		Folders.For(4).WriteJob(Job.Start(4, "Earlier"));
		Directory.CreateDirectory(Path.Combine(JobsFolder, "9"));

		// Act
		IReadOnlyList<Job> jobs = Folders.ListJobs();

		// Assert
		jobs.Select(job => job.Issue).Should().Equal(4, 30);
	}

	[Fact]
	public void ListJobs_NoJobsFolderYet_ReturnsNone()
	{
		// Arrange

		// Act
		IReadOnlyList<Job> jobs = Folders.ListJobs();

		// Assert
		jobs.Should().BeEmpty();
	}

	[Fact]
	public void ReadIntake_IntakesAnswer_ReadsItsKindRiskAndSurfaces()
	{
		// Arrange
		WriteFile("intake.json", """
			{ "issue": 42, "decision": "accept", "kind": "refactor", "risk": "high", "surfaces": ["ui", "security"] }
			""");

		// Act
		Outcome<Intake> outcome = Folders.For(42).ReadIntake();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new Intake(JobKind.Refactor, Risk.High, [Surface.Ui, Surface.Security], []));
	}

	// The Gate lets a Workshop job change only the protected files intake listed, so a blank entry must allow nothing.
	[Fact]
	public void ReadIntake_ProtectedFiles_ReadsTheExactPathsAndDropsBlankOnes()
	{
		// Arrange
		WriteFile("intake.json", """
			{ "kind": "change", "risk": "high", "surfaces": [],
			  "protectedFiles": [".github/workflows/ci.yml", "", null, "global.json"] }
			""");

		// Act
		Intake intake = Folders.For(42).ReadIntake().Value!;

		// Assert
		intake.ProtectedFiles.Should().Equal(".github/workflows/ci.yml", "global.json");
	}

	[Theory]
	[InlineData("""{ "kind": "epic", "risk": "low", "surfaces": [] }""", "Kind")]
	[InlineData("""{ "risk": "low", "surfaces": [] }""", "Kind")]
	[InlineData("""{ "kind": "fix", "risk": "1", "surfaces": [] }""", "Risk")]
	[InlineData("""{ "kind": "fix", "risk": "low,high", "surfaces": [] }""", "Risk")]
	[InlineData("""{ "kind": "fix", "surfaces": [] }""", "Risk")]
	[InlineData("""{ "kind": "fix", "risk": "low", "surfaces": ["ui", "securty"] }""", "Surfaces")]
	[InlineData("""{ "kind": "fix", "risk": "low", "surfaces": ["ui", null] }""", "Surfaces")]
	[InlineData("""{ "kind": "fix", "risk": "low" }""", "Surfaces")]
	public void ReadIntake_FieldIntakeDidntSettle_ReadsAsNull(string json, string field)
	{
		// Arrange
		WriteFile("intake.json", json);

		// Act
		Intake intake = Folders.For(42).ReadIntake().Value!;

		// Assert
		object? value = field switch
		{
			"Kind" => intake.Kind,
			"Risk" => intake.Risk,
			_ => intake.Surfaces,
		};
		value.Should().BeNull();
	}

	[Fact]
	public void ReadGate_WrittenGate_ReturnsTheReportAndKeepsItsLogAndSummary()
	{
		// Arrange
		GateReport report = new(42, "abc123", false, FixedTime.Noon, [new GateFailure("Gate.Coverage", "low")],
			["src/UI/Security/LocalReturnUrl.cs"]);
		Folders.For(42).WriteGate(report, "the log", "## Checks\n");

		// Act
		Outcome<GateReport> outcome = Folders.For(42).ReadGate();

		// Assert
		outcome.Value.Should().BeEquivalentTo(report);
		File.ReadAllText(Folders.For(42).GateLogPath).Should().Be("the log");
		File.ReadAllText(Folders.For(42).GateSummaryPath).Should().Be("## Checks\n");
	}

	[Fact]
	public void WriteGate_TwoRuns_KeepsEachRunInItsOwnNumberedFolder()
	{
		// Arrange
		GateReport failed = new(42, "abc123", false, FixedTime.Noon, [new GateFailure("Gate.ChecksFailed", "exit 1")], []);
		GateReport passed = new(42, "def456", true, FixedTime.Noon, [], []);

		// Act
		Folders.For(42).WriteGate(failed, "the first log", "## First\n");
		Folders.For(42).WriteGate(passed, "the second log", summary: null);

		// Assert
		string runs = Path.Combine(JobsFolder, "42", "gates");
		File.ReadAllText(Path.Combine(runs, "1", "gate.log")).Should().Be("the first log");
		File.ReadAllText(Path.Combine(runs, "1", "gate.md")).Should().Be("## First\n");
		File.ReadAllText(Path.Combine(runs, "1", "gate.json")).Should().Contain("Gate.ChecksFailed");
		File.ReadAllText(Path.Combine(runs, "2", "gate.log")).Should().Be("the second log");
		File.Exists(Path.Combine(runs, "2", "gate.md")).Should().BeFalse();
		Folders.For(42).ReadGate().Value!.Head.Should().Be("def456");
	}

	[Theory]
	[InlineData("gate.log", true)]
	[InlineData("gate.log", false)]
	[InlineData("gate.md", true)]
	[InlineData("gate.md", false)]
	public void WriteGate_LinkAtAFilesName_ReplacesTheLinkAndLeavesItsTarget(string name, bool targetExists)
	{
		// Arrange
		PlantedLink link = new(
			Path.Combine(JobsFolder, "42", name), Path.Combine(_root.Path, "other.txt"), targetExists);

		// Act
		Folders.For(42).WriteGate(
			new GateReport(42, "abc123", true, FixedTime.Noon, [], []), "the log", "## Checks\n");

		// Assert
		link.ShouldBeReplacedAndItsTargetLeft();
		File.ReadAllText(Path.Combine(JobsFolder, "42", "gate.log")).Should().Be("the log");
		File.ReadAllText(Path.Combine(JobsFolder, "42", "gate.md")).Should().Be("## Checks\n");
	}

	// The last row's repository folder has a line break and a terminal escape in its name, which the message shows as
	// spaces.
	[Theory]
	[InlineData("factory", true, "repository", "repository")]
	[InlineData("factory/jobs", true, "repository", "repository")]
	[InlineData("factory/jobs/42", true, "repository", "repository")]
	[InlineData("factory/jobs/42/gates", true, "repository", "repository")]
	[InlineData("factory/jobs/42", false, "repository", "repository")]
	[InlineData("factory/jobs/42/gates", false, "repository", "repository")]
	[InlineData("factory/jobs", true, "a\nb\u001bc", "a b c")]
	public void WriteGate_LinkedFolderAboveTheFiles_ThrowsAndWritesNothing(
		string linked, bool targetExists, string repository, string shown)
	{
		// Arrange
		string root = Path.Combine(_root.Path, repository);
		JobFolder job = new JobFolders(root).For(42);
		LinkedFolder link = new(Path.Combine(root, linked), Path.Combine(_root.Path, "elsewhere"), targetExists);
		bool real = linked == "factory/jobs/42/gates";
		if (real)
		{
			File.WriteAllText(job.GateLogPath, "the earlier log");
		}

		string[] before = real ? LinkedFolder.Contents(job.Path) : [];

		// Act
		Action write = () => job.WriteGate(
			new GateReport(42, "abc123", true, FixedTime.Noon, [], []), "the log", "## Checks\n");

		// Assert
		string message = write.Should().Throw<IOException>().Which.Message;
		message.Should().StartWith($"{_root.Path}/{shown}/{linked} is a link, ");
		message.Should().NotContainAny("\n", "\u001b");
		link.ShouldBeLeftWithItsTarget();
		if (real)
		{
			LinkedFolder.Contents(job.Path).Should().Equal(before);
		}
	}

	[Theory]
	[InlineData("the root itself")]
	[InlineData("the folder above it")]
	public void WriteGate_RepositoryRootBehindALink_WritesTheFiles(string what)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		string real = Path.Combine(_root.Path, "real");
		Directory.CreateDirectory(Path.Combine(real, "repository", "factory", "jobs")); // So the check meets real folders.
		string link = Path.Combine(_root.Path, "link");
		string root = what == "the root itself" ? link : Path.Combine(link, "repository");
		Directory.CreateSymbolicLink(link, what == "the root itself" ? Path.Combine(real, "repository") : real);
		JobFolder job = new JobFolders(root).For(42);

		// Act
		job.WriteGate(new GateReport(42, "abc123", true, FixedTime.Noon, [], []), "the log", "## Checks\n");

		// Assert
		string written = Path.Combine(real, "repository", "factory", "jobs", "42");
		File.ReadAllText(Path.Combine(written, "gate.log")).Should().Be("the log");
		File.ReadAllText(Path.Combine(written, "gate.md")).Should().Be("## Checks\n");
		job.ReadGate().Value!.Head.Should().Be("abc123");
	}

	[Fact]
	public void DeleteGate_EarlierRuns_KeepsThem()
	{
		// Arrange
		Folders.For(42).WriteGate(new GateReport(42, "abc123", false, FixedTime.Noon, [], []), "the log", null);

		// Act
		Folders.For(42).DeleteGate();

		// Assert
		File.Exists(Path.Combine(JobsFolder, "42", "gates", "1", "gate.json")).Should().BeTrue();
	}

	[Fact]
	public void WriteGate_NoSummary_LeavesGateMdOut()
	{
		// Arrange

		// Act
		Folders.For(42).WriteGate(new GateReport(42, "abc123", true, FixedTime.Noon, [], []), "the log", summary: null);

		// Assert
		File.Exists(Folders.For(42).GateSummaryPath).Should().BeFalse();
	}

	[Fact]
	public void ReadShots_WrittenShots_ReturnsTheReportFromShotsJson()
	{
		// Arrange
		ShotReport report = new(42, [new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png")], ["/admin/users/{Id}"]);
		Folders.For(42).WriteShots(report);

		// Act
		Outcome<ShotReport> outcome = Folders.For(42).ReadShots();

		// Assert
		outcome.Value.Should().BeEquivalentTo(report);
		File.Exists(Path.Combine(JobsFolder, "42", "shots", "shots.json")).Should().BeTrue();
	}

	[Fact]
	public void ShotPath_Shot_IsItsFileInAShotsFolderThatExists()
	{
		// Arrange
		Shot shot = new("/admin/users", "dark", "blue", "admin-users-dark-blue.png");

		// Act
		string path = Folders.For(42).ShotPath(shot);

		// Assert
		path.Should().Be(Path.Combine(JobsFolder, "42", "shots", "admin-users-dark-blue.png"));
		Directory.Exists(Folders.For(42).ShotsFolder).Should().BeTrue();
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ClearShots_EarlierShotsOrNone_LeavesNoShotsFolder(bool earlier)
	{
		// Arrange
		if (earlier)
		{
			Folders.For(42).WriteShots(new ShotReport(42, [], []));
			File.WriteAllText(Path.Combine(Folders.For(42).ShotsFolder, "old.png"), "x");
		}

		// Act
		Folders.For(42).ClearShots();

		// Assert
		Directory.Exists(Folders.For(42).ShotsFolder).Should().BeFalse();
	}

	[Fact]
	public void DeleteGate_EarlierGate_RemovesItsReportAndSummary()
	{
		// Arrange
		Folders.For(42).WriteGate(new GateReport(42, "abc123", true, FixedTime.Noon, [], []), "the log", "## Checks\n");

		// Act
		Folders.For(42).DeleteGate();

		// Assert
		Folders.For(42).ReadGate().ErrorCode.Should().Be("JobFile.Missing");
		File.Exists(Folders.For(42).GateSummaryPath).Should().BeFalse();
	}

	[Fact]
	public void ReadRoute_WrittenRoute_ReturnsIt()
	{
		// Arrange
		JobRoute route = new(42, "opus", [new ReviewerAssignment(Reviewer.Code, "sonnet")]);
		Folders.For(42).WriteRoute(route);

		// Act
		Outcome<JobRoute> outcome = Folders.For(42).ReadRoute();

		// Assert
		outcome.Value.Should().BeEquivalentTo(route);
	}

	[Fact]
	public void ReadCost_WrittenCost_ReturnsIt()
	{
		// Arrange
		JobCost cost = new(42, 1.5m, [new AgentRunCost("workshop-builder", "#42 builder round 1", 10, 20, 1.5m)], []);
		Folders.For(42).WriteCost(cost);

		// Act
		Outcome<JobCost> outcome = Folders.For(42).ReadCost();

		// Assert
		outcome.Value.Should().BeEquivalentTo(cost);
	}

	[Fact]
	public void ReadReviews_ReviewersAnswers_ReadsEachByReviewerInNameOrder()
	{
		// Arrange
		Folders.For(42).WriteJob(Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Review,
			History = [new JobEvent(JobStage.Gate, JobStage.Review, FixedTime.Noon, null)],
		});
		WriteFile("review-security.json", """{ "issue": 42, "reviewer": "security", "verdict": "changes" }""");
		WriteFile("review-code.json", """{ "issue": 42, "reviewer": "code", "verdict": "pass", "findings": [] }""");
		WriteFile("review-ux.json", "not json");
		WriteFile("review-ui.json", """{ "issue": 42, "reviewer": "ui" }""");
		WriteFile("review.diff", "diff --git");

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Select(review => (review.Reviewer, review.Review.Value?.Verdict, review.Review.ErrorCode)).Should().Equal(
			("code", "pass", null),
			("security", "changes", null),
			("ui", null, "JobFile.Unreadable"),
			("ux", null, "JobFile.Unreadable"));
	}

	// A lesson is read only when an answer is saved, so one that isn't text never makes the saved review unreadable.
	[Theory]
	[InlineData("7")]
	[InlineData("""["Assert the exact value"]""")]
	[InlineData("""{ "text": "Assert the exact value" }""")]
	public void ReadReviews_LessonThatIsntText_ReadsTheVerdict(string lesson)
	{
		// Arrange
		WriteFile(
			"review-code.json",
			$$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [ { "severity": "advisory", "problem": "x", "lesson": {{lesson}} } ] }
			""");

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Select(review => (review.Reviewer, review.Review.Value?.Verdict, review.Review.ErrorCode))
			.Should().Equal(("code", "changes", null));
	}

	// A send-back for tests and a --conflict move keep the Round, so its answers stay in the folder: one from before
	// the latest move to Review judged an earlier diff.
	[Theory]
	[InlineData("tests")]
	[InlineData("conflict")]
	[InlineData("neither")]
	public void ReadReviews_AnswerWrittenBeforeTheLatestMoveToReview_IsLeftOut(string moves)
	{
		// Arrange
		JobEvent first = new(JobStage.Gate, JobStage.Review, Clock(10, 0), null);
		JobEvent latest = new(JobStage.Gate, JobStage.Review, Clock(10, 40), null);
		IReadOnlyList<JobEvent> history = moves switch
		{
			"tests" =>
			[
				first,
				new JobEvent(JobStage.Review, JobStage.Spec, Clock(10, 10), null, Tests: true),
				new JobEvent(JobStage.Spec, JobStage.Build, Clock(10, 20), null),
				new JobEvent(JobStage.Build, JobStage.Gate, Clock(10, 30), null),
				latest,
			],
			"conflict" =>
			[
				first,
				new JobEvent(JobStage.Review, JobStage.Approve, Clock(10, 10), null),
				new JobEvent(JobStage.Approve, JobStage.Build, Clock(10, 20), null, Conflict: true),
				new JobEvent(JobStage.Build, JobStage.Gate, Clock(10, 30), null),
				latest,
			],
			_ => [latest],
		};
		Folders.For(42).WriteJob(Job.Start(42, "Add User search") with { Stage = JobStage.Review, History = history });
		WriteReview("code", "changes", Clock(10, 5));
		WriteReview("security", "pass", Clock(10, 45));

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Select(review => (review.Reviewer, review.Review.Value?.Verdict)).Should().Equal(("security", "pass"));
	}

	[Fact]
	public void ReadReviews_AnswerWrittenAfterTheLatestMoveToReview_IsRead()
	{
		// Arrange
		Folders.For(42).WriteJob(Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Approve,
			History =
			[
				new JobEvent(JobStage.Gate, JobStage.Review, Clock(10, 0), null),
				new JobEvent(JobStage.Review, JobStage.Approve, Clock(10, 20), null),
			],
		});
		WriteReview("code", "pass", Clock(10, 10));

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Select(review => (review.Reviewer, review.Review.Value?.Verdict)).Should().Equal(("code", "pass"));
	}

	// The Review's answers can land in the same instant the move is recorded, and "at or after" keeps them.
	[Fact]
	public void ReadReviews_AnswerWrittenAtTheLatestMoveToReview_IsRead()
	{
		// Arrange
		Folders.For(42).WriteJob(Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Review,
			History = [new JobEvent(JobStage.Gate, JobStage.Review, Clock(10, 0), null)],
		});
		WriteReview("code", "pass", Clock(10, 0));

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Select(review => (review.Reviewer, review.Review.Value?.Verdict)).Should().Equal(("code", "pass"));
	}

	[Theory]
	[InlineData("no job")]
	[InlineData("no move to Review")]
	public void ReadReviews_NoJobOrNoMoveToReview_ReadsEveryAnswer(string job)
	{
		// Arrange
		if (job == "no move to Review")
		{
			Folders.For(42).WriteJob(Job.Start(42, "Add User search") with
			{
				Stage = JobStage.Gate,
				History =
				[
					new JobEvent(JobStage.Intake, JobStage.Spec, Clock(9, 30), null),
					new JobEvent(JobStage.Spec, JobStage.Build, Clock(9, 40), null),
					new JobEvent(JobStage.Build, JobStage.Gate, Clock(9, 50), null),
				],
			});
		}

		WriteReview("code", "pass", Clock(9, 0));

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Select(review => (review.Reviewer, review.Review.Value?.Verdict)).Should().Equal(("code", "pass"));
	}

	// Step 6.7 of the workshop skill sends findings to a person only when every critical and warning one says the spec
	// forbids its fix, so a reviewer that leaves the mark out would silently cost a round.
	[Theory]
	[InlineData("critical")]
	[InlineData("warning")]
	[InlineData("Warning")]
	public void ReadReviews_BlockingFindingWithoutSpecForbidsFix_IsUnreadable(string severity)
	{
		// Arrange
		WriteFile("review-security.json", $$"""
			{ "issue": 42, "reviewer": "security", "verdict": "changes", "findings": [
			  { "severity": "{{severity}}", "file": "a.cs", "line": 1, "problem": "p", "fix": "f" } ] }
			""");

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Should().ContainSingle().Which.Review.Should().BeEquivalentTo(new
		{
			ErrorCode = "JobFile.Unreadable",
			Message = $"{Path.Combine(JobsFolder, "42", "review-security.json")} can't be read: "
				+ "a critical or warning finding has no specForbidsFix",
		});
	}

	[Theory]
	[InlineData("""{ "severity": "critical", "problem": "p", "specForbidsFix": false }""")]
	[InlineData("""{ "severity": "warning", "problem": "p", "specForbidsFix": true }""")]
	[InlineData("""{ "severity": "advisory", "problem": "p" }""")]
	public void ReadReviews_EveryBlockingFindingMarked_ReadsTheVerdict(string finding)
	{
		// Arrange
		WriteFile("review-ui.json", $$"""
			{ "issue": 42, "reviewer": "ui", "verdict": "changes", "findings": [{{finding}}] }
			""");

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Should().ContainSingle().Which.Review.Value.Should().Be(new Review("changes"));
	}

	// A mistyped instances or repeats is the reviewer's slip on an optional field, so it mustn't cost the verdict.
	[Theory]
	[InlineData("\"instances\": \"src/A.cs:12\"")]
	[InlineData("\"repeats\": \"two\"")]
	public void ReadReviews_MalformedInstancesOrRepeats_ReadsTheVerdict(string field)
	{
		// Arrange
		WriteFile("review-code.json", $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes", "findings": [
			  { "severity": "warning", "problem": "p", "specForbidsFix": false, {{field}} } ] }
			""");

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Should().ContainSingle().Which.Review.Value.Should().Be(new Review("changes"));
	}

	[Theory]
	[InlineData(", \"instances\": [\"src/A.cs:12\", \"Kestrel:Endpoints\"], \"repeats\": 1",
		new[] { "src/A.cs:12", "Kestrel:Endpoints" }, 1)]
	[InlineData("", new string[0], null)]
	public void ReadAnswers_FindingWithOrWithoutInstancesAndRepeats_CarriesThemOntoTheFinding(
		string fields, string[] instances, int? repeats)
	{
		// Arrange
		WriteFile("review-security.json", $$"""
			{ "issue": 42, "reviewer": "security", "verdict": "changes", "findings": [
			  { "severity": "warning", "problem": "p", "specForbidsFix": false{{fields}} } ] }
			""");

		// Act
		JobAnswers answers = Folders.For(42).ReadAnswers(2);

		// Assert
		ReviewFinding finding = answers.Findings.Should().ContainSingle().Subject;
		finding.Instances.Should().Equal(instances);
		finding.Repeats.Should().Be(repeats);
	}

	[Theory]
	[InlineData("\"instances\": \"src/A.cs:12\"", new string[0])]
	[InlineData("\"instances\": [3, \"src/A.cs:12\", null]", new[] { "src/A.cs:12" })]
	[InlineData("\"repeats\": \"two\"", new string[0])]
	[InlineData("\"repeats\": 0", new string[0])]
	[InlineData("\"repeats\": 2", new string[0])]
	[InlineData("\"repeats\": 1.5", new string[0])]
	[InlineData("\"repeats\": [1]", new string[0])]
	public void ReadAnswers_MalformedInstancesOrRepeats_ReadsTheFindingWithoutThem(string field, string[] instances)
	{
		// Arrange
		WriteFile("review-security.json", $$"""
			{ "issue": 42, "reviewer": "security", "verdict": "changes", "findings": [
			  { "severity": "warning", "problem": "p", "specForbidsFix": false, {{field}} } ] }
			""");

		// Act
		JobAnswers answers = Folders.For(42).ReadAnswers(2);

		// Assert
		answers.Unreadable.Should().BeEmpty();
		ReviewFinding finding = answers.Findings.Should().ContainSingle().Subject;
		finding.Severity.Should().Be("warning");
		finding.Problem.Should().Be("p");
		finding.Instances.Should().Equal(instances);
		finding.Repeats.Should().BeNull();
	}

	[Fact]
	public void RoundFolder_Round_IsItsFolderUnderRounds()
	{
		// Arrange

		// Act
		string folder = Folders.For(42).RoundFolder(2);

		// Assert
		folder.Should().Be(Path.Combine(JobsFolder, "42", "rounds", "2"));
	}

	[Fact]
	public void ArchiveRound_ReviewsAndApproval_MovesThemIntoTheRoundsFolderAndLeavesTheRest()
	{
		// Arrange
		WriteFile("review-code.json", """{ "issue": 42, "reviewer": "code", "verdict": "changes" }""");
		WriteFile("review-security.json", """{ "issue": 42, "reviewer": "security", "verdict": "pass" }""");
		WriteFile("approval.json", """{ "issue": 42, "decision": "changes", "mustFix": [] }""");
		WriteFile("review.diff", "diff --git");
		WriteFile("build.md", "# Build");

		// Act
		Folders.For(42).ArchiveRound(1);

		// Assert
		string round = Path.Combine(JobsFolder, "42", "rounds", "1");
		Directory.EnumerateFiles(round).Select(Path.GetFileName).Order(StringComparer.Ordinal).Should()
			.Equal("approval.json", "review-code.json", "review-security.json");
		File.ReadAllText(Path.Combine(round, "review-code.json")).Should()
			.Be("""{ "issue": 42, "reviewer": "code", "verdict": "changes" }""");
		Directory.EnumerateFiles(Path.Combine(JobsFolder, "42")).Select(Path.GetFileName).Order(StringComparer.Ordinal)
			.Should().Equal("build.md", "review.diff");
	}

	[Fact]
	public void ArchiveRound_RoundAlreadyFiled_ReplacesItsCopies()
	{
		// Arrange
		WriteFile("rounds/1/review-code.json", "old");
		WriteFile("review-code.json", "new");

		// Act
		Folders.For(42).ArchiveRound(1);

		// Assert
		File.ReadAllText(Path.Combine(JobsFolder, "42", "rounds", "1", "review-code.json")).Should().Be("new");
	}

	[Fact]
	public void ArchiveRound_NothingToFile_CreatesNoRoundsFolder()
	{
		// Arrange
		WriteFile("build.md", "# Build");

		// Act
		Folders.For(42).ArchiveRound(1);

		// Assert
		Directory.Exists(Path.Combine(JobsFolder, "42", "rounds")).Should().BeFalse();
	}

	[Fact]
	public void ReadApproval_ApproversAnswer_ReadsItsDecision()
	{
		// Arrange
		WriteFile("approval.json", """{ "decision": "escalate", "risks": ["src/A.cs: keeps access", null] }""");

		// Act
		Outcome<Approval> outcome = Folders.For(42).ReadApproval();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new Approval("escalate", ["src/A.cs: keeps access"]));
	}

	[Fact]
	public void ReadApproval_AnswerWithoutRisks_ReadsThemAsEmpty()
	{
		// Arrange
		WriteFile("approval.json", """{ "issue": 42, "decision": "approve", "mustFix": [] }""");

		// Act
		Outcome<Approval> outcome = Folders.For(42).ReadApproval();

		// Assert
		outcome.Value!.Risks.Should().BeEmpty();
	}

	[Fact]
	public void ReadApproval_NoDecision_FailsWithUnreadable()
	{
		// Arrange
		WriteFile("approval.json", """{ "issue": 42 }""");

		// Act
		Outcome<Approval> outcome = Folders.For(42).ReadApproval();

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unreadable");
	}

	[Fact]
	public void ReadBaseline_WrittenBaseline_ReturnsIt()
	{
		// Arrange
		Folders.WriteBaseline(new TestBaseline("abc123", 1529));

		// Act
		Outcome<TestBaseline> outcome = Folders.ReadBaseline();

		// Assert
		outcome.Value.Should().Be(new TestBaseline("abc123", 1529));
	}

	[Theory]
	[InlineData("job.json")]
	[InlineData("intake.json")]
	[InlineData("gate.json")]
	[InlineData("route.json")]
	[InlineData("approval.json")]
	[InlineData("cost.json")]
	[InlineData("shots/shots.json")]
	[InlineData("main-tests.json")]
	public void Read_FileThatIsntItsJson_FailsWithUnreadableNamingIt(string name)
	{
		// Arrange
		if (name == "main-tests.json")
		{
			Directory.CreateDirectory(JobsFolder);
			File.WriteAllText(Path.Combine(JobsFolder, name), "{ not json");
		}
		else
		{
			WriteFile(name, "{ not json");
		}

		// Act
		(string? code, string? message) = Read(name);

		// Assert
		code.Should().Be("JobFile.Unreadable");
		message.Should().Contain(name);
	}

	[Theory]
	[InlineData("intake.json")]
	[InlineData("gate.json")]
	[InlineData("route.json")]
	[InlineData("approval.json")]
	[InlineData("cost.json")]
	[InlineData("shots/shots.json")]
	[InlineData("main-tests.json")]
	public void Read_NoFile_FailsWithMissingNamingIt(string name)
	{
		// Arrange

		// Act
		(string? code, string? message) = Read(name);

		// Assert
		code.Should().Be("JobFile.Missing");
		message.Should().Contain(name);
	}

	[Fact]
	public void ReadTextFiles_JobsFolder_ReadsItsMarkdownAndJsonButNotJobJsonOrSubfolders()
	{
		// Arrange
		Folders.For(42).WriteJob(Job.Start(42, "Add User search"));
		WriteFile("spec.md", "# Spec");
		WriteFile("approval.json", "{}");
		WriteFile("review.diff", "diff");
		WriteFile("gate.log", "log");
		WriteFile("shots/shots.json", "{}");

		// Act
		IReadOnlyList<JobFile> files = Folders.For(42).ReadTextFiles();

		// Assert
		files.Should().Equal(new JobFile("approval.json", "{}"), new JobFile("spec.md", "# Spec"));
	}

	[Fact]
	public void ReadReviews_NoFolder_ReturnsNone()
	{
		// Arrange

		// Act
		IReadOnlyList<ReviewAnswer> reviews = Folders.For(42).ReadReviews();

		// Assert
		reviews.Should().BeEmpty();
	}

	[Theory]
	[InlineData(null)]
	[InlineData("2026-12-07T01:30:00.0000000+00:00")]
	// After the file was made, so a creation time, which is never later than the last write, can't pass for it.
	[InlineData("2099-01-01T00:00:00.0000000+00:00")]
	public void BuildWrittenAt_BuildNotes_GivesTheirLastWriteTimeOrNull(string? expected)
	{
		// Arrange
		WriteFile("spec.md", "# Spec");
		WriteFile("approval.json", """{ "decision": "approve" }""");
		File.SetLastWriteTimeUtc(
			Path.Combine(JobsFolder, "42", "spec.md"), new DateTime(2026, 12, 7, 1, 10, 0, DateTimeKind.Utc));
		File.SetLastWriteTimeUtc(
			Path.Combine(JobsFolder, "42", "approval.json"), new DateTime(2026, 12, 7, 2, 0, 0, DateTimeKind.Utc));
		if (expected is not null)
		{
			WriteFile("build.md", "# Build");
			File.SetLastWriteTimeUtc(
				Path.Combine(JobsFolder, "42", "build.md"),
				DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture).UtcDateTime);
		}

		// Act
		DateTimeOffset? at = Folders.For(42).BuildWrittenAt();

		// Assert
		at?.ToString("o", CultureInfo.InvariantCulture).Should().Be(expected);
		(at is null).Should().Be(expected is null);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("2026-12-07T01:30:00.0000000+00:00")]
	// After the file was made, so a creation time, which is never later than the last write, can't pass for it.
	[InlineData("2099-01-01T00:00:00.0000000+00:00")]
	public void ResearchWrittenAt_ResearchQuestions_GivesTheirLastWriteTimeOrNull(string? expected)
	{
		// Arrange
		WriteFile("spec.md", "# Spec");
		WriteFile("build.md", "# Build");
		File.SetLastWriteTimeUtc(
			Path.Combine(JobsFolder, "42", "spec.md"), new DateTime(2026, 12, 7, 1, 10, 0, DateTimeKind.Utc));
		File.SetLastWriteTimeUtc(
			Path.Combine(JobsFolder, "42", "build.md"), new DateTime(2026, 12, 7, 2, 0, 0, DateTimeKind.Utc));
		if (expected is not null)
		{
			WriteFile(JobFolder.ResearchQuestionsFile, """{ "questions": [] }""");
			File.SetLastWriteTimeUtc(
				Path.Combine(JobsFolder, "42", JobFolder.ResearchQuestionsFile),
				DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture).UtcDateTime);
		}

		// Act
		DateTimeOffset? at = Folders.For(42).ResearchWrittenAt();

		// Assert
		at?.ToString("o", CultureInfo.InvariantCulture).Should().Be(expected);
		(at is null).Should().Be(expected is null);
	}

	private (string? Code, string? Message) Read(string name)
	{
		JobFolder folder = Folders.For(42);
		return name switch
		{
			"job.json" => (folder.ReadJob().ErrorCode, folder.ReadJob().Message),
			"intake.json" => (folder.ReadIntake().ErrorCode, folder.ReadIntake().Message),
			"gate.json" => (folder.ReadGate().ErrorCode, folder.ReadGate().Message),
			"route.json" => (folder.ReadRoute().ErrorCode, folder.ReadRoute().Message),
			"approval.json" => (folder.ReadApproval().ErrorCode, folder.ReadApproval().Message),
			"cost.json" => (folder.ReadCost().ErrorCode, folder.ReadCost().Message),
			"shots/shots.json" => (folder.ReadShots().ErrorCode, folder.ReadShots().Message),
			_ => (Folders.ReadBaseline().ErrorCode, Folders.ReadBaseline().Message),
		};
	}

	private static DateTimeOffset Clock(int hour, int minute)
	{
		return new DateTimeOffset(2026, 12, 6, hour, minute, 0, TimeSpan.Zero);
	}

	private void WriteReview(string reviewer, string verdict, DateTimeOffset writtenAt)
	{
		string name = $"review-{reviewer}.json";
		WriteFile(name, $$"""{ "issue": 42, "reviewer": "{{reviewer}}", "verdict": "{{verdict}}", "findings": [] }""");
		File.SetLastWriteTimeUtc(Path.Combine(JobsFolder, "42", name), writtenAt.UtcDateTime);
	}

	private void WriteFile(string name, string text)
	{
		string path = Path.Combine(JobsFolder, "42", name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // Every name is a file under the job's folder.
		File.WriteAllText(path, text);
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("null")]
	[InlineData("""{ "question": "Merge?", "options": [], "suggested": 0, "why": "w" }""")]
	[InlineData("""{ "question": "Merge?", "options": [ { "label": "a", "say": "a" }, null ], "suggested": 0 }""")]
	[InlineData("""{ "question": "Merge?", "options": [ { "say": "a" }, { "label": "b" } ], "suggested": 0 }""")]
	[InlineData("""{ "question": "Merge?", "options": [ { "say": "a" }, { "say": "b" } ], "suggested": 2 }""")]
	[InlineData("""{ "question": "\ud800", "options": [ { "say": "a" } ], "suggested": 0 }""")]
	[InlineData("""{ "question": "Merge?", "options": [ { "say": "go \u202Eahead" } ], "suggested": 0 }""")]
	[InlineData("""{ "question": "Mer\u200Bge?", "options": [ { "say": "a" } ], "suggested": 0 }""")]
	public void ReadQuestion_FileThatIsntAValidQuestion_FailsWithUnreadable(string text)
	{
		// Arrange
		WriteFile("question.json", text);

		// Act
		Outcome<JobQuestion> read = Folders.For(42).ReadQuestion();

		// Assert
		read.Value.Should().BeNull();
		read.ErrorCode.Should().Be("JobFile.Unreadable");
		read.Message.Should().StartWith($"{Path.Combine(JobsFolder, "42", "question.json")} can't be read: ");
	}

	[Theory]
	[InlineData(UnopenableFile.Folder)]
	[InlineData(UnopenableFile.NoPermission)]
	[InlineData(UnopenableFile.Held)]
	public void ReadQuestion_FileThatCantBeOpened_FailsWithUnreadable(string fault)
	{
		// Arrange
		Folders.For(42).WriteQuestion(
			new JobQuestion("Merge it now?", [new QuestionOption("Go ahead", "go ahead")], 0, null));
		string path = Path.Combine(JobsFolder, "42", "question.json");
		using UnopenableFile unopenable = new(path, fault);

		// Act
		Outcome<JobQuestion> read = Folders.For(42).ReadQuestion();

		// Assert
		read.Value.Should().BeNull();
		read.ErrorCode.Should().Be("JobFile.Unreadable");
		read.Message.Should().StartWith($"{path} can't be read: ");
	}

	// The last row's link goes through a linked folder and up again, so its text names a plain file, not the pipe.
	[Theory]
	[MemberData(nameof(NotPlainFiles))]
	[InlineData("link through a linked folder to a pipe of mode 0444")]
	public async Task ReadQuestion_NotAPlainFileInItsPlace_FailsWithUnreadableWithoutWaiting(string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		await PutInPlaceAsync(QuestionPath, what);

		// Act
		Outcome<JobQuestion> read = await PlantedFiles.WithinPipeWaitAsync(() => Folders.For(42).ReadQuestion());

		// Assert
		read.Value.Should().BeNull();
		read.ErrorCode.Should().Be("JobFile.Unreadable");
		read.Message.Should().StartWith($"{QuestionPath} can't be read: ");
	}

	[Theory]
	[MemberData(nameof(PlainFiles))]
	public void ReadQuestion_PlainFileReadOnlyOrBehindALink_GivesTheQuestion(string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		PutPlain("question.json", what, EarlierText);

		// Act
		Outcome<JobQuestion> read = Folders.For(42).ReadQuestion();

		// Assert
		read.Value.Should().Be(s_earlier);
	}

	[Theory]
	[MemberData(nameof(NotPlainFilesOrADevice))]
	public async Task WriteQuestion_NotAPlainFileInItsPlace_FailsWithUnwritableAndLeavesIt(string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		await PutInPlaceAsync(QuestionPath, what);
		string folder = Path.Combine(JobsFolder, "42");
		string[] entries = Directory.GetFileSystemEntries(folder);
		string? target = new FileInfo(QuestionPath).LinkTarget;

		// Act
		Outcome<bool> written = await PlantedFiles.WithinPipeWaitAsync(() => Folders.For(42).WriteQuestion(s_new));

		// Assert
		written.ErrorCode.Should().Be("JobFile.Unwritable");
		written.Message.Should().StartWith($"{QuestionPath} can't be written: ");
		Directory.GetFileSystemEntries(folder).Should().BeEquivalentTo(entries);
		new FileInfo(QuestionPath).LinkTarget.Should().Be(target);
		(await PlantedFiles.IsPipeAsync(QuestionPath)).Should().Be(what.Contains("pipe", StringComparison.Ordinal));
		Path.Exists(MissingFile).Should().BeFalse();
	}

	[Theory]
	[MemberData(nameof(PlainFiles))]
	public void WriteQuestion_PlainFileReadOnlyOrBehindALink_SavesTheNewQuestion(string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		string file = PutPlain("question.json", what, EarlierText);

		// Act
		Outcome<bool> written = Folders.For(42).WriteQuestion(s_new);

		// Assert
		written.Value.Should().BeTrue();
		Folders.For(42).ReadQuestion().Value.Should().Be(s_new);
		new FileInfo(QuestionPath).LinkTarget.Should().BeNull();
		if (file != QuestionPath)
		{
			File.ReadAllText(file).Should().Be(EarlierText);
		}
	}

	[Theory]
	[MemberData(nameof(NotPlainFilesOrADevice))]
	public async Task ReadTextFiles_QuestionNotAPlainFile_LeavesOnlyItOut(string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		WriteFile("spec.md", "# Spec"); // First, so the folder's own order isn't the names' order.
		WriteFile("intake.json", """{ "kind": "fix" }""");
		await PutInPlaceAsync(QuestionPath, what);

		// Act
		IReadOnlyList<JobFile> files = await PlantedFiles.WithinPipeWaitAsync(() => Folders.For(42).ReadTextFiles());

		// Assert
		files.Should().Equal(new JobFile("intake.json", """{ "kind": "fix" }"""), new JobFile("spec.md", "# Spec"));
	}

	[Theory]
	[InlineData("question.json", "file of mode 0444", true)]
	[InlineData("spec.md", "file of mode 0444", true)]
	[InlineData("approval.json", "file of mode 0444", true)]
	[InlineData("question.json", "link to a file", false)]
	[InlineData("spec.md", "link to a file", false)]
	[InlineData("approval.json", "link to a file", false)]
	[InlineData("question.json", "link to a file of mode 0444", false)]
	[InlineData("spec.md", "link to a file of mode 0444", false)]
	[InlineData("approval.json", "link to a file of mode 0444", false)]
	[InlineData("spec.md", "link to the file beside it", false)]
	[InlineData("spec.md", "link to a missing file", false)]
	[InlineData("spec.md", "link to itself", false)]
	public async Task ReadTextFiles_ReadOnlyFileOrLink_ListsOnlyThePlainFile(string name, string what, bool listed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(what);
		WriteFile("a.md", "# Beside");
		string path = Path.Combine(JobsFolder, "42", name);
		if (what == "link to the file beside it")
		{
			Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
			File.CreateSymbolicLink(path, Path.Combine(JobsFolder, "42", "a.md"));
		}
		else if (what is "link to a missing file" or "link to itself")
		{
			await PutInPlaceAsync(path, what);
		}
		else
		{
			PutPlain(name, what, "its text");
		}

		JobFile[] expected = listed ? [new("a.md", "# Beside"), new(name, "its text")] : [new("a.md", "# Beside")];

		// Act
		IReadOnlyList<JobFile> files = Folders.For(42).ReadTextFiles();

		// Assert
		files.Should().Equal(expected);
	}

	[Theory]
	[InlineData("job.json", "pipe")]
	[InlineData("intake.json", "pipe")]
	[InlineData("gate.json", "pipe")]
	[InlineData("route.json", "pipe")]
	[InlineData("approval.json", "pipe")]
	[InlineData("cost.json", "pipe")]
	[InlineData("shots/shots.json", "pipe")]
	[InlineData("../main-tests.json", "pipe")]
	[InlineData("research-questions.json", "pipe")]
	[InlineData("review-code.json", "pipe")]
	[InlineData("../test-lessons.json", "pipe")]
	[InlineData("intake.json", "pipe of mode 0444")]
	[InlineData("intake.json", "link to a pipe")]
	[InlineData("intake.json", "link to a pipe of mode 0444")]
	[InlineData("job.json", "socket")]
	[InlineData("intake.json", "socket")]
	[InlineData("../main-tests.json", "socket")]
	[InlineData("intake.json", "link to a socket")]
	[InlineData("intake.json", "link to itself")]
	public async Task Read_NamedPipeInTheFilesPlace_FailsWithUnreadableWithoutWaiting(string name, string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(what);
		string path = Path.GetFullPath(Path.Combine(JobsFolder, "42", name));
		await PutInPlaceAsync(path, what);

		// Act
		(string? code, string? message) = await PlantedFiles.WithinPipeWaitAsync(() => FailureOf(name));

		// Assert
		code.Should().Be("JobFile.Unreadable");
		message.Should().StartWith($"{path} can't be read: ");
	}

	[Theory]
	[MemberData(nameof(PipesByRead))]
	public async Task ReadTextOrHash_NamedPipeInTheFilesPlace_ReadsAsNoneWithoutWaiting(
		string read, string name, string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(what);
		WriteFile("a.md", "# Beside");
		await PutInPlaceAsync(Path.Combine(JobsFolder, "42", name), what);

		// Act
		string? given = await PlantedFiles.WithinPipeWaitAsync(() => ReadBy(read));

		// Assert
		given.Should().Be(read == "ReadTextFiles" ? "a.md: # Beside" : null);
	}

	// The marked file's hash is sha256sum's over the bytes EF BB BF 7B 7D.
	[Theory]
	[InlineData("JobJson.Read", "intake.json", """{ "kind": "fix" }""", "file of mode 0444", "Fix")]
	[InlineData("JobJson.Read", "intake.json", """{ "kind": "fix" }""", "file with a byte order mark", "Fix")]
	[InlineData("JobJson.Read", "intake.json", """{ "kind": "fix" }""", "link to a file of mode 0444", "Fix")]
	[InlineData(
		"IntakeFingerprint", "intake.json", "{}", "file of mode 0444",
		"44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a")]
	[InlineData(
		"IntakeFingerprint", "intake.json", "{}", "file with a byte order mark",
		"aa25e978046d680ef8740d837e6de5bc1e2a2dc6089dbda1012544b538d53f65")]
	[InlineData(
		"IntakeFingerprint", "intake.json", "{}", "link to a file of mode 0444",
		"44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a")]
	[InlineData("ReadSpec", "spec.md", "# Spec", "file of mode 0444", "# Spec")]
	[InlineData("ReadSpec", "spec.md", "# Spec", "file with a byte order mark", "# Spec")]
	[InlineData("ReadSpec", "spec.md", "# Spec", "link to a file of mode 0444", "# Spec")]
	[InlineData("ReadBuildNotes", "build.md", "# Build", "file of mode 0444", "# Build")]
	[InlineData("ReadBuildNotes", "build.md", "# Build", "file with a byte order mark", "# Build")]
	[InlineData("ReadBuildNotes", "build.md", "# Build", "link to a file of mode 0444", "# Build")]
	[InlineData("ReadTextFiles", "spec.md", "# Spec", "file of mode 0444", "spec.md: # Spec")]
	[InlineData("ReadTextFiles", "spec.md", "# Spec", "file with a byte order mark", "spec.md: # Spec")]
	[InlineData("ReadChecksSummary", Results + "summary.md", "## Checks\n", "file of mode 0444", "## Checks\n")]
	[InlineData(
		"ReadFlakyTests", Results + "flaky.tsv", "UI.Tests.Unit\tUI.Tests.Unit.PageTests.Loads\n", "file of mode 0444",
		"UI.Tests.Unit: UI.Tests.Unit.PageTests.Loads")]
	public void ReadTextOrHash_PlainFileReadOnlyOrWithAMark_ReadsIt(
		string read, string name, string text, string what, string expected)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		PutPlain(name, what, text);

		// Act
		string? given = ReadBy(read);

		// Assert
		given.Should().Be(expected);
	}

	[Theory]
	[InlineData("a pipe")]
	[InlineData("a file")]
	public async Task IntakeFingerprint_FileSwappedAfterTheLook_GivesTheJudgedFilesHash(string with)
	{
		// Arrange
		WriteFile("intake.json", "{}");
		Action swap = await PlantedFiles.SwapAsync(
			Path.Combine(JobsFolder, "42", "intake.json"), with, """{ "kind": "fix" }""", _root.Path);

		// Act
		string? hash = await PlantedFiles.WithinPipeWaitAsync(() => Folders.For(42).IntakeFingerprint(swap));

		// Assert
		hash.Should().Be("44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a");
	}

	[Fact]
	public void WriteQuestion_EmptyFileItsUserMayNotWrite_FailsWithUnwritableAndLeavesIt()
	{
		// Arrange
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root writes to any file.");
		string file = PutPlain("question.json", "file of mode 0444", string.Empty);

		// Act
		Outcome<bool> written = Folders.For(42).WriteQuestion(s_new);

		// Assert
		written.ErrorCode.Should().Be("JobFile.Unwritable");
		written.Message.Should().StartWith($"{QuestionPath} can't be written: ");
		new FileInfo(file).Length.Should().Be(0);
		if (!OperatingSystem.IsWindows())
		{
			File.GetUnixFileMode(file).Should().Be(
				UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
		}

		Directory.GetFileSystemEntries(Path.Combine(JobsFolder, "42")).Should().Equal(QuestionPath);
	}

	[Theory]
	[InlineData(2001, 1)]
	[InlineData(6, 11)]
	public void ReadQuestion_FileOverALimit_FailsWithUnreadable(int length, int options)
	{
		// Arrange
		string listed = string.Join(", ", Enumerable.Repeat("""{ "say": "a" }""", options));
		WriteFile(
			"question.json",
			$$"""{ "question": "{{new string('q', length)}}", "options": [ {{listed}} ], "suggested": 0 }""");

		// Act
		Outcome<JobQuestion> read = Folders.For(42).ReadQuestion();

		// Assert
		read.Value.Should().BeNull();
		read.ErrorCode.Should().Be("JobFile.Unreadable");
	}

	[Theory]
	[InlineData("job.json")]
	[InlineData("review-code.json")]
	public void Write_ALinkAtThePathsTmpName_SavesTheFileAndLeavesTheLinksTarget(string name)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		string other = Path.Combine(_root.Path, "other.txt");
		File.WriteAllText(other, "theirs");
		WriteFile(name, "earlier");
		string path = Path.Combine(JobsFolder, "42", name);
		File.CreateSymbolicLink($"{path}.tmp", other);

		// Act
		Save(name);

		// Assert
		new FileInfo(path).LinkTarget.Should().BeNull();
		File.ReadAllText(path).Should().Contain("the new content");
		File.ReadAllText(other).Should().Be("theirs");
	}

	[Theory]
	[InlineData("job.json", "job.json")]
	[InlineData("review-code.json", "review-code.json")]
	[InlineData("intake.json", "intake-1.json")]
	public void Write_ThatFails_LeavesNoTemporaryFile(string name, string blocked)
	{
		// Arrange
		if (name != blocked)
		{
			WriteFile(name, "earlier");
		}

		WriteFile(Path.Combine(blocked, "kept.txt"), "kept");
		string folder = Path.Combine(JobsFolder, "42");
		string[] before = Contents(folder);

		// Act
		Exception? thrown = Record.Exception(() => Save(name));

		// Assert
		(thrown is IOException or UnauthorizedAccessException).Should().BeTrue("the save failed, and says so");
		Contents(folder).Should().Equal(before);
	}

	[Theory]
	[MemberData(nameof(LinkedGateInputs))]
	public void ReadGateInputs_LinkOrLinkedFolder_ReadsAsNone(string read, string file, string linked, bool targetExists)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		string path = Path.Combine(_root.Path, file);
		string elsewhere = Path.Combine(_root.Path, "elsewhere");
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // The file is always in a folder of these.
		File.WriteAllText(
			path,
			"UI.Tests.Unit\tUI.Tests.Unit.PageTests.Loads\nDomain.Tests.Unit\tDomain.Tests.Unit.ClockTests.Ticks\n");
		if (linked != file)
		{
			_ = new LinkedFolder(Path.Combine(_root.Path, linked), elsewhere);
		}
		else
		{
			File.Move(path, elsewhere);
			File.CreateSymbolicLink(path, targetExists ? elsewhere : MissingFile);
		}

		// Act
		string? given = ReadBy(read);

		// Assert
		given.Should().Be(read == "ReadFlakyTests" ? string.Empty : null);
	}

	[Theory]
	[InlineData("ReadChecksSummary", "summary.md", "pipe")]
	[InlineData("ReadChecksSummary", "summary.md", "pipe of mode 0444")]
	[InlineData("ReadChecksSummary", "summary.md", "link to a pipe")]
	[InlineData("ReadFlakyTests", "flaky.tsv", "pipe")]
	[InlineData("ReadFlakyTests", "flaky.tsv", "pipe of mode 0444")]
	[InlineData("ReadFlakyTests", "flaky.tsv", "link to a pipe")]
	[InlineData("ReadChecksSummary", "summary.md", "socket")]
	[InlineData("ReadFlakyTests", "flaky.tsv", "socket")]
	public async Task ReadTestResults_NotAPlainFileInTheFilesPlace_ReadsAsNoneWithoutWaiting(
		string read, string name, string what)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(what);
		await PutInPlaceAsync(Path.GetFullPath(Path.Combine(JobsFolder, "42", Results + name)), what);

		// Act
		string? given = await PlantedFiles.WithinPipeWaitAsync(() => ReadBy(read));

		// Assert
		given.Should().Be(read == "ReadFlakyTests" ? string.Empty : null);
	}

	[Theory]
	[InlineData("factory", true)]
	[InlineData("factory/jobs", true)]
	[InlineData("factory/jobs/42", true)]
	[InlineData("factory/jobs/42", false)]
	public void ReadTextFiles_LinkedFolder_GivesNothing(string linked, bool targetExists)
	{
		// Arrange
		if (targetExists)
		{
			WriteFile("spec.md", "# Spec");
			WriteFile("approval.json", """{ "decision": "approve" }""");
		}

		_ = new LinkedFolder(Path.Combine(_root.Path, linked), Path.Combine(_root.Path, "elsewhere"), targetExists);

		// Act
		IReadOnlyList<JobFile> files = Folders.For(42).ReadTextFiles();

		// Assert
		files.Should().BeEmpty();
	}

	[Theory]
	[MemberData(nameof(LinkedWrites))]
	public void Write_LinkedFolderAboveTheFile_IsRefusedAndChangesNothingInItsTarget(
		string write, string linked, bool targetExists)
	{
		// Arrange
		EarlierFiles();
		string folder = Path.Combine(_root.Path, linked);
		string target = Path.Combine(_root.Path, "elsewhere");
		if (!targetExists)
		{
			Directory.Delete(folder, recursive: true);
		}

		_ = new LinkedFolder(folder, target, targetExists);
		string[] before = LinkedFolder.Contents(_root.Path);

		// Act
		(string? code, string? message) = RefusalOf(write);

		// Assert
		code.Should().Be(
			write is "WriteQuestion" or "WriteQuestion again" or "DeleteQuestion" ? "JobFile.Unwritable" : "IOException");
		message.Should().Contain($"{folder} is a link");
		LinkedFolder.Contents(_root.Path).Should().Equal(before);
		Path.Exists(target).Should().Be(targetExists);
	}

	// The last row's shots folder is real, and holds a link to the one outside.
	[Theory]
	[InlineData("factory")]
	[InlineData("factory/jobs")]
	[InlineData("factory/jobs/42")]
	[InlineData("factory/jobs/42/shots")]
	[InlineData("factory/jobs/42/shots/inner")]
	public void ClearShots_LinkedFolder_DeletesNothingInItsTarget(string linked)
	{
		// Arrange
		bool inside = linked == "factory/jobs/42/shots/inner";
		WriteFile(inside ? "shots/inner/old.png" : "shots/old.png", "an old shot");
		WriteFile(inside ? "shots/inner/deep/older.png" : "shots/deep/older.png", "an older shot");
		string folder = Path.Combine(_root.Path, linked);
		string target = Path.Combine(_root.Path, "elsewhere");
		LinkedFolder link = new(folder, target);
		string[] before = LinkedFolder.Contents(target);

		// Act
		Action clear = Folders.For(42).ClearShots;

		// Assert
		if (inside)
		{
			clear.Should().NotThrow();
			Path.Exists(Path.Combine(JobsFolder, "42", "shots")).Should().BeFalse();
		}
		else
		{
			clear.Should().Throw<IOException>().Which.Message.Should().Contain($"{folder} is a link");
			link.ShouldBeLeftWithItsTarget();
		}

		LinkedFolder.Contents(target).Should().Equal(before);
		before.Should().Contain(entry => entry.EndsWith("old.png: an old shot", StringComparison.Ordinal))
			.And.Contain(entry => entry.EndsWith("older.png: an older shot", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("dangling link", 1, 2)]
	[InlineData("dangling link", 3, 4)]
	[InlineData("plain file", 1, 2)]
	[InlineData("link to a folder", 1, 2)]
	public void WriteGate_SomethingAtTheNextRunsNumber_KeepsTheRunInTheOneAfter(string what, int taken, int kept)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		string gates = Path.Combine(JobsFolder, "42", "gates");
		Directory.CreateDirectory(gates);
		foreach (int earlier in Enumerable.Range(1, taken - 1))
		{
			Directory.CreateDirectory(Path.Combine(gates, $"{earlier}"));
		}

		string place = Path.Combine(gates, $"{taken}");
		string target = Path.Combine(_root.Path, "elsewhere");
		if (what == "plain file")
		{
			File.WriteAllText(place, "theirs");
		}
		else
		{
			if (what == "link to a folder")
			{
				Directory.CreateDirectory(target);
			}

			Directory.CreateSymbolicLink(place, target);
		}

		// Act
		Folders.For(42).WriteGate(
			new GateReport(42, "abc123", true, FixedTime.Noon, [], []), "the log", "## Checks\n");

		// Assert
		string copy = Path.Combine(gates, $"{kept}");
		Directory.EnumerateFileSystemEntries(gates).Should().HaveCount(kept);
		File.ReadAllText(Path.Combine(copy, "gate.log")).Should().Be("the log");
		File.ReadAllText(Path.Combine(copy, "gate.md")).Should().Be("## Checks\n");
		File.ReadAllText(Path.Combine(copy, "gate.json")).Should().Contain("\"head\": \"abc123\"");
		if (what == "plain file")
		{
			File.ReadAllText(place).Should().Be("theirs");
		}
		else
		{
			new DirectoryInfo(place).LinkTarget.Should().Be(target);
			Path.Exists(target).Should().Be(what == "link to a folder");
			(Directory.Exists(target) ? Directory.GetFileSystemEntries(target) : []).Should().BeEmpty();
		}
	}

	// A command the job left running can put something else at a file's name before the run's copy is kept.
	[Theory]
	[InlineData("gate.log", "a link to a file")]
	[InlineData("gate.md", "a link to a file")]
	[InlineData("gate.json", "a link to a file")]
	[InlineData("gate.log", "a pipe")]
	[InlineData("gate.md", "a pipe")]
	[InlineData("gate.json", "a pipe")]
	public async Task WriteGate_FileSwappedBeforeTheCopyIsKept_KeepsTheRunsOwnText(string name, string with)
	{
		// Arrange
		CancellationToken token = TestContext.Current.CancellationToken;
		GateReport report = new(
			42, "abc123", false, FixedTime.Noon, [new GateFailure("Gate.Coverage", "low")], ["factory/checks.sh"]);
		Action swap = await PlantedFiles.SwapAsync(
			Path.Combine(JobsFolder, "42", name), with, "text from elsewhere", _root.Path);

		// Act
		bool written = await PlantedFiles.WithinPipeWaitAsync(() =>
		{
			Folders.For(42).WriteGate(report, "the log", "## Checks\n", swap);
			return true;
		});

		// Assert
		written.Should().BeTrue();
		string copy = Path.Combine(JobsFolder, "42", "gates", "1");
		LinkedFolder.Contents(copy).Should().HaveCount(3).And.NotContain(entry => entry.Contains(" -> "));
		(await File.ReadAllTextAsync(Path.Combine(copy, "gate.log"), token)).Should().Be("the log");
		(await File.ReadAllTextAsync(Path.Combine(copy, "gate.md"), token)).Should().Be("## Checks\n");
		string json = await File.ReadAllTextAsync(Path.Combine(copy, "gate.json"), token);
		JsonSerializer.Deserialize(json, WorkshopJson.Default.GateReport).Should().BeEquivalentTo(report);
	}

	// A file of each kind the writes replace, move or delete, all from an earlier run.
	private void EarlierFiles()
	{
		WriteFile("job.json", "the earlier job");
		WriteFile("intake.json", "the earlier intake");
		WriteFile("research-questions.json", "the earlier questions");
		WriteFile("question.json", EarlierText);
		WriteFile("route.json", "the earlier route");
		WriteFile("cost.json", "the earlier cost");
		WriteFile("review-code.json", "the earlier review");
		WriteFile("approval.json", "the earlier approval");
		WriteFile("shots/shots.json", "the earlier shots");
		WriteFile("rounds/1/review-code.json", "an older review");
		WriteFile("../main-tests.json", "the earlier count");
	}

	// How the write was refused: the code of an Outcome, or IOException when the method threw one.
	private (string? Code, string? Message) RefusalOf(string write)
	{
		JobFolder folder = Folders.For(42);
		try
		{
			switch (write)
			{
				case "WriteQuestion":
					return Of(folder.WriteQuestion(s_new));
				case "WriteQuestion again":
					return Of(folder.WriteQuestion(s_earlier));
				case "DeleteQuestion":
					return Of(folder.DeleteQuestion());
				case "WriteJob":
					folder.WriteJob(Job.Start(42, "Add User search"));
					break;
				case "WriteAnswer":
					folder.WriteAnswer(new AgentAnswerFile("intake.json", """{ "kind": "fix" }"""));
					break;
				case "WriteResearchQuestions":
					folder.WriteResearchQuestions(new ResearchQuestionSet([new ResearchQuestion("A.Package", "1.0", "Why?")]));
					break;
				case "WriteRoute":
					folder.WriteRoute(new JobRoute(42, "opus", []));
					break;
				case "WriteCost":
					folder.WriteCost(new JobCost(42, 1.25m, [], []));
					break;
				case "ArchiveRound":
					folder.ArchiveRound(1);
					break;
				case "ShotPath":
					folder.ShotPath(new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"));
					break;
				case "WriteShots":
					folder.WriteShots(new ShotReport(42, [], []));
					break;
				case "WriteBaseline":
					Folders.WriteBaseline(new TestBaseline("abc123", 10));
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(write), write, "No such write.");
			}
		}
		catch (IOException exception)
		{
			return (nameof(IOException), exception.Message);
		}

		return (null, null);

		static (string?, string?) Of(Outcome<bool> written) => (written.ErrorCode, written.Message);
	}

	// From the job's folder to its worktree's TestResults.
	private const string Results = "../../../.worktrees/42/TestResults/";

	// The text of s_earlier.
	private const string EarlierText =
		"""{ "question": "Merge it now?", "options": [ { "label": "Go ahead", "say": "go ahead" } ], "suggested": 0 }""";

	private string MissingFile => Path.Combine(_root.Path, "missing");

	// Puts one of the kinds NotPlainFiles names at the path. A link's target is outside the job's folder.
	private async Task PutInPlaceAsync(string path, string what)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no named pipes in a folder.");
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // Every path is a file under the jobs folder.
		string mode = what.EndsWith(" of mode 0444", StringComparison.Ordinal) ? "0444" : "0600";
		string target = Path.Combine(_root.Path, "pipe");
		switch (what)
		{
			case "pipe" or "pipe of mode 0444":
				await PlantedFiles.PipeAsync(path, mode);
				break;
			case "link to a pipe" or "link to a pipe of mode 0444":
				await PlantedFiles.PipeAsync(target, mode);
				File.CreateSymbolicLink(path, target);
				break;
			case "link to a link to a pipe":
				await PlantedFiles.PipeAsync(target, mode);
				string between = Path.Combine(_root.Path, "between");
				File.CreateSymbolicLink(between, target);
				File.CreateSymbolicLink(path, between);
				break;
			case "link through a linked folder to a pipe of mode 0444":
				string far = Path.Combine(_root.Path, "far");
				Directory.CreateDirectory(Path.Combine(far, "deep"));
				await PlantedFiles.PipeAsync(Path.Combine(far, "pipe"), mode);
				await File.WriteAllTextAsync(target, EarlierText, TestContext.Current.CancellationToken);
				string near = Path.Combine(_root.Path, "near");
				Directory.CreateSymbolicLink(near, Path.Combine(far, "deep"));
				File.CreateSymbolicLink(path, $"{near}/../pipe");
				break;
			case "socket":
				PlantedFiles.SocketAt(path);
				break;
			case "link to a socket":
				PlantedFiles.SocketAt(target);
				File.CreateSymbolicLink(path, target);
				break;
			case "link to itself":
				File.CreateSymbolicLink(path, path);
				break;
			case "link to a missing file":
				File.CreateSymbolicLink(path, MissingFile);
				break;
			case "link to a device":
				File.CreateSymbolicLink(path, "/dev/null");
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(what), what, "No such kind.");
		}
	}

	// Puts this text in a file of job 42, itself or behind a link, as the words say, and gives the file that holds it.
	private string PutPlain(string name, string what, string text)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes, and a link needs a privilege.");
		string path = Path.GetFullPath(Path.Combine(JobsFolder, "42", name));
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // Every name is a file below the repository's folder.
		bool link = what.StartsWith("link ", StringComparison.Ordinal);
		string file = link ? Path.Combine(_root.Path, "other.json") : path;
		File.WriteAllText(
			file, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: what == "file with a byte order mark"));
		if (what.EndsWith(" of mode 0444", StringComparison.Ordinal))
		{
			MakeReadOnly(file);
		}

		if (link)
		{
			File.CreateSymbolicLink(path, file);
		}

		return file;
	}

	private static void MakeReadOnly(string file)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
		}
	}

	// What one read of a job's file gives, as text: null for none, and each file a list holds as "<name>: <text>".
	private string? ReadBy(string read)
	{
		JobFolder folder = Folders.For(42);
		return read switch
		{
			"JobJson.Read" => folder.ReadIntake().Value?.Kind?.ToString(),
			"IntakeFingerprint" => folder.IntakeFingerprint(),
			"ReadSpec" => folder.ReadSpec(),
			"ReadBuildNotes" => folder.ReadBuildNotes(),
			"ReadTextFiles" => string.Join('\n', folder.ReadTextFiles().Select(file => $"{file.Name}: {file.Text}")),
			"ReadGateLog" => folder.ReadGateLog(),
			"ReadChecksSummary" => folder.ReadChecksSummary(),
			"ReadFlakyTests" => string.Join('\n', folder.ReadFlakyTests()),
			_ => throw new ArgumentOutOfRangeException(nameof(read), read, "No such read."),
		};
	}

	// How the public read of a JSON file of the jobs folder failed.
	private (string? Code, string? Message) FailureOf(string name)
	{
		JobFolder folder = Folders.For(42);
		return name switch
		{
			"job.json" => Of(folder.ReadJob()),
			"intake.json" => Of(folder.ReadIntake()),
			"gate.json" => Of(folder.ReadGate()),
			"route.json" => Of(folder.ReadRoute()),
			"approval.json" => Of(folder.ReadApproval()),
			"cost.json" => Of(folder.ReadCost()),
			"shots/shots.json" => Of(folder.ReadShots()),
			"../main-tests.json" => Of(Folders.ReadBaseline()),
			"research-questions.json" => Of(folder.ReadResearchQuestions()),
			"review-code.json" => Of(folder.ReadReviews().Should().ContainSingle().Subject.Review),
			"../test-lessons.json" => Of(new Pipeline(
				Folders, s_config, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(),
				new FixedTime(FixedTime.Noon)).ListLessons()),
			_ => throw new ArgumentOutOfRangeException(nameof(name), name, "No such file."),
		};

		static (string?, string?) Of<T>(Outcome<T> read) => (read.ErrorCode, read.Message);
	}

	// Saves a file of job 42 that holds the words "the new content": the job itself, or an agent's answer.
	private void Save(string name)
	{
		JobFolder folder = Folders.For(42);
		if (name == "job.json")
		{
			folder.WriteJob(Job.Start(42, "the new content"));
		}
		else
		{
			folder.WriteAnswer(new AgentAnswerFile(name, """{ "note": "the new content" }"""));
		}
	}

	// Every file and folder below the folder, a file with its text.
	private static string[] Contents(string folder)
	{
		return
		[
			.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
				.Order(StringComparer.Ordinal)
				.Select(entry => File.Exists(entry) ? $"{entry}: {File.ReadAllText(entry)}" : entry),
		];
	}
}

/// A link planted at a path where the engine writes, to a file that holds "theirs" or to one that isn't there. It skips
/// the test on Windows.
internal sealed class PlantedLink
{
	private readonly string _path;
	private readonly string _target;
	private readonly bool _targetExists;

	public PlantedLink(string path, string target, bool targetExists)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		_path = path;
		_target = target;
		_targetExists = targetExists;
		if (targetExists)
		{
			File.WriteAllText(target, "theirs");
		}

		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // Every path is a file under the jobs folder.
		File.CreateSymbolicLink(path, target);
	}

	/// Asserts that a file of its own stands in the link's place, and that nothing was written where the link led.
	public void ShouldBeReplacedAndItsTargetLeft()
	{
		File.Exists(_path).Should().BeTrue();
		new FileInfo(_path).LinkTarget.Should().BeNull("the link was replaced");
		TargetShouldBeLeft();
	}

	/// Asserts that the link still stands and leads where it did, and that nothing was written there.
	public void ShouldBeLeftWithItsTarget()
	{
		new FileInfo(_path).LinkTarget.Should().Be(_target);
		TargetShouldBeLeft();
	}

	private void TargetShouldBeLeft()
	{
		File.Exists(_target).Should().Be(_targetExists);
		if (_targetExists)
		{
			File.ReadAllText(_target).Should().Be("theirs");
		}
	}
}

/// A link planted in a folder's place, to a folder elsewhere or to one that isn't there. A folder already at the path
/// becomes the target, with all it holds. It skips the test on Windows.
internal sealed class LinkedFolder
{
	private readonly string _path;
	private readonly string _target;
	private readonly string[]? _before;

	public LinkedFolder(string path, string target, bool targetExists = true)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		_path = path;
		_target = target;
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // Every path is a folder below the repository's.
		if (Directory.Exists(path))
		{
			Directory.Move(path, target);
		}
		else if (targetExists)
		{
			Directory.CreateDirectory(target);
		}

		if (targetExists)
		{
			File.WriteAllText(Path.Combine(target, "theirs.txt"), "theirs");
			_before = Contents(target);
		}

		Directory.CreateSymbolicLink(path, target);
	}

	/// Asserts that the link still stands, and that its target holds what it did, or still isn't there.
	public void ShouldBeLeftWithItsTarget()
	{
		new DirectoryInfo(_path).LinkTarget.Should().Be(_target);
		if (_before is null)
		{
			Path.Exists(_target).Should().BeFalse();
		}
		else
		{
			Contents(_target).Should().Equal(_before);
		}
	}

	/// Everything below the folder: a file with its text, and a link with where it leads, never entered.
	public static string[] Contents(string folder)
	{
		return
		[
			.. new DirectoryInfo(folder).EnumerateFileSystemInfos()
				.OrderBy(entry => entry.Name, StringComparer.Ordinal)
				.SelectMany(entry => entry switch
				{
					{ LinkTarget: string target } => [$"{entry.FullName} -> {target}"],
					DirectoryInfo inner => [inner.FullName, .. Contents(inner.FullName)],
					_ => (string[])[$"{entry.FullName}: {File.ReadAllText(entry.FullName)}"],
				}),
		];
	}
}

/// Named pipes, and files that take another's name while it's being read.
internal static class PlantedFiles
{
	// How long a call may take before it counts as waiting on a named pipe for ever.
	private static readonly TimeSpan s_pipeWait = TimeSpan.FromSeconds(30);

	/// Makes a named pipe nobody writes to, so a reader that opens it waits for ever. It skips the test on Windows.
	public static async Task PipeAsync(string path, string mode = "0600")
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no named pipes in a folder.");
		CommandResult made = await new ProcessCommandRunner("mkfifo").RunAsync(
			["-m", mode, path], TestContext.Current.CancellationToken);
		made.ExitCode.Should().Be(0, made.Error);
	}

	/// Puts a Unix socket at the path, which no open succeeds on. It skips the test on Windows.
	public static void SocketAt(string path)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix socket file an open meets as one.");
		// A socket's path has a short limit, so it's bound right in the temporary folder and moved into place.
		string bound = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
		using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
		try
		{
			socket.Bind(new UnixDomainSocketEndPoint(bound));
		}
		catch (SocketException refused)
		{
			Assert.Skip($"The operating system binds no Unix socket at {bound}: {refused.Message}");
		}

		File.Move(bound, path);
	}

	/// Makes a "pipe", a "pipe of mode 0444", a "link to a pipe" in this folder, a "socket" or a "link to itself" at the
	/// path, in place of any file there.
	public static async Task PipeAtAsync(string path, string what, string folder)
	{
		string pipe = what == "link to a pipe" ? Path.Combine(folder, "pipe") : path;
		File.Delete(path);
		if (what == "socket")
		{
			SocketAt(path);
			return;
		}

		if (what == "link to itself")
		{
			Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
			File.CreateSymbolicLink(path, path);
			return;
		}

		await PipeAsync(pipe, what == "pipe of mode 0444" ? "0444" : "0600");
		if (pipe != path)
		{
			File.CreateSymbolicLink(path, pipe);
		}
	}

	/// Whether it's a named pipe or a link to one, asked without opening it.
	public static async Task<bool> IsPipeAsync(string path)
	{
		CommandResult asked = await new ProcessCommandRunner("test").RunAsync(
			["-p", path], TestContext.Current.CancellationToken);
		return asked.ExitCode == 0;
	}

	/// Runs it on a thread of its own, so an open that waits on a named pipe for ever fails the test and doesn't hang it.
	public static Task<T> WithinPipeWaitAsync<T>(Func<T> run)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		return Task.Run(run, cancellationToken).WaitAsync(s_pipeWait, cancellationToken);
	}

	/// Gives what renames "a pipe", "a pipe of mode 0444", "a link to a pipe", "a socket", or "a file" or "a link to a
	/// file" with this text, over the path. The other file is made in the folder first.
	public static async Task<Action> SwapAsync(string path, string with, string text, string folder)
	{
		string other = Path.Combine(folder, "swapped-in");
		switch (with)
		{
			case "a pipe":
				await PipeAsync(other);
				break;
			case "a pipe of mode 0444":
				await PipeAsync(other, "0444");
				break;
			case "a link to a pipe":
				string pipe = Path.Combine(folder, "pipe");
				await PipeAsync(pipe);
				File.CreateSymbolicLink(other, pipe);
				break;
			case "a socket":
				SocketAt(other);
				break;
			case "a link to a file":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
				string file = Path.Combine(folder, "elsewhere.txt");
				await File.WriteAllTextAsync(file, text, TestContext.Current.CancellationToken);
				File.CreateSymbolicLink(other, file);
				break;
			default:
				await File.WriteAllTextAsync(other, text, TestContext.Current.CancellationToken);
				break;
		}

		return () => File.Move(other, path, overwrite: true);
	}
}

/// A file that can't be opened until this is disposed: a folder in its place with a file in it, one its user has no
/// permission to open, or one another handle holds. It skips the test where the user can open the file all the same.
internal sealed class UnopenableFile : IDisposable
{
	public const string Folder = "a folder";

	public const string NoPermission = "no permission";

	public const string Held = "held";

	private readonly string _path;
	private readonly string _fault;
	private readonly FileStream? _held;

	public UnopenableFile(string path, string fault)
	{
		_path = path;
		_fault = fault;
		switch (fault)
		{
			case Folder:
				File.Delete(path);
				Directory.CreateDirectory(path);
				File.WriteAllText(Path.Combine(path, "kept.txt"), "kept");
				break;
			case NoPermission:
				Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root opens any file.");
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
				if (!OperatingSystem.IsWindows())
				{
					File.SetUnixFileMode(path, UnixFileMode.None);
				}

				break;
			default:
				_held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
				break;
		}
	}

	public void Dispose()
	{
		_held?.Dispose();
		if (_fault == NoPermission && !OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
		}
	}
}

/// Keeps new files out of a folder until this is disposed. It skips the test where the user can write there anyway.
internal sealed class ReadOnlyFolder : IDisposable
{
	private readonly string _path;

	public ReadOnlyFolder(string path)
	{
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root writes to any folder.");
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		_path = path;
		SetMode(UnixFileMode.UserRead | UnixFileMode.UserExecute);
	}

	public void Dispose()
	{
		SetMode(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
	}

	private void SetMode(UnixFileMode mode)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(_path, mode);
		}
	}
}
