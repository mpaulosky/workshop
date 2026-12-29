// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Xml.Linq;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Tests.Unit.Jobs;

namespace Workshop.Tests.Unit.Gates;

public sealed class GateTests : IDisposable
{
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
	private const string Base = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
	private const string Verified = "e1f2a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4";

	internal const int Issue = 42;

	// The repository the Gate's push trusts, and the address it pushes to for it.
	private const string Repository = GitBranchPushTests.Repository;
	private const string Address = GitBranchPushTests.Address;

	// A workflow whose one job gives itself a permissions block, which a test adds scopes to.
	private const string CiPath = ".github/workflows/ci.yml";
	private const string CiWorkflow = "name: CI\non: push\njobs:\n  build:\n    permissions:\n      contents: read\n";

	private readonly TempDirectory _root = new();
	private readonly TempDirectory _scratch = new();
	private readonly TempDirectory _pushes = new();
	private readonly TempDirectory _tested = new();
	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly ICommandRunner _checks = Substitute.For<ICommandRunner>();
	private readonly ICommandRunner _gh = Substitute.For<ICommandRunner>();
	private readonly FixedOrigin _origin = FixedOrigin.At(Head);
	private readonly ICommandRunner _scripts = Substitute.For<ICommandRunner>();
	private readonly IBranchChanges _branches = Substitute.For<IBranchChanges>();
	private readonly IProtectedPatch _patch = Substitute.For<IProtectedPatch>();
	private BranchChanges _changes = new(
		Head,
		Base,
		Clean: true,
		GitDiff.ParseNameStatus("M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/ProgramTests.cs\0"),
		[
			new BranchCommit("t1", ["tests/UI.Tests.Unit/ProgramTests.cs"]),
			new BranchCommit("c1", ["src/UI/Program.cs", "tests/UI.Tests.Unit/ProgramTests.cs"]),
		],
		[]);
	private readonly JobFolders _folders;
	private readonly Gate _sut;

	public GateTests()
	{
		_folders = new JobFolders(_root.Path);
		_sut = GateWith(new GitBranchPush(_git, Repository, [Repository], _pushes.Path));
		Directory.CreateDirectory(Worktree);
		// A Workshop job has a spec; this one's only criterion is one the job's tests can't prove, so it asks for no row.
		Directory.CreateDirectory(Folder.Path);
		File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), UnprovenSpec);
		Baseline(new TestBaseline(Base, 10));
		Git("status", new CommandResult(0, string.Empty, string.Empty));
		// The push makes a fresh repository and fetches the judged commit into it.
		Git("init", new CommandResult(0, string.Empty, string.Empty));
		Fetch(new CommandResult(0, string.Empty, string.Empty));
		// The worktree is on the job's own branch, which a push asks for.
		Branch(new CommandResult(0, "refs/heads/feature/42-x\n", string.Empty));
		// The tightening check's read of a file's text at a commit fails unless a test answers it.
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("cat-file")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: invalid object name\n"));
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ => Outcome<BranchChanges>.Ok(_changes));
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, PassingChecks(6, 4), string.Empty));
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, PassingChecks(6, 4), string.Empty));
	}

	private JobFolder Folder => _folders.For(Issue);

	private string Worktree => Folder.Worktree;

	public void Dispose()
	{
		_root.Dispose();
		_scratch.Dispose();
		_pushes.Dispose();
		_tested.Dispose();
	}

	[Fact]
	public async Task GateJobAsync_CleanBranchWithPassingChecks_PassesAtTheHead()
	{
		// Arrange

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Head, Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Fact]
	public async Task GateJobAsync_Checks_RunsTheMainCopyInTheWorktreeAndKeepsItsOutput()
	{
		// Arrange
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "out\n", "err\n"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "--in", Worktree })),
			Arg.Any<CancellationToken>());
		outcome.ErrorCode.Should().BeNull();
		(await File.ReadAllTextAsync(Folder.GateLogPath, TestContext.Current.CancellationToken))
			.Should().Be("out\n\n==> standard error\nerr\n");
	}

	[Fact]
	public async Task GateJobAsync_Worktree_ReadsItsBranchOnceAndCallsNoGit()
	{
		// Arrange

		// Act
		await GateAsync();

		// Assert
		await _branches.Received(1).ReadAsync(Worktree, Head, Arg.Any<CancellationToken>());
		await _git.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		await _git.DidNotReceiveWithAnyArgs().RunAsync(default!, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task GateJobAsync_ProtectedPathsChanged_FailsNamingThemAndStillRunsTheChecks()
	{
		// Arrange
		Diff("M\0factory/checks.sh\0D\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.ProtectedPath",
				"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: "
				+ "factory/checks.sh, global.json."));
		await _checks.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task GateJobAsync_ManualJobChangingProtectedPaths_ListsThemInTheReportWithoutFailing()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		Diff("M\0factory/checks.sh\0D\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		Folder.ReadGate().Value!.ProtectedChanged.Should().Equal("factory/checks.sh", "global.json");
	}

	[Fact]
	public async Task GateJobAsync_ManualJob_IsStillHeldToEveryOtherRule()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		Diff("M\0factory/checks.sh\0M\0src/UI/Program.cs\0");
		Commits(("c1", "src/UI/Program.cs\0factory/checks.sh"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.NotTestFirst");
	}

	[Fact]
	public async Task GateJobAsync_WorkshopJob_ListsNoProtectedChangesInTheReport()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Add User search"));
		Diff("M\0factory/checks.sh\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Contain("Gate.ProtectedPath");
		Folder.ReadGate().Value!.ProtectedChanged.Should().BeEmpty();
	}

	[Fact]
	public async Task GateJobAsync_HumanPathsChanged_ListsThemInTheReportWithoutFailing()
	{
		// Arrange
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Security/LocalReturnUrl.cs\0A\0tests/UI.Tests.Unit/ProgramTests.cs\0");
		Commit("c1", "src/UI/Program.cs\0src/UI/Security/LocalReturnUrl.cs");
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/UI/Security/LocalReturnUrl.cs", [1, 1]));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		Folder.ReadGate().Value!.HumanPaths.Should().Equal("src/UI/Security/LocalReturnUrl.cs");
	}

	[Fact]
	public async Task GateJobAsync_UiPathsChanged_ListsThemInTheReportWithoutFailing()
	{
		// Arrange
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Components/Pager.cs\0A\0tests/UI.Tests.Unit/ProgramTests.cs\0");
		Commit("c1", "src/UI/Program.cs\0src/UI/Components/Pager.cs");
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/UI/Components/Pager.cs", [1, 1]));
		Gate gate = new(
			_git, _branches, _checks, [], [], _folders, new FixedTime(FixedTime.Noon), _origin,
			uiPaths: ["src/UI/Components/**"]);

		// Act
		Outcome<GateRun> outcome = await gate.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		Folder.ReadGate().Value!.UiPaths.Should().Equal("src/UI/Components/Pager.cs");
	}

	[Fact]
	public async Task GateJobAsync_NoUiPathsConfigured_ListsNoneInTheReport()
	{
		// Arrange

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.UiPaths.Should().BeEmpty();
	}

	[Fact]
	public async Task GateJobAsync_ChecksRanFlakyTests_PassesAndListsThemInTheReport()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(Worktree, "TestResults"));
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, "TestResults", "flaky.tsv"),
			"UI.Tests.Unit\tUI.Tests.Unit.PageTests.Loads\nDomain.Tests.Unit\tDomain.Tests.Unit.ClockTests.Ticks\n",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
		Folder.ReadGate().Value!.FlakyTests.Should().Equal(
			"UI.Tests.Unit: UI.Tests.Unit.PageTests.Loads", "Domain.Tests.Unit: Domain.Tests.Unit.ClockTests.Ticks");
	}

	[Fact]
	public async Task GateJobAsync_NoFlakyTests_ListsNoneInTheReport()
	{
		// Arrange

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.FlakyTests.Should().BeEmpty();
	}

	[Fact]
	public async Task GateJobAsync_NoHumanPathsChanged_ListsNoneInTheReport()
	{
		// Arrange

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.HumanPaths.Should().BeEmpty();
	}

	[Fact]
	public async Task GateJobAsync_ChecksFail_FailsWithTheirExitCode()
	{
		// Arrange
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, "error CS1002\n", string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure("Gate.ChecksFailed", "factory/checks.sh exited with 1; see gate.log."));
		outcome.Value.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task GateJobAsync_UncommittedChanges_IsRefusedWithoutRunningTheChecks()
	{
		// Arrange
		Status(new CommandResult(0, " M src/UI/Program.cs\n", string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.DirtyWorktree");
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	private const string OnlyPlaceholders =
		"The worktree has only empty untracked files, such as a sandbox's placeholders: ";
	private const string Uncommitted = "The worktree has uncommitted or untracked files: ";
	private const string CommitsOnly = "; the gate judges commits only.";

	// The status's lines, the files on disk as "<kind> <path>", and the refusal. A placeholder is an untracked path
	// that is an empty plain file or a link to /dev/null, and the Gate refuses one as it does any other file.
	[Theory]
	[InlineData("?? .mcp.json\n", new[] { "empty .mcp.json" }, OnlyPlaceholders + ".mcp.json" + CommitsOnly)]
	[InlineData("?? .gitconfig\n", new[] { "null .gitconfig" }, OnlyPlaceholders + ".gitconfig" + CommitsOnly)]
	[InlineData(
		"?? .zshrc\n?? .bashrc\n", new[] { "empty .zshrc", "null .bashrc" },
		OnlyPlaceholders + ".zshrc, .bashrc" + CommitsOnly)]
	[InlineData(
		"?? notes.txt\n?? .mcp.json\n", new[] { "byte notes.txt", "empty .mcp.json" },
		Uncommitted + "notes.txt, .mcp.json" + CommitsOnly)]
	[InlineData(
		"?? .zshrc\n?? notes.txt\n", new[] { "empty .zshrc", "byte notes.txt" },
		Uncommitted + ".zshrc, notes.txt" + CommitsOnly)]
	[InlineData(" M src/emptied.cs\n", new[] { "empty src/emptied.cs" }, Uncommitted + "src/emptied.cs" + CommitsOnly)]
	[InlineData("A  staged.txt\n", new[] { "empty staged.txt" }, Uncommitted + "staged.txt" + CommitsOnly)]
	[InlineData("?? one.txt\n", new[] { "byte one.txt" }, Uncommitted + "one.txt" + CommitsOnly)]
	[InlineData("?? away\n", new[] { "link away" }, Uncommitted + "away" + CommitsOnly)]
	[InlineData("?? dir/\n", new[] { "folder dir" }, Uncommitted + "dir/" + CommitsOnly)]
	[InlineData(
		"?? \" a\"\n", new[] { "empty  a", "empty \" a\"" }, Uncommitted + "\" a\"" + CommitsOnly)]
	[InlineData("?? a\u001b[31mb\n", new[] { "byte a\u001b[31mb" }, Uncommitted + "a [31mb" + CommitsOnly)]
	public async Task GateJobAsync_WorktreeNotClean_NamesTheFilesAndTellsPlaceholdersApart(
		string status, string[] files, string expected)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(files);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The placeholders are links to /dev/null.");
		foreach (string file in files)
		{
			InTheWorktree(file.Split(' ', 2)[0], file.Split(' ', 2)[1]);
		}

		Status(new CommandResult(0, status, string.Empty));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "Gate.DirtyWorktree", Message = expected });
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
		File.Exists(Path.Combine(Folder.Path, "gate.json")).Should().BeFalse();
	}

	// A status that fails, with or without a line, and one that lists nothing: there is no list to judge.
	[Theory]
	[InlineData(128, "?? .mcp.json\n")]
	[InlineData(128, "")]
	[InlineData(0, "")]
	public async Task GateJobAsync_WorktreeNotCleanAndItsFilesCantBeListed_StillRefusesNamingNone(
		int exitCode, string status)
	{
		// Arrange
		InTheWorktree("empty", ".mcp.json");
		Status(new CommandResult(exitCode, status, exitCode == 0 ? string.Empty : "fatal: not a git repository\n"));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Gate.DirtyWorktree",
			Message = "The worktree has uncommitted or untracked files; the gate judges commits only.",
		});
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_BranchCannotBeRead_IsRefusedAsGitFailedWithItsError()
	{
		// Arrange
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Fail("Git.Failed", "fatal: bad revision 'origin/main...HEAD'"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Gate.GitFailed",
			Message = "fatal: bad revision 'origin/main...HEAD'",
		});
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("src/UI/Program.cs\0", "tests/UI.Tests.Unit/ProgramTests.cs\0")]
	[InlineData("src/UI/Program.cs\0tests/UI.Tests.Unit/ProgramTests.cs\0", "docs/notes.md\0")]
	public async Task GateJobAsync_CodeChangedBeforeATestCommit_FailsAsNotTestFirst(string first, string second)
	{
		// Arrange
		Commit("t1", first);
		Commit("c1", second);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NotTestFirst", "Commit t1 changes src/ before any commit changes tests/; commit the tests first."));
	}

	[Fact]
	public async Task GateJobAsync_NoCodeChange_NeedsNoTestCommitOrCoverage()
	{
		// Arrange
		Diff("M\0docs/notes.md\0");
		Commits(("d1", "docs/notes.md\0"));
		File.Delete(CoveragePath);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ChangedFileUnderCovered_FailsNamingItsCoverage()
	{
		// Arrange
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Other.cs\0");
		Coverage(("src/UI/Program.cs", [1, 0, 0, 0]), ("src/UI/Other.cs", [1, 1, 1, 1, 0]), ("src/UI/Untouched.cs", [0]));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.LowCoverage", "Line coverage of these changed files is under 80%: src/UI/Program.cs (25%)."));
	}

	// A report's DTD is never fetched, so one that isn't there changes nothing.
	[Fact]
	public async Task GateJobAsync_ReportNamesAMissingLocalDtd_JudgesItsCoverage()
	{
		// Arrange
		Diff("M\0src/UI/Program.cs\0");
		Coverage(("src/UI/Program.cs", [1, 0, 0, 0]));
		string report = (await File.ReadAllTextAsync(CoveragePath, TestContext.Current.CancellationToken))
			.Replace("http://cobertura.sourceforge.net/xml/coverage-04.dtd", "missing.dtd", StringComparison.Ordinal);
		report.Should().Contain("<!DOCTYPE coverage SYSTEM \"missing.dtd\">");
		await File.WriteAllTextAsync(CoveragePath, report, TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.LowCoverage", "Line coverage of these changed files is under 80%: src/UI/Program.cs (25%)."));
	}

	[Fact]
	public async Task GateJobAsync_FileUnderSeveralClasses_CountsEachLineOnce()
	{
		// Arrange
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/UI/Program.cs", [1, 1, 1, 1, 0]));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ChangedFileOfAProjectMissingFromCoverage_FailsAsNotMeasured()
	{
		// Arrange: src/Lib.Testsupport matches checks.sh's -*.Tests* filter, so none of its files is in the report.
		Project("src/UI/UI.csproj");
		Project("src/Lib.Testsupport/Lib.Testsupport.csproj");
		Diff("M\0src/UI/Program.cs\0A\0src/Lib.Testsupport/Service.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NotMeasured",
			"These changed files' projects have no file in the merged coverage, so no test measured them: "
				+ "src/Lib.Testsupport/Service.cs. Test the project, or rename it if its assembly's name contains "
				+ ".Tests, which the coverage leaves out."));
	}

	[Fact]
	public async Task GateJobAsync_ChangedFileMissingFromCoverageInAMeasuredProject_Passes()
	{
		// Arrange: an interface has no executable lines, so the report leaves it out while it lists its project's others.
		Project("src/UI/UI.csproj");
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Services/IClock.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ChangedFileOfTheAppHost_IsNotJudgedForCoverage()
	{
		// Arrange: checks.sh leaves the AppHost (orchestration, no logic) out of the coverage on purpose.
		Project("src/UI/UI.csproj");
		Project("src/AppHost/AppHost.csproj");
		Diff("M\0src/UI/Program.cs\0M\0src/AppHost/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_AppHostTheBranchAdds_IsJudgedForCoverage()
	{
		// Arrange: a job's own AppHost.csproj, which checks.sh's -AppHost filter would drop, earns no exemption.
		Project("src/UI/UI.csproj");
		Project("src/Billing/AppHost.csproj");
		Diff("M\0src/UI/Program.cs\0A\0src/Billing/AppHost.csproj\0A\0src/Billing/Invoice.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain("src/Billing/Invoice.cs");
	}

	[Theory]
	[InlineData("""<Compile Remove="Billing/**" />""")]
	[InlineData("""<Compile Condition="'$(X)' == ''" Include="../Other/*.cs" />""")]
	[InlineData("""<compile include="../Other/*.cs" />""")]
	[InlineData("""<Compile Update="A.cs" Include="../Other/*.cs" />""")]
	[InlineData("""<PropertyGroup><enabledefaultcompileitems>false</enabledefaultcompileitems></PropertyGroup>""")]
	[InlineData("""<PropertyGroup><EnableDefaultItems>false</EnableDefaultItems></PropertyGroup>""")]
	[InlineData("""<PropertyGroup><DefaultItemExcludes>Billing/**</DefaultItemExcludes></PropertyGroup>""")]
	[InlineData("""<Target Name="T"><CreateItem Include="../Other/*.cs" /></Target>""")]
	[InlineData("""<Import Project="../Other/items.txt" />""")]
	[InlineData("""<CustomAfterMicrosoftCommonTargets>x</CustomAfterMicrosoftCommonTargets>""")]
	[InlineData("""<PropertyGroup><DirectoryBuildTargetsPath>x.txt</DirectoryBuildTargetsPath></PropertyGroup>""")]
	[InlineData("""<DefaultExcludesInProjectFolder>B/**</DefaultExcludesInProjectFolder>""")]
	public async Task GateJobAsync_ChangedBuildFileThatMovesCompileItems_JudgesEveryMissingFile(string item)
	{
		// Arrange: src/UI is measured, but the branch's project file moves its compile items, so a file missing from the
		// report may have been compiled into an assembly the coverage leaves out. MSBuild ignores the case of names and
		// the order of attributes.
		Project("src/UI/UI.csproj");
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, "src/UI/UI.csproj"),
			$"""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>{item}</ItemGroup></Project>""",
			TestContext.Current.CancellationToken);
		Diff("M\0src/UI/Program.cs\0M\0src/UI/UI.csproj\0A\0src/UI/Billing/Invoice.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain("src/UI/Billing/Invoice.cs").And.Contain("src/UI/UI.csproj");
	}

	[Fact]
	public async Task GateJobAsync_ChangedBuildFileThatOnlyUpdatesCompileItems_KeepsMissingFilesExcused()
	{
		// Arrange: Update changes an item's metadata and moves no file, so an interface missing from the report passes.
		Project("src/UI/UI.csproj");
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, "src/UI/UI.csproj"),
			"""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Update="Strings.Designer.cs" /></ItemGroup></Project>""",
			TestContext.Current.CancellationToken);
		Diff("M\0src/UI/Program.cs\0M\0src/UI/UI.csproj\0A\0src/UI/Services/IClock.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ProjectTheBranchAddsAboveAMeasuredOne_JudgesEveryMissingFile()
	{
		// Arrange: a project added in a parent folder compiles src/UI's files through its default glob, into an assembly
		// the coverage may leave out, while src/UI still looks measured.
		Project("src/UI/UI.csproj");
		Project("src/Billing.Tests.csproj");
		Diff("M\0src/UI/Program.cs\0A\0src/Billing.Tests.csproj\0A\0src/UI/Billing/Invoice.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain("src/UI/Billing/Invoice.cs").And.Contain("src/Billing.Tests.csproj");
	}

	[Fact]
	public async Task GateJobAsync_ProjectTheBranchAddsBesideOthers_KeepsMissingFilesExcused()
	{
		// Arrange: a new project beside src/UI takes none of its files, so an interface src/UI gains still passes.
		Project("src/UI/UI.csproj");
		Project("src/New/New.csproj");
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/New/Thing.cs", [1, 1]));
		Diff("M\0src/UI/Program.cs\0A\0src/New/New.csproj\0A\0src/New/Thing.cs\0A\0src/UI/Services/IClock.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ProjectTheBranchAddsWithItsOwnFiles_KeepsItsMissingFilesExcused()
	{
		// Arrange: the new project's own interface is missing from the report while its other file is measured.
		Project("src/UI/UI.csproj");
		Project("src/New/New.csproj");
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/New/Thing.cs", [1, 1]));
		Diff("M\0src/UI/Program.cs\0A\0src/New/New.csproj\0A\0src/New/Thing.cs\0A\0src/New/IThing.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ChangedSharedItemsFileThatMovesCompileItems_JudgesEveryMissingFile()
	{
		// Arrange: a shared project's .projitems carries Compile items as a .csproj does.
		Project("src/UI/UI.csproj");
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, "src/UI/Shared.projitems"),
			"""<Project><ItemGroup><Compile Include="../Other/*.cs" /></ItemGroup></Project>""",
			TestContext.Current.CancellationToken);
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Shared.projitems\0A\0src/UI/Billing/Invoice.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain("src/UI/Shared.projitems");
	}

	[Theory]
	[InlineData("src/UI/UI.csproj.user")]
	[InlineData("src/Directory.Build.rsp")]
	[InlineData("src/UI/UI.CSPROJ")]
	public async Task GateJobAsync_ChangedBuildFileMSBuildReadsUnasked_JudgesEveryMissingFile(string buildFile)
	{
		// Arrange: MSBuild reads a project's .user file and a Directory.Build.rsp by itself, and either can move items.
		Project("src/UI/UI.csproj");
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, buildFile),
			"""<Project><ItemGroup><Compile Remove="Billing/**" /></ItemGroup></Project>""",
			TestContext.Current.CancellationToken);
		Diff($"M\0src/UI/Program.cs\0A\0{buildFile}\0A\0src/UI/Billing/Invoice.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain(buildFile);
	}

	[Fact]
	public async Task GateJobAsync_ChangedFileUnderANestedObjFolder_IsJudgedForCoverage()
	{
		// Arrange: checks.sh's -**/obj/** file filter drops it from the report, though src/UI's glob still compiles it.
		Project("src/UI/UI.csproj");
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Billing/obj/Invoice.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain("src/UI/Billing/obj/Invoice.cs");
	}

	[Fact]
	public async Task GateJobAsync_ChangedNonCSharpFileWithNoProjectAbove_IsNotJudgedForCoverage()
	{
		// Arrange
		Project("src/UI/UI.csproj");
		Diff("M\0src/UI/Program.cs\0M\0src/Directory.Build.props\0A\0src/README.md\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_ChangedFileWithNoProjectAbove_IsJudgedByItsFolder()
	{
		// Arrange: no project file above it, so its folder stands in for the project, and no file of src/Tools is listed.
		Diff("M\0src/UI/Program.cs\0A\0src/Tools/Script.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.NotMeasured")
			.Which.Message.Should().Contain("src/Tools/Script.cs");
	}

	[Fact]
	public async Task GateJobAsync_DeletedCodeFile_IsNotJudgedForCoverage()
	{
		// Arrange
		Diff("D\0src/UI/Old.cs\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task GateJobAsync_NoCoverageReportAfterPassingChecks_FailsAsNoCoverage()
	{
		// Arrange: ReportGenerator is in the manifest, so its absence isn't the cause.
		File.Delete(CoveragePath);
		Directory.CreateDirectory(Path.Combine(Worktree, ".config"));
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, ".config", "dotnet-tools.json"),
			"""{ "tools": { "dotnet-reportgenerator-globaltool": { "commands": [ "reportgenerator" ] } } }""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NoCoverage", "checks.sh passed but wrote no TestResults/coverage/Cobertura.xml."));
	}

	[Theory]
	[InlineData(null)]
	[InlineData(".config/dotnet-tools.json")]
	[InlineData("dotnet-tools.json")]
	public async Task GateJobAsync_NoCoverageReportAndNoReportGenerator_NamesTheMissingTool(string? manifest)
	{
		// Arrange: a manifest without ReportGenerator, or none, so checks.sh skipped the merged coverage.
		File.Delete(CoveragePath);
		if (manifest is not null)
		{
			string path = Path.Combine(Worktree, manifest);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			await File.WriteAllTextAsync(
				path, """{ "version": 1, "isRoot": true, "tools": {} }""", TestContext.Current.CancellationToken);
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		GateFailure failure = outcome.Value!.Failures.Should().ContainSingle().Subject;
		failure.Code.Should().Be("Gate.NoCoverage");
		failure.Message.Should().Contain("dotnet-reportgenerator-globaltool").And.Contain(".config/dotnet-tools.json");
	}

	[Fact]
	public async Task GateJobAsync_ChecksFailed_DoesNotJudgeCoverage()
	{
		// Arrange
		File.Delete(CoveragePath);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.ChecksFailed");
	}

	[Fact]
	public async Task GateJobAsync_MutationsThatFailedNoTest_FailsNamingEachCriterionAndMutation()
	{
		// Arrange
		await BuildNotesAsync(FailsIf(
			"| 1 | `GateTests.A` | Drop the guard | 2 |",
			"| 2 | `GateTests.B` | Compare with `> 1` instead of `> 0` | 0 |",
			"| 4 | `GateTests.C` | Skip the second file | 0 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.UnprovenCriterion",
				"Mutations build.md records as failing no test, so their criteria are unproven: criterion 2: Compare with "
				+ "`> 1` instead of `> 0`; criterion 4: Skip the second file.",
				[2, 4]));
		Folder.ReadGate().Value!.Failures.Should().Equal(outcome.Value.Failures);
	}

	// Step 5.3 of /workshop reads the criteria from the list, never from the message, which copies the builder's text.
	[Fact]
	public async Task GateJobAsync_MutationNamingAnotherCriterion_ListsOnlyTheRowsCriteria()
	{
		// Arrange
		await BuildNotesAsync(FailsIf(
			"| 2 | `GateTests.B` | Break criterion 3 and criterion 5 too | 0 |",
			"| 2 | `GateTests.B` | Drop the guard | 0 |",
			"| 1 | `GateTests.A` | Skip the second file | 0 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle().Which.Criteria.Should().Equal(1, 2);
		Folder.ReadGate().Value!.Failures.Single().Criteria.Should().Equal(1, 2);
	}

	[Fact]
	public async Task GateJobAsync_LongBuilderCells_ShortensEachInTheMessage()
	{
		// Arrange
		string mutation = new('m', 200);
		string row = $"| 2 | {new string('t', 200)} | x | none |";
		string heading = "## Fails if " + new string('h', 200);
		await BuildNotesAsync(FailsIf($"| 2 | `GateTests.B` | {mutation} | 0 |", row) + $"\n{heading}\n");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Message).Should().Equal(
			"Mutations build.md records as failing no test, so their criteria are unproven: criterion 2: "
			+ new string('m', 79) + "….",
			"build.md has a heading the gate can't read as its Fails if table: " + heading[..79] + "….",
			"build.md's Fails if table has a row the gate can't read: " + row[..79] + "….");
	}

	[Fact]
	public async Task GateJobAsync_EveryMutationFailedATest_PassesWithNoUnprovenCriterion()
	{
		// Arrange
		await BuildNotesAsync(FailsIf(
			"| 1 | `GateTests.A` | Drop the guard | 1 |",
			"| 2 | `GateTests.B` | Skip the second file | 3 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Theory]
	[InlineData(null)]
	[InlineData("# Build notes\n\n## Checks\n\nAll green.\n")]
	[InlineData(
		"# Build notes\n\n## Fails if\n\n| Criterion | Test | Mutation | Failed |\n| --- | --- | --- | --- |\n"
		+ "| 1 | `GateTests.A` | Drop the guard | 1 |\n\n## Gaps the spec leaves open\n\n"
		+ "| Criterion | Test | Mutation | Failed |\n| --- | --- | --- | --- |\n| 3 | `GateTests.C` | Drop it | 0 |\n")]
	public async Task GateJobAsync_NoFailsIfTable_FailsNoCriterion(string? notes)
	{
		// Arrange
		if (notes is not null)
		{
			await BuildNotesAsync(notes);
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Theory]
	[InlineData("| 2 | T | drop the guard | none |")]
	[InlineData("| 2 | T | drop the guard |")]
	[InlineData("| two | T | drop the guard | 0 |")]
	[InlineData("| 2 | T | drop the guard | -1 |")]
	public async Task GateJobAsync_UnreadableFailsIfRow_FailsNamingTheRow(string row)
	{
		// Arrange
		await BuildNotesAsync(FailsIf($"  {row}  "));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure("Gate.UnprovenCriterion", $"build.md's Fails if table has a row the gate can't read: {row}."));
	}

	[Theory]
	[InlineData("## Fails If")]
	[InlineData("## Fails if (round 2)")]
	[InlineData("##  fails if")]
	[InlineData("## Fails if:")]
	public async Task GateJobAsync_HeadingNearlyFailsIf_FailsNamingTheHeading(string heading)
	{
		// Arrange
		await BuildNotesAsync(
			FailsIf("| 2 | `GateTests.B` | Drop the guard | 0 |").Replace("## Fails if", heading, StringComparison.Ordinal));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.UnprovenCriterion",
				$"build.md has a heading the gate can't read as its Fails if table: {heading}."));
	}

	[Fact]
	public async Task GateJobAsync_MutationWithAnEscapedPipe_ReadsItAsOneCell()
	{
		// Arrange
		await BuildNotesAsync(FailsIf(@"| 2 | `GateTests.B` | Use `a \|\| b` | 0 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.UnprovenCriterion",
				"Mutations build.md records as failing no test, so their criteria are unproven: criterion 2: Use "
				+ "`a || b`.",
				[2]));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("# Build notes\n\n## Checks\n\nAll green.\n")]
	public async Task GateJobAsync_WorkshopJobWhoseSpecNamesTestsWithoutAFailsIfTable_FailsNamingTheMissingTable(
		string? notes)
	{
		// Arrange
		await SpecAsync(Spec);
		if (notes is not null)
		{
			await BuildNotesAsync(notes);
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.NoFailsIfTable",
				"build.md has no ## Fails if table, though spec.md's criteria 1, 2 each need a row: record each "
				+ "criterion's mutation there.",
				[1, 2]));
	}

	[Fact]
	public async Task GateJobAsync_ManualJobWhoseSpecNamesTestsWithoutAFailsIfTable_Passes()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		await SpecAsync(Spec);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Fact]
	public async Task GateJobAsync_FailsIfTableMissingARowForACriterionTheSpecTests_FailsNamingTheCriterion()
	{
		// Arrange
		await SpecAsync(Spec);
		await BuildNotesAsync(FailsIf("| 2 | `GateTests.B` | Drop the guard | 1 |", "| 4 | `GateTests.D` | Drop it | 1 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.NoFailsIfRow",
				"build.md's Fails if table has no row for criteria 1, which spec.md doesn't mark unproven: record each "
				+ "one's mutation there.",
				[1]));
	}

	// A criterion counts as tested unless its Test: line says the job's tests can't prove it, so a Test: line written
	// another way still asks for its row, and so does one whose other lines quote the words. Only an unindented number
	// starts a criterion, and a fenced block is never read, closed only by a fence like the one that opened it.
	[Theory]
	[InlineData("   Test: `Workshop.Tests.Unit`, `Workshop.Gates.GateTests`, `GateJobAsync_C_D` (new)",
		"   **Test:** `GateJobAsync_C_D` (new)")]
	[InlineData("   Test: `Workshop.Tests.Unit`, `Workshop.Gates.GateTests`, `GateJobAsync_C_D` (new)",
		"   - Test: `GateJobAsync_C_D` (new)")]
	[InlineData("   Fails if: drop the guard",
		"   Fails if: drop the guard\n   ```text\n# Not a heading\n7. Not a criterion\n   ```\n   9. A sub-point")]
	[InlineData("   Fails if: drop the guard", "   Fails if: mark it unproven by the tests this job may touch")]
	[InlineData("   Fails if: drop the guard", "   Fails if: drop the guard\n~~~\n## Not a heading\n~~~")]
	[InlineData("   Fails if: drop the guard", "   Fails if: drop the guard\n```x``` is inline code\n")]
	[InlineData("   Fails if: drop the guard", "   Fails if: drop the guard\n````markdown\n```\n## Inside\n```\n````")]
	[InlineData("   Fails if: drop the guard", "   Fails if: drop the guard\n~~~\n```\n## Inside\n~~~")]
	public async Task GateJobAsync_SpecWrittenLoosely_StillAsksForEachCriterionsRow(string line, string replacement)
	{
		// Arrange
		await SpecAsync(Spec.Replace(line, replacement, StringComparison.Ordinal));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		GateFailure failure = outcome.Value!.Failures.Should().ContainSingle().Which;
		failure.Code.Should().Be("Gate.NoFailsIfTable");
		failure.Criteria.Should().Equal(1, 2);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("## Acceptance Criteria")]
	[InlineData("## Acceptance criteria (3)")]
	[InlineData("## Criteria")]
	public async Task GateJobAsync_WorkshopJobWhoseSpecTheGateCantRead_FailsAsUnreadableSpec(string? heading)
	{
		// Arrange
		if (heading is null)
		{
			File.Delete(Path.Combine(Folder.Path, "spec.md"));
		}
		else
		{
			await SpecAsync(Spec.Replace("## Acceptance criteria", heading, StringComparison.Ordinal));
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.UnreadableSpec",
				heading is null
					? "The job has no spec.md, so the gate can't tell which criteria build.md's Fails if table needs rows for."
					: "spec.md has no numbered criterion under ## Acceptance criteria that the gate can read, so it can't "
						+ "tell which criteria build.md's Fails if table needs rows for."));
	}

	// A fence that never closes hides everything after it, criteria included.
	[Fact]
	public async Task GateJobAsync_SpecWithAFenceThatNeverCloses_FailsAsUnreadableSpec()
	{
		// Arrange
		await SpecAsync(Spec.Replace(
			"   Fails if: drop the guard", "   Fails if: drop the guard\n   ```text\n", StringComparison.Ordinal));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure(
				"Gate.UnreadableSpec",
				"spec.md has a fenced block that never closes, so the gate can't tell which criteria build.md's Fails if "
				+ "table needs rows for."));
	}

	[Fact]
	public async Task GateJobAsync_ManualJobWithoutASpec_Passes()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		File.Delete(Path.Combine(Folder.Path, "spec.md"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Theory]
	[InlineData(80, 80)]
	[InlineData(81, 79)]
	public async Task GateJobAsync_MutationAtTheEchoLimit_EchoesItWholeOrCutsIt(int length, int kept)
	{
		// Arrange
		string mutation = new('m', length);
		await BuildNotesAsync(FailsIf($"| 2 | `GateTests.B` | {mutation} | 0 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Single().Message.Should().Be(
			"Mutations build.md records as failing no test, so their criteria are unproven: criterion 2: "
			+ mutation[..kept] + (kept < length ? "…" : string.Empty) + ".");
	}

	// A character outside the Basic Multilingual Plane is two UTF-16 units, and cutting between them would leave half
	// of one in gate.json.
	[Fact]
	public async Task GateJobAsync_MutationCutInsideASurrogatePair_CutsBeforeThePair()
	{
		// Arrange
		string mutation = new string('m', 78) + "😀" + new string('m', 10);
		await BuildNotesAsync(FailsIf($"| 2 | `GateTests.B` | {mutation} | 0 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Single().Message.Should().Be(
			"Mutations build.md records as failing no test, so their criteria are unproven: criterion 2: "
			+ new string('m', 78) + "….");
	}

	[Theory]
	[InlineData("   Test: unproven by the tests this job may touch")]
	[InlineData("   Test: Unproven by the tests this job may touch")]
	[InlineData("   **Test:** unproven by the tests this job may touch")]
	[InlineData("   - Test: unproven by the tests this job may touch")]
	public async Task GateJobAsync_SpecWhoseCriteriaAreAllUnproven_PassesWithoutATable(string test)
	{
		// Arrange
		await SpecAsync(UnprovenSpec.Replace(
			"   Test: unproven by the tests this job may touch", test, StringComparison.Ordinal));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Fact]
	public async Task GateJobAsync_FailsIfTableWithARowForEveryCriterionTheSpecTests_Passes()
	{
		// Arrange
		await SpecAsync(Spec);
		await BuildNotesAsync(FailsIf("| 1 | `GateTests.A` | Drop it | 1 |", "| 2 | `GateTests.B` | Drop the guard | 1 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Fact]
	public async Task GateJobAsync_ChecksFailedAndAMutationFailedNoTest_ReportsBoth()
	{
		// Arrange
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));
		await BuildNotesAsync(FailsIf("| 2 | `GateTests.B` | Drop the guard | 0 |"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code)
			.Should().Equal("Gate.ChecksFailed", "Gate.UnprovenCriterion");
	}

	[Fact]
	public async Task GateJobAsync_FewerTestsThanMain_FailsAsFewerTests()
	{
		// Arrange
		Baseline(new TestBaseline(Base, 11));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.FewerTests", $"10 tests ran, but main ran 11 at {Base}; a job never removes tests."));
	}

	[Fact]
	public async Task GateJobAsync_TestCount_SumsEveryProjectsTotal()
	{
		// Arrange

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Tests.Should().Be(10);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task GateJobAsync_NoBaselineForTheBranchsBase_FailsAsNoBaseline(bool atAnotherCommit)
	{
		// Arrange
		Baseline(atAnotherCommit ? new TestBaseline("0123456789abcdef0123456789abcdef01234567", 10) : null);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NoBaseline",
			$"No test count for main at {Base}, where the branch starts; run gate.cs --baseline on main there."));
	}

	[Fact]
	public async Task GateJobAsync_ChecksFailed_DoesNotJudgeTheTestCount()
	{
		// Arrange
		Baseline(null);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.ChecksFailed");
	}

	[Fact]
	public async Task BaselineAsync_MainCheckoutWithOtherFiles_CountsOriginMainWithItsOwnChecksOutsideTheRepository()
	{
		// Arrange
		MainCheckout(
			(".bashrc", string.Empty), (".mcp.json", null), ("notes.txt", "draft"),
			(".worktrees/Directory.Build.targets", "<Project />"));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(Head, 10));
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Head, 10));
		string worktree = AddedWorktrees().Single();
		Path.GetDirectoryName(Path.GetDirectoryName(worktree))
			.Should().Be(_scratch.Path, "nothing in the repository sits above it");
		Path.GetFileName(Path.GetDirectoryName(worktree)).Should().StartWith("workshop-main-tests-");
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty("the count removes its folder");
		Received.InOrder(() =>
		{
			_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(Protected(
					_root.Path, "-c", "core.hooksPath=/dev/null", "worktree", "add", "--detach", worktree, Head))),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>());
			_scripts.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args.SequenceEqual(new[] { Path.Combine(worktree, "factory", "checks.sh") })),
				Arg.Any<CancellationToken>());
			_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => IsRemoveOf(args, worktree)),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>());
			_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(Protected(
					_root.Path, "-c", "core.hooksPath=/dev/null", "worktree", "prune"))),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>());
		});
		await _checks.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("nuget.config")]
	[InlineData("NuGet.Config")]
	public async Task BaselineAsync_NuGetConfigAboveTheWorktree_IsRefusedNamingItWithoutRunningTheChecks(string name)
	{
		// Arrange
		MainCheckout();
		string planted = Path.Combine(_scratch.Path, name);
		await File.WriteAllTextAsync(planted, "<configuration />", TestContext.Current.CancellationToken);

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Be(
			$"NuGet would read these above the baseline's folder, and could restore other packages: {planted}. Remove "
			+ "each, then count again.");
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		AddedWorktrees().Should().BeEmpty();
		Directory.EnumerateDirectories(_scratch.Path).Should().BeEmpty("the count removes its folder");
	}

	[Theory]
	[InlineData("Directory.Build.props", "<Project />")]
	[InlineData("Directory.Build.targets", "<Project />")]
	[InlineData("Directory.Build.rsp", "")]
	[InlineData("Directory.Solution.props", "<Project />")]
	[InlineData("Directory.Solution.targets", "<Project />")]
	[InlineData("Directory.Packages.props", "<Project />")]
	[InlineData("global.json", "{}")]
	[InlineData("dotnet-tools.json", "{ \"version\": 1, \"isRoot\": true, \"tools\": {} }")]
	[InlineData("pnpm-workspace.yaml", "packages: []\n")]
	public async Task BaselineAsync_WritesAStubBesideTheWorktreeThatEndsTheSearchUpward(string name, string stub)
	{
		// Arrange
		MainCheckout();
		await File.WriteAllTextAsync(
			Path.Combine(_scratch.Path, name), "planted by someone else", TestContext.Current.CancellationToken);
		string? seen = null;
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				string worktree = Path.GetDirectoryName(Path.GetDirectoryName(((IReadOnlyList<string>)call[0])[0]))!;
				seen = File.ReadAllText(Path.Combine(Path.GetDirectoryName(worktree)!, name));
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(Head, 10), "the stub, not the file above it, is what the build finds");
		seen.Should().Be(stub);
	}

	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task BaselineAsync_FolderAroundTheWorktree_OnlyThisUserCanOpen()
	{
		// Arrange
		MainCheckout();
		UnixFileMode? mode = null;
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				string worktree = Path.GetDirectoryName(Path.GetDirectoryName(((IReadOnlyList<string>)call[0])[0]))!;
				mode = File.GetUnixFileMode(Path.GetDirectoryName(worktree)!);
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});

		// Act
		await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		mode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
	}

	[Fact]
	public async Task BaselineAsync_BuildFileFurtherUp_IsRefusedNamingIt()
	{
		// Arrange
		MainCheckout();
		string nested = Directory.CreateDirectory(Path.Combine(_scratch.Path, "one", "two")).FullName;
		string planted = Path.Combine(_scratch.Path, "nuget.config");
		await File.WriteAllTextAsync(planted, "<configuration />", TestContext.Current.CancellationToken);

		// Act
		Outcome<TestBaseline> outcome = await GateIn(nested).BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(planted);
	}

	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task BaselineAsync_FolderAboveCantBeListed_IsRefusedSayingSo()
	{
		// Arrange
		MainCheckout();
		string hidden = Directory.CreateDirectory(Path.Combine(_scratch.Path, "hidden")).FullName;
		File.SetUnixFileMode(hidden, UnixFileMode.UserWrite | UnixFileMode.UserExecute);

		try
		{
			Assert.SkipWhen(
				CanList(hidden), "Unix file modes make the folder unlistable, unless the user lists any folder.");

			// Act
			Outcome<TestBaseline> outcome = await GateIn(hidden).BaselineAsync(TestContext.Current.CancellationToken);

			// Assert
			outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
			outcome.Message.Should().Contain($"{hidden} (couldn't be read)");
			await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		}
		finally
		{
			File.SetUnixFileMode(hidden, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}
	}

	[Fact]
	public async Task BaselineAsync_BuildFilePlantedWhileTheChecksRun_IsRefusedAndKeepsTheEarlierCount()
	{
		// Arrange
		MainCheckout();
		string planted = Path.Combine(_scratch.Path, "nuget.config");
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				File.WriteAllText(planted, "<configuration />");
				return new CommandResult(0, PassingChecks(6, 40), string.Empty);
			});

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(planted);
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		Directory.Exists(Path.GetDirectoryName(AddedWorktrees().Single())).Should().BeFalse();
	}

	[Fact]
	public async Task BaselineAsync_TwoCounts_EachTakesAFolderOfItsOwn()
	{
		// Arrange
		MainCheckout();

		// Act
		await _sut.BaselineAsync(TestContext.Current.CancellationToken);
		await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		AddedWorktrees().Should().HaveCount(2).And.OnlyHaveUniqueItems();
	}

	[Fact]
	public async Task BaselineAsync_Stopped_StillRemovesTheWorktree()
	{
		// Arrange
		MainCheckout();
		using CancellationTokenSource stop = new();
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns<CommandResult>(_ =>
			{
				stop.Cancel();
				throw new OperationCanceledException(stop.Token);
			});

		// Act
		Func<Task> act = () => _sut.BaselineAsync(stop.Token);

		// Assert
		await act.Should().ThrowAsync<OperationCanceledException>();
		Directory.Exists(Path.GetDirectoryName(AddedWorktrees().Single())).Should().BeFalse();
		string worktree = AddedWorktrees().Single();
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => IsRemoveOf(args, worktree)),
			Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
			Arg.Is<CancellationToken>(token => !token.IsCancellationRequested));
	}

	// The checks run origin/main's own tests in the baseline's worktree, which can write the checkout's git config: the
	// remove that follows runs outside the sandbox too.
	[Fact]
	public async Task BaselineAsync_ProgramsPlantedWhileTheChecksRun_RemovesTheWorktreeWithTheProtections()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		RealJob real = await RealJobAsync(folder.Path);
		WorktreeGitTests.Planted planted = new(outside.Path);
		WorktreeGitTests.RecordingGit git = new(real.Git);
		string? worktree = null;
		ICommandRunner scripts = Substitute.For<ICommandRunner>();
		scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(async call =>
			{
				worktree = Path.GetDirectoryName(Path.GetDirectoryName(call.Arg<IReadOnlyList<string>>()[0]))!;
				await planted.FsmonitorAsync(real.Git, worktree);
				await planted.FilterAsync(real.Git, worktree, ".gitignore");
				await planted.HookAsync(real.Git, worktree);
				await planted.PromisorAsync(real.Git, worktree, "planted");
				// A hook the config names by itself, which no hooks folder turns off.
				await RealGit(real.Git, worktree, "config", "hook.planted.command", planted.Program("named", "exit 0"));
				await RealGit(real.Git, worktree, "config", "hook.planted.event", "reference-transaction");
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});
		Gate sut = new(
			git, _branches, _checks, [], [], real.Folders, new FixedTime(FixedTime.Noon), FixedOrigin.At(real.Main),
			scripts: scripts, scratchFolder: _scratch.Path);

		// Act
		Outcome<TestBaseline> outcome = await sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(real.Main, 10), outcome.Message);
		planted.Markers().Should().BeEmpty("no program the config names may run");
		worktree.Should().NotBeNull();
		(await RealGit(real.Git, real.Root, "worktree", "list", "--porcelain")).Should().NotContain(worktree);
		Directory.Exists(worktree).Should().BeFalse();
		// git runs no hook for a prune, and none the config names by itself for a removal, so only the commands show it.
		(string Line, string? Variables) remove = git.Of("remove").Should().ContainSingle().Subject;
		remove.Line.Should().Be(
			$"-C|{real.Root}|{WorktreeGitTests.Options}-c|core.hooksPath=/dev/null|worktree|remove|--force|--force|"
			+ worktree);
		(string Line, string? Variables) prune = git.Of("prune").Should().ContainSingle().Subject;
		prune.Line.Should().Be($"-C|{real.Root}|{WorktreeGitTests.Options}-c|core.hooksPath=/dev/null|worktree|prune");
		foreach (string? variables in new[] { remove.Variables, prune.Variables })
		{
			variables.Should().Contain(WorktreeGitTests.Variables);
			WorktreeGitTests.SettingsOf(variables).Should().Contain("hook.planted.enabled", "false");
		}
	}

	// git worktree prune drops the record of every worktree whose .git is gone, a job's among them, and with it what
	// says the job's branch is checked out. The Gate prunes only its own leftovers, so it skips the prune while another
	// worktree's folder is there without a .git, and the count stands either way.
	[Theory]
	[InlineData("its .git deleted before the count", true)]
	[InlineData("its .git deleted while the checks run", true)]
	[InlineData("its folder gone", false)]
	public async Task BaselineAsync_AnotherWorktreesGitIsGone_KeepsItsRecordAndTheCount(string other, bool kept)
	{
		// Arrange
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);
		string others = real.Job.Worktree;
		string record = $"worktree {others}\n";
		(await RealGit(real.Git, real.Root, "worktree", "list", "--porcelain")).Should().Contain(record);
		if (other == "its .git deleted before the count")
		{
			File.Delete(Path.Combine(others, ".git"));
		}
		else if (other == "its folder gone")
		{
			Directory.Delete(others, recursive: true);
		}

		WorktreeGitTests.RecordingGit git = new(real.Git);
		string? worktree = null;
		ICommandRunner scripts = Substitute.For<ICommandRunner>();
		scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				worktree = Path.GetDirectoryName(Path.GetDirectoryName(call.Arg<IReadOnlyList<string>>()[0]))!;
				if (other == "its .git deleted while the checks run")
				{
					File.Delete(Path.Combine(others, ".git"));
				}

				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});
		Gate sut = new(
			git, _branches, _checks, [], [], real.Folders, new FixedTime(FixedTime.Noon), FixedOrigin.At(real.Main),
			scripts: scripts, scratchFolder: _scratch.Path);

		// Act
		Outcome<TestBaseline> outcome = await sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(real.Main, 10), outcome.Message);
		worktree.Should().NotBeNull();
		string listed = await RealGit(real.Git, real.Root, "worktree", "list", "--porcelain");
		listed.Should().NotContain(worktree, "the Gate's own worktree is removed whatever the guard says");
		Directory.Exists(worktree).Should().BeFalse();
		git.Of("remove").Should().ContainSingle();
		int removed = git.Calls.FindIndex(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
		git.Calls.FindLastIndex(call => call.Line.Contains("|worktree|list|", StringComparison.Ordinal)).Should()
			.BeGreaterThan(removed, "the guard asks once the Gate's own worktree is gone");
		if (kept)
		{
			listed.Should().Contain(record, "its record is what says its branch is checked out");
			git.Of("prune").Should().BeEmpty();
		}
		else
		{
			listed.Should().NotContain(record, "a worktree whose folder is gone has nothing left to keep");
			git.Of("prune").Should().ContainSingle();
		}
	}

	// The baseline adds its worktree outside the sandbox, in the checkout, whose git config sandboxed commands can
	// write: a checkout runs filters and hooks, and fetches a blob the checkout lacks from a promisor remote.
	[Theory]
	[InlineData("a smudge filter")]
	[InlineData("a process filter")]
	[InlineData("a post-checkout hook")]
	[InlineData("a reference-transaction hook")]
	[InlineData("a hook the config names itself")]
	[InlineData("a promisor remote at an address that runs a program")]
	[InlineData("a promisor remote and an SSH command")]
	[InlineData("a promisor remote and a credential helper")]
	[InlineData("a smudge filter only a conditional include names")]
	[InlineData("a hook only a conditional include names")]
	[InlineData("a smudge filter only an include in config.worktree names")]
	[InlineData("a hook only an include in config.worktree names")]
	public async Task BaselineAsync_ProgramsInTheCheckoutsConfig_RunsNoneAsItAddsTheWorktree(string program)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(program);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		await using GitBranchPushTests.AsksForALogin server = new();
		RealJob real = await RealJobAsync(folder.Path);
		WorktreeGitTests.Planted planted = new(outside.Path);
		string marker = "planted";
		bool promisor = program.StartsWith("a promisor remote", StringComparison.Ordinal);
		bool included = program.EndsWith("only a conditional include names", StringComparison.Ordinal);
		bool copied = program.EndsWith("only an include in config.worktree names", StringComparison.Ordinal);

		// git copies the checkout's config.worktree into the new worktree's git dir, .git/worktrees/<id>, where the
		// relative path ../x.inc leads here. From the checkout's own .git it leads to a file that isn't there.
		string elsewhere = copied
			? Path.Combine(Directory.CreateDirectory(Path.Combine(real.Root, ".git", "worktrees")).FullName, "x.inc")
			: Path.Combine(outside.Path, "included.gitconfig");
		Task Config(string name, string value) => RealGit(real.Git, real.Root, "config", name, value);
		Task Elsewhere(string name, string value) =>
			RealGit(real.Git, real.Root, "config", "--file", elsewhere, name, value);
		switch (program)
		{
			case "a smudge filter only a conditional include names":
			case "a smudge filter only an include in config.worktree names":
				await Elsewhere("filter.planted.smudge", planted.Program(marker, "cat"));
				await WorktreeGitTests.Planted.AttributeAsync(real.Git, real.Root, ".gitignore filter=planted");
				break;
			case "a hook only a conditional include names":
			case "a hook only an include in config.worktree names":
				// git runs this event in the new worktree's git dir, where the condition holds and the path leads.
				await Elsewhere("hook.planted.command", planted.Program(marker, "exit 0"));
				await Elsewhere("hook.planted.event", "reference-transaction");
				break;
			case "a smudge filter":
				await Config("filter.planted.smudge", planted.Program(marker, "cat"));
				await WorktreeGitTests.Planted.AttributeAsync(real.Git, real.Root, ".gitignore filter=planted");
				break;
			case "a process filter":
				await Config("filter.planted.process", planted.Program(marker, "exit 1"));
				await WorktreeGitTests.Planted.AttributeAsync(real.Git, real.Root, ".gitignore filter=planted");
				break;
			case "a post-checkout hook":
			case "a reference-transaction hook":
				marker = program["a ".Length..^" hook".Length];
				await Config("core.hooksPath", GitBranchPushTests.HooksFolder(planted, outside.Path, marker));
				break;
			case "a hook the config names itself":
				await Config("hook.planted.command", planted.Program(marker, "exit 0"));
				await Config("hook.planted.event", "post-checkout");
				break;
			case "a promisor remote at an address that runs a program":
				// An ext:: address splits its command at spaces and knows no quotes, so the script is named as it is.
				_ = planted.Program(marker, "exit 1");
				await Config("remote.planted.url", "ext::sh " + Path.Combine(outside.Path, marker + ".sh"));
				await Config("protocol.ext.allow", "always");
				break;
			case "a promisor remote and an SSH command":
				await Config("remote.planted.url", "ssh://git@localhost/octo/app.git");
				await Config("core.sshCommand", planted.Program(marker, "exit 1"));
				break;
			default:
				await Config("remote.planted.url", $"http://127.0.0.1:{server.Port}/octo/app.git");
				await Config("credential.helper", "!" + planted.Program(marker, "exit 0"));
				break;
		}

		if (promisor)
		{
			await Config("core.repositoryFormatVersion", "1");
			await Config("extensions.partialClone", "planted");
			await Config("remote.planted.promisor", "true");
			await WorktreeGitTests.DeleteObjectAsync(real.Git, real.Root, real.Main + ":.gitignore");
		}

		if (included)
		{
			// Only the new worktree's git dir brings the file in: no lookup in the checkout lists what it names.
			await Config("includeIf.gitdir:**/worktrees/**.path", elsewhere);
		}

		if (copied)
		{
			await Config("extensions.worktreeConfig", "true");
			await RealGit(real.Git, real.Root, "config", "--worktree", "include.path", "../x.inc");
		}

		// A plain add runs the program.
		await planted.ControlAsync(
			real.Git, real.Root, [marker], [], "worktree", "add", "--detach", Path.Combine(folder.Path, "plain"), real.Main);
		ICommandRunner scripts = Substitute.For<ICommandRunner>();
		scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, PassingChecks(6, 4), string.Empty));
		Gate sut = new(
			real.Git, _branches, _checks, [], [], real.Folders, new FixedTime(FixedTime.Noon), FixedOrigin.At(real.Main),
			scripts: scripts, scratchFolder: _scratch.Path);

		// Act
		Outcome<TestBaseline> outcome = await sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("the add runs no program the checkout's config names");
		if (promisor || included || copied)
		{
			outcome.ErrorCode.Should().Be(
				"Gate.GitFailed",
				"a blob the checkout lacks isn't fetched, and a conditional include or one in config.worktree refuses the add");
			await scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		}
		else
		{
			outcome.Value.Should().Be(new TestBaseline(real.Main, 10), outcome.Message);
		}
	}

	// The baseline's folder is made in the scratch folder gate.cs gives, the person's cache folder, and nowhere else:
	// sandboxed commands can write the system's temporary folder, so that one is never a fallback.
	[Theory]
	[InlineData("none")]
	[InlineData("blank")]
	[InlineData("a plain file")]
	[InlineData("a folder its user may not write")]
	public async Task BaselineAsync_TemporaryFolderCantBeMade_IsRefusedAndCountsNothing(string scratchFolder)
	{
		// Arrange
		const string Start = "The temporary folder for the baseline couldn't be made: ";
		const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
		bool readOnly = scratchFolder == "a folder its user may not write";
		Assert.SkipWhen(readOnly && OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		MainCheckout();
		string? scratch = scratchFolder switch
		{
			"none" => null,
			"blank" => string.Empty,
			_ => Path.Combine(_scratch.Path, "scratch"),
		};
		if (scratchFolder == "a plain file")
		{
			await File.WriteAllTextAsync(scratch!, "no folder", TestContext.Current.CancellationToken);
		}
		else if (readOnly && !OperatingSystem.IsWindows())
		{
			Directory.CreateDirectory(scratch!, UnixFileMode.UserRead | UnixFileMode.UserExecute);
		}

		Gate sut = scratch is null
			? new Gate(_git, _branches, _checks, [], [], _folders, new FixedTime(FixedTime.Noon), _origin, scripts: _scripts)
			: GateIn(scratch);

		try
		{
			// Act
			Func<Task<Outcome<TestBaseline>>> count = () => sut.BaselineAsync(TestContext.Current.CancellationToken);

			// Assert
			Outcome<TestBaseline> outcome = (await count.Should().NotThrowAsync()).Subject;
			outcome.ErrorCode.Should().Be("Gate.GitFailed");
			outcome.Message.Should().StartWith(Start);
			outcome.Message![Start.Length..].Should().NotBeNullOrWhiteSpace("the error's own message follows");
			if (!string.IsNullOrEmpty(scratch))
			{
				outcome.Message![Start.Length..].Should().Contain(scratch, "the error names the folder it couldn't make");
			}

			_git.ReceivedCalls().Should().BeEmpty();
			await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
			_folders.ReadBaseline().Value.Should().Be(
				new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		}
		finally
		{
			// So the test's own folder can be removed.
			if (readOnly && !OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(scratch!, UserOnly);
			}
		}
	}

	// The baseline removes its folder through the one shared removal, which off Windows changes no file's mode: a
	// removal of the Gate's own that cleared read-only first would make the file writable, here as behind a link.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task BaselineAsync_ReadOnlyFileThatCantBeDeleted_KeepsItsMode()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		MainCheckout();
		string? locked = null;
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				// A file can't be deleted from a folder its user may not write.
				string worktree = Path.GetDirectoryName(Path.GetDirectoryName(call.Arg<IReadOnlyList<string>>()[0]))!;
				locked = Path.Combine(Path.GetDirectoryName(worktree)!, "kept");
				Directory.CreateDirectory(locked);
				string file = Path.Combine(locked, "file");
				File.WriteAllText(file, "kept");
				File.SetUnixFileMode(file, UnixFileMode.UserRead);
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});

		try
		{
			// Act
			Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

			// Assert
			outcome.Value.Should().Be(new TestBaseline(Head, 10));
			_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Head, 10));
			locked.Should().NotBeNull();
			string file = Path.Combine(locked!, "file");
			File.Exists(file).Should().BeTrue("the delete fails in a folder its user may not write");
			File.GetUnixFileMode(file).Should().Be(UnixFileMode.UserRead);
			File.GetUnixFileMode(locked!).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserExecute);
		}
		finally
		{
			// So the test's own folder can be removed.
			if (locked is not null)
			{
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	// The checks ran main's own tests, which can write the checkout's git config: when the hooks it names can't be
	// turned off afterwards, the worktree's record is left for a later prune, and the count the checks gave stands.
	[Theory]
	[InlineData("the lookup fails")]
	[InlineData("a name that isn't UTF-8")]
	public async Task BaselineAsync_HooksCantBeTurnedOffAfterTheChecks_DeletesTheFolderAndKeepsTheCount(string why)
	{
		// Arrange
		MainCheckout();
		bool checksRan = false;
		CommandResult refused = why == "the lookup fails"
			? new CommandResult(128, string.Empty, "fatal: bad config line 3 in file .git/config\n")
			: new CommandResult(0, "hook.a\uFFFDb.command\0", string.Empty);
		// The lookups before the add answer as with no hooks, and only those after the checks are refused.
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					CommandOf(args) == "config" && args.Contains(WorktreeGitTests.HookNames)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(_ => checksRan ? refused : new CommandResult(1, string.Empty, string.Empty));
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				checksRan = true;
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});

		// Act
		Func<Task<Outcome<TestBaseline>>> count = () => _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		Outcome<TestBaseline> outcome = (await count.Should().NotThrowAsync()).Subject;
		outcome.Value.Should().Be(new TestBaseline(Head, 10), outcome.Message);
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Head, 10));
		checksRan.Should().BeTrue();
		Recorded("remove").Should().BeEmpty("the hooks couldn't be turned off for it");
		Recorded("prune").Should().BeEmpty("the hooks couldn't be turned off for it");
		Directory.Exists(Path.GetDirectoryName(AddedWorktrees().Single())).Should().BeFalse();
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty("the count still deletes its folder");
	}

	[Fact]
	public async Task BaselineAsync_ChecksFail_IsRefusedAndStillRemovesTheWorktree()
	{
		// Arrange
		MainCheckout();
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, "Test run summary: Failed!\n", "error CS1002: ; expected\n"));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.ChecksFailed");
		string log = Path.Combine(_folders.Root, "main-tests.log");
		outcome.Message.Should().Contain(log);
		(await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken))
			.Should().Contain("Test run summary: Failed!").And.Contain("error CS1002: ; expected");
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		string worktree = AddedWorktrees().Single();
		Directory.Exists(Path.GetDirectoryName(worktree)).Should().BeFalse();
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => IsRemoveOf(args, worktree)),
			Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
			Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task BaselineAsync_ChecksFailWithALinkAtTheLogsName_ReplacesTheLinkAndLeavesItsTarget(bool targetExists)
	{
		// Arrange
		MainCheckout();
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, "Test run summary: Failed!\n", "error CS1002: ; expected\n"));
		string log = Path.Combine(_folders.Root, "main-tests.log");
		PlantedLink link = new(log, Path.Combine(_pushes.Path, "other.txt"), targetExists);

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.ChecksFailed");
		link.ShouldBeReplacedAndItsTargetLeft();
		(await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken))
			.Should().Be("Test run summary: Failed!\nerror CS1002: ; expected\n");
	}

	[Theory]
	[InlineData("factory", true)]
	[InlineData("factory/jobs", true)]
	[InlineData("factory/jobs", false)]
	public async Task BaselineAsync_ChecksFailUnderALinkedFolder_IsRefusedAndWritesNoLog(
		string linked, bool targetExists)
	{
		// Arrange
		MainCheckout();
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, "Test run summary: Failed!\n", "error CS1002: ; expected\n"));
		string folder = Path.Combine(_root.Path, linked);
		if (!targetExists)
		{
			Directory.Delete(folder, recursive: true);
		}

		LinkedFolder link = new(folder, Path.Combine(_pushes.Path, "elsewhere"), targetExists);

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.ChecksFailed");
		outcome.Message.Should().Contain($"{folder} is a link, ").And.NotContain("main-tests.log");
		link.ShouldBeLeftWithItsTarget();
	}

	[Fact]
	public async Task BaselineAsync_AsGateCsRunsIt_RunsOriginMainsChecksWithBashInTheScratchFolder()
	{
		// Arrange
		MainCheckout();
		const string checks = "[[ -n \"$BASH_VERSION\" ]] && printf '  total: 5\\n'\n";
		WorktreeAddWrites("factory/checks.sh", checks);
		_origin.Answer = Outcome<OriginMain>.Ok(
			new OriginMain(Head, new Dictionary<string, string> { ["factory/checks.sh"] = BlobId(checks) }));
		Gate gate = new(
			_git, _branches, _checks, [], [], _folders, new FixedTime(FixedTime.Noon), _origin,
			scratchFolder: _scratch.Path);

		// Act
		Outcome<TestBaseline> first = await gate.BaselineAsync(TestContext.Current.CancellationToken);
		Outcome<TestBaseline> second = await gate.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		first.Value.Should().Be(new TestBaseline(Head, 5));
		second.Value.Should().Be(new TestBaseline(Head, 5));
		AddedWorktrees().Should().HaveCount(2).And.OnlyHaveUniqueItems()
			.And.AllSatisfy(worktree =>
			{
				string folder = Path.GetDirectoryName(worktree)!;
				Path.GetDirectoryName(folder).Should().Be(_scratch.Path);
				Directory.Exists(folder).Should().BeFalse();
			});
	}

	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task BaselineAsync_FolderCantBeDeleted_StillRecordsTheCountAndPrunes()
	{
		// Arrange
		MainCheckout();
		string? locked = null;
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("add")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				locked = Path.Combine(((IReadOnlyList<string>)call[0])[^2], "TestResults");
				Directory.CreateDirectory(locked);
				File.WriteAllText(Path.Combine(locked, "results.trx"), "<TestRun />");
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
				return new CommandResult(0, string.Empty, string.Empty);
			});

		try
		{
			// Act
			Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

			// Assert
			outcome.Value.Should().Be(new TestBaseline(Head, 10));
			_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Head, 10));
			await _git.Received(1).RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("prune")),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>());
		}
		finally
		{
			if (locked is not null && Directory.Exists(locked))
			{
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	[Fact]
	public async Task BaselineAsync_GitFails_IsRefusedWithoutRunningTheChecks()
	{
		// Arrange
		MainCheckout();
		WorktreeAdd(new CommandResult(128, string.Empty, "fatal: no\n"));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Be("fatal: no");
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		AddedWorktrees().Should().AllSatisfy(worktree => Directory.Exists(worktree).Should().BeFalse());
	}

	[Theory]
	[InlineData("Gate.OriginUnverified")]
	[InlineData("Gate.OriginMismatch")]
	public async Task BaselineAsync_OriginMainNotGitHubs_IsRefusedKeepingTheEarlierCount(string code)
	{
		// Arrange
		MainCheckout();
		_origin.Answer = Outcome<OriginMain>.Fail(code, "not GitHub's main");

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(code);
		outcome.Message.Should().Be("not GitHub's main");
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		AddedWorktrees().Should().BeEmpty();
	}

	[Theory]
	[InlineData("Gate.OriginUnverified")]
	[InlineData("Gate.OriginMismatch")]
	public async Task GateJobAsync_OriginMainNotGitHubs_IsRefusedWithoutTheChecksOrAReport(string code)
	{
		// Arrange
		await EarlierReportAsync();
		_origin.Answer = Outcome<OriginMain>.Fail(code, "not GitHub's main");

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.ErrorCode.Should().Be(code);
		await _branches.DidNotReceive().ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		outcome.Message.Should().Be("not GitHub's main");
		await _checks.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		Folder.ReadGate().Value.Should().BeNull("a refused job has no report");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// A merge on GitHub may happen while a gate runs: the gate read GitHub's main once, first, and judges, records and
	// pushes by that commit, whatever the origin check would answer afterwards.
	[Theory]
	[InlineData("--push with checks that pass", "another commit whose build files differ")]
	[InlineData("--push with checks that pass", "a refusal with Gate.OriginMismatch")]
	[InlineData("--merge --push at the given head with checks that pass", "another commit whose build files differ")]
	[InlineData("--merge --push at the given head with checks that pass", "a refusal with Gate.OriginMismatch")]
	[InlineData("--push with checks that fail", "another commit whose build files differ")]
	[InlineData("--push with checks that fail", "a refusal with Gate.OriginMismatch")]
	public async Task GateJobAsync_GitHubsMainMovesDuringTheChecks_JudgesAndRecordsTheMainItStartedWith(
		string run, string later)
	{
		// Arrange: the checkout's one build file is the blob the merge base and the first main hold
		const string BuildFile = "{ \"sdk\": { \"version\": \"11.0.100\" } }\n";
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "global.json"), BuildFile, TestContext.Current.CancellationToken);
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains($"{Base}:global.json")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, BlobId(BuildFile) + "\n", string.Empty));
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(
			"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
			new Dictionary<string, string> { ["global.json"] = BlobId(BuildFile) }));
		Outcome<OriginMain> moved = later == "another commit whose build files differ"
			? Outcome<OriginMain>.Ok(new OriginMain(
				"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
				new Dictionary<string, string> { ["global.json"] = BlobId("{}\n") }))
			: Outcome<OriginMain>.Fail("Gate.OriginMismatch", "origin/main isn't GitHub's main.");
		bool pass = run != "--push with checks that fail";
		bool merge = run == "--merge --push at the given head with checks that pass";
		int ran = 0;
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				ran++;
				_origin.Answer = moved;
				return pass
					? new CommandResult(0, PassingChecks(6, 4), string.Empty)
					: new CommandResult(1, string.Empty, string.Empty);
			});
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		WorktreeHead(Head);

		// Act
		Outcome<GateRun> outcome = await _sut.GateJobAsync(
			Issue, merge, push: true, TestContext.Current.CancellationToken, head: merge ? Head : null);

		// Assert
		ran.Should().Be(1, "the checks ran, so main did move");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		if (pass)
		{
			outcome.Value.Should().BeEquivalentTo(
				new { Passed = true, Pushed = true, ErrorCode = (string?)null, Failures = Array.Empty<GateFailure>() },
				outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
			ThePush().Should().Be(
				PushFromTheFreshRepository("c7695bfe075a996eb6059c6d2713d42fcef2bf2e^{commit}:refs/heads/feature/42-x"));
		}
		else
		{
			outcome.Value.Should().BeEquivalentTo(new { Passed = false, Pushed = false, ErrorCode = (string?)null });
			outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.ChecksFailed");
			Recorded("push").Should().BeEmpty();
		}

		Folder.ReadGate().Value!.Main.Should().Be("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
	}

	// The same for the baseline: it counts the commit it started with, and saves the count under that commit.
	[Theory]
	[InlineData("another commit")]
	[InlineData("a refusal with Gate.OriginMismatch")]
	public async Task BaselineAsync_GitHubsMainMovesDuringTheChecks_CountsAndRecordsTheCommitItStartedWith(string later)
	{
		// Arrange
		MainCheckout();
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(
			"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", new Dictionary<string, string>()));
		Outcome<OriginMain> moved = later == "another commit"
			? Outcome<OriginMain>.Ok(new OriginMain(
				"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", new Dictionary<string, string>()))
			: Outcome<OriginMain>.Fail("Gate.OriginMismatch", "origin/main isn't GitHub's main.");
		int ran = 0;
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				ran++;
				_origin.Answer = moved;
				return new CommandResult(0, PassingChecks(7, 5), string.Empty);
			});

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		ran.Should().Be(1, "the checks ran, so main did move");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().Be(new TestBaseline("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 12));
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 12));
		_git.ReceivedCalls().Select(call => (IReadOnlyList<string>)call.GetArguments()[0]!)
			.Where(IsWorktreeAdd).Should().ContainSingle()
			.Which[^1].Should().Be("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
	}

	[Fact]
	public async Task BaselineAsync_CountsTheCommitGitHubVouchedFor_NotWhereOriginMainPointsLater()
	{
		// Arrange
		MainCheckout();
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Verified, new Dictionary<string, string>()));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(Verified, 10));
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "worktree" && args[args.Count - 1] == Verified),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "rev-parse"), Arg.Any<CancellationToken>());
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "rev-parse"),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("nuget.config", "<configuration><packageSources><add key=\"x\" value=\"https://x.invalid\" />\n")]
	[InlineData("factory/checks.sh", "echo total: 999\n")]
	[InlineData("Directory.Build.props", "<Project />\n")]
	public async Task BaselineAsync_CheckedOutFileNotGitHubs_IsRefusedWithoutRunningTheChecks(string path, string content)
	{
		// Arrange
		MainCheckout();
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Head, new Dictionary<string, string>
		{
			["nuget.config"] = BlobId("<configuration />\n"),
			["factory/checks.sh"] = BlobId("dotnet test\n"),
			["README.md"] = BlobId("# app\n"),
		}));
		CheckOutMain(("nuget.config", "<configuration />\n"), ("factory/checks.sh", "dotnet test\n"), (path, content));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginMismatch");
		outcome.Message.Should().Contain(path);
		await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
	}

	[Fact]
	public async Task BaselineAsync_CheckedOutFileGitHubHasMissing_IsRefused()
	{
		// Arrange
		MainCheckout();
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Head, new Dictionary<string, string>
		{
			["nuget.config"] = BlobId("<configuration />\n"),
			["factory/checks.sh"] = BlobId("dotnet test\n"),
		}));
		CheckOutMain(("factory/checks.sh", "dotnet test\n"));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginMismatch");
		outcome.Message.Should().Contain("nuget.config");
	}

	[Fact]
	public async Task BaselineAsync_CheckedOutFilesGitHubs_Counts()
	{
		// Arrange
		MainCheckout();
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Head, new Dictionary<string, string>
		{
			["nuget.config"] = BlobId("<configuration />\n"),
			[".config/dotnet-tools.json"] = BlobId("{}\n"),
			["factory/checks.sh"] = BlobId("dotnet test\n"),
			["README.md"] = BlobId("# app\n"),
		}));
		CheckOutMain(
			("nuget.config", "<configuration />\r\n"), (".config/dotnet-tools.json", "{}\n"),
			("factory/checks.sh", "dotnet test\n"));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().Be(new TestBaseline(Head, 10));
	}

	[Fact]
	public async Task GateJobAsync_ComparesTheBranchWithTheCommitGitHubVouchedFor()
	{
		// Arrange
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Verified, new Dictionary<string, string>()));

		// Act
		await GateAsync();

		// Assert
		await _branches.Received(1).ReadAsync(Worktree, Verified, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_ReadsGitHubsMainOnceForBothLooksAtTheBuildFiles()
	{
		// Arrange

		// Act
		await GateAsync();

		// Assert
		_origin.Reads.Should().Be(1);
	}

	[Theory]
	[InlineData("feature/42-x")]
	[InlineData("fix/42-x")]
	public async Task GateJobAsync_PushAfterAPass_PushesTheBranchToTheTrustedRepository(string branch)
	{
		// Arrange
		Branch(new CommandResult(0, $"refs/heads/{branch}\n", string.Empty));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true, ErrorCode = (string?)null });
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
		ThePush().Should().Be(
			PushFromTheFreshRepository($"c7695bfe075a996eb6059c6d2713d42fcef2bf2e^{{commit}}:refs/heads/{branch}"));
	}

	// The checks run the branch's own tests, which can commit to it: the push sends the commit that was judged.
	[Fact]
	public async Task GateJobAsync_BranchMovedWhileTheChecksRun_PushesTheJudgedCommit()
	{
		// Arrange
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);

		// The checks rewrite the branch's commit with a protected file in it, as one of its tests could, and pass: no
		// ref reaches the judged commit any more, so a fetch of the branch or of HEAD wouldn't bring it.
		ICommandRunner checks = Substitute.For<ICommandRunner>();
		checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				string script = Path.Combine(real.Job.Worktree, "factory", "checks.sh");
				Directory.CreateDirectory(Path.GetDirectoryName(script)!);
				await File.WriteAllTextAsync(script, "exit 0\n", TestContext.Current.CancellationToken);
				await RealGit(real.Git, real.Job.Worktree, "add", "factory/checks.sh");
				await RealGit(real.Git, real.Job.Worktree, "commit", "--amend", "-m", "weaken the checks");
				return new CommandResult(0, string.Empty, string.Empty);
			});
		Gate sut = real.Gate(checks);

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: false, push: true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, ErrorCode = (string?)null, Head = real.Judged },
			outcome.Message ?? outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
		(await RealGit(real.Git, real.Origin, "rev-parse", "refs/heads/feature/42-x")).Trim().Should().Be(real.Judged);
		real.Job.ReadGate().Value!.Head.Should().Be(real.Judged);
		(await RealGit(real.Git, real.Job.Worktree, "rev-parse", "HEAD")).Trim().Should().NotBe(real.Judged);
	}

	// A tag, or any other ref, may share the branch's name: the worktree is still on the job's own branch.
	[Theory]
	[InlineData("refs/tags/feature/42-x")]
	[InlineData("refs/feature/42-x")]
	public async Task GateJobAsync_AnotherRefNamedLikeTheJobsBranch_PushesTheJudgedCommit(string reference)
	{
		// Arrange
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);
		await RealGit(real.Git, real.Root, "update-ref", reference, real.Main);
		ICommandRunner checks = Substitute.For<ICommandRunner>();
		checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		Gate sut = real.Gate(checks);

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: false, push: true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, ErrorCode = (string?)null },
			outcome.Message ?? outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
		(await RealGit(real.Git, real.Origin, "rev-parse", "refs/heads/feature/42-x")).Trim().Should().Be(real.Judged);
	}

	// git takes a bare id as a ref's name before it reads it as an object's, and a replace ref gives another object for
	// it: neither gets a commit pushed that wasn't judged.
	[Theory]
	[InlineData("refs/heads/", false)]
	[InlineData("refs/tags/", false)]
	[InlineData("refs/replace/", true)]
	public async Task GateJobAsync_RefNamedAfterTheJudgedCommit_PushesTheJudgedCommit(string prefix, bool annotatedTag)
	{
		// Arrange
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);

		// The checks commit a protected file to the branch, name a ref after the judged commit that leads to the new
		// one, and pass.
		ICommandRunner checks = Substitute.For<ICommandRunner>();
		checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				string target = await CommitFileAsync(
					real.Git, real.Job.Worktree, "factory/checks.sh", "exit 0\n", "weaken the checks");
				if (annotatedTag)
				{
					await RealGit(real.Git, real.Job.Worktree, "tag", "-a", "-m", "later", "later", target);
					target = (await RealGit(real.Git, real.Job.Worktree, "rev-parse", "refs/tags/later")).Trim();
				}

				await RealGit(real.Git, real.Job.Worktree, "update-ref", prefix + real.Judged, target);
				return new CommandResult(0, string.Empty, string.Empty);
			});
		Gate sut = real.Gate(checks);

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: false, push: true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, ErrorCode = (string?)null },
			outcome.Message ?? outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
		(await RealGit(real.Git, real.Origin, "rev-parse", "refs/heads/feature/42-x")).Trim().Should().Be(real.Judged);
	}

	// Only the job's own branch is pushed to: a worktree on main, on another job's branch, on a ref that is no branch or
	// on none pushes nothing. Each case is what git symbolic-ref answers.
	public static TheoryData<int, string, string, string> NotTheJobsBranch => new()
	{
		{ 0, "refs/heads/main\n", "", "{0} is on main, not a branch of job 42 (feature/42-* or fix/42-*)." },
		{
			0, "refs/heads/feature/421-x\n", "",
			"{0} is on feature/421-x, not a branch of job 42 (feature/42-* or fix/42-*)."
		},
		{ 0, "refs/heads/fix/7-x\n", "", "{0} is on fix/7-x, not a branch of job 42 (feature/42-* or fix/42-*)." },
		{
			0, "refs/heads/hotfix/42-x\n", "",
			"{0} is on hotfix/42-x, not a branch of job 42 (feature/42-* or fix/42-*)."
		},
		{ 0, "refs/heads/feature/42\n", "", "{0} is on feature/42, not a branch of job 42 (feature/42-* or fix/42-*)." },
		{
			0, "refs/feature/42-x\n", "",
			"{0} is on refs/feature/42-x, not a branch of job 42 (feature/42-* or fix/42-*)."
		},
		{
			0, "refs/heads/Feature/42-x\n", "",
			"{0} is on Feature/42-x, not a branch of job 42 (feature/42-* or fix/42-*)."
		},
		{
			0, "refs/heads/Fix/42-x\n", "",
			"{0} is on Fix/42-x, not a branch of job 42 (feature/42-* or fix/42-*)."
		},
		{
			0, "refs/Heads/feature/42-x\n", "",
			"{0} is on refs/Heads/feature/42-x, not a branch of job 42 (feature/42-* or fix/42-*)."
		},
		{ 1, "", "", "{0} is on no branch." },
		{ 128, "", "fatal: not a git repository\n", "fatal: not a git repository" },
	};

	[Theory]
	[MemberData(nameof(NotTheJobsBranch))]
	public async Task GateJobAsync_PushFromABranchNotTheJobs_KeepsThePassAndPushesNothing(
		int exitCode, string output, string error, string message)
	{
		// Arrange
		Branch(new CommandResult(exitCode, output, error));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = false,
			ErrorCode = "Gate.NotJobBranch",
			Message = string.Format(CultureInfo.InvariantCulture, message, Worktree),
		});
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[MemberData(nameof(NotTheJobsBranch))]
	public async Task ReleaseAsync_BranchNotTheJobs_IsRefusedAndPushesNothing(
		int exitCode, string output, string error, string message)
	{
		// Arrange
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		Branch(new CommandResult(exitCode, output, error));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			Value = (GateRun?)null,
			ErrorCode = "Gate.NotJobBranch",
			Message = string.Format(CultureInfo.InvariantCulture, message, Worktree),
		});
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// A Workshop job may change the protected files its trusted issue named; a person sees them before the push.
	[Fact]
	public async Task GateJobAsync_WorkshopJobChangingTheProtectedFilesIntakeListed_PassesAndListsThem()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		Folder.ReadGate().Value!.ProtectedChanged.Should().Equal(".github/workflows/ci.yml");
	}

	// The move to Spec checked who listed the protected files; a list written or changed after it names none.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task GateJobAsync_ProtectedFileListedAfterTheMoveToSpec_FailsItAsUnlisted(bool checkedOthers)
	{
		// Arrange
		await ProtectedFilesAsync(checkedOthers ? ["global.json"] : []);
		await IntakeAsync("""{ "kind": "change", "protectedFiles": [".github/workflows/ci.yml", "global.json"] }""");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ProtectedPath")
			.Which.Message.Should().Contain(".github/workflows/ci.yml");
		Folder.ReadGate().Value!.ProtectedChanged.Should().BeEmpty();
	}

	[Fact]
	public async Task GateJobAsync_WorkshopJobChangingAProtectedFileIntakeDidntList_FailsNamingOnlyThatOne()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0.github/workflows/release.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ProtectedPath")
			.Which.Message.Should().EndWith(": .github/workflows/release.yml.");
		Folder.ReadGate().Value!.ProtectedChanged.Should().Equal(".github/workflows/ci.yml");
	}

	// Intake names exact files: a folder in its list doesn't let the job change what's under it.
	[Fact]
	public async Task GateJobAsync_WorkshopJobChangingAFileUnderAFolderIntakeListed_FailsNamingIt()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/", ".github/workflows");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ProtectedPath")
			.Which.Message.Should().EndWith(": .github/workflows/ci.yml.");
		Folder.ReadGate().Value!.ProtectedChanged.Should().BeEmpty();
	}

	// The Workshop's own files stay out of every job's reach, whatever intake listed.
	[Fact]
	public async Task GateJobAsync_WorkshopJobChangingAnOwnedFileIntakeListed_FailsNamingIt()
	{
		// Arrange
		await ProtectedFilesAsync("factory/bin/gate.cs");
		Diff("M\0factory/bin/gate.cs\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ProtectedPath")
			.Which.Message.Should().EndWith(": factory/bin/gate.cs.");
		Folder.ReadGate().Value!.ProtectedChanged.Should().BeEmpty();
	}

	// CI runs the branch's own workflows with the repository's secrets, so protected changes wait for a person.
	[Fact]
	public async Task GateJobAsync_PushAfterAPassWithProtectedChanges_HoldsItAndPushesNothing()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, Held = true });
		Folder.ReadGate().Value!.Held.Should().BeTrue();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// A manual job's person wrote its protected changes, so the Manual Gate lists them for the reviewers and pushes.
	[Fact]
	public async Task GateJobAsync_PushOfAManualJobWithProtectedChanges_PushesItWithoutHolding()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true, Held = false });
		Folder.ReadGate().Value!.ProtectedChanged.Should().Equal(".github/workflows/ci.yml");
		await _patch.DidNotReceiveWithAnyArgs()
			.ReadAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task GateJobAsync_PushWithAGoAheadOnTheSameProtectedChanges_PushesIt()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		GoAhead(Head, "patch-1");
		Patch("patch-1");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true, Held = false });
		await _patch.Received(1).ReadAsync(
			Worktree,
			Arg.Any<string>(),
			Head,
			Arg.Is<IReadOnlyList<string>>(files => files.Count == 1 && files[0] == ".github/workflows/ci.yml"),
			Arg.Any<CancellationToken>());
	}

	// A branch's tests can move the checkout's origin/main, and its merge base is the branch's own to choose, so the
	// protected changes are read against the commit GitHub vouched for.
	[Fact]
	public async Task GateJobAsync_PushWithAGoAhead_ReadsTheProtectedPatchAgainstTheVerifiedMain()
	{
		// Arrange
		_origin.Answer = FixedOrigin.At(Verified).Answer;
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		GoAhead(Head, "patch-1");
		Patch("patch-1");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		await GateAsync(push: true);

		// Assert
		await _patch.Received(1).ReadAsync(
			Worktree,
			Verified,
			Head,
			Arg.Is<IReadOnlyList<string>>(files => files.Count == 1 && files[0] == ".github/workflows/ci.yml"),
			Arg.Any<CancellationToken>());
		await _patch.ReceivedWithAnyArgs(1)
			.ReadAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("patch-2")]
	[InlineData("")]
	public async Task GateJobAsync_PushWithAGoAheadOnOtherProtectedChanges_HoldsIt(string current)
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		GoAhead(Head, "patch-1");
		Patch(current);
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, Held = true });
	}

	// A repository that says nothing, or says a person reviews protected changes, keeps the hold, and its report
	// doesn't tell /workshop to skip anyone.
	[Theory]
	[InlineData(null)]
	[InlineData(true)]
	public async Task GateJobAsync_PersonReviewsProtectedLeftOutOrTrue_HoldsThePushAndSaysNoReviewIsSkipped(
		bool? personReviewsProtected)
	{
		// Arrange
		Gate sut = GateReviewing(personReviewsProtected);
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, Held = true });
		Folder.ReadGate().Value!.Held.Should().BeTrue();
		(await GateJsonAsync()).Should().Contain("\"held\": true").And.NotContain("noPersonReview");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// With the setting off the push isn't held, and the report still names every file the reviewers and the approver
	// judge in the person's place.
	[Fact]
	public async Task GateJobAsync_PersonReviewsProtectedFalse_PushesProtectedChangesAndSaysNoPersonReviews()
	{
		// Arrange
		Gate sut = GateReviewing(false);
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff(
			"M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0A\0src/UI/Security/LocalReturnUrl.cs\0"
			+ "A\0tests/UI.Tests.Unit/ProgramTests.cs\0");
		Commit("c1", "src/UI/Program.cs\0src/UI/Security/LocalReturnUrl.cs");
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/UI/Security/LocalReturnUrl.cs", [1, 1]));
		FileAt(Base, CiPath, CiWorkflow);
		FileAt(Head, CiPath, CiWorkflow + "      issues: write\n");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, Held = false, ErrorCode = (string?)null });
		Folder.ReadJob().Value!.GoAhead.Should().BeNull("no go-ahead is recorded");
		GateReport report = Folder.ReadGate().Value!;
		report.ProtectedChanged.Should().Equal(".github/workflows/ci.yml");
		report.HumanPaths.Should().Equal("src/UI/Security/LocalReturnUrl.cs");
		report.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(".github/workflows/ci.yml", "loosens", ["job build widens issues to write"])]);
		report.Held.Should().BeFalse();
		report.NoPersonReview.Should().BeTrue();
		(await GateJsonAsync()).Should().Contain("\"noPersonReview\": true").And.NotContain("\"held\"");
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// The setting lifts the person's review of the files the issue named, never the rule that the issue names them.
	[Fact]
	public async Task GateJobAsync_PersonReviewsProtectedFalseAndAnUnnamedProtectedFile_StillFails()
	{
		// Arrange
		Gate sut = GateReviewing(false);
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0.github/workflows/release.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().ContainSingle().Which.Should().Be(
			new GateFailure(
				"Gate.ProtectedPath",
				"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: "
				+ ".github/workflows/release.yml."));
		outcome.Value.Should().BeEquivalentTo(new { Passed = false, Pushed = false, Held = false });
		(await GateJsonAsync()).Should().NotContain("noPersonReview");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// A job's branch can't lift its own review: the Gate goes by what it was given, from the main checkout's config,
	// whatever the config in the job's worktree says.
	[Fact]
	public async Task GateJobAsync_JobsOwnConfigTurnsPersonReviewsOff_StillHoldsThePush()
	{
		// Arrange
		Gate sut = GateReviewing(true);
		string config = Path.Combine(Worktree, "factory", "config.json");
		Directory.CreateDirectory(Path.GetDirectoryName(config)!);
		await File.WriteAllTextAsync(config, ConfigWithoutAPersonsReview, TestContext.Current.CancellationToken);
		WorkshopConfig.Load(config).Value!.PersonReviewsProtected.Should().BeFalse("the job's own config turns it off");
		await ProtectedFilesAsync("factory/config.json");
		Diff("M\0factory/config.json\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, Held = true });
		Folder.ReadGate().Value!.ProtectedChanged.Should().Equal("factory/config.json");
		(await GateJsonAsync()).Should().Contain("\"held\": true").And.NotContain("noPersonReview");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// gate.cs is the only place that builds the Gate a person runs, and its config is the main checkout's: the setting
	// reaches the Gate from there, or false in the config would change nothing.
	[Fact]
	public void GateScript_Gate_GetsPersonReviewsProtectedFromTheMainCheckoutsConfig()
	{
		// Arrange
		DirectoryInfo? folder = new(AppContext.BaseDirectory);
		while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "factory", "bin", "gate.cs")))
		{
			folder = folder.Parent;
		}

		string script = File.ReadAllText(Path.Combine(folder!.FullName, "factory", "bin", "gate.cs"));

		// Act: the script with its comments and whitespace left out
		string code = string.Concat(
			script.Split('\n').Select(line => line.Split("//")[0])
				.SelectMany(line => line.Where(c => !char.IsWhiteSpace(c))));

		// Assert
		const string Construction = "Gategate=new(";
		const string Load = "WorkshopConfig.Load(";
		code.Should().Contain(Construction);
		string construction = code[code.IndexOf(Construction, StringComparison.Ordinal)..];
		construction[..construction.IndexOf(';', StringComparison.Ordinal)].Should().Contain(
			"personReviewsProtected:settings?.PersonReviewsProtected??true");
		code.Split(Load).Should().HaveCount(2, "the script reads one config");
		code.Should().Contain(Load + "Path.Combine(rootPath,\"factory\",\"config.json\"))");
	}

	// No go-ahead let this push through, so a stop the person lifted again ends nothing it rests on.
	[Fact]
	public async Task GateJobAsync_PersonReviewsProtectedFalseStoppedAndResumedMeanwhile_PushesIt()
	{
		// Arrange
		Gate sut = GateReviewing(false);
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		DuringTheFetch(() => Stop(resume: true));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, Held = false, ErrorCode = (string?)null, Message = (string?)null });
		Folder.ReadJob().Value!.Stops.Should().ContainSingle().Which.ResumeNote.Should().Be("go on");
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// A manual job's person still decides its merge, so its report never says that nobody reviews.
	[Fact]
	public async Task GateJobAsync_PersonReviewsProtectedFalseOnAManualJob_DoesntSayNoPersonReviews()
	{
		// Arrange
		Gate sut = GateReviewing(false);
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true, Held = false });
		Folder.ReadGate().Value!.ProtectedChanged.Should().Equal(".github/workflows/ci.yml");
		(await GateJsonAsync()).Should().NotContain("noPersonReview");
	}

	// /workshop stops a job at Approve for a humanPaths file alone, so the report says so for one too, protected file
	// or not.
	[Fact]
	public async Task GateJobAsync_PersonReviewsProtectedFalseAndOnlyAHumanPathChanged_SaysNoPersonReviews()
	{
		// Arrange
		Gate sut = GateReviewing(false);
		Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Gate, Round = 1 });
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Security/LocalReturnUrl.cs\0A\0tests/UI.Tests.Unit/ProgramTests.cs\0");
		Commit("c1", "src/UI/Program.cs\0src/UI/Security/LocalReturnUrl.cs");
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/UI/Security/LocalReturnUrl.cs", [1, 1]));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true, Held = false });
		GateReport report = Folder.ReadGate().Value!;
		report.HumanPaths.Should().Equal("src/UI/Security/LocalReturnUrl.cs");
		report.ProtectedChanged.Should().BeEmpty();
		(await GateJsonAsync()).Should().Contain("\"noPersonReview\": true");
	}

	// The setting counts only as the main checkout's factory/config.json says it, and only while that file is the one
	// GitHub's main holds: sandboxed commands can write the file, and the value gate.cs read from it.
	[Theory]
	[InlineData("missing", true)]
	[InlineData("empty", true)]
	[InlineData("malformed", true)]
	[InlineData("differs", true)]
	[InlineData("a link to the right bytes", true)]
	[InlineData("a named pipe", true)]
	[InlineData("no blob on GitHub", true)]
	[InlineData("only the worktree's copy matches", true)]
	[InlineData("GitHub's, and says true", true)]
	[InlineData("GitHub's, and says nothing", true)]
	[InlineData("CRLF of GitHub's LF", false)]
	[InlineData("GitHub's own, with a byte order mark", false)]
	[InlineData("a byte order mark GitHub's lacks", true)]
	public async Task GateJobAsync_PersonReviewsProtectedFalse_CountsOnlyWhenTheCheckoutsConfigIsGitHubs(
		string config, bool held)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Rows put a link and a named pipe in the file's place.");
		Gate sut = GateReviewing(false);
		const string saysTrue = "\"personReviewsProtected\": true,";
		const string saysFalse = "\"personReviewsProtected\": false,";
		const string mark = "\uFEFF";
		ConfigWithoutAPersonsReview.Should().Contain(saysFalse);
		// Where the checkout's file isn't GitHub's, git answers GitHub's good config by its id, in the main checkout only:
		// the lists come from there, and only the person's review is in question.
		switch (config)
		{
			case "missing":
				File.Delete(MainCheckoutsConfig);
				GitAnswersBlob(ConfigWithoutAPersonsReview);
				break;
			case "empty":
				MainCheckoutHas(string.Empty, onGitHub: ConfigWithoutAPersonsReview);
				break;
			case "malformed":
				MainCheckoutHas("{ \"personReviewsProtected\": false", onGitHub: ConfigWithoutAPersonsReview);
				break;
			case "differs":
				MainCheckoutHas(ConfigWithoutAPersonsReview + "\n", onGitHub: ConfigWithoutAPersonsReview);
				break;
			case "a link to the right bytes":
				string elsewhere = Path.Combine(_tested.Path, "config.json");
				File.Move(MainCheckoutsConfig, elsewhere);
				File.CreateSymbolicLink(MainCheckoutsConfig, elsewhere);
				GitAnswersBlob(ConfigWithoutAPersonsReview);
				break;
			case "a named pipe":
				// Nothing ever writes to it, so a Gate that opens it waits for ever.
				File.Delete(MainCheckoutsConfig);
				CommandResult pipe = await new ProcessCommandRunner("mkfifo").RunAsync(
					[MainCheckoutsConfig], TestContext.Current.CancellationToken);
				pipe.ExitCode.Should().Be(0, pipe.Error);
				GitAnswersBlob(ConfigWithoutAPersonsReview);
				break;
			case "no blob on GitHub":
				_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Head, new Dictionary<string, string>()));
				break;
			case "only the worktree's copy matches":
				MainCheckoutHas(ConfigWithoutAPersonsReview + "\n", onGitHub: ConfigWithoutAPersonsReview);
				string own = Path.Combine(Worktree, "factory", "config.json");
				Directory.CreateDirectory(Path.GetDirectoryName(own)!);
				await File.WriteAllTextAsync(own, ConfigWithoutAPersonsReview, TestContext.Current.CancellationToken);
				break;
			case "GitHub's, and says true":
				string reviewed = ConfigWithoutAPersonsReview.Replace(saysFalse, saysTrue, StringComparison.Ordinal);
				MainCheckoutHas(reviewed, onGitHub: reviewed);
				break;
			case "GitHub's, and says nothing":
				string silent = ConfigWithoutAPersonsReview.Replace(saysFalse, string.Empty, StringComparison.Ordinal);
				MainCheckoutHas(silent, onGitHub: silent);
				break;
			case "GitHub's own, with a byte order mark":
				MainCheckoutHas(mark + ConfigWithoutAPersonsReview, onGitHub: mark + ConfigWithoutAPersonsReview);
				(await File.ReadAllBytesAsync(MainCheckoutsConfig, TestContext.Current.CancellationToken))
					.Should().StartWith(new byte[] { 0xEF, 0xBB, 0xBF });
				break;
			case "a byte order mark GitHub's lacks":
				MainCheckoutHas(mark + ConfigWithoutAPersonsReview, onGitHub: ConfigWithoutAPersonsReview);
				break;
			default:
				ConfigWithoutAPersonsReview.Should().Contain("\n").And.NotContain("\r");
				MainCheckoutHas(
					ConfigWithoutAPersonsReview.Replace("\n", "\r\n", StringComparison.Ordinal),
					onGitHub: ConfigWithoutAPersonsReview);
				break;
		}

		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act: on another thread and under a time limit, which only a Gate that opens the named pipe runs into, since
		// the open itself is what waits
		Outcome<GateRun> outcome = await Task
			.Run(() => sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = !held, Held = held, NoPersonReview = !held, ErrorCode = (string?)null });
		string report = await GateJsonAsync();
		if (held)
		{
			report.Should().Contain("\"held\": true").And.NotContain("noPersonReview");
		}
		else
		{
			report.Should().Contain("\"noPersonReview\": true").And.NotContain("\"held\"");
		}

		await _git.Received(held ? 0 : 1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// Sandboxed commands can write the main checkout's config, and gate.cs hands the Gate the lists it read there: the
	// Gate adds the ones in the config GitHub's main holds, so that file can add a path and never take one away.
	[Theory]
	[InlineData("protectedPaths emptied", "", HumanOnGitHub, false, CiPath, SecurityFile, true)]
	[InlineData("humanPaths emptied", ProtectedOnGitHub, "", false, CiPath, SecurityFile, true)]
	[InlineData("both emptied", "", "", false, CiPath, SecurityFile, true)]
	[InlineData("one entry taken out of each", "global.json", "src/UI/Auth/**", false, CiPath, SecurityFile, true)]
	[InlineData("a protected file intake didn't name", "", "", false, CiPath, SecurityFile, false)]
	[InlineData(
		"an entry more than GitHub's", ProtectedOnGitHub + ",docs/**", HumanOnGitHub + ",src/UI/Program.cs", false,
		CiPath + ",docs/notes.md", "src/UI/Program.cs," + SecurityFile, true)]
	[InlineData("a path both name", ProtectedOnGitHub, HumanOnGitHub, false, CiPath, SecurityFile, true)]
	[InlineData("a person reviews, and both emptied", "", "", true, CiPath, SecurityFile, true)]
	[InlineData("GitHub's blob has a byte order mark", "", "", false, CiPath, SecurityFile, true)]
	[InlineData("GitHub's keys are in another letter case", "", "", false, CiPath, SecurityFile, true)]
	[InlineData("no such file on GitHub", "", "", false, "", "", false)]
	public async Task GateJobAsync_MainCheckoutsConfigIsNotGitHubs_NeverShortensTheProtectedOrHumanPaths(
		string row, string handedProtected, string handedHuman, bool personReviews, string expectedProtected,
		string expectedHuman, bool held)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(handedProtected);
		ArgumentNullException.ThrowIfNull(handedHuman);
		ArgumentNullException.ThrowIfNull(expectedProtected);
		ArgumentNullException.ThrowIfNull(expectedHuman);
		Gate sut = GateHanded(Listed(handedProtected), Listed(handedHuman), personReviews);
		// The checkout's own config, with both lists emptied, is in the job's worktree too: neither is GitHub's.
		const string shortened = "{ \"personReviewsProtected\": false, \"protectedPaths\": [], \"humanPaths\": [] }\n";
		Directory.CreateDirectory(Path.Combine(Worktree, "factory"));
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, "factory", "config.json"), shortened, TestContext.Current.CancellationToken);
		switch (row)
		{
			case "no such file on GitHub":
				Directory.CreateDirectory(Path.GetDirectoryName(MainCheckoutsConfig)!);
				await File.WriteAllTextAsync(MainCheckoutsConfig, shortened, TestContext.Current.CancellationToken);
				break;
			case "GitHub's blob has a byte order mark":
				// The runner reads git's output as text, which drops the mark the id was made with.
				MainCheckoutHas(shortened, onGitHub: "\uFEFF" + ConfigOnGitHub, answered: ConfigOnGitHub);
				break;
			case "GitHub's keys are in another letter case":
				// The config's loader ignores the letter case of a key, so the Gate's own read of the lists does too.
				MainCheckoutHas(
					shortened,
					onGitHub: ConfigOnGitHub
						.Replace("\"protectedPaths\"", "\"ProtectedPaths\"", StringComparison.Ordinal)
						.Replace("\"humanPaths\"", "\"HUMANPATHS\"", StringComparison.Ordinal));
				break;
			default:
				MainCheckoutHas(shortened, onGitHub: ConfigOnGitHub);
				break;
		}

		string unnamed = row == "a protected file intake didn't name" ? "M\0.github/workflows/release.yml\0" : string.Empty;
		string local = row == "an entry more than GitHub's" ? "A\0docs/notes.md\0" : string.Empty;
		await ProtectedFilesAsync(Listed(expectedProtected));
		Diff(
			$"M\0{CiPath}\0{unnamed}M\0src/UI/Program.cs\0A\0{SecurityFile}\0{local}"
			+ "A\0tests/UI.Tests.Unit/ProgramTests.cs\0");
		Commit("c1", "src/UI/Program.cs\0" + SecurityFile);
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), (SecurityFile, [1, 1]));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		if (unnamed.Length > 0)
		{
			outcome.Value!.Failures.Should().Equal(new GateFailure(
				"Gate.ProtectedPath",
				"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: "
				+ ".github/workflows/release.yml."));
		}
		else
		{
			outcome.Value!.Failures.Should().BeEmpty();
		}

		bool pushed = row == "no such file on GitHub";
		outcome.Value.Should().BeEquivalentTo(new { Passed = unnamed.Length == 0, Pushed = pushed, Held = held });
		GateReport report = Folder.ReadGate().Value!;
		report.ProtectedChanged.Should().Equal(Listed(expectedProtected));
		report.HumanPaths.Should().Equal(Listed(expectedHuman));
		report.Held.Should().Be(held);
		report.NoPersonReview.Should().BeFalse();
		await _git.Received(pushed ? 1 : 0).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// The runner hands the Gate a blob as text, so this row goes through the real runner and real git: GitHub's config
	// starts with a byte order mark, and the Gate still takes it for the blob GitHub named and reads its lists.
	[Fact]
	public async Task GateJobAsync_GitHubsConfigWithAByteOrderMarkReadByRealGit_GivesItsLists()
	{
		// Arrange
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);
		real.Job.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		string onGitHub = Path.Combine(folder.Path, "config.json");
		await File.WriteAllBytesAsync(
			onGitHub,
			[0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(
				"{ \"protectedPaths\": [ \"docs/**\" ], \"humanPaths\": [ \"docs/notes.md\" ] }\n")],
			TestContext.Current.CancellationToken);
		string blob = (await RealGit(real.Git, real.Root, "hash-object", "-w", onGitHub)).Trim();
		blob.Should().Be("32877384f48c64a091ff30c08693fb4158a22730", "the id git gives the bytes with their mark");
		Gate sut = new(
			real.Git, new GitBranchChanges(real.Git), PassingChecks(), [], [], real.Folders,
			new FixedTime(FixedTime.Noon),
			FixedOrigin.At(real.Main, new Dictionary<string, string> { ["factory/config.json"] = blob }));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		GateReport report = real.Job.ReadGate().Value!;
		report.ProtectedChanged.Should().Equal("docs/notes.md");
		report.HumanPaths.Should().Equal("docs/notes.md");
	}

	// With a config in the checkout that isn't GitHub's, the lists GitHub's main holds are the only ones to trust: when
	// they can't be read, the run is refused as for a main that can't be verified, before any check runs.
	[Theory]
	[InlineData("a failed read", false)]
	[InlineData("a failed read", true)]
	[InlineData("another file's bytes under the id", false)]
	[InlineData("an empty blob", false)]
	[InlineData("not JSON", false)]
	[InlineData("no JSON object", false)]
	[InlineData("without protectedPaths", false)]
	[InlineData("without humanPaths", false)]
	[InlineData("a list that isn't a list of text", false)]
	public async Task GateJobAsync_GitHubsConfigCantBeRead_IsRefusedBeforeTheChecks(string blob, bool personReviews)
	{
		// Arrange
		Gate sut = GateHanded([], [], personReviews);
		await EarlierReportAsync();
		const string shortened = "{ \"personReviewsProtected\": false, \"protectedPaths\": [], \"humanPaths\": [] }\n";
		string? onGitHub = blob switch
		{
			"an empty blob" => string.Empty,
			"not JSON" => "{ \"protectedPaths\": [",
			"no JSON object" => "[]\n",
			"without protectedPaths" => "{ \"humanPaths\": [] }\n",
			"without humanPaths" => "{ \"protectedPaths\": [] }\n",
			"a list that isn't a list of text" => "{ \"protectedPaths\": [ 1 ], \"humanPaths\": [] }\n",
			_ => null,
		};
		switch (blob)
		{
			case "a failed read":
				// git has no such object, and answers as the constructor says.
				MainCheckoutHas(shortened, onGitHub: ConfigOnGitHub, answered: null);
				break;
			case "another file's bytes under the id":
				MainCheckoutHas(shortened, onGitHub: ConfigOnGitHub, answered: shortened);
				break;
			default:
				// These bytes are the blob GitHub named, so only the look at what they say refuses them.
				MainCheckoutHas(shortened, onGitHub: onGitHub!);
				break;
		}

		await ProtectedFilesAsync(CiPath);
		Diff($"M\0{CiPath}\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Be(
			"The main checkout's factory/config.json isn't the one GitHub's main holds, and GitHub's couldn't be read "
			+ "there, so the protected and human paths can't be trusted. Pull the main checkout, then run the gate "
			+ "again.");
		outcome.Value.Should().BeNull();
		File.Exists(Path.Combine(Folder.Path, "gate.json")).Should().BeFalse();
		File.Exists(Folder.GateSummaryPath).Should().BeFalse();
		await _checks.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
		// The one read, in the main checkout, which fetches no object it lacks.
		(string line, string? variables) = Recorded("cat-file").Should().ContainSingle().Subject;
		line.Should().StartWith($"-C|{_root.Path}|").And.Contain("|--no-lazy-fetch|")
			.And.EndWith($"|cat-file|blob|{_origin.Answer.Value!.RootBlobs["factory/config.json"]}");
		variables.Should().Contain("GIT_NO_LAZY_FETCH=1");
	}

	// The verdict compares where the branch left main with its head, as the changed-file list does, so a main that
	// moved on isn't counted against the branch, and a replace ref can't swap either side.
	[Fact]
	public async Task GateJobAsync_ProtectedWorkflowChanged_WritesItsTighteningVerdict()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		FileAt(Base, CiPath, CiWorkflow);
		FileAt(Head, CiPath, CiWorkflow + "      issues: write\n");

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(".github/workflows/ci.yml", "loosens", ["job build widens issues to write"])]);
		(await File.ReadAllTextAsync(Path.Combine(Folder.Path, "gate.json"), TestContext.Current.CancellationToken))
			.Should().Contain("\"tightening\": [");
	}

	// An added file has nothing before it and a deleted one nothing after, so git is never asked for that side.
	[Theory]
	[InlineData(
		"A", ".claude/agents/helper.md", Head, "---\nname: helper\ntools: Read\n---\n", "loosens", "adds tool Read")]
	[InlineData("D", CiPath, Base, CiWorkflow, "tightens", null)]
	public async Task GateJobAsync_ProtectedFileAddedOrDeleted_JudgesTheMissingSideAsAbsent(
		string status, string path, string commit, string text, string verdict, string? reason)
	{
		// Arrange
		Gate sut = new(
			_git, _branches, _checks, [".claude/**", ".github/**"], [], _folders, new FixedTime(FixedTime.Noon), _origin,
			protectedPatch: _patch);
		await ProtectedFilesAsync(path);
		Diff($"{status}\0{path}\0M\0src/UI/Program.cs\0");
		FileAt(commit, path, text);

		// Act
		await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		Folder.ReadGate().Value!.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(path, verdict, reason is null ? [] : [reason])]);
		await _git.ReceivedWithAnyArgs(1).RunAsync(default!, default!, TestContext.Current.CancellationToken);
		await _git.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	// The check is advisory, so a side it can't read is reported and the job goes on.
	[Fact]
	public async Task GateJobAsync_TighteningReadFails_ReportsCantJudgeWithGitsErrorAndStillPasses()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("cat-file")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: bad object\n"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		Folder.ReadGate().Value!.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(".github/workflows/ci.yml", "cantJudge", ["fatal: bad object"])]);
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Failures = Array.Empty<GateFailure>(), ErrorCode = (string?)null });
		Folder.ReadGate().Value!.Passed.Should().BeTrue();
	}

	// Git's error can quote the branch's own path, so it's shown on one line as the check's other reasons are.
	[Fact]
	public async Task GateJobAsync_TighteningReadFailsOverSeveralLines_ReportsGitsErrorOnOneLine()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("cat-file")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: bad\u001b[2J object\nhint: try again\n"));

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(".github/workflows/ci.yml", "cantJudge", ["fatal: bad [2J object hint: try again"])]);
	}

	// Without a commit, git would read ":<path>" from the index, which is no side of the branch.
	[Fact]
	public async Task GateJobAsync_TighteningWithNoMergeBase_ReportsCantJudgeWithoutAskingGit()
	{
		// Arrange
		await ProtectedFilesAsync(CiPath);
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		_changes = _changes with { MergeBase = string.Empty };

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(CiPath, "cantJudge", ["the branch's commits couldn't be named"])]);
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("cat-file")), Arg.Any<CancellationToken>());
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("cat-file")),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_NoProtectedChange_WritesAnEmptyTightening()
	{
		// Arrange

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value!.Tightening.Should().NotBeNull().And.BeEmpty();
	}

	// No verdict decides anything: a person's go-ahead still releases a loosening change, and a change that only
	// tightens still waits for a person.
	[Theory]
	[InlineData(true, "contents: write", "loosens", true, false)]
	[InlineData(false, "contents: none", "tightens", false, true)]
	public async Task GateJobAsync_TighteningVerdicts_LeaveThePassAndTheHoldAsTheyWere(
		bool goAhead, string scope, string verdict, bool pushed, bool held)
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		if (goAhead)
		{
			GoAhead(Head, "patch-1");
			Patch("patch-1");
		}

		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		FileAt(Base, CiPath, CiWorkflow);
		FileAt(Head, CiPath, CiWorkflow.Replace("contents: read", scope, StringComparison.Ordinal));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = pushed, Held = held });
		Folder.ReadGate().Value!.Tightening.Should().ContainSingle().Which.Verdict.Should().Be(verdict);
		await _git.Received(pushed ? 1 : 0).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// The tightening check gives the reason "not a file the check judges" only once git read the file from its commit.
	// A tracked file whose name isn't UTF-8 can't be asked about by name, so whether it was edited can't be told: the
	// worktree's status refuses it, and the gate judges nothing.
	[Theory]
	[MemberData(nameof(AwkwardFileNames.All), MemberType = typeof(AwkwardFileNames))]
	public async Task GateJobAsync_ProtectedFileWithAnAwkwardName_ReportsItUnderItsRealNameOrRefusesOneNotUtf8(
		string name)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);
		real.Job.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		await File.WriteAllTextAsync(
			Path.Combine(real.Job.Path, "intake.json"),
			$$"""{ "kind": "change", "protectedFiles": ["{{JsonEncodedText.Encode(name)}}"] }""",
			TestContext.Current.CancellationToken);
		try
		{
			await AwkwardFileNames.WriteAsync(real.Job.Worktree, name, "notes\n");
			await RealGit(real.Git, real.Job.Worktree, "add", "-A");
			await RealGit(real.Git, real.Job.Worktree, "commit", "-m", "awkward");
			Gate sut = new(
				real.Git, new GitBranchChanges(real.Git), PassingChecks(), ["*.log"], [], real.Folders,
				new FixedTime(FixedTime.Noon), FixedOrigin.At(real.Main));

			// Act
			Outcome<GateRun> outcome = await sut.GateJobAsync(
				Issue, merge: false, push: false, TestContext.Current.CancellationToken);

			// Assert
			if (!AwkwardFileNames.IsUtf8(name))
			{
				outcome.Value.Should().BeNull();
				outcome.ErrorCode.Should().Be("Gate.GitFailed");
				outcome.Message.Should().Be(
					$"{real.Job.Worktree} has a tracked file whose path isn't UTF-8 (li\uFFFDb.log), so its changes "
						+ "can't be read.");
				return;
			}

			outcome.ErrorCode.Should().BeNull(outcome.Message);
			GateReport report = real.Job.ReadGate().Value!;
			report.ProtectedChanged.Should().Equal(name);
			TighteningVerdict verdict = report.Tightening.Should().ContainSingle().Which;
			verdict.Path.Should().Be(name);
			verdict.Verdict.Should().Be("cantJudge");
			verdict.Reasons.Should().Equal("not a file the check judges");
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(folder.Path);
		}
	}

	// A line break or a terminal escape in a name would forge a line of the Gate's output. Each row's message is whole.
	// "{0}" is the folder the checkout lies in, and "{1}" a name's 200 letters, more than a reason of the tightening
	// check keeps.
	[Theory]
	[InlineData(
		"Gate.ProtectedPath",
		"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: factory/a b.log, "
			+ "factory/c  [31md{1}.log.")]
	[InlineData(
		"Gate.KindViolation",
		"A refactor job changes no tests, but this one changed: tests/UI.Tests.Unit/a  [31mb{1}.cs.")]
	[InlineData(
		"Gate.ReceivedSnapshot",
		"The job committed snapshots that were never accepted: tests/UI.Tests.E2E/a  [31mb{1}.received.png.")]
	[InlineData(
		"Gate.SnapshotChanged",
		"Intake didn't flag ui, but the job changed snapshot baselines: tests/UI.Tests.E2E/a  [31mb{1}.verified.png.")]
	[InlineData(
		"Gate.LongLine",
		"These added lines are over 120 columns, counting a tab as 2: src/UI/a  [31mb{1}.cs:7 (121).")]
	[InlineData(
		"Gate.NotMeasured",
		"These changed files' projects have no file in the merged coverage, so no test measured them: "
			+ "src/Lib/a  [31mb{1}.cs. Test the project, or rename it if its assembly's name contains .Tests, which the "
			+ "coverage leaves out.")]
	[InlineData(
		"Gate.NotMeasured",
		"These changed files aren't in the merged coverage, and the branch changes build files that move compile items "
			+ "(src/UI/c  [31md{1}.csproj.user), so they may be compiled into an assembly the coverage leaves out: "
			+ "src/UI/a  [31mb{1}.cs.",
		"a build file")]
	[InlineData("Gate.LowCoverage", "Line coverage of these changed files is under 80%: src/UI/a  b{1}.cs (25%).")]
	[InlineData(
		"Gate.BuildFileAbove",
		"A build in the job's worktree would read these, which no diff shows: {0}/nuget.config. Inside the repository, "
			+ "delete each, or restore it to the job's merge base and GitHub's main: pull main when the checkout is behind, "
			+ "or merge origin/main into the job's branch when the branch is. One above the repository that you keep can be "
			+ "named in WORKSHOP_TRUSTED_BUILD_FILES instead. Then gate again.")]
	[InlineData("Gate.NoWorktree", "There's no worktree at {0}/repo/.worktrees/42.")]
	[InlineData(
		"Gate.NotJobBranch",
		"{0}/repo/.worktrees/42 is on main, not a branch of job 42 (feature/42-* or fix/42-*).", "on main")]
	[InlineData("Gate.NotJobBranch", "{0}/repo/.worktrees/42 is on no branch.", "on no branch")]
	public async Task GateJobAsync_FailureNamingAPathWithHiddenCharacters_ShowsThemAsSpaces(
		string code, string message, string how = "")
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(code);
		using TempDirectory outer = new();
		string name = new('x', 200);
		string expected = string.Format(
			CultureInfo.InvariantCulture, message, $"{outer.Path}/odd  [31mfolder/{name}", name);
		Gate gate = _sut;
		bool push = code == "Gate.NotJobBranch";
		switch (code)
		{
			case "Gate.ProtectedPath":
				await ProtectedFilesAsync("factory/a b.log");
				Diff($"M\0factory/a\nb.log\0M\0factory/c\n\u001b[31md{name}.log\0");
				break;
			case "Gate.KindViolation":
				await IntakeAsync(JobKind.Refactor);
				Diff($"A\0tests/UI.Tests.Unit/a\n\u001b[31mb{name}.cs\0");
				gate = new Gate(
					_git, _branches, _checks, [], ["tests/**"], _folders, new FixedTime(FixedTime.Noon), _origin,
					uiPaths: ["tests/**"]);
				break;
			case "Gate.ReceivedSnapshot":
				Diff($"A\0tests/UI.Tests.E2E/a\n\u001b[31mb{name}.received.png\0");
				break;
			case "Gate.SnapshotChanged":
				await IntakeAsync("""{ "kind": "feature", "surfaces": [] }""");
				Diff($"M\0tests/UI.Tests.E2E/a\n\u001b[31mb{name}.verified.png\0");
				break;
			case "Gate.LongLine":
				Added(new AddedLine($"src/UI/a\n\u001b[31mb{name}.cs", 7, new string('x', 121)));
				break;
			case "Gate.NotMeasured":
				Project("src/UI/UI.csproj");
				Project("src/Lib/Lib.csproj");
				Diff(how == "a build file"
					? $"A\0src/UI/c\n\u001b[31md{name}.csproj.user\0A\0src/UI/a\n\u001b[31mb{name}.cs\0"
					: $"A\0src/Lib/a\n\u001b[31mb{name}.cs\0");
				break;
			case "Gate.LowCoverage":
				// The report is XML, which holds no escape character and reads a bare line break in a name as a space.
				Diff($"A\0src/UI/a\n\u202Eb{name}.cs\0");
				Coverage(($"src/UI/a&#10;\u202Eb{name}.cs", [1, 0, 0, 0]));
				break;
			case "Gate.BuildFileAbove":
				string above = Path.Combine(AwkwardFileNames.MakeHiddenFolder(outer.Path), name);
				await WriteAsync(Path.Combine(above, "nuget.config"), "<configuration />");
				gate = GateOf(new JobFolders(Path.Combine(above, "repo")), makeWorktree: true);
				break;
			default:
				JobFolders folders = new(Path.Combine(AwkwardFileNames.MakeHiddenFolder(outer.Path), name, "repo"));
				gate = GateOf(folders, makeWorktree: push);
				Diff("M\0docs/notes.md\0");
				Commits(("d1", "docs/notes.md\0"));
				Branch(
					how == "on main"
						? new CommandResult(0, "refs/heads/main\n", string.Empty)
						: new CommandResult(1, string.Empty, string.Empty),
					folders.For(Issue).Worktree);
				break;
		}

		// Act
		Outcome<GateRun> outcome =
			await gate.GateJobAsync(Issue, merge: false, push, TestContext.Current.CancellationToken);

		// Assert
		if (outcome.Value is not { } run)
		{
			outcome.Should().BeEquivalentTo(new { ErrorCode = code, Message = expected });
		}
		else if (push)
		{
			run.Should().BeEquivalentTo(new { Passed = true, Pushed = false, ErrorCode = code, Message = expected });
			Recorded("push").Should().BeEmpty();
		}
		else
		{
			run.Failures.Should().Equal(new GateFailure(code, expected));
		}

		if (code == "Gate.KindViolation")
		{
			GateReport report = Folder.ReadGate().Value!;
			report.HumanPaths.Should().Equal($"tests/UI.Tests.Unit/a\n\u001b[31mb{name}.cs");
			report.UiPaths.Should().Equal($"tests/UI.Tests.Unit/a\n\u001b[31mb{name}.cs");
		}
	}

	[Fact]
	public async Task BaselineAsync_NuGetConfigAboveInAFolderWithHiddenCharacters_ShowsThemAsSpaces()
	{
		// Arrange
		MainCheckout();
		string scratch = AwkwardFileNames.MakeHiddenFolder(_scratch.Path);
		await WriteAsync(Path.Combine(scratch, "nuget.config"), "<configuration />");

		// Act
		Outcome<TestBaseline> outcome = await GateIn(scratch).BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Gate.BuildFileAbove",
			Message = "NuGet would read these above the baseline's folder, and could restore other packages: "
				+ $"{_scratch.Path}/odd  [31mfolder/nuget.config. Remove each, then count again.",
		});
		await _scripts.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReleaseAsync_NoWorktreeInAFolderWithHiddenCharacters_ShowsThemAsSpaces()
	{
		// Arrange
		JobFolders folders = new(Path.Combine(AwkwardFileNames.MakeHiddenFolder(_scratch.Path), "repo"));

		// Act
		Outcome<GateRun> outcome = await GateOf(folders, makeWorktree: false)
			.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			Value = (GateRun?)null,
			ErrorCode = "Gate.NoWorktree",
			Message = $"There's no worktree at {_scratch.Path}/odd  [31mfolder/repo/.worktrees/42.",
		});
		Recorded("push").Should().BeEmpty();
	}

	[Fact]
	public async Task BaselineAsync_ChecksFailInAFolderWithHiddenCharacters_ShowsTheLogsPathWithSpaces()
	{
		// Arrange
		MainCheckout();
		_scripts.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(3, "Test run summary: Failed!\n", "error CS1002: ; expected\n"));
		string folder = AwkwardFileNames.MakeHiddenFolder(_pushes.Path);
		Gate gate = GateOf(new JobFolders(Path.Combine(folder, "repo")), makeWorktree: false);

		// Act
		Outcome<TestBaseline> outcome = await gate.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Gate.ChecksFailed",
			Message = "factory/checks.sh exited with 3 on main, as "
				+ $"{_pushes.Path}/odd  [31mfolder/repo/factory/jobs/main-tests.log shows; fix main first.",
		});
		string log = Path.Combine(folder, "repo", "factory", "jobs", "main-tests.log");
		(await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken))
			.Should().Be("Test run summary: Failed!\nerror CS1002: ; expected\n");
	}

	// The gate runs outside the sandbox, and git fetches an object the worktree lacks from a promisor remote by itself,
	// with the program the config names: the read of a protected file's text fails instead.
	[Fact]
	public async Task GateJobAsync_PromisorRemoteProgramAndAMissingBlob_ReportsCantJudgeWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		RealJob real = await RealJobWithAWorkflowAsync(folder.Path);
		WorktreeGitTests.Planted planted = new(outside.Path);
		await planted.PromisorAsync(real.Git, real.Job.Worktree, "planted");
		await WorktreeGitTests.DeleteObjectAsync(real.Git, real.Job.Worktree, $"{real.Judged}:{CiPath}");
		await planted.ControlAsync(
			real.Git, real.Job.Worktree, ["promisor"], [], "cat-file", "blob", $"{real.Judged}:{CiPath}");
		Gate sut = WorkflowGate(real, real.Git, PassingChecks());

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		planted.Ran("promisor").Should().BeFalse("the gate fetches no object the worktree lacks");
		real.Job.ReadGate().Value!.Tightening.Should().ContainSingle()
			.Which.Should().BeEquivalentTo(new { Path = CiPath, Verdict = "cantJudge" });
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, ErrorCode = (string?)null },
			outcome.Message ?? outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
	}

	[Fact]
	public async Task GateJobAsync_PushWithAProtectedChange_ReadsTheWorktreeWithTheProtections()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		FileAt(Base, CiPath, CiWorkflow);
		FileAt(Head, CiPath, CiWorkflow + "      issues: write\n");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true });
		string read = $"-C|{Worktree}|{WorktreeGitTests.Options}";
		Recorded("cat-file").Should().BeEquivalentTo(new (string, string?)[]
		{
			($"{read}cat-file|blob|{Base}:{CiPath}", WorktreeGitTests.Variables),
			($"{read}cat-file|blob|{Head}:{CiPath}", WorktreeGitTests.Variables),
		});
		Recorded("symbolic-ref").Should().Equal(($"{read}symbolic-ref|-q|HEAD", WorktreeGitTests.Variables));
		Recorded("config").Should().BeEmpty();
		Recorded("push").Should().ContainSingle()
			.Which.Line.Split('|').Should().Contain(Address).And.NotContain(Worktree);
	}

	// The programs are planted before the gate runs, and the head's commit goes as the branch is read for the push, so
	// neither of the gate's own two reads of the worktree may run one or fetch, and nor may the push's fetch of that
	// commit, which fails.
	[Fact]
	public async Task GateJobAsync_ProgramsInTheWorktreesConfig_JudgesAndRunsNoneWhenThePushCantFetch()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		RealJob real = await RealJobWithAWorkflowAsync(folder.Path);
		string worktree = real.Job.Worktree;
		WorktreeGitTests.Planted planted = new(outside.Path);
		await planted.FsmonitorAsync(real.Git, worktree);

		// The attribute is the branch's own, in a committed .gitattributes: a status refuses one no commit holds. Its
		// commit is the job's head from here on, the one the gate judges.
		await planted.FilterAsync(real.Git, worktree, ".gitignore", committed: true);
		string judged = (await RealGit(real.Git, worktree, "rev-parse", "HEAD")).Trim();
		await planted.ControlAsync(real.Git, worktree, ["fsmonitor", "planted"], [".gitignore"]);
		await planted.PromisorAsync(real.Git, worktree, "planted");
		WorktreeGitTests.RecordingGit git = new(real.Git)
		{
			Before = async args =>
			{
				if (args.Contains("symbolic-ref"))
				{
					await WorktreeGitTests.DeleteObjectAsync(real.Git, worktree, judged);
				}
			},
		};
		Gate sut = WorkflowGate(real, git, PassingChecks());

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: false, push: true, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("no program the config names may run");
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = false, ErrorCode = "Gate.GitFailed", Head = judged },
			outcome.Message ?? outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
		real.Job.ReadGate().Value!.Tightening.Should().BeEquivalentTo(
			[new TighteningVerdict(".github/workflows/ci.yml", "loosens", ["job build widens issues to write"])]);
		git.Of("push").Should().BeEmpty();
		string read = $"-C|{worktree}|{WorktreeGitTests.Options}";
		git.Of("cat-file").Should().BeEquivalentTo(new (string, string?)[]
		{
			($"{read}cat-file|blob|{real.Main}:.github/workflows/ci.yml", WorktreeGitTests.Variables),
			($"{read}cat-file|blob|{judged}:.github/workflows/ci.yml", WorktreeGitTests.Variables),
		});
		git.Of("symbolic-ref").Should().Equal(($"{read}symbolic-ref|-q|HEAD", WorktreeGitTests.Variables));
	}

	// The checkout's config would answer with a hooks folder, but the push runs no hook and never asks for one.
	[Fact]
	public async Task GateJobAsync_PushWithAHooksPathInTheCheckout_NeverReadsIt()
	{
		// Arrange
		Git("config", new CommandResult(0, ".githooks\n", string.Empty));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value!.Pushed.Should().BeTrue();
		Recorded("config").Should().BeEmpty();
		Recorded("push").Should().ContainSingle().Which.Line.Should().NotContain(".githooks");
	}

	[Fact]
	public async Task GateJobAsync_FetchForThePushFails_KeepsThePassAndPushesNothing()
	{
		// Arrange
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		Fetch(new CommandResult(128, string.Empty, "fatal: remote error: upload-pack: not our ref\n"));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = false,
			ErrorCode = "Gate.GitFailed",
			Message = "fatal: remote error: upload-pack: not our ref",
		});
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// The Gate pushes outside the sandbox, and sandboxed commands can write the checkout's git config: a push from the
	// worktree to origin would run the programs that config names.
	[Theory]
	[InlineData("--push")]
	[InlineData("--merge --push")]
	[InlineData("--release")]
	public async Task Push_ProgramsInTheCheckoutsConfig_RunsNoneAndReachesTheTrustedBranch(string command)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		RealJob real = await RealJobAsync(folder.Path);
		await RealGit(real.Git, real.Root, "update-ref", "refs/remotes/origin/main", real.Main);
		if (command == "--release")
		{
			Job started = Job.Start(Issue, "Pin the CI image");
			JobEvent given = new(
				JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "go-ahead", GoAhead: real.Judged,
				ProtectedPatch: "patch-1");
			real.Job.WriteJob(started with { Stage = JobStage.Approve, History = [.. started.History, given] });
			real.Job.WriteGate(
				new GateReport(Issue, real.Judged, true, FixedTime.Noon, [], [], [".github/workflows/ci.yml"], Held: true),
				"log",
				null);
		}

		WorktreeGitTests.Planted planted = new(outside.Path);
		await RealGit(real.Git, real.Root, "config", "core.sshCommand", planted.Program("ssh", "exit 1"));
		await RealGit(real.Git, real.Root, "config", "credential.helper", "!" + planted.Program("helper", "exit 0"));
		// git splits an ext:: address at its spaces and asks no shell, so the program is the script's own path, with
		// the spaces and percent signs in it escaped.
		planted.Program("ext", "exit 1");
		string program = Path.Combine(outside.Path, "ext.sh")
			.Replace("%", "%%", StringComparison.Ordinal).Replace(" ", "% ", StringComparison.Ordinal);
		await RealGit(real.Git, real.Root, "config", "protocol.ext.allow", "always");
		await RealGit(real.Git, real.Root, "config", "remote.origin.url", $"ext::sh {program}");
		string hooks = GitBranchPushTests.HooksFolder(planted, outside.Path, "pre-push", "reference-transaction");
		await RealGit(real.Git, real.Root, "config", "core.hooksPath", hooks);

		// A plain push to origin in the worktree runs the program its address names.
		await real.Git.RunAsync(
			["-C", real.Job.Worktree, "push", "origin", "feature/42-x"], TestContext.Current.CancellationToken);
		planted.Ran("ext").Should().BeTrue("plain git runs the program origin's address names");
		foreach (string marker in planted.Markers())
		{
			planted.Forget(marker);
		}

		Gate sut = real.Gate(PassingChecks());

		// Act
		Outcome<GateRun> outcome = command == "--release"
			? await sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await sut.GateJobAsync(
				Issue, merge: command == "--merge --push", push: true, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("the push runs no program the checkout's config names");
		outcome.Value.Should().BeEquivalentTo(
			new { Pushed = true, ErrorCode = (string?)null, Head = real.Judged },
			outcome.Message ?? outcome.Value?.Message ?? string.Join("; ", outcome.Value?.Failures ?? []));
		(await GitBranchPushTests.RefAsync(real.Git, real.Origin, "refs/heads/feature/42-x")).Should().Be(real.Judged);
	}

	[Theory]
	[InlineData("--push, to a repository that isn't trusted")]
	[InlineData("--release, to a repository that isn't trusted")]
	[InlineData("--push, by a Gate built without a push")]
	public async Task Push_NoTrustedRepository_IsRefusedAndPushesNothing(string scenario)
	{
		// Arrange
		Gate sut = GateWith(scenario == "--push, by a Gate built without a push"
			? null
			: new GitBranchPush(_git, Repository, ["octo/other"], _pushes.Path));
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		bool release = scenario == "--release, to a repository that isn't trusted";
		if (release)
		{
			GoAhead(Head, "patch-1");
			Gated(Head, passed: true);
		}

		// Act
		Outcome<GateRun> outcome = release
			? await sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await sut.GateJobAsync(Issue, merge: false, push: true, TestContext.Current.CancellationToken);

		// Assert
		if (release)
		{
			outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
			outcome.Value.Should().BeNull();
		}
		else
		{
			outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, ErrorCode = "Gate.OriginUnverified" });
			Folder.ReadGate().Value!.Passed.Should().BeTrue();
		}

		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
	}

	// After a person's go-ahead the approved head is pushed as it is, without judging it again.
	[Fact]
	public async Task ReleaseAsync_GoAheadOnTheGatesPassedHead_PushesWithoutRunningTheChecks()
	{
		// Arrange
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Head, Pushed = true });
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
		ThePush().Should().Be(
			PushFromTheFreshRepository("c7695bfe075a996eb6059c6d2713d42fcef2bf2e^{commit}:refs/heads/feature/42-x"));
	}

	// A release pushes too, so it asks whether origin/main is GitHub's as a run of the Gate does, right before the
	// push: its other refusals come first and keep their codes.
	[Theory]
	[InlineData("Gate.OriginMismatch")]
	[InlineData("Gate.OriginUnverified")]
	public async Task ReleaseAsync_OriginCheckRefuses_IsRefusedAndPushesNothing(string code)
	{
		// Arrange
		const string Why = "origin/main isn't GitHub's main.";
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		_origin.Answer = Outcome<OriginMain>.Fail(code, Why);

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(code);
		outcome.Message.Should().Be(Why);
		outcome.Value.Should().BeNull();
		_origin.Reads.Should().Be(1);
		foreach (string command in (string[])["init", "fetch", "push"])
		{
			Recorded(command).Should().BeEmpty($"no {command} runs for a release the origin check refuses");
		}
	}

	// The origin check is the release's last question: whatever else stands in its way answers first, with its own
	// code, and GitHub isn't asked for a release that would be refused anyway.
	[Theory]
	[InlineData("no worktree", "Gate.NoWorktree")]
	[InlineData("a stopped Job", "Gate.Stopped")]
	[InlineData("no go-ahead on protected changes", "Gate.NoGoAhead")]
	[InlineData("a gate.json that didn't pass", "Gate.NotPassed")]
	[InlineData("a branch git can't read", "Gate.GitFailed")]
	[InlineData("a worktree that isn't clean at the go-ahead's head", "Gate.HeadMoved")]
	public async Task ReleaseAsync_RefusedBeforeTheOriginCheck_KeepsItsOwnCode(string inTheWay, string code)
	{
		// Arrange: the go-ahead, gate.json and the worktree would release the Job, but for the one thing named
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		_origin.Answer = Outcome<OriginMain>.Fail("Gate.OriginMismatch", "origin/main isn't GitHub's main.");
		switch (inTheWay)
		{
			case "no worktree":
				Directory.Delete(Worktree, recursive: true);
				break;
			case "a stopped Job":
				Stop();
				break;
			case "no go-ahead on protected changes":
				Folder.WriteJob(Job.Start(Issue, "Pin the CI image"));
				break;
			case "a gate.json that didn't pass":
				Gated(Head, passed: false);
				break;
			case "a branch git can't read":
				_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
					.Returns(Outcome<BranchChanges>.Fail("Git.Failed", "fatal: bad revision 'origin/main...HEAD'"));
				break;
			default:
				_changes = _changes with { Clean = false };
				break;
		}

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(code);
		outcome.Value.Should().BeNull();
		_origin.Reads.Should().Be(0, "the origin check is asked last, and only for a release nothing else refuses");
		foreach (string command in (string[])["init", "fetch", "push"])
		{
			Recorded(command).Should().BeEmpty($"no {command} runs for a release that is refused");
		}
	}

	[Fact]
	public async Task ReleaseAsync_NoGoAheadOnProtectedChanges_IsRefused()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Pin the CI image"));
		Gated(Head, passed: true);

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.NoGoAhead");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(false, Head)]
	[InlineData(true, Base)]
	public async Task ReleaseAsync_GateDidntPassTheGoAheadsHead_IsRefused(bool passed, string gated)
	{
		// Arrange
		GoAhead(Head, "patch-1");
		Gated(gated, passed);

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.NotPassed");
	}

	[Theory]
	[InlineData(false, Head)]
	[InlineData(true, Base)]
	public async Task ReleaseAsync_WorktreeNotCleanAtTheGoAheadsHead_IsRefused(bool clean, string head)
	{
		// Arrange
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		_changes = _changes with { Clean = clean, Head = head };

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.HeadMoved");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_PushAfterAFailure_PushesNothing()
	{
		// Arrange
		Baseline(null);

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = false, Pushed = false });
		await _git.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		await _git.DidNotReceiveWithAnyArgs().RunAsync(default!, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task GateJobAsync_PushRejected_KeepsThePassAndGivesGitsError()
	{
		// Arrange
		Git("push", new CommandResult(1, string.Empty, "! [rejected] HEAD -> feature/42-x (fetch first)\n"));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = false,
			ErrorCode = "Gate.PushFailed",
			Message = "! [rejected] HEAD -> feature/42-x (fetch first)",
		});
	}

	[Fact]
	public async Task GateJobAsync_Judged_WritesTheReportAtTheClocksTime()
	{
		// Arrange
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(2, string.Empty, string.Empty));

		// Act
		await GateAsync();

		// Assert
		Folder.ReadGate().Value.Should().BeEquivalentTo(new
		{
			Issue,
			Head,
			Passed = false,
			At = FixedTime.Noon,
			Failures = new[] { new GateFailure("Gate.ChecksFailed", "factory/checks.sh exited with 2; see gate.log.") },
		});
	}

	[Theory]
	[InlineData(0)]
	[InlineData(2)]
	public async Task GateJobAsync_ChecksWroteASummary_CopiesItToGateMd(int checksExitCode)
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(Worktree, "TestResults"));
		await File.WriteAllTextAsync(
			Path.Combine(Worktree, "TestResults", "summary.md"), "## Checks\n", TestContext.Current.CancellationToken);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(checksExitCode, PassingChecks(6, 4), string.Empty));

		// Act
		await GateAsync();

		// Assert
		(await File.ReadAllTextAsync(Folder.GateSummaryPath, TestContext.Current.CancellationToken)).Should().Be("## Checks\n");
	}

	[Fact]
	public async Task GateJobAsync_ChecksWroteNoSummary_LeavesNoGateMd()
	{
		// Arrange
		await EarlierReportAsync();

		// Act
		await GateAsync();

		// Assert
		File.Exists(Folder.GateSummaryPath).Should().BeFalse();
	}

	[Theory]
	[InlineData("no worktree", "Gate.NoWorktree")]
	[InlineData("dirty", "Gate.DirtyWorktree")]
	[InlineData("unreadable intake", "JobFile.Unreadable")]
	public async Task GateJobAsync_Refused_RemovesTheEarlierReport(string why, string errorCode)
	{
		// Arrange
		await EarlierReportAsync();
		switch (why)
		{
			case "no worktree":
				Directory.Delete(Worktree, recursive: true);
				break;
			case "dirty":
				Status(new CommandResult(0, " M src/UI/Program.cs\n", string.Empty));
				break;
			default:
				await File.WriteAllTextAsync(
					Path.Combine(Folder.Path, "intake.json"), "not json", TestContext.Current.CancellationToken);
				break;
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be(errorCode);
		File.Exists(Path.Combine(Folder.Path, "gate.json")).Should().BeFalse();
		File.Exists(Folder.GateSummaryPath).Should().BeFalse();
	}

	[Fact]
	public async Task GateJobAsync_NoWorktree_IsRefusedNamingIt()
	{
		// Arrange
		Directory.Delete(Worktree, recursive: true);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "Gate.NoWorktree", Message = $"There's no worktree at {Worktree}." });
	}

	[Fact]
	public async Task GateJobAsync_IntakeThatIsntJson_IsRefusedNamingIt()
	{
		// Arrange
		Directory.CreateDirectory(Folder.Path);
		await File.WriteAllTextAsync(Path.Combine(Folder.Path, "intake.json"), "not json", TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unreadable");
		outcome.Message.Should().Contain("intake.json");
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("""{ "kind": "feature", "surfaces": ["ui"] }""", false)]
	[InlineData("""{ "kind": "feature", "surfaces": ["security"] }""", true)]
	[InlineData("""{ "kind": "feature" }""", true)]
	[InlineData("""{ "kind": "feature", "surfaces": ["ui", "uj"] }""", true)]
	public async Task GateJobAsync_IntakeSurfaces_DecideWhetherABaselineMayChange(string intake, bool snapshotChanged)
	{
		// Arrange
		Diff("M\0src/UI/Program.cs\0M\0tests/UI.Tests.E2E/HomeTests.Home_Dark.verified.png\0");
		await IntakeAsync(intake);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Any(failure => failure.Code == "Gate.SnapshotChanged").Should().Be(snapshotChanged);
	}

	[Theory]
	[InlineData(null)]
	[InlineData(JobKind.Feature)]
	[InlineData(JobKind.Change)]
	[InlineData(JobKind.Fix)]
	public async Task GateJobAsync_KindThatAddsTests_MustCommitThemFirst(JobKind? kind)
	{
		// Arrange
		await IntakeAsync(kind);
		Commit("t1", "src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.NotTestFirst");
	}

	[Fact]
	public async Task GateJobAsync_RefactorWithoutTestChanges_NeedsNoTestCommit()
	{
		// Arrange
		await IntakeAsync(JobKind.Refactor);
		Diff("M\0src/UI/Program.cs\0");
		Commits(("c1", "src/UI/Program.cs\0"));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Theory]
	[InlineData(JobKind.Refactor, "M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/NewTests.cs\0",
		"A refactor job changes no tests, but this one changed: tests/UI.Tests.Unit/NewTests.cs.")]
	[InlineData(JobKind.TestFix, "M\0tests/UI.Tests.Unit/ProgramTests.cs\0D\0src/UI/Old.cs\0",
		"A test-fix job changes no app code, but this one changed: src/UI/Old.cs.")]
	public async Task GateJobAsync_ChangeTheKindForbids_FailsAsKindViolation(JobKind kind, string diff, string message)
	{
		// Arrange
		await IntakeAsync(kind);
		Diff(diff);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.KindViolation")
			.Which.Message.Should().Be(message);
	}

	[Fact]
	public async Task GateJobAsync_Merge_RunsTheSlowTierToo()
	{
		// Arrange

		// Act
		await GateAsync(merge: true);

		// Assert
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "--merge", "--in", Worktree })),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_AddedCSharpOrRazorLinesOver120Columns_FailsNamingEachLineAndItsWidth()
	{
		// Arrange
		Added(
			new AddedLine("src/UI/A.cs", 7, new string('x', 121)),
			new AddedLine("src/UI/A.cs", 8, new string('x', 120)),
			new AddedLine("src/UI/Pages/B.razor", 3, new string('x', 125)));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.LongLine",
			"These added lines are over 120 columns, counting a tab as 2: src/UI/A.cs:7 (121), src/UI/Pages/B.razor:3 (125)."));
	}

	[Theory]
	[InlineData(118, false)]
	[InlineData(119, true)]
	public async Task GateJobAsync_AddedLineWithATab_CountsTheTabAsTwoColumns(int characters, bool fails)
	{
		// Arrange
		Added(new AddedLine("src/UI/A.cs", 1, "\t" + new string('x', characters)));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Any(failure => failure.Code == "Gate.LongLine").Should().Be(fails);
	}

	[Theory]
	[InlineData("docs/plan.md")]
	[InlineData("src/UI/appsettings.json")]
	[InlineData("tests/UI.Tests.Unit/A.cs.snap")]
	public async Task GateJobAsync_LongAddedLineOutsideCSharpAndRazor_PassesTheLineRule(string path)
	{
		// Arrange
		Added(new AddedLine(path, 1, new string('x', 200)));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task GateJobAsync_ReceivedSnapshotCommitted_FailsWhateverTheSurfaces(bool ui)
	{
		// Arrange
		await IntakeAsync($$"""{ "kind": "feature", "surfaces": [{{(ui ? "\"ui\"" : string.Empty)}}] }""");
		Diff("M\0src/UI/Program.cs\0A\0tests/UI.Tests.E2E/HomeTests.Home_Light.received.png\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ReceivedSnapshot")
			.Which.Message.Should().Contain("tests/UI.Tests.E2E/HomeTests.Home_Light.received.png");
	}

	[Theory]
	[InlineData("M", false, true)]
	[InlineData("A", false, true)]
	[InlineData("D", false, true)]
	[InlineData("M", true, false)]
	public async Task GateJobAsync_SnapshotBaselineChanged_FailsUnlessIntakeFlaggedUi(string status, bool ui, bool fails)
	{
		// Arrange
		await IntakeAsync($$"""{ "kind": "feature", "surfaces": [{{(ui ? "\"ui\"" : string.Empty)}}] }""");
		Diff($"M\0src/UI/Program.cs\0{status}\0tests/UI.Tests.E2E/HomeTests.Home_Dark.verified.png\0");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.Failures.Any(failure => failure.Code == "Gate.SnapshotChanged").Should().Be(fails);
	}

	[Theory]
	[InlineData("nuget.config")]
	[InlineData("Directory.Build.props")]
	public async Task GateJobAsync_BuildFileAboveTheRepository_IsRefusedUnlessThePersonTrustsIt(string name)
	{
		// Arrange
		using TempDirectory outer = new();
		string planted = Path.Combine(outer.Path, name);
		await File.WriteAllTextAsync(planted, "<Project />", TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> refused = await GateUnder(outer.Path, []);
		Outcome<GateRun> trusted = await GateUnder(outer.Path, [planted]);

		// Assert
		refused.ErrorCode.Should().Be("Gate.BuildFileAbove");
		refused.Message.Should().Contain(planted);
		trusted.ErrorCode.Should().BeNull();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("--no-replace-objects")), Arg.Any<CancellationToken>());
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("--no-replace-objects")),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_TrustingAnotherFile_DoesntCoverOneAboveTheRepository()
	{
		// Arrange
		using TempDirectory outer = new();
		string planted = Path.Combine(outer.Path, "nuget.config");
		await File.WriteAllTextAsync(planted, "<configuration />", TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> outcome = await GateUnder(
			outer.Path, [Path.Combine(outer.Path, "NuGet.Config"), Path.Combine(outer.Path, "repo", "nuget.config")]);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
	}

	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_FolderAboveCantBeListed_IsRefusedNamingIt()
	{
		// Arrange
		using TempDirectory outer = new();
		string repository = Path.Combine(outer.Path, "repo");
		Directory.CreateDirectory(Path.Combine(repository, ".worktrees", Issue.ToString(CultureInfo.InvariantCulture)));
		File.SetUnixFileMode(outer.Path, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		try
		{
			Assert.SkipWhen(
				CanList(outer.Path), "Unix file modes make the folder unlistable, unless the user lists any folder.");

			// Act
			Outcome<GateRun> outcome = await GateUnder(outer.Path, []);

			// Assert
			outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
			outcome.Message.Should().Contain($"{outer.Path} (couldn't be read)");
		}
		finally
		{
			File.SetUnixFileMode(outer.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}
	}

	// Root lists a folder whatever its mode, so a test that needs an unlistable folder can't make one as root.
	private static bool CanList(string folder)
	{
		try
		{
			_ = Directory.EnumerateFileSystemEntries(folder).Any();
			return true;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
	}

	// What checks.sh prints for each test project Microsoft.Testing.Platform runs.
	private static string PassingChecks(params int[] totals)
	{
		return string.Concat(totals.Select(total => $"Test run summary: Passed!\n  total: {total}\n  failed: 0\n"));
	}

	private string CoveragePath => Path.Combine(Worktree, "TestResults", "coverage", "Cobertura.xml");

	// An empty project file in the worktree, which marks its folder as one project's.
	private void Project(string path)
	{
		string file = Path.Combine(Worktree, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
	}

	// Writes a merged Cobertura report as ReportGenerator does: absolute file names, one class per entry, and a hit
	// count per line numbered from 1.
	private void Coverage(params (string File, int[] Hits)[] classes)
	{
		IEnumerable<string> entries = classes.Select((entry, index) =>
		{
			IEnumerable<string> lines = entry.Hits.Select((hits, line) => $"<line number=\"{line + 1}\" hits=\"{hits}\" />");
			string file = Path.Combine(Worktree, entry.File);
			return $"<class name=\"C{index}\" filename=\"{file}\"><methods /><lines>{string.Concat(lines)}</lines></class>";
		});
		Directory.CreateDirectory(Path.GetDirectoryName(CoveragePath)!);
		File.WriteAllText(CoveragePath, $"""
			<?xml version="1.0" encoding="utf-8"?>
			<!DOCTYPE coverage SYSTEM "http://cobertura.sourceforge.net/xml/coverage-04.dtd">
			<coverage><sources /><packages><package name="UI"><classes>{string.Concat(entries)}</classes></package></packages></coverage>
			""");
	}

	[Fact]
	public async Task GateJobAsync_LineRuleOff_PassesLongAddedLines()
	{
		// Arrange
		Gate sut = WithSettings(new GateSettings(MaxLineWidth: 0));
		Added(new AddedLine("src/UI/A.cs", 7, new string('x', 300)));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
	}

	[Fact]
	public async Task GateJobAsync_LineWidthSetting_FailsPastItAndNamesIt()
	{
		// Arrange
		Gate sut = WithSettings(new GateSettings(MaxLineWidth: 100));
		Added(new AddedLine("src/UI/A.cs", 7, new string('x', 101)), new AddedLine("src/UI/A.cs", 8, new string('x', 100)));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.LongLine", "These added lines are over 100 columns, counting a tab as 2: src/UI/A.cs:7 (101)."));
	}

	private static readonly GateSettings s_otherFolders = new(CodeFolders: ["app/"], TestFolders: ["spec/", "testutils/"]);

	[Fact]
	public async Task GateJobAsync_CodeFoldersSetting_JudgesTestFirstByThem()
	{
		// Arrange
		Gate sut = WithSettings(s_otherFolders);
		Commits(("t1", "app/Program.cs\0"), ("c1", "testutils/Fixture.cs\0"));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NotTestFirst", "Commit t1 changes app/ before any commit changes spec/ or testutils/; commit the tests first."));
	}

	[Fact]
	public async Task GateJobAsync_TestFoldersSetting_CountsAnyOfThemAsTheTestCommit()
	{
		// Arrange
		Gate sut = WithSettings(s_otherFolders);
		Commits(("t1", "testutils/Fixture.cs\0"), ("c1", "app/Program.cs\0src/Old.cs\0"));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().NotContain(failure => failure.Code == "Gate.NotTestFirst");
	}

	[Theory]
	[InlineData(JobKind.Refactor, "M\0app/Program.cs\0M\0tests/Old.cs\0A\0testutils/Fixture.cs\0",
		"A refactor job changes no tests, but this one changed: testutils/Fixture.cs.")]
	[InlineData(JobKind.TestFix, "M\0spec/ProgramTests.cs\0M\0src/Old.cs\0D\0app/Old.cs\0",
		"A test-fix job changes no app code, but this one changed: app/Old.cs.")]
	public async Task GateJobAsync_FoldersSetting_DecidesWhatTheKindForbids(JobKind kind, string diff, string message)
	{
		// Arrange
		Gate sut = WithSettings(s_otherFolders);
		await IntakeAsync(kind);
		Diff(diff);

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.KindViolation")
			.Which.Message.Should().Be(message);
	}

	[Fact]
	public async Task GateJobAsync_CodeFoldersSetting_JudgesCoverageOfThemOnly()
	{
		// Arrange
		Gate sut = WithSettings(s_otherFolders);
		Diff("M\0app/Program.cs\0M\0src/Old.cs\0");
		Coverage(("app/Program.cs", [1, 0, 0, 0]), ("src/Old.cs", [0, 0]));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.LowCoverage")
			.Which.Message.Should().Be("Line coverage of these changed files is under 80%: app/Program.cs (25%).");
	}

	private const string TwoLongLines = "These added lines are over 120 columns, counting a tab as 2: "
		+ "src/UI/A.cs:7 (121), src/UI/Pages/B.razor:3 (125).";

	private const string TabbedLine = "These added lines are over 120 columns, counting a tab as 2: src/UI/A.cs:1 (121).";

	// Each line is path:line:characters, with :tabs after for that many leading tabs. An empty expected message means no
	// failure.
	[Theory]
	[InlineData(120, TwoLongLines, "src/UI/A.cs:7:121", "src/UI/Pages/B.razor:3:125")]
	[InlineData(120, "", "src/UI/A.cs:8:120")]
	[InlineData(120, TabbedLine, "src/UI/A.cs:1:1:60")]
	[InlineData(120, "", "docs/plan.md:1:200")]
	[InlineData(0, "", "src/UI/A.cs:7:300")]
	public async Task LongLinesAsync_AddedLines_FailsExactlyAsGateJobAsyncDoes(
		int width, string expected, params string[] lines)
	{
		// Arrange
		Gate sut = WithSettings(new GateSettings(MaxLineWidth: width));
		Added([.. lines.Select(ToAddedLine)]);
		GateFailure[] failures = string.IsNullOrEmpty(expected) ? [] : [new GateFailure("Gate.LongLine", expected)];

		// Act
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		Outcome<IReadOnlyList<GateFailure>> longLines = await sut.LongLinesAsync(Worktree, cancellationToken);
		Outcome<GateRun> gated = await sut.GateJobAsync(Issue, merge: false, push: false, cancellationToken);

		// Assert
		longLines.Value.Should().Equal(failures);
		gated.Value!.Failures.Should().Equal(failures);
	}

	[Fact]
	public async Task LongLinesAsync_LongLinesInOwnedFiles_AreLeftOutAsGateJobAsyncLeavesThem()
	{
		// Arrange
		Gate sut = new(
			_git, _branches, _checks, [], [], _folders, new FixedTime(FixedTime.Noon), _origin,
			ownedFiles: ["factory/src/", ".github/scripts/ReleasePost.cs"]);
		Added(
			new AddedLine("factory/src/Workshop/Gates/Gate.cs", 1, new string('x', 200)),
			new AddedLine(".github/scripts/ReleasePost.cs", 2, new string('x', 200)),
			new AddedLine("src/UI/A.cs", 7, new string('x', 121)));
		GateFailure expected = new(
			"Gate.LongLine", "These added lines are over 120 columns, counting a tab as 2: src/UI/A.cs:7 (121).");

		// Act
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		Outcome<IReadOnlyList<GateFailure>> longLines = await sut.LongLinesAsync(Worktree, cancellationToken);
		Outcome<GateRun> gated = await sut.GateJobAsync(Issue, merge: false, push: false, cancellationToken);

		// Assert
		longLines.Value.Should().Equal(expected);
		gated.Value!.Failures.Where(failure => failure.Code == "Gate.LongLine").Should().Equal(expected);
	}

	[Fact]
	public async Task LongLinesAsync_DirtyWorktree_StillJudgesTheCommittedLines()
	{
		// Arrange
		_changes = _changes with { Clean = false };
		Added(new AddedLine("src/UI/A.cs", 7, new string('x', 121)));

		// Act
		Outcome<IReadOnlyList<GateFailure>> outcome =
			await _sut.LongLinesAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(new GateFailure(
			"Gate.LongLine", "These added lines are over 120 columns, counting a tab as 2: src/UI/A.cs:7 (121)."));
	}

	[Fact]
	public async Task LongLinesAsync_BranchCannotBeRead_IsRefusedAsGitFailedWithItsError()
	{
		// Arrange
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Fail("Git.Failed", "fatal: ambiguous argument 'origin/main'"));

		// Act
		Outcome<IReadOnlyList<GateFailure>> outcome =
			await _sut.LongLinesAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(
			new { ErrorCode = "Gate.GitFailed", Message = "fatal: ambiguous argument 'origin/main'" });
		await _checks.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	private static AddedLine ToAddedLine(string spec)
	{
		string[] parts = spec.Split(':');
		int tabs = parts.Length > 3 ? int.Parse(parts[3], CultureInfo.InvariantCulture) : 0;
		return new AddedLine(
			parts[0],
			int.Parse(parts[1], CultureInfo.InvariantCulture),
			new string('\t', tabs) + new string('x', int.Parse(parts[2], CultureInfo.InvariantCulture)));
	}

	private Gate WithSettings(GateSettings settings)
	{
		return new Gate(
			_git, _branches, _checks, ["factory/**", "global.json"], ["src/UI/Security/**"], _folders,
			new FixedTime(FixedTime.Noon), _origin, settings);
	}

	// A round that only disputed findings leaves the head where the last gate passed it: the checks would find the same.
	[Fact]
	public async Task GateJobAsync_AgainAtAPassedHeadAndMain_ReusesTheReportWithoutRunningTheChecks()
	{
		// Arrange
		_origin.Answer = FixedOrigin.At(Base).Answer; // GitHub's main isn't the branch's head.
		await IntakeAsync(JobKind.Feature);
		await GateAsync();
		_checks.ClearReceivedCalls();

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Head, Passed = true, ReusedFrom = (DateTimeOffset?)FixedTime.Noon });
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		Folder.ReadGate().Value.Should().BeEquivalentTo(new { Head, Passed = true, At = FixedTime.Noon });
	}

	[Theory]
	[InlineData("pipe")]
	[InlineData("pipe of mode 0444")]
	[InlineData("link to a pipe")]
	[InlineData("socket")]
	public async Task GateJobAsync_NamedPipeAtTheGateLog_RunsTheChecksAgainWithoutWaiting(string what)
	{
		// Arrange
		_origin.Answer = FixedOrigin.At(Base).Answer; // GitHub's main isn't the branch's head.
		await IntakeAsync(JobKind.Feature);
		await GateAsync();
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, PassingChecks(7, 5), string.Empty));
		await PlantedFiles.PipeAtAsync(Folder.GateLogPath, what, _pushes.Path);

		// Act
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(() => GateAsync());

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Head, Passed = true, ReusedFrom = (DateTimeOffset?)null });
		new FileInfo(Folder.GateLogPath).LinkTarget.Should().BeNull();
		(await PlantedFiles.IsPipeAsync(Folder.GateLogPath)).Should().BeFalse();
		(await GateLogAsync()).Should().Be(FreshLog);
	}

	[Theory]
	[InlineData("outside the repository")]
	[InlineData("in the job's folder")]
	[InlineData("missing")]
	public async Task GateJobAsync_LinkAtTheGateLog_RunsTheChecksAgain(string target)
	{
		// Arrange
		_origin.Answer = FixedOrigin.At(Base).Answer; // GitHub's main isn't the branch's head.
		await IntakeAsync(JobKind.Feature);
		await GateAsync();
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, PassingChecks(7, 5), string.Empty));
		string theirs = Path.Combine(target == "in the job's folder" ? Folder.Path : _pushes.Path, "theirs.log");
		string text = PassingChecks(7, 6); // One line of it isn't the new run's.
		if (target != "missing")
		{
			await File.WriteAllTextAsync(theirs, text, TestContext.Current.CancellationToken);
		}

		File.Delete(Folder.GateLogPath);
		File.CreateSymbolicLink(Folder.GateLogPath, theirs);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Head, Passed = true, ReusedFrom = (DateTimeOffset?)null });
		new FileInfo(Folder.GateLogPath).LinkTarget.Should().BeNull();
		(await GateLogAsync()).Should().Be(FreshLog);
		(await File.ReadAllTextAsync(
			Path.Combine(Folder.GateRunsFolder, "2", "gate.log"), TestContext.Current.CancellationToken))
			.Should().Be(FreshLog);
		File.Exists(theirs).Should().Be(target != "missing");
		if (target != "missing")
		{
			(await File.ReadAllTextAsync(theirs, TestContext.Current.CancellationToken)).Should().Be(text);
		}
	}

	// The branch changes only a test, so it passes without a coverage report.
	[Theory]
	[InlineData("summary.md", false)]
	[InlineData("flaky.tsv", false)]
	[InlineData("", false)]
	[InlineData("summary.md", true)]
	[InlineData("flaky.tsv", true)]
	public async Task GateJobAsync_LinkedTestResults_CopiesNoOutsideText(string linked, bool reused)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(linked);
		const string Marker = "an-outside-text";
		_origin.Answer = FixedOrigin.At(Base).Answer; // GitHub's main isn't the branch's head.
		await IntakeAsync(JobKind.Feature);
		Diff("A\0tests/UI.Tests.Unit/ProgramTests.cs\0");
		Commits(("t1", "tests/UI.Tests.Unit/ProgramTests.cs"));
		if (reused)
		{
			await GateAsync();
		}

		string outside = Path.Combine(_pushes.Path, "outside");
		Directory.CreateDirectory(outside);
		await File.WriteAllTextAsync(
			Path.Combine(outside, "summary.md"), $"## {Marker}\n", TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(outside, "flaky.tsv"), $"{Marker}\t{Marker}.PageTests.Loads\n",
			TestContext.Current.CancellationToken);
		string[] before = LinkedFolder.Contents(outside);
		string results = Path.Combine(Worktree, "TestResults");
		Directory.Delete(results, recursive: true);
		if (linked.Length == 0)
		{
			Directory.CreateSymbolicLink(results, outside);
		}
		else
		{
			Directory.CreateDirectory(results);
			File.CreateSymbolicLink(Path.Combine(results, linked), Path.Combine(outside, linked));
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Head, Passed = true, ReusedFrom = reused ? (DateTimeOffset?)FixedTime.Noon : null });
		File.Exists(Folder.GateSummaryPath).Should().BeFalse();
		Folder.ReadGate().Value!.FlakyTests.Should().BeEmpty();
		LinkedFolder.Contents(Folder.Path).Should().NotContain(
			entry => entry.Contains(Marker, StringComparison.Ordinal));
		LinkedFolder.Contents(outside).Should().Equal(before);
	}

	// The checks link the job's folder themselves in the row that says so.
	[Theory]
	[InlineData("factory", false)]
	[InlineData("factory/jobs", false)]
	[InlineData("factory/jobs/42", false)]
	[InlineData("factory/jobs/42/gates", false)]
	[InlineData("factory/jobs/42", true)]
	public async Task GateJobAsync_LinkedJobFolder_IsRefusedAndWritesNothingInItsTarget(string linked, bool byTheChecks)
	{
		// Arrange
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		await EarlierReportAsync();
		string folder = Path.Combine(_root.Path, linked);
		LinkedFolder? link = byTheChecks ? null : Link();
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				link ??= Link();
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unwritable");
		outcome.Message.Should().StartWith($"{folder} is a link, ");
		link!.ShouldBeLeftWithItsTarget();
		Recorded("push").Should().BeEmpty();
		if (!byTheChecks && linked != "factory/jobs/42/gates")
		{
			await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
		}

		LinkedFolder Link() => new(folder, Path.Combine(_pushes.Path, "elsewhere"));
	}

	[Fact]
	public async Task GateJobAsync_Pass_RecordsMainTheTierAndTheIntakeItJudgedBy()
	{
		// Arrange
		_origin.Answer = FixedOrigin.At(Base).Answer;
		await IntakeAsync(JobKind.Feature);

		// Act
		await GateAsync(merge: true);

		// Assert
		Folder.ReadGate().Value.Should().BeEquivalentTo(new { Head, Main = Base, Merge = true });
		Folder.ReadGate().Value!.Intake.Should().MatchRegex("^[0-9a-f]{64}$");
	}

	[Fact]
	public async Task GateJobAsync_MergeAfterAPlainPass_RunsTheChecksAgain()
	{
		// Arrange
		await GateAsync();
		_checks.ClearReceivedCalls();

		// Act
		Outcome<GateRun> outcome = await GateAsync(merge: true);

		// Assert
		outcome.Value!.ReusedFrom.Should().BeNull();
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("--merge")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_PlainAfterAMergePass_ReusesIt()
	{
		// Arrange
		await GateAsync(merge: true);
		_checks.ClearReceivedCalls();

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.ReusedFrom.Should().Be(FixedTime.Noon);
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	public static TheoryData<string> Changes => ["head", "main", "intake", "dirty", "failed", "protected"];

	[Theory]
	[MemberData(nameof(Changes))]
	public async Task GateJobAsync_AgainAfterAChange_RunsTheChecksAgain(string change)
	{
		// Arrange
		await IntakeAsync(JobKind.Feature);
		if (change == "failed")
		{
			_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
				.Returns(new CommandResult(1, PassingChecks(6, 4), string.Empty));
		}

		if (change == "protected")
		{
			await ProtectedFilesAsync(".github/workflows/ci.yml");
			Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		}

		await GateAsync();
		_checks.ClearReceivedCalls();
		switch (change)
		{
			case "head":
				_changes = _changes with { Head = Verified };
				break;
			case "main":
				_origin.Answer = FixedOrigin.At(Verified).Answer;
				break;
			case "intake":
				await IntakeAsync(JobKind.Fix);
				break;
			case "dirty":
				Status(new CommandResult(0, " M src/UI/Program.cs\n", string.Empty));
				break;
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value?.ReusedFrom.Should().BeNull();
		await _checks.Received(change == "dirty" ? 0 : 1)
			.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_PushAtAPassedHead_ReusesThePassAndPushes()
	{
		// Arrange
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		await GateAsync();
		_checks.ClearReceivedCalls();

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, ReusedFrom = (DateTimeOffset?)FixedTime.Noon });
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	// A report that itself reused the checks names when they ran, not when it was written.
	[Fact]
	public async Task GateJobAsync_AgainAfterAReusedPass_NamesWhenTheChecksRan()
	{
		// Arrange
		DateTimeOffset ran = FixedTime.Noon.AddHours(-2);
		Folder.WriteGate(
			new GateReport(
				Issue, Head, true, FixedTime.Noon.AddHours(-1), [], [], [], Main: Head, Merge: true,
				Intake: Folder.IntakeFingerprint(), ChecksFrom: ran),
			PassingChecks(6, 4),
			null);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.Value!.ReusedFrom.Should().Be(ran);
		Folder.ReadGate().Value!.ChecksFrom.Should().Be(ran);
	}

	// gate.json is in a folder agents write: a pass one forged may skip checks.sh, never the protected paths' rules.
	[Fact]
	public async Task GateJobAsync_ForgedPassAtTheHead_StillHoldsThePushOfAProtectedChange()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		Forge();

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = false, Held = true, ReusedFrom = (DateTimeOffset?)FixedTime.Noon });
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_ForgedPassAtTheHead_StillFailsAProtectedChangeIntakeDidntList()
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Diff("M\0.github/workflows/release.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		Forge();

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ProtectedPath");
		outcome.Value.Pushed.Should().BeFalse();
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	// A gate.json naming the head, GitHub's main and intake.json as a pass with no protected change would, with this log.
	private void Forge(string? log = null)
	{
		Folder.WriteGate(
			new GateReport(
				Issue, Head, true, FixedTime.Noon, [], [], [], Main: Head, Merge: true, Intake: Folder.IntakeFingerprint()),
			log ?? PassingChecks(6, 4),
			null);
	}

	private Task<Outcome<GateRun>> GateAsync(bool merge = false, bool push = false)
	{
		return _sut.GateJobAsync(Issue, merge, push, TestContext.Current.CancellationToken);
	}

	// The main checkout, with these untracked files in it: each with its content, or a link to /dev/null for none.
	// The baseline's worktree add checks out these files, as origin/main's objects in the checkout's .git hold them.
	private void CheckOutMain(params (string Path, string Content)[] files)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => IsWorktreeAdd(args)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				string tree = call.Arg<IReadOnlyList<string>>()[^2];
				foreach ((string path, string content) in files)
				{
					string file = Path.Combine(tree, path);
					Directory.CreateDirectory(Path.GetDirectoryName(file)!);
					File.WriteAllText(file, content);
				}

				return new CommandResult(0, string.Empty, string.Empty);
			});
	}

	// git's SHA-1 blob id for this text.
	internal static string BlobId(string content)
	{
		byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
		byte[] header = System.Text.Encoding.ASCII.GetBytes($"blob {bytes.Length}\0");
#pragma warning disable CA5350 // git's object id, not a security hash.
		return Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData([.. header, .. bytes]));
#pragma warning restore CA5350
	}

	private void MainCheckout(params (string Path, string? Content)[] untracked)
	{
		foreach ((string path, string? content) in untracked)
		{
			string file = Path.Combine(_root.Path, path);
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			if (content is null)
			{
				File.CreateSymbolicLink(file, "/dev/null");
			}
			else
			{
				File.WriteAllText(file, content);
			}
		}

		Git("rev-parse", new CommandResult(0, Head + "\n", string.Empty));
		Git("worktree", new CommandResult(0, string.Empty, string.Empty));
		// The add, the forced remove and the prune run with variables, after lookups in the checkout's config, of its
		// conditional includes, its filters and the hooks it names: git exits 1 when it names none.
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "config"),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));
		// The forced remove and the prune run with variables too, and so does the add, which is answered last.
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "worktree"),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		WorktreeAdd(new CommandResult(0, string.Empty, string.Empty));
	}

	// What git answers the baseline's worktree add, which runs with variables.
	private void WorktreeAdd(CommandResult result)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => IsWorktreeAdd(args)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// Whether a command is git's worktree add, whatever options it starts with.
	private static bool IsWorktreeAdd(IReadOnlyList<string> args)
	{
		return CommandOf(args) == "worktree" && args.Contains("add");
	}

	// Gates the job in a repository at outer/repo, trusting these files above it.
	private async Task<Outcome<GateRun>> GateUnder(string outer, IReadOnlyList<string> trusted)
	{
		JobFolders folders = new(Path.Combine(outer, "repo"));
		Directory.CreateDirectory(folders.For(Issue).Worktree);
		folders.WriteBaseline(new TestBaseline(Base, 10));
		Gate gate = new(
			_git, _branches, _checks, [], [], folders, new FixedTime(FixedTime.Noon), _origin, trustedBuildFiles: trusted);
		return await gate.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);
	}

	// A gate whose checkout is another folder than the tests' own, with a count for main and job 42's spec, and with the
	// job's worktree when it's asked for.
	private Gate GateOf(JobFolders folders, bool makeWorktree)
	{
		JobFolder job = folders.For(Issue);
		Directory.CreateDirectory(job.Path);
		File.WriteAllText(Path.Combine(job.Path, "spec.md"), UnprovenSpec);
		folders.WriteBaseline(new TestBaseline(Base, 10));
		if (makeWorktree)
		{
			Directory.CreateDirectory(job.Worktree);
		}

		return new Gate(
			_git, _branches, _checks, [], [], folders, new FixedTime(FixedTime.Noon), _origin, scripts: _scripts,
			scratchFolder: _scratch.Path, branchPush: new GitBranchPush(_git, Repository, [Repository], _pushes.Path));
	}

	// A gate that counts the baseline in a folder of this one.
	private Gate GateIn(string scratchFolder)
	{
		return new Gate(
			_git, _branches, _checks, [], [], _folders, new FixedTime(FixedTime.Noon), _origin, scripts: _scripts,
			scratchFolder: scratchFolder);
	}

	// Makes git's worktree add write this file into the new worktree, as the checkout of origin/main would.
	private void WorktreeAddWrites(string path, string content)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => IsWorktreeAdd(args)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				string file = Path.Combine(((IReadOnlyList<string>)call[0])[^2], path);
				Directory.CreateDirectory(Path.GetDirectoryName(file)!);
				File.WriteAllText(file, content);
				return new CommandResult(0, string.Empty, string.Empty);
			});
	}

	// The folders the baseline added a worktree at, in order.
	private List<string> AddedWorktrees()
	{
		return [.. _git.ReceivedCalls()
			.Select(call => (IReadOnlyList<string>)call.GetArguments()[0]!)
			.Where(IsWorktreeAdd)
			.Select(args => args[^2])];
	}

	// Records main's test count, or removes it to leave none.
	private void Baseline(TestBaseline? baseline)
	{
		if (baseline is null)
		{
			File.Delete(_folders.BaselinePath);
			return;
		}

		_folders.WriteBaseline(baseline);
	}

	private Task IntakeAsync(JobKind? kind)
	{
		string? name = kind switch
		{
			JobKind.Feature => "feature",
			JobKind.Change => "change",
			JobKind.Fix => "fix",
			JobKind.Refactor => "refactor",
			JobKind.TestFix => "test-fix",
			_ => null,
		};
		return name is null ? Task.CompletedTask : IntakeAsync($$"""{ "kind": "{{name}}" }""");
	}

	private async Task IntakeAsync(string json)
	{
		Directory.CreateDirectory(Folder.Path);
		await File.WriteAllTextAsync(Path.Combine(Folder.Path, "intake.json"), json, TestContext.Current.CancellationToken);
	}

	// The builder's notes, build.md in the job's folder.
	private async Task BuildNotesAsync(string notes)
	{
		Directory.CreateDirectory(Folder.Path);
		await File.WriteAllTextAsync(Path.Combine(Folder.Path, "build.md"), notes, TestContext.Current.CancellationToken);
	}

	// A spec whose criteria 1 and 2 name a test, 3 is one the job's tests can't prove, and a later section whose
	// numbered Test: line isn't a criterion.
	private const string Spec =
		"# Spec: Gate it (#42)\n\nKind: feature\n\n## Summary\n\n5. Not a criterion.\n   Test: `P`, `C`, `M` (new)\n\n"
		+ "## Acceptance criteria\n\n"
		+ "1. One.\n   Test: `Workshop.Tests.Unit`, `Workshop.Gates.GateTests`, `GateJobAsync_A_B` (new)\n"
		+ "   Fails if: drop the guard\n"
		+ "2. Two.\n   Test: `Workshop.Tests.Unit`, `Workshop.Gates.GateTests`, `GateJobAsync_C_D` (new)\n"
		+ "   Fails if: compare with > 1\n"
		+ "3. Three.\n   Test: unproven by the tests this job may touch\n   Fails if: skip it\n\n"
		+ "## Files\n\n4. A file.\n   Test: `P`, `C`, `M` (new)\n";

	// A spec whose only criterion the job's tests can't prove.
	private const string UnprovenSpec =
		"# Spec: Gate it (#42)\n\n## Acceptance criteria\n\n1. One.\n   Test: unproven by the tests this job may touch\n"
		+ "   Fails if: drop the guard\n";

	// The job's spec, spec.md in its folder.
	private async Task SpecAsync(string spec)
	{
		Directory.CreateDirectory(Folder.Path);
		await File.WriteAllTextAsync(Path.Combine(Folder.Path, "spec.md"), spec, TestContext.Current.CancellationToken);
	}

	// build.md with a Fails if table of these rows, and a section after it the rule must not read.
	private static string FailsIf(params string[] rows)
	{
		return "# Build notes\n\n## Fails if\n\n| Criterion | Test | Mutation | Failed |\n| --- | --- | --- | --- |\n"
			+ string.Join("\n", rows) + "\n\n## Checks\n\nAll green.\n";
	}

	// A report and a summary from an earlier run, which a new run must never leave behind.
	private async Task EarlierReportAsync()
	{
		Directory.CreateDirectory(Folder.Path);
		await File.WriteAllTextAsync(Path.Combine(Folder.Path, "gate.json"), "{}", TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(Folder.GateSummaryPath, "## Checks\n", TestContext.Current.CancellationToken);
	}

	// The branch's changed files, written as git diff -z --name-status prints them.
	internal void Diff(string nameStatus)
	{
		_changes = _changes with { Changed = GitDiff.ParseNameStatus(nameStatus) };
	}

	// The lines the branch adds, as git diff -U0 reads them.
	private void Added(params AddedLine[] lines)
	{
		_changes = _changes with { Added = lines };
	}

	// The branch's commits oldest first, each with its files NUL-separated.
	private void Commits(params (string Sha, string Files)[] commits)
	{
		_changes = _changes with
		{
			Commits = [.. commits.Select(commit => new BranchCommit(commit.Sha, ToPaths(commit.Files)))],
		};
	}

	// Changes the files of one of the branch's commits, keeping its place.
	private void Commit(string sha, string files)
	{
		_changes = _changes with
		{
			Commits = [.. _changes.Commits.Select(commit => commit.Sha == sha ? new BranchCommit(sha, ToPaths(files)) : commit)],
		};
	}

	private static string[] ToPaths(string files)
	{
		return files.Split('\0', StringSplitOptions.RemoveEmptyEntries);
	}

	// A real repository with a bare one as its origin, and job 42's worktree on feature/42-x, whose one commit, the one
	// the Gate judges, adds docs/notes.md. Its git has a person's config of its own, which leads the trusted address
	// to that bare repository: it's the trusted repository a push arrives at.
	private static async Task<RealJob> RealJobAsync(string folder)
	{
		GitBranchPushTests.PersonsGit git = new(Path.Combine(folder, "person.gitconfig"));
		string origin = await GitBranchPushTests.BareAsync(git, Path.Combine(folder, "origin.git"));
		await git.LeadsToAsync(origin);
		string root = Path.Combine(folder, "repo");
		await RealGit(git, folder, "init", "--initial-branch=main", root);
		await RealGit(git, root, "config", "user.email", "tests@example.invalid");
		await RealGit(git, root, "config", "user.name", "Tests");
		await RealGit(git, root, "config", "commit.gpgsign", "false");
		await RealGit(git, root, "config", "tag.gpgsign", "false");
		await RealGit(git, root, "remote", "add", "origin", origin);
		string main = await CommitFileAsync(git, root, ".gitignore", ".worktrees/\nfactory/jobs/\n", "start");
		JobFolders folders = new(root);
		JobFolder job = folders.For(Issue);
		await RealGit(git, root, "worktree", "add", job.Worktree, "-b", "feature/42-x");
		string judged = await CommitFileAsync(git, job.Worktree, "docs/notes.md", "notes\n", "notes");
		folders.WriteBaseline(new TestBaseline(main, 0));
		Directory.CreateDirectory(job.Path);
		await File.WriteAllTextAsync(
			Path.Combine(job.Path, "spec.md"), UnprovenSpec, TestContext.Current.CancellationToken);
		string scratch = Directory.CreateDirectory(Path.Combine(folder, "pushes")).FullName;
		return new RealJob(git, origin, root, folders, job, main, judged, scratch);
	}

	private sealed record RealJob(
		ICommandRunner Git, string Origin, string Root, JobFolders Folders, JobFolder Job, string Main, string Judged,
		string Scratch)
	{
		// The Gate over the real git and the real read of the branch, with factory/ protected.
		public Gate Gate(ICommandRunner checks)
		{
			return new Gate(
				Git, new GitBranchChanges(Git), checks, ["factory/**"], [], Folders, new FixedTime(FixedTime.Noon),
				FixedOrigin.At(Main), branchPush: Push(Git));
		}

		// The push for the trusted repository through this git, from a fresh repository in the job's own scratch folder.
		public GitBranchPush Push(ICommandRunner git)
		{
			return new GitBranchPush(git, Repository, [Repository], Scratch);
		}
	}

	// Commits one file in a real repository or worktree, and answers the commit's id.
	private static async Task<string> CommitFileAsync(
		ICommandRunner git, string folder, string file, string content, string message)
	{
		string path = Path.Combine(folder, file);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
		await RealGit(git, folder, "add", file);
		await RealGit(git, folder, "commit", "-m", message);
		return (await RealGit(git, folder, "rev-parse", "HEAD")).Trim();
	}

	private static async Task<string> RealGit(ICommandRunner git, string folder, params string[] args)
	{
		CommandResult result = await git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}

	private void Git(string command, CommandResult result)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == command), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// What git answers the fetch of the judged commit into the push's fresh repository, which runs with variables.
	private void Fetch(CommandResult result)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "fetch"),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// The Gate the tests judge with, pushing through this push, or through none.
	private Gate GateWith(GitBranchPush? branchPush)
	{
		return new Gate(
			_git, _branches, _checks, ["factory/**", "global.json", ".github/**"], ["src/UI/Security/**"], _folders,
			new FixedTime(FixedTime.Noon), _origin, ownedFiles: ["factory/bin/"], protectedPatch: _patch, scripts: _scripts,
			scratchFolder: _scratch.Path, branchPush: branchPush);
	}

	// That Gate, told whether a person reviews a job's protected changes, or told nothing, as a repository whose config
	// leaves the setting out.
	private Gate GateReviewing(bool? personReviewsProtected)
	{
		// The setting is off only where the main checkout's config says so and is the one GitHub's main holds.
		if (personReviewsProtected == false)
		{
			MainCheckoutHas(ConfigWithoutAPersonsReview, onGitHub: ConfigWithoutAPersonsReview);
		}

		GitBranchPush push = new(_git, Repository, [Repository], _pushes.Path);
		return personReviewsProtected is not bool reviews
			? GateWith(push)
			: new Gate(
				_git, _branches, _checks, ["factory/**", "global.json", ".github/**"], ["src/UI/Security/**"], _folders,
				new FixedTime(FixedTime.Noon), _origin, ownedFiles: ["factory/bin/"], protectedPatch: _patch,
				scripts: _scripts, scratchFolder: _scratch.Path, branchPush: push, personReviewsProtected: reviews);
	}

	// That Gate where a person doesn't review, or does, handed these lists as gate.cs read them in the main checkout.
	private Gate GateHanded(string[] protectedPaths, string[] humanPaths, bool personReviewsProtected)
	{
		return new Gate(
			_git, _branches, _checks, protectedPaths, humanPaths, _folders, new FixedTime(FixedTime.Noon), _origin,
			ownedFiles: ["factory/bin/"], protectedPatch: _patch, scripts: _scripts, scratchFolder: _scratch.Path,
			branchPush: new GitBranchPush(_git, Repository, [Repository], _pushes.Path),
			personReviewsProtected: personReviewsProtected);
	}

	// The entries of a list written with commas between them, none for an empty one.
	private static string[] Listed(string entries)
	{
		return entries.Split(',', StringSplitOptions.RemoveEmptyEntries);
	}

	// The lists of the config GitHub's main holds in the tests of a checkout whose own config isn't that one.
	private const string ProtectedOnGitHub = ".github/**,global.json";
	private const string HumanOnGitHub = "src/UI/Security/**,src/UI/Auth/**";
	private const string SecurityFile = "src/UI/Security/LocalReturnUrl.cs";
	private const string ConfigOnGitHub = """
		{
			"personReviewsProtected": false,
			"protectedPaths": [ ".github/**", "global.json" ],
			"humanPaths": [ "src/UI/Security/**", "src/UI/Auth/**" ]
		}

		""";

	private string MainCheckoutsConfig => Path.Combine(_root.Path, "factory", "config.json");

	// The main checkout's factory/config.json with this text, and GitHub's main holding the blob of that other text.
	// Where the file isn't that blob, as it is or with LF endings, git answers the blob by its id: with GitHub's text,
	// or with what the test says, null being no answer.
	private void MainCheckoutHas(string config, string onGitHub)
	{
		MainCheckoutHas(config, onGitHub, answered: onGitHub);
	}

	private void MainCheckoutHas(string config, string onGitHub, string? answered)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(MainCheckoutsConfig)!);
		File.WriteAllText(MainCheckoutsConfig, config);
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(
			Head, new Dictionary<string, string> { ["factory/config.json"] = BlobId(onGitHub) }, _mainsTree));
		if (answered is not null && config.Replace("\r\n", "\n", StringComparison.Ordinal) != onGitHub)
		{
			GitAnswersBlob(onGitHub, answered);
		}
	}

	// git's answer for the blob of this text, asked by its exact id in the main checkout and nowhere else: the text
	// itself, or another one planted under that id.
	private void GitAnswersBlob(string content, string? answered = null)
	{
		string id = BlobId(content);
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args[1] == _root.Path && args.Contains("cat-file") && args[args.Count - 1] == id),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, answered ?? content, string.Empty));
	}

	// The branch's read calls the worktree dirty, and its status then answers this: the config names no filter and no
	// core.worktree, sets no conversion and has no info/attributes at the path git answers, and the index holds
	// nothing, so git's own lines are the whole answer.
	private void Status(CommandResult status)
	{
		_changes = _changes with { Clean = false };
		StatusCommand("config", new CommandResult(1, string.Empty, string.Empty));
		StatusCommand(
			"rev-parse",
			new CommandResult(0, Path.Combine(Worktree, ".git", "info", "attributes") + "\n", string.Empty));
		StatusCommand("ls-files", new CommandResult(0, string.Empty, string.Empty));
		StatusCommand("status", status);
	}

	private void StatusCommand(string command, CommandResult result)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args[1] == Worktree && CommandOf(args) == command),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// A file in the job's worktree: empty, of one byte, a link to /dev/null, a link to an empty file elsewhere, or a
	// folder.
	private void InTheWorktree(string kind, string path)
	{
		string file = Path.Combine(Worktree, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		switch (kind)
		{
			case "empty":
				File.WriteAllBytes(file, []);
				break;
			case "byte":
				File.WriteAllBytes(file, [(byte)'x']);
				break;
			case "null":
				File.CreateSymbolicLink(file, "/dev/null");
				break;
			case "link":
				string target = Path.Combine(_tested.Path, "empty");
				File.WriteAllBytes(target, []);
				File.CreateSymbolicLink(file, target);
				break;
			default:
				Directory.CreateDirectory(file);
				break;
		}
	}

	// gate.json as the Gate wrote it, since a field that's left out reads back the same as one that's false.
	private Task<string> GateJsonAsync()
	{
		return File.ReadAllTextAsync(Path.Combine(Folder.Path, "gate.json"), TestContext.Current.CancellationToken);
	}

	// A whole config a job's branch might carry, which loads and turns the person's review off.
	private const string ConfigWithoutAPersonsReview = """
		{
			"personReviewsProtected": false,
			"concurrency": 1,
			"maxBuildRounds": 3,
			"labels": { "queue": "q", "inProgress": "p", "needsInfo": "i", "needsHuman": "h" },
			"protectedPaths": [ "factory/**" ],
			"humanPaths": [],
			"routing": {
				"code": { "low": "haiku", "medium": "sonnet", "high": "sonnet" },
				"security": "opus",
				"ux": "sonnet",
				"ui": "haiku",
				"spec": { "default": "opus", "overrides": [] }
			},
			"browser": { "portBase": 5100, "portStride": 10, "palettes": [ "blue" ] }
		}
		""";

	// The one push git got, as its arguments joined by "|", which ran with no variables.
	private string ThePush()
	{
		(string line, string? variables) = Recorded("push").Should().ContainSingle().Subject;
		variables.Should().BeNull();
		return line;
	}

	// The push of a refspec as the Gate makes it: from the fresh repository the fetch filled, which is in the scratch
	// folder and so is neither the worktree nor the main checkout, with no hooks, to the trusted address.
	private string PushFromTheFreshRepository(string refspec)
	{
		string fresh = GitBranchPushTests.FreshFolderOf(
			(IReadOnlyList<string>)_git.ReceivedCalls().Select(call => call.GetArguments())
				.Single(arguments => CommandOf((IReadOnlyList<string>)arguments[0]!) == "fetch")[0]!);
		Path.GetDirectoryName(fresh).Should().Be(_pushes.Path);
		return $"--git-dir={fresh}|-c|core.hooksPath=/dev/null|-C|{fresh}|push|{Address}|{refspec}";
	}

	// What git answers when the Gate reads the worktree's branch as a full ref, and only then: a read of the short name
	// gets no branch.
	private void Branch(CommandResult result, string? worktree = null)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args.SequenceEqual(Protected(worktree ?? Worktree, "symbolic-ref", "-q", "HEAD"))),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// The git command after its -C and -c options, --shallow-file and its file, and the options that stand alone.
	private static string? CommandOf(IReadOnlyList<string> args)
	{
		int index = 0;
		while (index < args.Count && args[index].StartsWith('-', StringComparison.Ordinal))
		{
			index += args[index] is "-C" or "-c" or "--shallow-file" ? 2 : 1;
		}

		return index < args.Count ? args[index] : null;
	}

	// A command in a folder, as every read of a worktree runs it: after -C and the options that keep git from running
	// a program the worktree's config names.
	private static string[] Protected(string folder, params string[] command)
	{
		return ["-C", folder, .. WorktreeGitTests.Options.Split('|')[..^1], .. command];
	}

	// Whether these are the two variables such a read runs with, and no other.
	private static bool AreTheVariables(IReadOnlyDictionary<string, string> variables)
	{
		return variables.Count == 2 && variables["GIT_GRAFT_FILE"] == "/dev/null" && variables["GIT_NO_LAZY_FETCH"] == "1";
	}

	// Whether git is asked to remove the baseline's worktree, a locked one too, with those options and no hooks.
	private bool IsRemoveOf(IReadOnlyList<string> args, string worktree)
	{
		return args.SequenceEqual(Protected(
			_root.Path, "-c", "core.hooksPath=/dev/null", "worktree", "remove", "--force", "--force", worktree));
	}

	// The calls git got for a command, each as its arguments joined by "|" and its variables, null for a call with none.
	private List<(string Line, string? Variables)> Recorded(string command)
	{
		return [.. _git.ReceivedCalls()
			.Select(call => call.GetArguments())
			.Where(arguments => ((IReadOnlyList<string>)arguments[0]!).Contains(command))
			.Select(arguments => (
				string.Join('|', (IReadOnlyList<string>)arguments[0]!),
				arguments[1] is IReadOnlyDictionary<string, string> variables
					? SortedPairs.Join(variables)
					: null))];
	}

	// A real manual job as RealJobAsync makes it, whose main holds a workflow and whose branch widens what it may do:
	// a protected change the tightening check reads from git's objects and finds to loosen.
	private static async Task<RealJob> RealJobWithAWorkflowAsync(string folder)
	{
		RealJob real = await RealJobAsync(folder);
		string main = await CommitFileAsync(real.Git, real.Root, CiPath, CiWorkflow, "workflow");
		await RealGit(real.Git, real.Job.Worktree, "rebase", "main");
		string judged = await CommitFileAsync(
			real.Git, real.Job.Worktree, CiPath, CiWorkflow + "      issues: write\n", "widen the workflow");
		real.Folders.WriteBaseline(new TestBaseline(main, 0));
		real.Job.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
		return real with { Main = main, Judged = judged };
	}

	// The Gate over this git and the real read of the branch, with the workflows protected.
	private static Gate WorkflowGate(RealJob real, ICommandRunner git, ICommandRunner checks)
	{
		return new Gate(
			git, new GitBranchChanges(git), checks, [".github/**"], [], real.Folders, new FixedTime(FixedTime.Noon),
			FixedOrigin.At(real.Main), branchPush: real.Push(git));
	}

	private static ICommandRunner PassingChecks()
	{
		ICommandRunner checks = Substitute.For<ICommandRunner>();
		checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		return checks;
	}

	[Theory]
	[InlineData("before the run")]
	[InlineData("while the checks ran")]
	[InlineData("during the fetch for the push")]
	public async Task GateJobAsync_PushOfAStoppedJob_KeepsThePassAndPushesNothing(string stopped)
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Gate, Round = 1 });
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		switch (stopped)
		{
			case "before the run":
				Stop();
				break;
			case "while the checks ran":
				_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
				{
					Stop();
					return new CommandResult(0, PassingChecks(6, 4), string.Empty);
				});
				break;
			default:
				DuringTheFetch(() => Stop());
				break;
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, ErrorCode = "Gate.Stopped" });
		Folder.ReadGate().Value!.Passed.Should().BeTrue();
		Folder.ReadJob().Value!.IsStopped.Should().BeTrue();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("before the release")]
	[InlineData("while the release reads the branch")]
	public async Task ReleaseAsync_StoppedJob_IsRefusedAndPushesNothing(string stopped)
	{
		// Arrange: the go-ahead and the gate would release the job
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		if (stopped == "before the release")
		{
			Stop();
		}
		else
		{
			_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
			{
				Stop();
				return Outcome<BranchChanges>.Ok(_changes);
			});
		}

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.Stopped");
		outcome.Value.Should().BeNull();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task GateJobAsync_PushWithAnUnreadableJob_PushesNothing(bool jobJsonExists)
	{
		// Arrange: a job.json that can't be read may hold a stop; a job with none has no stop to hold
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		if (jobJsonExists)
		{
			await File.WriteAllTextAsync(
				Path.Combine(Folder.Path, "job.json"), "not a job", TestContext.Current.CancellationToken);
		}

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		if (jobJsonExists)
		{
			outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, ErrorCode = "JobFile.Unreadable" });
			await _git.DidNotReceive().RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
		}
		else
		{
			outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = true, ErrorCode = (string?)null });
			await _git.Received(1).RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
		}
	}

	[Theory]
	[InlineData("release")]
	[InlineData("gate")]
	public async Task Push_OnAGoAheadStoppedAndResumedMeanwhile_IsRefusedAndPushesNothing(string command)
	{
		// Arrange: the push rests on a go-ahead, and the job is stopped and resumed after that go-ahead was read
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		GoAhead(Head, "patch-1");
		Patch("patch-1");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		if (command == "release")
		{
			Gated(Head, passed: true);
			_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
			{
				Stop(resume: true);
				return Outcome<BranchChanges>.Ok(_changes);
			});
		}
		else
		{
			DuringTheFetch(() => Stop(resume: true));
		}

		// Act
		Outcome<GateRun> outcome = command == "release"
			? await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await GateAsync(push: true);

		// Assert
		outcome.ErrorCode.Should().Be(command == "release" ? "Gate.Stopped" : null);
		if (command == "gate")
		{
			outcome.Value.Should().BeEquivalentTo(
				new { Passed = true, Pushed = false, Held = false, ErrorCode = "Gate.Stopped" });
		}

		Folder.ReadJob().Value.Should().BeEquivalentTo(new { IsStopped = false });
		Folder.ReadJob().Value!.Stops.Should().ContainSingle();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// The commit the reviewers saw is the only one a merge gate may judge and push.
	[Theory]
	[InlineData("before the checks")]
	[InlineData("while the checks ran")]
	public async Task GateJobAsync_WorktreeAtAnotherCommitThanTheGivenHead_PushesNothing(string moved)
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Approve, Round = 1 });
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		WorktreeHead(Head);
		if (moved == "before the checks")
		{
			_changes = _changes with { Head = Verified };
		}
		else
		{
			_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
			{
				WorktreeHead(Verified);
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});
		}

		// Act
		Outcome<GateRun> outcome = await _sut.GateJobAsync(
			Issue, merge: true, push: true, TestContext.Current.CancellationToken, Head);

		// Assert
		if (moved == "before the checks")
		{
			outcome.ErrorCode.Should().Be("Gate.HeadMoved");
			outcome.Message.Should().Contain(Head).And.Contain(Verified);
			outcome.Value.Should().BeNull();
			_checks.ReceivedCalls().Should().BeEmpty();
		}
		else
		{
			outcome.ErrorCode.Should().BeNull();
			outcome.Value.Should().BeEquivalentTo(
				new { Head, Passed = true, Pushed = false, ErrorCode = "Gate.HeadMoved" });
			outcome.Value!.Message.Should().Contain(Head).And.Contain(Verified);
			Folder.ReadGate().Value.Should().BeEquivalentTo(new { Head, Passed = true });
		}

		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// A head git can't name is no proof the worktree stayed at the commit judged, whatever git printed, so nothing
	// is pushed. The checks still passed at that commit, so the run keeps its pass.
	[Theory]
	[InlineData("no output")]
	[InlineData("the given commit printed all the same")]
	public async Task GateJobAsync_WorktreesHeadUnreadableAfterTheChecks_KeepsThePassAndPushesNothing(string printed)
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Approve, Round = 1 });
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		WorktreeHead(printed == "no output" ? string.Empty : Head, exitCode: 128);

		// Act
		Outcome<GateRun> outcome = await _sut.GateJobAsync(
			Issue, merge: true, push: true, TestContext.Current.CancellationToken, Head);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new { Head, Passed = true, Pushed = false, Held = false, ErrorCode = "Gate.HeadMoved" });
		outcome.Value!.Message.Should().Contain(Head);
		Folder.ReadGate().Value.Should().BeEquivalentTo(new { Head, Passed = true, Held = false });
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_WorktreeAtTheGivenHead_PushesThatCommit()
	{
		// Arrange
		Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Approve, Round = 1 });
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		WorktreeHead(Head);
		using StringWriter output = new();
		using StringWriter error = new();
		GateCli cli = new(_sut, output, error);

		// Act
		int exitCode = await cli.RunAsync(
			["42", "--merge", "--push", "--head", Head], TestContext.Current.CancellationToken);

		// Assert
		error.ToString().Should().BeEmpty();
		exitCode.Should().Be(0);
		output.ToString().Should().Be($"PASS 42 at {Head}{Environment.NewLine}PUSHED 42{Environment.NewLine}");
		ThePush().Should().Be(PushFromTheFreshRepository($"{Head}^{{commit}}:refs/heads/feature/42-x"));
		// The look after the checks, which only a run given a head makes.
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.SequenceEqual(Protected(Worktree, "rev-parse", "--verify", "HEAD^{commit}"))),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
	}

	// A go-ahead is a person's word on the job as it was: once another command moved it, the push no longer rests
	// on what they saw, stop or no stop.
	[Theory]
	[InlineData("gate", "during the fetch", "escalated")]
	[InlineData("gate", "during the fetch", "dropped")]
	[InlineData("gate", "during the fetch", "moved to Build")]
	[InlineData("gate", "during the fetch", "moved away and back")]
	[InlineData("release", "during the fetch", "escalated")]
	[InlineData("release", "during the fetch", "dropped")]
	[InlineData("release", "during the fetch", "moved to Build")]
	[InlineData("release", "during the fetch", "moved away and back")]
	[InlineData("gate", "while the checks ran", "dropped")]
	[InlineData("gate", "while the checks ran", "moved to Build")]
	public async Task Push_OnAGoAheadWhoseJobMovedMeanwhile_IsRefusedAndPushesNothing(
		string command, string when, string how)
	{
		// Arrange: the push rests on a go-ahead, and another command saves the job, with no stop, after it was read
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		GoAhead(Head, "patch-1");
		Patch("patch-1");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		JobStage now = how switch
		{
			"escalated" => JobStage.Escalated,
			"dropped" => JobStage.Rejected,
			"moved to Build" => JobStage.Build,
			_ => JobStage.Approve,
		};
		if (command == "release")
		{
			Gated(Head, passed: true);
		}

		if (when == "during the fetch")
		{
			DuringTheFetch(() => MoveMeanwhile(how));
		}
		else
		{
			_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
			{
				MoveMeanwhile(how);
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});
		}

		// Act
		Outcome<GateRun> outcome = command == "release"
			? await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await GateAsync(push: true);

		// Assert
		if (command == "release")
		{
			outcome.ErrorCode.Should().Be("Gate.JobMoved");
		}
		else
		{
			outcome.ErrorCode.Should().BeNull();
			outcome.Value.Should().BeEquivalentTo(
				new { Passed = true, Pushed = false, Held = false, ErrorCode = "Gate.JobMoved" });
			Folder.ReadGate().Value.Should().BeEquivalentTo(new { Passed = true, Held = false });
		}

		Job saved = Folder.ReadJob().Value!;
		saved.Stage.Should().Be(now);
		saved.Stops.Should().BeNull();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// Two reads of an unchanged job.json give two lists of protected files, which are equal only by their content.
	[Theory]
	[InlineData("gate")]
	[InlineData("release")]
	public async Task Push_OnAGoAheadOfAnUnchangedJobWithListedProtectedFiles_Pushes(string command)
	{
		// Arrange
		await ProtectedFilesAsync(".github/workflows/ci.yml", "global.json");
		GoAhead(Head, "patch-1");
		Patch("patch-1");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		if (command == "release")
		{
			Gated(Head, passed: true);
		}

		// Act
		Outcome<GateRun> outcome = command == "release"
			? await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await GateAsync(push: true);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(new { Head, Pushed = true, ErrorCode = (string?)null });
		Folder.ReadJob().Value!.History[^2].ProtectedFiles.Should().Equal(".github/workflows/ci.yml", "global.json");
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// A stop is the person's own word, so it's what they're told, though the job was moved too: the go-ahead the
	// push rested on is gone either way, and a job nobody may push is never held for a person to release.
	[Theory]
	[InlineData("gate", "while the checks ran", "stopped and dropped")]
	[InlineData("gate", "while the checks ran", "stopped, resumed and moved to Build")]
	[InlineData("gate", "during the fetch", "stopped and dropped")]
	[InlineData("gate", "during the fetch", "stopped, resumed and moved to Build")]
	[InlineData("release", "during the fetch", "stopped and dropped")]
	[InlineData("release", "during the fetch", "stopped, resumed and moved to Build")]
	public async Task Push_OnAGoAheadWhoseJobWasStoppedAndMovedMeanwhile_IsRefusedAsStopped(
		string command, string when, string how)
	{
		// Arrange: the push rests on a go-ahead, and the job is stopped and then moved after it was read
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		GoAhead(Head, "patch-1");
		Patch("patch-1");
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		if (command == "release")
		{
			Gated(Head, passed: true);
		}

		if (when == "during the fetch")
		{
			DuringTheFetch(() => StopAndMove(how));
		}
		else
		{
			_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
			{
				StopAndMove(how);
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});
		}

		// Act
		Outcome<GateRun> outcome = command == "release"
			? await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await GateAsync(push: true);

		// Assert
		if (command == "release")
		{
			outcome.ErrorCode.Should().Be("Gate.Stopped");
			outcome.Value.Should().BeNull();
		}
		else
		{
			outcome.ErrorCode.Should().BeNull();
			outcome.Value.Should().BeEquivalentTo(
				new { Passed = true, Pushed = false, Held = false, ErrorCode = "Gate.Stopped" });
			Folder.ReadGate().Value.Should().BeEquivalentTo(new { Passed = true, Held = false });
			(await GateJsonAsync()).Should().NotContain("held");
		}

		Job saved = Folder.ReadJob().Value!;
		saved.Stage.Should().Be(how == "stopped and dropped" ? JobStage.Rejected : JobStage.Build);
		saved.Stops.Should().ContainSingle();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// With no go-ahead at the first read there's nothing a move could have ended: the person still has to see the
	// protected changes, so the run is held as for a job nobody moved.
	[Theory]
	[InlineData("moved to Build", JobStage.Build)]
	[InlineData("escalated", JobStage.Escalated)]
	public async Task GateJobAsync_ProtectedPushOnNoGoAheadMovedWhileTheChecksRan_IsHeld(string how, JobStage now)
	{
		// Arrange: a person reviews the protected changes, none gave a go-ahead, and the job at Gate is moved meanwhile
		await ProtectedFilesAsync(".github/workflows/ci.yml");
		Folder.WriteJob(Folder.ReadJob().Value! with { Stage = JobStage.Gate, Round = 1 });
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
		{
			MoveMeanwhile(how);
			return new CommandResult(0, PassingChecks(6, 4), string.Empty);
		});

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = false, Held = true, ErrorCode = (string?)null, Message = (string?)null });
		Folder.ReadGate().Value.Should().BeEquivalentTo(new { Passed = true, Held = true });
		(await GateJsonAsync()).Should().Contain("\"held\": true");
		Folder.ReadJob().Value!.Stage.Should().Be(now);
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// Every push is for the job as the command first read it, go-ahead or none: one escalated, dropped or moved
	// meanwhile is no longer the job the run was started for.
	[Theory]
	[InlineData(NobodyReviews, "during the fetch", "escalated")]
	[InlineData(NobodyReviews, "during the fetch", "dropped")]
	[InlineData(NobodyReviews, "during the fetch", "moved to Build")]
	[InlineData(NobodyReviews, "during the fetch", "moved away and back")]
	[InlineData(NobodyReviews, "while the checks ran", "escalated")]
	[InlineData(ManualJob, "during the fetch", "escalated")]
	[InlineData(ManualJob, "during the fetch", "dropped")]
	[InlineData(ManualJob, "during the fetch", "moved to Build")]
	[InlineData(ManualJob, "during the fetch", "moved away and back")]
	[InlineData(ManualJob, "while the checks ran", "escalated")]
	[InlineData(NoProtectedChanges, "during the fetch", "escalated")]
	[InlineData(NoProtectedChanges, "during the fetch", "dropped")]
	[InlineData(NoProtectedChanges, "during the fetch", "moved to Build")]
	[InlineData(NoProtectedChanges, "during the fetch", "moved away and back")]
	[InlineData(NoProtectedChanges, "while the checks ran", "escalated")]
	[InlineData(NoProtectedChanges, "during the fetch", "stopped, resumed and moved to Build")]
	[InlineData(PersonReviews, "while the checks ran", "given a go-ahead")]
	public async Task GateJobAsync_PushOnNoGoAheadWhoseJobMovedMeanwhile_IsRefusedAndPushesNothing(
		string job, string when, string how)
	{
		// Arrange: no go-ahead held when the run first read the job, and another command saves it meanwhile
		Gate sut = await AtGateOnNoGoAheadAsync(job);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		Action save = how switch
		{
			"stopped, resumed and moved to Build" => () => StopAndMove(how),
			"given a go-ahead" => GiveAGoAhead,
			_ => () => MoveMeanwhile(how),
		};
		void GiveAGoAhead()
		{
			GoAhead(Head, "patch-1");
			Patch("patch-1");
		}

		if (when == "during the fetch")
		{
			DuringTheFetch(save);
		}
		else
		{
			_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
			{
				save();
				return new CommandResult(0, PassingChecks(6, 4), string.Empty);
			});
		}

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new
			{
				Passed = true,
				Pushed = false,
				Held = false,
				ErrorCode = "Gate.JobMoved",
				Message = "Job #42 was moved by another command since this one read it, so nothing is pushed: look at the "
					+ "job, and run the command again if it still applies.",
			});
		Folder.ReadGate().Value.Should().BeEquivalentTo(new { Passed = true, Held = false });
		Folder.ReadJob().Value!.HasUnresumedStop.Should().BeFalse();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// A stop the person never lifted is what they're told about, also when they dropped the job after it.
	[Theory]
	[InlineData(NobodyReviews)]
	[InlineData(ManualJob)]
	[InlineData(NoProtectedChanges)]
	public async Task GateJobAsync_PushOnNoGoAheadWhoseJobWasStoppedAndDroppedMeanwhile_IsRefusedAsStopped(string job)
	{
		// Arrange: the job is stopped and then dropped during the fetch for the push, the stop never resumed
		Gate sut = await AtGateOnNoGoAheadAsync(job);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		DuringTheFetch(() => StopAndMove("stopped and dropped"));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = false, Held = false, ErrorCode = "Gate.Stopped" });
		Job saved = Folder.ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Rejected);
		saved.HasUnresumedStop.Should().BeTrue();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	private const string NobodyReviews = "a Workshop job with protected changes nobody reviews";
	private const string ManualJob = "a manual job with protected changes";
	private const string NoProtectedChanges = "a Workshop job with no protected changes";
	private const string PersonReviews = "a Workshop job with protected changes a person reviews";

	// A job at Gate whose passing push rests on no go-ahead, and the Gate that judges it.
	private async Task<Gate> AtGateOnNoGoAheadAsync(string job)
	{
		const string protectedChange = "M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0";
		switch (job)
		{
			case NobodyReviews or PersonReviews:
				await ProtectedFilesAsync(".github/workflows/ci.yml");
				Folder.WriteJob(Folder.ReadJob().Value! with { Stage = JobStage.Gate, Round = 1 });
				Diff(protectedChange);
				return job == NobodyReviews ? GateReviewing(false) : _sut;
			case ManualJob:
				Folder.WriteJob(
					Job.Start(Issue, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Gate, Round = 1 });
				Diff(protectedChange);
				return _sut;
			default:
				Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Gate, Round = 1 });
				return _sut;
		}
	}

	// Saves a stop of the job and then a move of it, as two other job.cs runs would: a drop with the stop never
	// resumed, or a resume and then a move back to Build.
	private void StopAndMove(string how)
	{
		if (how == "stopped and dropped")
		{
			StopAndEnd(JobStage.Rejected);
			return;
		}

		Stop(resume: true);
		MoveMeanwhile("moved to Build");
	}

	// What the worktree's own head is when the Gate looks at it again after the checks, and git's exit code for that
	// look.
	private void WorktreeHead(string head, int exitCode = 0)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args.SequenceEqual(Protected(Worktree, "rev-parse", "--verify", "HEAD^{commit}"))),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(
				exitCode, head + "\n", exitCode == 0 ? string.Empty : "fatal: Needed a single revision"));
	}

	// Saves what another job.cs run made of the job meanwhile, with no stop: it escalated it, dropped it, sent it
	// back to Build without ending the go-ahead, or escalated it and brought it back, so the Stage is the same and
	// only the history differs. A job at Approve comes back on the same go-ahead again.
	private void MoveMeanwhile(string how)
	{
		Job job = Folder.ReadJob().Value!;
		DateTimeOffset at = FixedTime.Noon.AddMinutes(1);
		Job escalated = Moved(job.MoveTo(JobStage.Escalated, 3, at, "needs a person"));
		JobEvent back = job.Stage == JobStage.Approve
			? new JobEvent(
				JobStage.Escalated, JobStage.Approve, at, "go-ahead", GoAhead: Head, ProtectedPatch: "patch-1")
			: new JobEvent(JobStage.Escalated, job.Stage, at, "go on");
		Folder.WriteJob(how switch
		{
			"escalated" => escalated,
			"dropped" => Moved(escalated.MoveTo(JobStage.Rejected, 3, at, "replaced by #50")),
			"moved to Build" => Moved(job.MoveTo(JobStage.Build, 3, at, "approver: changes")),
			_ => escalated with { Stage = job.Stage, History = [.. escalated.History, back] },
		});
	}

	private static Job Moved(Outcome<Job> move)
	{
		move.ErrorCode.Should().BeNull(move.Message);
		return move.Value!;
	}

	[Fact]
	public async Task ReleaseAsync_JobUnreadableBeforeThePush_IsRefusedAndPushesNothing()
	{
		// Arrange
		GoAhead(Head, "patch-1");
		Gated(Head, passed: true);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
		{
			File.WriteAllText(Path.Combine(Folder.Path, "job.json"), "not a job");
			return Outcome<BranchChanges>.Ok(_changes);
		});

		// Act
		Outcome<GateRun> outcome = await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("JobFile.Unreadable");
		outcome.Value.Should().BeNull();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("gate")]
	[InlineData("gate, on a job.json unreadable at the first read")]
	[InlineData("release")]
	public async Task Push_JobGoneBeforeThePush_IsRefusedAndPushesNothing(string command)
	{
		// Arrange: job.json was there when the command first read it, and is deleted during the fetch for the push
		string jobPath = Path.Combine(Folder.Path, "job.json");
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		switch (command)
		{
			case "gate":
				Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Gate, Round = 1 });
				break;
			case "release":
				GoAhead(Head, "patch-1");
				Gated(Head, passed: true);
				break;
			default:
				await File.WriteAllTextAsync(jobPath, "not a job", TestContext.Current.CancellationToken);
				break;
		}

		DuringTheFetch(() => File.Delete(jobPath));

		// Act
		Outcome<GateRun> outcome = command == "release"
			? await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await GateAsync(push: true);

		// Assert
		string? message;
		if (command == "release")
		{
			outcome.ErrorCode.Should().Be("Job.NotFound");
			outcome.Value.Should().BeNull();
			message = outcome.Message;
		}
		else
		{
			outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, ErrorCode = "Job.NotFound" });
			Folder.ReadGate().Value!.Passed.Should().BeTrue();
			message = outcome.Value!.Message;
		}

		message.Should().Contain("job.json is gone").And.Contain("a stop can't be ruled out");
		File.Exists(jobPath).Should().BeFalse();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("a Workshop job with no protected changes")]
	[InlineData("a manual job with protected changes")]
	public async Task GateJobAsync_PushOnNoGoAheadStoppedAndResumedMeanwhile_PushesIt(string job)
	{
		// Arrange: no go-ahead lets this push through, so a stop the person lifted again ends nothing it rests on
		if (job == "a manual job with protected changes")
		{
			Folder.WriteJob(Job.Start(Issue, "Rotate the release token", JobTrack.Manual));
			Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		}
		else
		{
			Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Gate, Round = 1 });
		}

		Git("push", new CommandResult(0, string.Empty, string.Empty));
		DuringTheFetch(() => Stop(resume: true));

		// Act
		Outcome<GateRun> outcome = await GateAsync(push: true);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, Held = false, ErrorCode = (string?)null, Message = (string?)null });
		Folder.ReadJob().Value.Should().BeEquivalentTo(new { IsStopped = false });
		Folder.ReadJob().Value!.Stops.Should().ContainSingle().Which.ResumeNote.Should().Be("go on");
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("gate, stopped and dropped before the run")]
	[InlineData("gate, stopped and dropped while the checks ran")]
	[InlineData("gate, stopped and dropped during the fetch for the push")]
	[InlineData("gate, stopped and ended at Merged during the fetch for the push")]
	[InlineData("release, stopped and dropped before the release")]
	public async Task Push_StoppedJobThatHasEnded_IsRefusedAndPushesNothing(string scenario)
	{
		// Arrange: the job's last stop was never resumed, and the job has ended since, so IsStopped is false
		Git("push", new CommandResult(0, string.Empty, string.Empty));
		bool release = scenario == "release, stopped and dropped before the release";
		if (release)
		{
			GoAhead(Head, "patch-1");
			Gated(Head, passed: true);
		}
		else
		{
			Folder.WriteJob(Job.Start(Issue, "Add User search") with { Stage = JobStage.Gate, Round = 1 });
		}

		switch (scenario)
		{
			case "gate, stopped and dropped while the checks ran":
				_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(_ =>
				{
					StopAndEnd(JobStage.Rejected);
					return new CommandResult(0, PassingChecks(6, 4), string.Empty);
				});
				break;
			case "gate, stopped and dropped during the fetch for the push":
				DuringTheFetch(() => StopAndEnd(JobStage.Rejected));
				break;
			case "gate, stopped and ended at Merged during the fetch for the push":
				DuringTheFetch(() => StopAndEnd(JobStage.Merged));
				break;
			default:
				StopAndEnd(JobStage.Rejected);
				break;
		}

		// Act
		Outcome<GateRun> outcome = release
			? await _sut.ReleaseAsync(Issue, TestContext.Current.CancellationToken)
			: await GateAsync(push: true);

		// Assert
		string? message;
		if (release)
		{
			outcome.ErrorCode.Should().Be("Gate.Stopped");
			outcome.Value.Should().BeNull();
			message = outcome.Message;
		}
		else
		{
			outcome.Value.Should().BeEquivalentTo(new { Passed = true, Pushed = false, ErrorCode = "Gate.Stopped" });
			Folder.ReadGate().Value!.Passed.Should().BeTrue();
			message = outcome.Value!.Message;
		}

		message.Should().Contain("was stopped").And.NotContain("job.cs resume");
		Folder.ReadJob().Value!.IsStopped.Should().BeFalse();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	// Saves a stop of the job and then its end, with the stop never resumed: a drop to Rejected as job.cs move makes
	// it, or the end at Merged a sync records.
	private void StopAndEnd(JobStage end)
	{
		Job stopped = Folder.ReadJob().Value!.Stop(FixedTime.Noon, "hold on").Value!;
		Folder.WriteJob(end == JobStage.Merged
			? stopped.RecordMerge(FixedTime.Noon, "Merged PR #7")
			: stopped.MoveTo(JobStage.Rejected, 3, FixedTime.Noon, "not needed any more").Value!);
	}

	// Saves a stop of the job as job.cs stop would, and its resume when asked.
	private void Stop(bool resume = false)
	{
		Job stopped = Folder.ReadJob().Value!.Stop(FixedTime.Noon, "hold on").Value!;
		Folder.WriteJob(resume ? stopped.Resume(FixedTime.Noon, "go on").Value! : stopped);
	}

	// Runs the action during the Gate's last git command before a push: the fetch of the judged commit into the fresh
	// repository the push goes from.
	private void DuringTheFetch(Action action)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "fetch"),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				action();
				return new CommandResult(0, string.Empty, string.Empty);
			});
	}

	// A Workshop job whose intake lists the protected files it may change, as its move to Spec checked them.
	private Task ProtectedFilesAsync(params string[] files)
	{
		Job started = Job.Start(Issue, "Pin the CI image");
		JobEvent spec = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted", ProtectedFiles: files);
		Folder.WriteJob(started with { Stage = JobStage.Spec, History = [.. started.History, spec] });
		string listed = string.Join(", ", files.Select(file => $"\"{file}\""));
		return IntakeAsync($$"""{ "kind": "change", "protectedFiles": [{{listed}}] }""");
	}

	// A person's go-ahead at the head, on protected changes with the given id.
	private void GoAhead(string head, string patch)
	{
		Job checkedAtSpec = Folder.ReadJob().Value ?? Job.Start(Issue, "Pin the CI image");
		JobEvent given = new(
			JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "go-ahead", GoAhead: head, ProtectedPatch: patch);
		Folder.WriteJob(checkedAtSpec with { Stage = JobStage.Approve, History = [.. checkedAtSpec.History, given] });
	}

	// The Gate's report on a branch with a protected change, as a run before the go-ahead wrote it.
	private void Gated(string head, bool passed)
	{
		Folder.WriteGate(
			new GateReport(Issue, head, passed, FixedTime.Noon, [], [], [".github/workflows/ci.yml"], Held: passed),
			"log",
			null);
	}

	// A file's text at a commit, as the tightening check reads it from git's objects without replace refs.
	private void FileAt(string commit, string path, string text)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args.Contains("--no-replace-objects") && args.Contains("cat-file") && args.Contains($"{commit}:{path}")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, text, string.Empty));
	}

	private void Patch(string id)
	{
		_patch.ReadAsync(
				Worktree, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok(id));
	}

	// The tree of the judged commit, or of GitHub's main: the id real git's write-tree gives the files JudgedFiles
	// holds, with the script executable, and the one it gives them in a SHA-256 repository. Then an earlier record of
	// another tree and count.
	private const string Tree = "92fa7a7911ab6a55268777fb3d760935e6a14094";
	private const string Sha256Tree = "f3c01903ddb3389a7c517bb140c8933f14d459dd1c8b44e424f8f7e0751bd758";
	private const string EarlierRecord = "fedcba9876543210fedcba9876543210fedcba98 3\n";

	// GitHub's factory/checks.sh and another one, each with the id git hash-object gives it.
	private const string ChecksPath = "factory/checks.sh";
	private const string GitHubsChecks = "#!/usr/bin/env bash\necho the checks\n";
	private const string GitHubsChecksId = "6b4ba9e28dc6460d1b642d92639133da0ae78b34";
	private const string OtherChecks = "#!/usr/bin/env bash\necho other checks\n";
	private const string OtherChecksId = "db151a8bd7857434d0c080995905d0d349850eb1";

	// How long a run may take before it counts as waiting on a named pipe for ever.
	private static readonly TimeSpan PipeWait = TimeSpan.FromSeconds(30);

	// What checks.sh --list prints before the test projects.
	private const string ListHead = "solution\tApp.slnx\nrestore\tlocked\nslowTestTimeout\t1800\n";

	private const string ProjectFile = "tests/A.Tests/A.Tests.csproj";
	private const string TestFile = "tests/A.Tests/ATests.cs";
	private const string ScriptFile = "scripts/run.sh";

	// The judged commit's files, which git's worktree add checks out.
	private static readonly (string Path, string Content)[] JudgedFiles =
	[
		(".gitignore", "obj/\n"),
		(ScriptFile, "#!/bin/sh\necho run\n"),
		(ProjectFile, "<Project />\n"),
		(TestFile, "namespace A.Tests;\n\npublic sealed class ATests\n{\n}\n"),
	];

	private const string FastProjects =
		"fast\t-\ttests/Domain.Tests.Unit/Domain.Tests.Unit.csproj\n"
		+ "fast\tdocker\ttests/slow/Slow.Tests.csproj\n"
		+ "fast\t-\ttests/UI.Tests.Unit/UI.Tests.Unit.csproj\n";

	private string RecordPath => Path.Combine(_tested.Path, "workshop-tested-tree");

	private string RunningChecks => Path.Combine(_root.Path, "factory", "checks.sh");

	[Fact]
	public async Task BaselineAsync_RecordOfGitHubsTree_SavesItsCountAtMainsCommitWithoutTheChecks()
	{
		// Arrange
		MainCheckout();
		_git.ClearReceivedCalls();
		GitHubsMain(Verified, Tree);
		await RecordAsync($"{Tree} 57\n");
		Gate sut = GateRecording(_tested.Path);

		// Act
		Outcome<TestBaseline> first = await sut.BaselineAsync(TestContext.Current.CancellationToken);
		Outcome<TestBaseline> second = await sut.BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		first.Value.Should().Be(new TestBaseline(Verified, 57, Reused: true), first.Message);
		second.Value.Should().Be(new TestBaseline(Verified, 57, Reused: true), "a reuse keeps the record");
		string saved = await File.ReadAllTextAsync(_folders.BaselinePath, TestContext.Current.CancellationToken);
		saved.ReplaceLineEndings("\n").Should().Be(
			$"{{\n  \"head\": \"{Verified}\",\n  \"tests\": 57\n}}", "a reused count is saved as a counted one");
		_git.ReceivedCalls().Should().BeEmpty();
		_scripts.ReceivedCalls().Should().BeEmpty();
		_checks.ReceivedCalls().Should().BeEmpty();
	}

	[Theory]
	[InlineData("no record", Tree)]
	[InlineData("no record", null)]
	[InlineData("a malformed record", Tree)]
	[InlineData("a folder in its place", Tree)]
	[InlineData("a named pipe in its place", Tree)]
	[InlineData("a tree that differs in its last digit", Tree)]
	public async Task BaselineAsync_NoRecordOfGitHubsTree_CountsWithTheChecks(string recorded, string? tree)
	{
		// Arrange
		MainCheckout();
		GitHubsMain(Head, tree);
		switch (recorded)
		{
			case "a malformed record":
				await RecordAsync($"{Tree} 57 tests\n");
				break;
			case "a folder in its place":
				Directory.CreateDirectory(RecordPath);
				break;
			case "a named pipe in its place":
				await PipeAsync(RecordPath);
				break;
			case "a tree that differs in its last digit":
				await RecordAsync($"{Tree[..^1]}8 57\n");
				break;
		}

		// Act
		Outcome<TestBaseline> outcome = await WithinPipeWaitAsync(
			() => GateRecording(_tested.Path).BaselineAsync(TestContext.Current.CancellationToken));

		// Assert
		outcome.Value.Should().Be(new TestBaseline(Head, 10, Reused: false), outcome.Message);
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Head, 10));
		string worktree = AddedWorktrees().Should().ContainSingle().Subject;
		await _scripts.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.SequenceEqual(new[] { Path.Combine(worktree, "factory", "checks.sh") })),
			Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("Gate.OriginMismatch")]
	[InlineData("Gate.OriginUnverified")]
	public async Task BaselineAsync_OriginRefusedWithARecord_IsRefusedAndReusesNothing(string code)
	{
		// Arrange
		MainCheckout();
		_git.ClearReceivedCalls();
		_origin.Answer = Outcome<OriginMain>.Fail(code, "not GitHub's main");
		await RecordAsync($"{Tree} 57\n");

		// Act
		Outcome<TestBaseline> outcome =
			await GateRecording(_tested.Path).BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be(code);
		outcome.Message.Should().Be("not GitHub's main");
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Base, 10), "a refused baseline keeps the earlier one");
		(await ReadRecordAsync()).Should().Be($"{Tree} 57\n");
		_git.ReceivedCalls().Should().BeEmpty();
		_scripts.ReceivedCalls().Should().BeEmpty();
	}

	[Theory]
	[InlineData("factory", false)]
	[InlineData("factory/jobs", false)]
	[InlineData("factory", true)]
	[InlineData("factory/jobs", true)]
	public async Task BaselineAsync_CountUnderALinkedFolder_IsRefusedAndSavesNothing(string linked, bool reused)
	{
		// Arrange
		MainCheckout();
		GitHubsMain(Verified, Tree);
		if (reused)
		{
			await RecordAsync($"{Tree} 57\n");
		}

		string earlier = Path.Combine(_root.Path, "factory", "jobs", "main-tests.json");
		Directory.CreateDirectory(Path.GetDirectoryName(earlier)!); // The count's own folder.
		await File.WriteAllTextAsync(earlier, "the earlier count", TestContext.Current.CancellationToken);
		string folder = Path.Combine(_root.Path, linked);
		LinkedFolder link = new(folder, Path.Combine(_pushes.Path, "elsewhere"));

		// Act
		Outcome<TestBaseline> outcome =
			await GateRecording(_tested.Path).BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("JobFile.Unwritable");
		outcome.Message.Should().Contain($"{folder} is a link");
		link.ShouldBeLeftWithItsTarget();
		await _scripts.ReceivedWithAnyArgs(reused ? 0 : 1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	// Agents write factory/jobs/, and a job's commands the repository's root: a count kept there could be forged.
	[Fact]
	public async Task BaselineAsync_CountsInTheJobsFolders_AreNeverReused()
	{
		// Arrange
		MainCheckout(
			("workshop-tested-tree", $"{Tree} 61\n"),
			("factory/jobs/workshop-tested-tree", $"{Tree} 62\n"),
			($"factory/jobs/{Issue}/workshop-tested-tree", $"{Tree} 63\n"));
		GitHubsMain(Head, Tree);
		Forge(PassingChecks(60, 4));

		// Act
		Outcome<TestBaseline> outcome =
			await GateRecording(_tested.Path).BaselineAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(Head, 10, Reused: false), outcome.Message);
		_folders.ReadBaseline().Value.Should().Be(new TestBaseline(Head, 10));
		await _scripts.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(FastProjects, "no push asked for", "\n", Tree)]
	[InlineData("", "no push asked for", "\n", Tree)]
	[InlineData(FastProjects, "pushed", "\n", Tree)]
	[InlineData(FastProjects, "held for a person", "\n", Tree)]
	[InlineData(FastProjects, "pushed", "\r\n", Tree)]
	[InlineData(FastProjects, "pushed", "\n", Sha256Tree)]
	public async Task GateJobAsync_MergePassWithNoSlowProject_RecordsItsTreeAndCount(
		string projects, string push, string lineEnding, string tree)
	{
		// Arrange
		await RecordableRunAsync(ListHead + projects);
		TreeRead(new CommandResult(0, tree + "\n", string.Empty));
		await HeldWhenAskedAsync(push);
		await WriteAsync(RunningChecks, GitHubsChecks.Replace("\n", lineEnding, StringComparison.Ordinal));

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: push != "no push asked for");

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = push == "pushed",
			Held = push == "held for a person",
			ErrorCode = (string?)null,
			Tests = 12,
		});
		(await ReadRecordAsync()).Should().Be($"{tree} 12\n");
		string fresh = AddedWorktrees().Should().ContainSingle().Subject;
		_checkCalls.Should().Equal($"--list --in {fresh}", $"--merge --in {fresh}");
		Directory.EnumerateFiles(_root.Path, "*", SearchOption.AllDirectories)
			.Where(file => Path.GetFileName(file).Contains("tested-tree", StringComparison.Ordinal)
				|| File.ReadAllText(file).Contains(tree, StringComparison.Ordinal))
			.Should().BeEmpty("a job's commands can write what is under the repository");
	}

	[Theory]
	[InlineData("checks that fail in both folders", FastProjects)]
	[InlineData("another rule fails", FastProjects)]
	[InlineData("no --merge", FastProjects)]
	[InlineData("a passing merge gate", "slow\tchromium\ttests/Browser.Tests/Browser.Tests.csproj\n")]
	[InlineData("a passing merge gate", "slow\tdocker\ttests/AppHost.Tests/AppHost.Tests.csproj\n")]
	[InlineData("a passing merge gate", "slow\tchromium,docker\ttests/Mixed.Tests/Mixed.Tests.csproj\n")]
	[InlineData("a passing merge gate", FastProjects + "slow\tdocker\ttests/AppHost.Tests/AppHost.Tests.csproj\n")]
	public async Task GateJobAsync_RunThatMayNotBeReused_RecordsNothing(string run, string projects)
	{
		// Arrange
		await RecordableRunAsync(ListHead + projects);
		bool merge = run != "no --merge";
		switch (run)
		{
			case "checks that fail in both folders":
				_freshRun = fresh => FreshRun(fresh) with { ExitCode = 1 };
				_worktreeRun = () => new CommandResult(1, WorktreeLog, string.Empty);
				break;
			case "another rule fails":
				Added(new AddedLine("src/UI/A.cs", 7, new string('x', 300)));
				break;
		}

		// Act
		Outcome<GateRun> outcome = await GateRecording(_tested.Path)
			.GateJobAsync(Issue, merge, push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().Be(run is "no --merge" or "a passing merge gate");
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
		string? fresh = AddedWorktrees().SingleOrDefault();
		string[] calls = run switch
		{
			"no --merge" => [$"--in {Worktree}"],
			"another rule fails" => [$"--list --in {fresh}", $"--merge --in {fresh}"],
			"a passing merge gate" => [$"--list --in {fresh}", $"--merge --in {Worktree}"],
			_ => [$"--list --in {fresh}", $"--merge --in {fresh}", $"--merge --in {Worktree}"],
		};
		_checkCalls.Should().Equal(calls);
		(fresh is null).Should().Be(run == "no --merge", "only a run that may record makes a fresh checkout");
	}

	// gate.json and gate.log are in a folder agents write: a pass one forged would plant its count for main.
	[Fact]
	public async Task GateJobAsync_MergePassOnReusedChecks_RecordsNothing()
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		Forge(PassingChecks(40, 2));

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: false);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Tests = 42, ReusedFrom = (DateTimeOffset?)FixedTime.Noon });
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
		AddedWorktrees().Should().BeEmpty();
		_checkCalls.Should().BeEmpty();
	}

	[Theory]
	[InlineData("a rev-parse that fails after it printed the tree")]
	[InlineData("a rev-parse that answers no full id")]
	[InlineData("a list that fails after it printed fast projects")]
	[InlineData("a list that says nothing")]
	[InlineData("a plain file as the folder")]
	public async Task GateJobAsync_RecordCantBeMade_KeepsThePassAndThePush(string why)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		File.Delete(RecordPath);
		string folder = _tested.Path;
		switch (why)
		{
			case "a rev-parse that fails after it printed the tree":
				TreeRead(new CommandResult(128, Tree + "\n", "fatal: bad object"));
				break;
			case "a rev-parse that answers no full id":
				TreeRead(new CommandResult(0, Tree[..^1] + "\n", string.Empty));
				break;
			case "a list that fails after it printed fast projects":
				_list = _ => new CommandResult(1, ListHead + FastProjects, "no restore");
				break;
			case "a list that says nothing":
				_list = _ => new CommandResult(0, string.Empty, string.Empty);
				break;
			case "a plain file as the folder":
				folder = Path.Combine(_tested.Path, "file");
				await File.WriteAllTextAsync(folder, "a file", TestContext.Current.CancellationToken);
				break;
		}

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(folder, push: true);

		// Assert
		bool standsIn = why == "a plain file as the folder";
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, ErrorCode = (string?)null, Tests = standsIn ? 12 : 13 });
		(await GateLogAsync()).Should().Be(standsIn ? FreshLog : WorktreeLog);
		string? fresh = AddedWorktrees().SingleOrDefault();
		bool treeUnread = why is "a rev-parse that fails after it printed the tree"
			or "a rev-parse that answers no full id";
		_checkCalls.Should().Equal(treeUnread
			? [$"--merge --in {Worktree}"]
			: [$"--list --in {fresh}", $"--merge --in {(standsIn ? fresh : Worktree)}"]);
		Directory.EnumerateFileSystemEntries(_tested.Path).Where(entry => entry != folder)
			.Should().BeEmpty("nothing is recorded");
		if (folder != _tested.Path)
		{
			(await File.ReadAllTextAsync(folder, TestContext.Current.CancellationToken)).Should().Be("a file");
		}
	}

	// A baseline of the judged tree would run that tree's own factory/checks.sh: the count is that baseline's only when
	// the script that ran is the same one, by GitHub's word.
	[Theory]
	[InlineData("the judged commit's differs", "pushed")]
	[InlineData("the running copy differs", "pushed")]
	[InlineData("both are the same, and not GitHub's", "pushed")]
	[InlineData("GitHub names none", "pushed")]
	[InlineData("GitHub names only one at the root", "pushed")]
	[InlineData("a rev-parse that fails after it printed GitHub's id", "pushed")]
	[InlineData("a rev-parse that answers the id without its last digit", "pushed")]
	[InlineData("no running copy", "pushed")]
	[InlineData("a folder in the running copy's place", "pushed")]
	[InlineData("a link to a file with the right bytes", "pushed")]
	[InlineData("a named pipe in the running copy's place", "pushed")]
	[InlineData("a running copy made GitHub's while the checks ran", "pushed")]
	[InlineData("a running copy changed while the list was read", "pushed")]
	[InlineData("a running copy changed during the fresh run", "pushed")]
	[InlineData("the judged commit's differs", "no push asked for")]
	[InlineData("the running copy differs", "no push asked for")]
	[InlineData("the judged commit's differs", "held for a person")]
	[InlineData("the running copy differs", "held for a person")]
	public async Task GateJobAsync_ChecksThatRanArentMainsAndTheJobs_RecordsNothing(string what, string push)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		await HeldWhenAskedAsync(push);
		IOriginCheck origin = await ChecksDifferAsync(what);

		// Act
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(
			() => MergeGateAsync(_tested.Path, push: push != "no push asked for", origin));

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = push == "pushed",
			Held = push == "held for a person",
			ErrorCode = (string?)null,
		});
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
		if (!SameAtTheFirstLook.Contains(what))
		{
			AddedWorktrees().Should().BeEmpty("a run that can't record needs no fresh checkout");
			_checkCalls.Should().Equal($"--merge --in {Worktree}");
		}
	}

	// The rows whose running copy is GitHub's before the checks, so only something after that look differs.
	private static readonly string[] SameAtTheFirstLook =
	[
		"the judged commit's differs", "a rev-parse that fails after it printed GitHub's id",
		"a rev-parse that answers the id without its last digit", "a running copy changed while the list was read",
		"a running copy changed during the fresh run",
	];

	// A process a job's commands left running can change the worktree up to the last read the record needs.
	[Theory]
	[InlineData("another head", "pushed", "Gate.HeadMoved")]
	[InlineData("another head", "no push asked for", null)]
	[InlineData("another head", "held for a person", null)]
	[InlineData("a head that differs in its last digit", "no push asked for", null)]
	[InlineData("changed files", "pushed", null)]
	[InlineData("changed files", "no push asked for", null)]
	[InlineData("changed files", "held for a person", null)]
	[InlineData("a failed read", "pushed", null)]
	[InlineData("a failed read", "no push asked for", null)]
	[InlineData("a failed read", "held for a person", null)]
	public async Task GateJobAsync_WorktreeNoLongerCleanAtTheJudgedCommit_RecordsNothing(
		string now, string push, string? errorCode)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		await HeldWhenAskedAsync(push);
		bool listed = false;
		bool freshRan = false;
		bool treeRead = false;
		bool scriptRead = false;
		_list = _ =>
		{
			listed = true;
			return new CommandResult(0, ListHead + FastProjects, string.Empty);
		};
		_freshRun = fresh =>
		{
			freshRan = true;
			return FreshRun(fresh);
		};
		TreeRead(new CommandResult(0, Tree + "\n", string.Empty), () => treeRead = true);
		ScriptRead(new CommandResult(0, GitHubsChecksId + "\n", string.Empty), () => scriptRead = true);
		Outcome<BranchChanges> changed = now switch
		{
			"another head" => Outcome<BranchChanges>.Ok(_changes with { Head = Verified }),
			"a head that differs in its last digit" => Outcome<BranchChanges>.Ok(_changes with { Head = Head[..^1] + "f" }),
			"changed files" => Outcome<BranchChanges>.Ok(_changes with { Clean = false }),
			_ => Outcome<BranchChanges>.Fail("Git.Failed", "fatal: index file corrupt"),
		};
		BranchChanges judged = _changes;
		BranchRead(() => listed && freshRan && treeRead && scriptRead ? changed : Outcome<BranchChanges>.Ok(judged));
		WorktreeHead(changed.Value?.Head ?? Head);

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: push != "no push asked for");

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = push == "pushed" && errorCode is null,
			Held = push == "held for a person",
			ErrorCode = errorCode,
		});
		freshRan.Should().BeTrue("the changed answer comes only after it");
		treeRead.Should().BeTrue("the changed answer comes only after it");
		scriptRead.Should().BeTrue("the changed answer comes only after it");
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
	}

	// A committed .gitignore can hide a file that steers a build, or one an earlier build left, so the worktree still
	// counts as clean. The checks count one test fewer in a folder that holds such a file.
	[Theory]
	[InlineData("tests/A.Tests/A.Tests.csproj.user", "before the checks")]
	[InlineData("Directory.Build.rsp", "before the checks")]
	[InlineData("tests/A.Tests/obj/A.Tests.csproj.extra.props", "before the checks")]
	[InlineData("tests/A.Tests/obj/A.Tests.csproj.extra.targets", "before the checks")]
	[InlineData("tests/A.Tests/obj/A.Tests.csproj.nuget.g.props", "before the checks")]
	[InlineData("tests/A.Tests/Generated_Code/More.cs", "before the checks")]
	[InlineData("tests/A.Tests/obj/Release/net11.0/A.Tests.dll", "before the checks")]
	[InlineData("tests/A.Tests/A.Tests.csproj.user", "during --list")]
	[InlineData("tests/A.Tests/A.Tests.csproj.user", "during the fresh run")]
	[InlineData(null, "never")]
	public async Task GateJobAsync_IgnoredFilesInTheJobsWorktree_NeverChangeTheRecordedCount(string? planted, string when)
	{
		// Arrange
		const string Restored = "written by the restore";
		const string Planted = "planted";
		await RecordableRunAsync(ListHead + FastProjects);
		Dictionary<string, string> ignored = new()
		{
			["tests/A.Tests/obj/A.Tests.csproj.nuget.g.props"] = Restored,
			["tests/A.Tests/obj/A.Tests.csproj.nuget.g.targets"] = Restored,
			["tests/A.Tests/obj/project.assets.json"] = Restored,
		};
		void Plant(string at)
		{
			if (planted is not null && at == when)
			{
				ignored[planted] = Planted;
				string file = Path.Combine(Worktree, planted);
				Directory.CreateDirectory(Path.GetDirectoryName(file)!);
				File.WriteAllText(file, Planted);
			}
		}

		string Count(string folder)
		{
			bool steered = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
				.Any(file => File.ReadAllText(file) == Planted);
			return steered ? PassingChecks(7, 4) : PassingChecks(7, 5);
		}

		foreach ((string path, string content) in ignored)
		{
			await WriteAsync(Path.Combine(Worktree, path), content);
		}

		Plant("before the checks");
		_list = _ =>
		{
			Plant("during --list");
			return new CommandResult(0, ListHead + FastProjects, string.Empty);
		};
		_freshRun = fresh =>
		{
			Plant("during the fresh run");
			return FreshRun(fresh) with { Output = Count(fresh) };
		};
		_worktreeRun = () => new CommandResult(0, Count(Worktree), string.Empty);

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: false);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, ErrorCode = (string?)null, Tests = 12 });
		(await ReadRecordAsync()).Should().Be($"{Tree} 12\n");
		foreach ((string path, string content) in ignored)
		{
			(await File.ReadAllTextAsync(Path.Combine(Worktree, path), TestContext.Current.CancellationToken))
				.Should().Be(content, path);
		}
	}

	[Theory]
	[InlineData("a blank scratch folder", "pushed", 0)]
	[InlineData("a plain file as the scratch folder", "pushed", 0)]
	[InlineData("a worktree add that fails", "pushed", 1)]
	[InlineData("a worktree add that fails", "no push asked for", 1)]
	[InlineData("a worktree add that fails", "held for a person", 1)]
	[InlineData("a nuget.config above from the start", "pushed", 0)]
	[InlineData("a nuget.config above since the fresh run", "pushed", 1)]
	[InlineData("a fresh run that fails", "pushed", 1)]
	[InlineData("a fresh run that leaves no results", "pushed", 1)]
	[InlineData("results that can't be put in place", "pushed", 1)]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_FreshRunCantStandIn_JudgesTheJobsWorktreeAndRecordsNothing(
		string why, string push, int checkouts)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		await HeldWhenAskedAsync(push);
		string config = Path.Combine(_scratch.Path, "nuget.config");
		string earlier = Path.Combine(Worktree, "TestResults", "earlier");
		switch (why)
		{
			case "a blank scratch folder":
				_freshIn = " ";
				break;
			case "a plain file as the scratch folder":
				_freshIn = Path.Combine(_scratch.Path, "file");
				await WriteAsync(_freshIn, "a file");
				break;
			case "a worktree add that fails":
				FreshCheckoutsAreMade(addExitCode: 128);
				break;
			case "a nuget.config above from the start":
				await WriteAsync(config, "<configuration />");
				break;
			case "a nuget.config above since the fresh run":
				_freshRun = fresh =>
				{
					File.WriteAllText(config, "<configuration />");
					return FreshRun(fresh);
				};
				break;
			case "a fresh run that fails":
				_freshRun = fresh => FreshRun(fresh) with { ExitCode = 1 };
				break;
			case "a fresh run that leaves no results":
				_freshRun = _ => new CommandResult(0, FreshLog, string.Empty);
				break;
			case "results that can't be put in place":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
				Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root changes a folder without write permission too.");
				Diff("M\0docs/notes.md\0");
				await WriteAsync(Path.Combine(earlier, "kept.txt"), "kept");
				Writable(earlier, false);
				Writable(Worktree, false);
				break;
		}

		try
		{
			// Act
			Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: push != "no push asked for");

			// Assert
			outcome.Value.Should().BeEquivalentTo(new
			{
				Passed = true,
				Pushed = push == "pushed",
				Held = push == "held for a person",
				ErrorCode = (string?)null,
				Tests = 13,
			});
			(await GateLogAsync()).Should().Be(WorktreeLog);
			(await ReadRecordAsync()).Should().Be(EarlierRecord);
			AddedWorktrees().Should().HaveCount(checkouts);
			_checkCalls.Where(call => call.EndsWith(" " + Worktree, StringComparison.Ordinal))
				.Should().Equal($"--merge --in {Worktree}");
		}
		finally
		{
			if (Directory.Exists(earlier))
			{
				Writable(Worktree, true);
				Writable(earlier, true);
			}
		}
	}

	// A pass in the job's worktree would hide that the same commit's checks failed in a fresh checkout.
	[Theory]
	[InlineData(1, false)]
	[InlineData(3, false)]
	[InlineData(3, true)]
	public async Task GateJobAsync_FreshRunFailsAndTheWorktreesPasses_KeepsItsExitCodeInTheReport(
		int exitCode, bool configAbove)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		FreshRunFailsWith(exitCode);
		if (configAbove)
		{
			AfterTheFreshRun(() => File.WriteAllText(Path.Combine(_scratch.Path, "nuget.config"), "<configuration />"));
		}

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: false);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Passed = true, Tests = 13 }, outcome.Message);
		FreshRunExitCodeIn(await GateJsonAsync()).Should().Be(exitCode);
		FreshRunExitCodeIn(await KeptAsync(1, "gate.json")).Should().Be(exitCode);
	}

	[Theory]
	[InlineData("no push asked for")]
	[InlineData("pushed")]
	[InlineData("held for a person")]
	public async Task GateJobAsync_FreshRunFailsAndTheWorktreesPasses_ChangesNothingButTheReport(string push)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		await HeldWhenAskedAsync(push);
		FreshRunFailsWith(3);

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: push != "no push asked for");

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Failures = Array.Empty<GateFailure>(),
			Pushed = push == "pushed",
			Held = push == "held for a person",
			ErrorCode = (string?)null,
			Tests = 13,
		});
		Folder.ReadGate().Value.Should().BeEquivalentTo(
			new { Passed = true, Failures = Array.Empty<GateFailure>(), Held = push == "held for a person" });
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
		(await GateLogAsync()).Should().Be(WorktreeLog);
		(await KeptAsync(1, "gate.log")).Should().Be(WorktreeLog);
	}

	[Theory]
	[InlineData(2, "Gate.ChecksFailed", "factory/checks.sh exited with 2; see gate.log.")]
	[InlineData(
		0, "Gate.LongLine", "These added lines are over 120 columns, counting a tab as 2: src/UI/A.cs:7 (300).")]
	public async Task GateJobAsync_FreshRunFailsAndTheJobFails_KeepsItsExitCodeAndTheJobsOwnFailures(
		int worktreesExitCode, string code, string message)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		FreshRunFailsWith(3);
		_worktreeRun = () => new CommandResult(worktreesExitCode, WorktreeLog, string.Empty);
		if (code == "Gate.LongLine")
		{
			Added(new AddedLine("src/UI/A.cs", 7, new string('x', 300)));
		}

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: false);

		// Assert
		GateFailure[] own = [new GateFailure(code, message)];
		outcome.Value!.Failures.Should().BeEquivalentTo(own);
		Folder.ReadGate().Value!.Failures.Should().BeEquivalentTo(own);
		FreshRunExitCodeIn(await GateJsonAsync()).Should().Be(3);
		FreshRunExitCodeIn(await KeptAsync(1, "gate.json")).Should().Be(3);
		(await GateLogAsync()).Should().Be(WorktreeLog);
		(await KeptAsync(1, "gate.log")).Should().Be(WorktreeLog);
	}

	// The calls are the ones the checks answered, by what each ran on, so a row proves it took the path it names.
	[Theory]
	[InlineData("a fresh run that stands in", 0, "list, fresh")]
	[InlineData("a fresh run that leaves no results", 0, "list, fresh, worktree")]
	[InlineData("a nuget.config above since the fresh run", 0, "list, fresh, worktree")]
	[InlineData("a worktree add that fails", 0, "worktree")]
	[InlineData("a list that fails", 0, "list, worktree")]
	[InlineData("a fresh checkout with a file missing", 0, "worktree")]
	[InlineData("a slow test project", 0, "list, worktree")]
	[InlineData("no --merge", 2, "worktree")]
	[InlineData("a worktree add that fails", 2, "worktree")]
	[InlineData("a fresh run that leaves no results", 2, "list, fresh, worktree")]
	public async Task GateJobAsync_NoFreshRunFailed_LeavesItsExitCodeOutOfTheReport(
		string run, int worktreesExitCode, string calls)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		_worktreeRun = () => new CommandResult(worktreesExitCode, WorktreeLog, string.Empty);
		switch (run)
		{
			case "a fresh run that leaves no results":
				_freshRun = _ => new CommandResult(0, FreshLog, string.Empty);
				break;
			case "a nuget.config above since the fresh run":
				AfterTheFreshRun(
					() => File.WriteAllText(Path.Combine(_scratch.Path, "nuget.config"), "<configuration />"));
				break;
			case "a worktree add that fails":
				FreshCheckoutsAreMade(addExitCode: 128);
				break;
			case "a list that fails":
				_list = _ => new CommandResult(1, ListHead + FastProjects, "no restore");
				break;
			case "a fresh checkout with a file missing":
				_checkedOut = fresh => File.Delete(Path.Combine(fresh, TestFile));
				break;
			case "a slow test project":
				_list = _ => new CommandResult(
					0, ListHead + "slow\tdocker\ttests/AppHost.Tests/AppHost.Tests.csproj\n", string.Empty);
				break;
		}

		// Act
		Outcome<GateRun> outcome = await GateRecording(_tested.Path)
			.GateJobAsync(Issue, merge: run != "no --merge", push: false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().Be(worktreesExitCode == 0);
		string.Join(", ", _checkCalls.Select(call =>
			call.StartsWith("--list ", StringComparison.Ordinal) ? "list"
			: call.EndsWith(" " + Worktree, StringComparison.Ordinal) ? "worktree"
			: "fresh")).Should().Be(calls);
		(await GateJsonAsync()).Should().NotContainEquivalentOf("freshRunExitCode");
		(await KeptAsync(1, "gate.json")).Should().NotContainEquivalentOf("freshRunExitCode");
	}

	[Fact]
	public async Task GateJobAsync_AgainAfterAFailedFreshRun_ReusesTheChecksAndLeavesItsExitCodeOut()
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		FreshRunFailsWith(3);
		await MergeGateAsync(_tested.Path, push: false);
		string first = await KeptAsync(1, "gate.json");
		_checkCalls.Clear();

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: false);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Tests = 13, ReusedFrom = (DateTimeOffset?)FixedTime.Noon });
		_checkCalls.Should().BeEmpty();
		(await GateJsonAsync()).Should().NotContainEquivalentOf("freshRunExitCode");
		(await KeptAsync(2, "gate.json")).Should().NotContainEquivalentOf("freshRunExitCode");
		(await KeptAsync(1, "gate.json")).Should().Be(first);
		FreshRunExitCodeIn(first).Should().Be(3);
	}

	[Fact]
	public async Task ReadGate_ReportWithoutAFreshRunExitCode_GivesTheReportWithNone()
	{
		// Arrange
		await WriteAsync(
			Path.Combine(Folder.Path, "gate.json"),
			"""
			{
			  "issue": 42,
			  "head": "c7695bfe075a996eb6059c6d2713d42fcef2bf2e",
			  "passed": true,
			  "at": "2026-07-01T12:00:00+00:00",
			  "failures": [],
			  "humanPaths": [],
			  "protectedChanged": ["global.json"],
			  "flakyTests": [],
			  "uiPaths": [],
			  "held": true,
			  "main": "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6",
			  "merge": true,
			  "intake": null,
			  "checksFrom": "2026-07-01T11:00:00+00:00",
			  "tightening": [],
			  "noPersonReview": true,
			  "addedFiles": ["global.json"]
			}
			""");

		// Act
		Outcome<GateReport> outcome = Folder.ReadGate();

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Head.Should().Be("c7695bfe075a996eb6059c6d2713d42fcef2bf2e");
		outcome.Value.Passed.Should().BeTrue();
		outcome.Value.FreshRunExitCode.Should().BeNull();
	}

	// The checks fail in the fresh checkout, with test totals and an error the run in the job's worktree doesn't give.
	private void FreshRunFailsWith(int exitCode)
	{
		_freshRun = fresh => FreshRun(fresh) with { ExitCode = exitCode, Error = "the fresh run's own error\n" };
	}

	// The number a report's own text has, or null when it has no such property.
	private static int? FreshRunExitCodeIn(string json)
	{
		using JsonDocument report = JsonDocument.Parse(json);
		return report.RootElement.TryGetProperty("freshRunExitCode", out JsonElement exitCode)
			? exitCode.GetInt32()
			: null;
	}

	// A file of the copy the Gate kept of a run.
	private Task<string> KeptAsync(int run, string file)
	{
		return File.ReadAllTextAsync(
			Path.Combine(Folder.GateRunsFolder, $"{run}", file), TestContext.Current.CancellationToken);
	}

	[UnsupportedOSPlatform("windows")]
	private static void Writable(string folder, bool writable)
	{
		UnixFileMode readable = UnixFileMode.UserRead | UnixFileMode.UserExecute;
		File.SetUnixFileMode(folder, writable ? readable | UnixFileMode.UserWrite : readable);
	}

	[Theory]
	[InlineData("over an earlier run's")]
	[InlineData("over a link")]
	[InlineData("no report, and no code changed")]
	[InlineData("no report, and code changed")]
	[InlineData("from a scratch folder behind a link")]
	[InlineData("a report that names a DTD")]
	public async Task GateJobAsync_FreshRunStandsIn_PutsItsResultsInTheJobsWorktree(string how)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		string results = Path.Combine(Worktree, "TestResults");
		bool reports = how is not ("no report, and no code changed" or "no report, and code changed");
		EarlierResults(results, reports ? 0 : 1);
		using TempDirectory outside = new();
		string linked = Path.Combine(outside.Path, "linked");
		switch (how)
		{
			case "over a link":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a link only for some users.");
				await WriteAsync(Path.Combine(linked, "kept.txt"), "kept");
				Directory.Delete(results, recursive: true);
				Directory.CreateSymbolicLink(results, linked);
				break;
			case "no report, and no code changed":
				Diff("M\0docs/notes.md\0");
				break;
			case "from a scratch folder behind a link":
				// The checks run at the folder's physical path, so the report names that one.
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a link only for some users.");
				_freshIn = Path.Combine(outside.Path, "scratch");
				Directory.CreateSymbolicLink(_freshIn, _scratch.Path);
				break;
		}

		_freshRun = fresh =>
		{
			CommandResult run = FreshResults(fresh, how == "from a scratch folder behind a link"
				? fresh.Replace(_freshIn!, _scratch.Path, StringComparison.Ordinal)
				: fresh, reports);
			if (how == "a report that names a DTD")
			{
				NameDtd(fresh);
			}

			return run;
		};

		// Act
		Outcome<GateRun> first = await MergeGateAsync(_tested.Path, push: false);
		int calls = _checkCalls.Count;
		Outcome<GateRun> second = await MergeGateAsync(_tested.Path, push: false);

		// Assert
		bool passes = how != "no report, and code changed";
		first.Value!.Failures.Select(failure => failure.Code)
			.Should().Equal(passes ? Array.Empty<string>() : ["Gate.NoCoverage"]);
		_checkCalls.Should().NotContain($"--merge --in {Worktree}");
		(await ReadRecordAsync()).Should().Be(passes ? $"{Tree} 12\n" : EarlierRecord);
		string[] files = reports
			? [".started", "attachments/checks-files", "checks-files.txt", "coverage/Cobertura.xml", "flaky.tsv",
				"summary.md"]
			: [".started", "attachments/checks-files", "checks-files.txt", "flaky.tsv", "summary.md"];
		FilesIn(results).Should().Equal(files);
		new DirectoryInfo(results).LinkTarget.Should().BeNull();
		Folder.ReadGate().Value!.FlakyTests.Should().Equal("UI.Tests.Unit: UI.Tests.Unit.PageTests.Loads");
		(await File.ReadAllTextAsync(Folder.GateSummaryPath, TestContext.Current.CancellationToken))
			.Should().Be("## The fresh run\n");
		if (reports)
		{
			XDocument.Load(CoveragePath).Descendants("class").Select(file => (string?)file.Attribute("filename"))
				.Should().Equal([$"{Worktree}/src/UI/Program.cs"], "the fresh checkout its paths named is gone");
		}

		if (passes)
		{
			second.Value.Should().BeEquivalentTo(
				new { Passed = true, Tests = 12, ReusedFrom = (DateTimeOffset?)FixedTime.Noon });
			_checkCalls.Should().HaveCount(calls, "the second run reuses the first one's checks");
		}

		if (how == "over a link")
		{
			FilesIn(linked).Should().Equal("kept.txt");
			(await File.ReadAllTextAsync(Path.Combine(linked, "kept.txt"), TestContext.Current.CancellationToken))
				.Should().Be("kept");
		}
	}

	// The job's own tests write in the fresh checkout: a copy that followed a link would bring over a file from anywhere,
	// so one there is a copy that fails, and one that opened a named pipe would wait for ever. A report that can't be
	// read can't be put in place either: the run in the job's worktree then clears the results and writes its own.
	[Theory]
	[InlineData("a link to a file", 13)]
	[InlineData("a link to a folder", 13)]
	[InlineData("a link to a folder in the results' own place", 13)]
	[InlineData("a named pipe", 12)]
	[InlineData("a report of 0 bytes", 13)]
	[InlineData("a report cut off in its first element", 13)]
	public async Task GateJobAsync_FreshResultsHoldWhatCantBeCopied_BringsNoneOfItOver(string what, int tests)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no named pipes in a folder.");
		await RecordableRunAsync(ListHead + FastProjects);
		bool report = what is "a report of 0 bytes" or "a report cut off in its first element";
		if (report)
		{
			_worktreeRun = WorktreeResults;
		}
		else
		{
			Diff("M\0docs/notes.md\0");
		}

		await WriteAsync(Path.Combine(_pushes.Path, "secret.txt"), "secret");
		string pipe = Path.Combine(_scratch.Path, "pipe");
		await PipeAsync(pipe);
		_freshRun = fresh =>
		{
			CommandResult run = FreshRun(fresh);
			string planted = Path.Combine(fresh, "TestResults", "planted");
			switch (what)
			{
				case "a link to a file":
					File.CreateSymbolicLink(planted, Path.Combine(_pushes.Path, "secret.txt"));
					break;
				case "a link to a folder":
					Directory.CreateSymbolicLink(planted, _pushes.Path);
					break;
				case "a link to a folder in the results' own place":
					string results = Path.Combine(fresh, "TestResults");
					Directory.Delete(results, recursive: true);
					Directory.CreateSymbolicLink(results, _pushes.Path);
					break;
				case "a report of 0 bytes":
				case "a report cut off in its first element":
					File.WriteAllText(
						Path.Combine(fresh, "TestResults", "coverage", "Cobertura.xml"),
						what == "a report of 0 bytes" ? string.Empty : "<coverage");
					break;
				default:
					File.Move(pipe, planted);
					break;
			}

			return run;
		};

		// Act
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(() => MergeGateAsync(_tested.Path, push: report));

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = report, Held = false, ErrorCode = (string?)null, Tests = tests });
		(await ReadRecordAsync()).Should().Be(tests == 12 ? $"{Tree} 12\n" : EarlierRecord);
		File.Exists(Path.Combine(Worktree, "TestResults", "planted", "secret.txt")).Should().BeFalse();
		File.Exists(Path.Combine(Worktree, "TestResults", "secret.txt")).Should().BeFalse();
		FileInfo copied = new(Path.Combine(Worktree, "TestResults", "planted"));
		(copied.Exists ? copied.Length : 0).Should().Be(0, "no byte of what a link leads to is brought over");
		if (report)
		{
			FilesIn(Path.Combine(Worktree, "TestResults")).Should().Equal("coverage/Cobertura.xml", "own.txt");
		}

		if (tests == 13)
		{
			(await GateLogAsync()).Should().Be(WorktreeLog);
			string fresh = AddedWorktrees().Should().ContainSingle().Subject;
			_checkCalls.Should().Equal(
				$"--list --in {fresh}", $"--merge --in {fresh}", $"--merge --in {Worktree}");
		}
	}

	// A job's commands can't write the scratch folder the Gate's copy is made in. Should a name stand there all the same,
	// the copy ends at it, whatever it is, and the job's worktree is judged by a run of its own.
	[Theory]
	[InlineData("a link to a file", "flaky.tsv")]
	[InlineData("a link to a name that isn't there", "flaky.tsv")]
	[InlineData("a link to a file", ".started")]
	[InlineData("a link to a name that isn't there", ".started")]
	[InlineData("a link to a named pipe", ".started")]
	[InlineData("a plain file", "summary.md")]
	[InlineData("a plain file", ".started")]
	[InlineData("a link to a file", "coverage/Cobertura.xml")]
	[InlineData("a link to a folder", "coverage")]
	[InlineData("a real folder", "coverage")]
	[InlineData("swapped for a link to a folder", "")]
	[InlineData("swapped for a link to a folder", "coverage")]
	[InlineData("swapped for a link to a folder", "attachments/deep")]
	public async Task GateJobAsync_NamePlantedInTheResultsCopy_OpensNothingAndJudgesTheJobsWorktree(
		string what, string where)
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		string[] before = Everything(outside.Path);
		using TempDirectory aside = new();
		bool swapped = what == "swapped for a link to a folder";
		string? copy = null;
		string? planted = null;
		_atResultsStep = (step, path) =>
		{
			if (step != Gate.ResultsStep.FolderMade)
			{
				return;
			}

			copy ??= path;
			string name = Path.Combine(copy, where);
			if (planted is not null || path != (swapped ? name : Path.GetDirectoryName(name)))
			{
				return;
			}

			if (swapped)
			{
				Directory.Move(path, Path.Combine(aside.Path, "moved"));
				name = path;
			}

			Plant(what, name, outside.Path);
			planted = name;
		};

		// Act
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(() => MergeGateAsync(_tested.Path, push: true));

		// Assert
		planted.Should().NotBeNull("the row is about what stands there");
		Everything(outside.Path).Should().Equal(before);
		await JudgedInTheWorktreeAsync(outcome);
	}

	[Theory]
	[InlineData("a link to a folder")]
	[InlineData("a link to a name that isn't there")]
	[InlineData("a plain file")]
	[InlineData("a real folder")]
	[InlineData("an empty folder")]
	public async Task GateJobAsync_NamePlantedWhereTheResultsGo_EntersNothingAndJudgesTheJobsWorktree(string what)
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		string[] before = Everything(outside.Path);
		string results = Path.Combine(Worktree, "TestResults");
		string[]? cleared = null;
		string[]? planted = null;
		string[]? atTheRun = null;
		_atResultsStep = (step, path) =>
		{
			if (step == Gate.ResultsStep.BeforeMove)
			{
				cleared = Standing(path);
				Plant(what, results, outside.Path);
				planted = Standing(results);
			}
		};
		_worktreeRun = () =>
		{
			atTheRun = Standing(results);
			return WorktreeResults();
		};

		// Act
		Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: true);

		// Assert
		cleared.Should().BeEmpty("the earlier results are gone right before the move into their place");
		planted.Should().NotBeNullOrEmpty();
		atTheRun.Should().Equal(planted);
		Everything(outside.Path).Should().Equal(before);
		await JudgedInTheWorktreeAsync(outcome);
	}

	[Theory]
	[InlineData("a report of 0 bytes")]
	[InlineData("a report cut off in its first element")]
	[InlineData("a link to a report")]
	[InlineData("a link to a folder with a report")]
	[InlineData("a named pipe")]
	[InlineData("a report its user may not read")]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_FreshReportCantBeRead_MakesNothingInTheJobsWorktree(string what)
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		Assert.SkipWhen(
			what == "a report its user may not read" && Environment.IsPrivilegedProcess, "Root reads any file.");
		string pipe = Path.Combine(_scratch.Path, "pipe");
		await PipeAsync(pipe);
		string linked = Path.Combine(outside.Path, "Cobertura.xml");
		string[]? before = null;
		_freshRun = fresh =>
		{
			CommandResult run = FreshResults(fresh, fresh, reports: true);
			File.WriteAllText(linked, Report(fresh, 1, 1, 1, 1, 0));
			string coverage = Path.Combine(fresh, "TestResults", "coverage");
			string report = Path.Combine(coverage, "Cobertura.xml");
			switch (what)
			{
				case "a report of 0 bytes":
					File.WriteAllText(report, string.Empty);
					break;
				case "a report cut off in its first element":
					File.WriteAllText(report, "<coverage");
					break;
				case "a link to a report":
					File.Delete(report);
					File.CreateSymbolicLink(report, linked);
					break;
				case "a link to a folder with a report":
					Directory.Delete(coverage, recursive: true);
					Directory.CreateSymbolicLink(coverage, outside.Path);
					break;
				case "a named pipe":
					File.Move(pipe, report, overwrite: true);
					break;
				default:
					File.SetUnixFileMode(report, UnixFileMode.None);
					break;
			}

			before = [.. Everything(outside.Path), .. EntriesByTheWorktree(), .. EntriesInTheScratchFolder()];
			return run;
		};
		List<string> made = [];
		_atResultsStep = (_, path) => made.Add(path);
		string[]? atTheRun = null;
		_worktreeRun = () =>
		{
			atTheRun = [.. Everything(outside.Path), .. EntriesByTheWorktree(), .. EntriesInTheScratchFolder()];
			return WorktreeResults();
		};

		// Act
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(() => MergeGateAsync(_tested.Path, push: true));

		// Assert
		made.Should().BeEmpty("the report is read before the copy starts");
		atTheRun.Should().Equal(before);
		await JudgedInTheWorktreeAsync(outcome);
	}

	[Theory]
	[InlineData("moved into place", 12)]
	[InlineData("a copy that failed at a planted file", 13)]
	[InlineData("a new folder swapped for a link", 13)]
	[InlineData("a move that failed", 13)]
	[InlineData("earlier results that can't be removed", 13)]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_ResultsCopied_LeavesNoNewFolderAndNeverReusesItsName(string how, int tests)
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		bool locks = how == "earlier results that can't be removed";
		Assert.SkipWhen(
			locks && Environment.IsPrivilegedProcess, "Root changes a folder without write permission too.");
		string locked = Path.Combine(Worktree, "TestResults", "locked");
		if (locks)
		{
			LockWhileTheResultsAreBrought(locked);
		}

		string[] before = Everything(outside.Path);
		using TempDirectory aside = new();
		string[] beside = EntriesByTheWorktree();
		beside.Should().Contain(Path.Combine(Worktree, "TestResults"));
		string[] scratch = EntriesInTheScratchFolder();
		List<string> copies = [];
		List<string> files = [];
		int moves = 0;
		bool made = false;
		_atResultsStep = (step, path) =>
		{
			if (step == Gate.ResultsStep.FileWritten)
			{
				files.Add(Path.GetRelativePath(copies[^1], path));
			}

			if (step == Gate.ResultsStep.BeforeMove)
			{
				moves++;
				if (how == "a move that failed")
				{
					Plant("a real folder", path, outside.Path);
				}
			}

			if (step != Gate.ResultsStep.FolderMade || made)
			{
				return;
			}

			made = true;
			copies.Add(path);
			switch (how)
			{
				case "a copy that failed at a planted file":
					Plant("a plain file", Path.Combine(path, "summary.md"), outside.Path);
					break;
				case "a new folder swapped for a link":
					Directory.Move(path, Path.Combine(aside.Path, $"moved{copies.Count}"));
					Plant("a link to a folder", path, outside.Path);
					break;
			}
		};

		try
		{
			// Act
			Outcome<GateRun> first = await MergeGateAsync(_tested.Path, push: true);
			string[] afterFirst = EntriesByTheWorktree();
			string[] scratchAfterFirst = EntriesInTheScratchFolder();
			File.Delete(Path.Combine(Folder.Path, "gate.json"));
			made = false;
			Outcome<GateRun> second = await MergeGateAsync(_tested.Path, push: true);

			// Assert
			foreach (Outcome<GateRun> outcome in new[] { first, second })
			{
				outcome.Value.Should().BeEquivalentTo(
					new { Passed = true, Pushed = true, ErrorCode = (string?)null, Tests = tests }, outcome.Message);
			}

			copies.Should().HaveCount(2).And.OnlyHaveUniqueItems().And.AllSatisfy(
				copy => copy.Should().MatchRegex("[^0-9a-f][0-9a-f]{32}$"));
			copies[0][^32..].Should().NotBe(copies[1][^32..]);
			afterFirst.Should().Equal(beside);
			EntriesByTheWorktree().Should().Equal(beside);
			scratchAfterFirst.Should().Equal(scratch);
			EntriesInTheScratchFolder().Should().Equal(scratch);
			Everything(outside.Path).Should().Equal(before);
			if (locks)
			{
				files.Order(StringComparer.Ordinal).Should().Equal(
					s_copiedFiles.Concat(s_copiedFiles).Order(StringComparer.Ordinal), "each run's copy was whole");
				moves.Should().Be(0, "the earlier results still stand where it would go");
			}
		}
		finally
		{
			if (Directory.Exists(locked))
			{
				Writable(locked, true);
			}
		}
	}

	[Fact]
	public async Task GateJobAsync_CopiedReportSwappedForALink_WritesNothingThroughIt()
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		// A report too, so a save of what the link leads to would change it.
		await WriteAsync(Path.Combine(outside.Path, "victim.txt"), Report(Worktree, 1, 1, 1, 1, 0));
		string[] before = Everything(outside.Path);
		string? report = null;
		_atResultsStep = (step, path) =>
		{
			if (step == Gate.ResultsStep.FileWritten && Path.GetFileName(path) == "Cobertura.xml")
			{
				report = File.ReadAllText(path);
				File.Delete(path);
				Plant("a link to a file", path, outside.Path);
			}
		};

		// Act
		await MergeGateAsync(_tested.Path, push: true);

		// Assert
		XDocument.Parse(report!.TrimStart('\uFEFF')).Descendants("class").Attributes("filename")
			.Select(file => file.Value).Should().Equal($"{Worktree}/src/UI/Program.cs");
		report.Should().NotContain(AddedWorktrees().Should().ContainSingle().Subject);
		Everything(outside.Path).Should().Equal(before);
	}

	// The copy is made where a job's commands can't write, so there's no folder of it they could swap for a link: until
	// the one move, the worktree and the folder it's in stay as the fresh run left them.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_ResultsCopied_MakesTheWholeCopyInTheScratchFolder()
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		string results = Path.Combine(Worktree, "TestResults");
		string beside = Path.GetDirectoryName(Worktree)!;
		string[] scratch = EntriesInTheScratchFolder();
		string[] before = [];
		AfterTheFreshRun(() => before = StateByTheWorktree());
		List<(Gate.ResultsStep Step, string Path, bool Stands)> steps = [];
		List<string[]> states = [];
		FileStream? held = null;
		_atResultsStep = (step, path) =>
		{
			steps.Add((step, path, step == Gate.ResultsStep.FolderMade ? Directory.Exists(path) : File.Exists(path)));
			states.Add(StateByTheWorktree());
			if (step == Gate.ResultsStep.BeforeMove)
			{
				// Only a move brings over this very file, and none can stop beside the worktree on its way.
				held = new FileStream(
					Path.Combine(steps[0].Path, "checks-files.txt"), FileMode.Append, FileAccess.Write,
					FileShare.ReadWrite | FileShare.Delete);
				Writable(beside, false);
			}
		};

		try
		{
			// Act
			Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: true);

			// Assert
			string copy = steps[0].Path;
			Path.GetDirectoryName(copy).Should().Be(_scratch.Path);
			Path.GetFileName(copy).Should().MatchRegex("^workshop-results-[0-9a-f]{32}$");
			Made(Gate.ResultsStep.FolderMade).Should().Equal(".", "attachments", "attachments/deep", "coverage");
			Made(Gate.ResultsStep.FileWritten).Should().Equal(s_copiedFiles);
			steps.SkipLast(1).Should().OnlyContain(step => step.Stands);
			steps[^1].Should().Be((Gate.ResultsStep.BeforeMove, results, false));
			states.SkipLast(1).Should().AllSatisfy(state => state.Should().Equal(before));
			states[^1].Should().Equal(WithoutResults(before));
			outcome.Value.Should().BeEquivalentTo(
				new { Passed = true, Pushed = true, ErrorCode = (string?)null, Tests = 12 }, outcome.Message);
			_checkCalls.Should().NotContain($"--merge --in {Worktree}");
			FilesIn(results).Should().Equal(s_copiedFiles);
			EntriesInTheScratchFolder().Should().Equal(scratch);
			await held!.WriteAsync(", moved"u8.ToArray(), TestContext.Current.CancellationToken);
			await held.FlushAsync(TestContext.Current.CancellationToken);
			(await File.ReadAllTextAsync(
				Path.Combine(results, "checks-files.txt"), TestContext.Current.CancellationToken))
				.Should().Be("the tests' own, moved");

			string[] Made(Gate.ResultsStep made)
			{
				return [.. steps.Where(step => step.Step == made).Select(step => Path.GetRelativePath(copy, step.Path))
					.Order(StringComparer.Ordinal)];
			}
		}
		finally
		{
			Writable(beside, true);
			if (held is not null)
			{
				await held.DisposeAsync();
			}
		}
	}

	[Theory]
	[InlineData("a scratch folder its user may no longer write")]
	[InlineData("a scratch folder on another file system")]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_ResultsCopyCantBeMadeOrMoved_JudgesTheJobsWorktreeAndLeavesNoCopy(string why)
	{
		// Arrange
		using TempDirectory outside = await RunInBothPlacesAsync();
		bool moves = why == "a scratch folder on another file system";
		Assert.SkipWhen(
			!moves && Environment.IsPrivilegedProcess, "Root changes a folder without write permission too.");
		string? shared = moves ? InSharedMemory() : null;
		_freshIn = shared;
		string[] scratch = EntriesInTheScratchFolder();
		string[] before = [];
		AfterTheFreshRun(() =>
		{
			before = StateByTheWorktree();
			if (!moves)
			{
				Writable(_scratch.Path, false);
			}
		});
		List<(Gate.ResultsStep Step, string Path)> steps = [];
		_atResultsStep = (step, path) => steps.Add((step, path));
		string[]? atTheRun = null;
		string[]? scratchAtTheRun = null;
		_worktreeRun = () =>
		{
			atTheRun = StateByTheWorktree();
			scratchAtTheRun = EntriesInTheScratchFolder();
			return WorktreeResults();
		};

		try
		{
			// Act
			Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: true);

			// Assert
			if (moves)
			{
				Path.GetDirectoryName(steps[0].Path).Should().Be(shared);
				steps.Where(step => step.Step == Gate.ResultsStep.FileWritten)
					.Select(step => Path.GetRelativePath(steps[0].Path, step.Path)).Order(StringComparer.Ordinal)
					.Should().Equal(s_copiedFiles);
				steps[^1].Should().Be((Gate.ResultsStep.BeforeMove, Path.Combine(Worktree, "TestResults")));
			}
			else
			{
				steps.Should().BeEmpty("no folder is made anywhere else");
			}

			atTheRun.Should().Equal(moves ? WithoutResults(before) : before);
			scratchAtTheRun.Should().Equal(scratch);
			await JudgedInTheWorktreeAsync(outcome);
		}
		finally
		{
			Writable(_scratch.Path, true);
			if (shared is not null)
			{
				Directory.Delete(shared, recursive: true);
			}
		}
	}

	// The files of a recording run's fresh results that are brought over, below the results' folder.
	private static readonly string[] s_copiedFiles =
	[
		".started", "attachments/checks-files", "attachments/deep/file", "checks-files.txt", "coverage/Cobertura.xml",
		"flaky.tsv", "summary.md",
	];

	// A recording run whose fresh results hold a folder two levels down too, with results of an earlier run in the
	// worktree and a run there that writes its own. Outside them is a folder with a file, a folder and a named pipe.
	private async Task<TempDirectory> RunInBothPlacesAsync()
	{
		await RecordableRunAsync(ListHead + FastProjects);
		EarlierResults(Path.Combine(Worktree, "TestResults"), 0);
		_freshRun = fresh =>
		{
			CommandResult run = FreshResults(fresh, fresh, reports: true);
			string deep = Path.Combine(fresh, "TestResults", "attachments", "deep");
			File.WriteAllText(Path.Combine(Directory.CreateDirectory(deep).FullName, "file"), "deep");
			return run;
		};
		_worktreeRun = WorktreeResults;
		TempDirectory outside = new();
		await WriteAsync(Path.Combine(outside.Path, "victim.txt"), "kept");
		await WriteAsync(Path.Combine(outside.Path, "folder", "kept.txt"), "kept");
		await PipeAsync(Path.Combine(outside.Path, "pipe"));
		return outside;
	}

	// Puts something at a name the Gate is about to make.
	private static void Plant(string what, string name, string outside)
	{
		switch (what)
		{
			case "a link to a file":
				File.CreateSymbolicLink(name, Path.Combine(outside, "victim.txt"));
				break;
			case "a link to a name that isn't there":
				File.CreateSymbolicLink(name, Path.Combine(outside, "missing"));
				break;
			case "a link to a named pipe":
				File.CreateSymbolicLink(name, Path.Combine(outside, "pipe"));
				break;
			case "a link to a folder":
			case "swapped for a link to a folder":
				Directory.CreateSymbolicLink(name, Path.Combine(outside, "folder"));
				break;
			case "a plain file":
				File.WriteAllText(name, "planted");
				break;
			case "a real folder":
				Directory.CreateDirectory(name);
				File.WriteAllText(Path.Combine(name, "own.txt"), "planted");
				break;
			case "an empty folder":
				Directory.CreateDirectory(name);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(what), what, "No such row.");
		}
	}

	// What stands at a name, with where a link leads and everything in a real folder; empty when nothing does.
	private static string[] Standing(string name)
	{
		FileInfo entry = new(name);
		if (entry.LinkTarget is string target)
		{
			return [$"a link to {target}"];
		}

		return Directory.Exists(name) ? ["a folder", .. Everything(name)]
			: entry.Exists ? [$"a file: {File.ReadAllText(name)}"]
			: [];
	}

	// Each entry in a folder and below it: its path, and a file's size, time and text. A pipe says it's empty, so it
	// isn't read.
	private static string[] Everything(string folder)
	{
		return [.. new DirectoryInfo(folder)
			.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
			.Select(entry => entry is FileInfo { LinkTarget: null } file
				? $"{file.FullName} {file.Length} {file.LastWriteTimeUtc:O} "
					+ (file.Length > 0 ? File.ReadAllText(file.FullName) : string.Empty)
				: entry.FullName)
			.Order(StringComparer.Ordinal)];
	}

	// The entries of the job's worktree and of the folder it's in.
	private string[] EntriesByTheWorktree()
	{
		return [.. new[] { Path.GetDirectoryName(Worktree)!, Worktree }
			.SelectMany(Directory.EnumerateFileSystemEntries).Order(StringComparer.Ordinal)];
	}

	// The entries of the scratch folder but for the fresh checkout's own folder, which is there until its run was judged.
	private string[] EntriesInTheScratchFolder()
	{
		return [.. Directory.EnumerateFileSystemEntries(_freshIn ?? _scratch.Path)
			.Where(entry => !Path.GetFileName(entry).StartsWith("workshop-merge-tests-", StringComparison.Ordinal))
			.Order(StringComparer.Ordinal)];
	}

	// The entries of the folder the job's worktree is in, and all the worktree holds.
	private string[] StateByTheWorktree()
	{
		return [
			.. Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(Worktree)!).Order(StringComparer.Ordinal),
			.. Everything(Worktree)];
	}

	// The same without the worktree's results.
	private string[] WithoutResults(string[] state)
	{
		string results = Path.Combine(Worktree, "TestResults");
		return [.. state.Where(entry =>
			entry != results && !entry.StartsWith(results + "/", StringComparison.Ordinal))];
	}

	// Does this once the fresh run has ended, before the Gate brings its results over.
	private void AfterTheFreshRun(Action then)
	{
		Func<string, CommandResult> run = _freshRun;
		_freshRun = fresh =>
		{
			CommandResult ended = run(fresh);
			then();
			return ended;
		};
	}

	// Has a folder with a file in it, which its user may not write, stand among the earlier results from the end of the
	// fresh run until the checks start in the job's worktree.
	[UnsupportedOSPlatform("windows")]
	private void LockWhileTheResultsAreBrought(string folder)
	{
		AfterTheFreshRun(() =>
		{
			Directory.CreateDirectory(folder);
			File.WriteAllText(Path.Combine(folder, "kept.txt"), "kept");
			Writable(folder, false);
		});
		Func<CommandResult> run = _worktreeRun;
		_worktreeRun = () =>
		{
			Writable(folder, true);
			return run();
		};
	}

	// The fresh run gave nothing to judge: the job passes on the run in its worktree, and nothing is recorded.
	private async Task JudgedInTheWorktreeAsync(Outcome<GateRun> outcome)
	{
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, Held = false, ErrorCode = (string?)null, Tests = 13 }, outcome.Message);
		(await GateLogAsync()).Should().Be(WorktreeLog);
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
		string fresh = AddedWorktrees().Should().ContainSingle().Subject;
		_checkCalls.Should().Equal($"--list --in {fresh}", $"--merge --in {fresh}", $"--merge --in {Worktree}");
		FilesIn(Path.Combine(Worktree, "TestResults")).Should().Equal("coverage/Cobertura.xml", "own.txt");
	}

	// A passing run in the job's worktree that clears the results there and leaves its own, as checks.sh does: its
	// report has the changed file at 80%, the lowest that passes.
	private CommandResult WorktreeResults()
	{
		string results = Path.Combine(Worktree, "TestResults");
		if (Directory.Exists(results))
		{
			Directory.Delete(results, recursive: true);
		}
		else
		{
			File.Delete(results);
		}

		WriteReport(Worktree, Worktree, 1, 1, 1, 1, 0);
		File.WriteAllText(Path.Combine(results, "own.txt"), "own");
		return new CommandResult(0, WorktreeLog, string.Empty);
	}

	// Whatever git says about the fresh checkout, its files are what counts: its config and its objects are a job's
	// commands' to write. Each row differs from a run that records in one thing.
	[Theory]
	[InlineData("one byte of a file changed", "pushed")]
	[InlineData("a file missing", "pushed")]
	[InlineData("a file missing", "no push asked for")]
	[InlineData("a file missing", "held for a person")]
	[InlineData("a missing file the checks would write back", "pushed")]
	[InlineData("an extra test file", "pushed")]
	[InlineData("an extra file in an obj folder", "pushed")]
	[InlineData("an extra file named .git in a subfolder", "pushed")]
	[InlineData("a file made executable", "pushed")]
	[InlineData("the script no longer executable", "pushed")]
	[InlineData("a link to the right bytes", "pushed")]
	[InlineData("a file moved to another folder", "pushed")]
	[InlineData("a name in another letter case", "pushed")]
	[InlineData("a file with CRLF for LF", "pushed")]
	[InlineData("a named pipe in a file's place", "pushed")]
	[InlineData("a file without read permission", "pushed")]
	[InlineData("a judged tree that differs in its last digit", "pushed")]
	public async Task GateJobAsync_FreshCheckoutIsntTheJudgedTree_JudgesTheJobsWorktreeAndRecordsNothing(
		string what, string push)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		await HeldWhenAskedAsync(push);
		GitSaysTheFreshCheckoutIsUntouched();
		string pipe = Path.Combine(_pushes.Path, "pipe");
		switch (what)
		{
			case "a judged tree that differs in its last digit":
				TreeRead(new CommandResult(0, Tree[..^1] + "5\n", string.Empty));
				break;
			case "a named pipe in a file's place":
				await PipeAsync(pipe);
				break;
			case "a file without read permission":
				Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root reads a file without the permission too.");
				break;
			case "a name in another letter case":
				Assert.SkipWhen(
					Directory.Exists(_scratch.Path.ToUpperInvariant()), "The file system ignores letter case.");
				break;
			case "a missing file the checks would write back":
				_list = fresh =>
				{
					WriteBack(fresh);
					return new CommandResult(0, ListHead + FastProjects, string.Empty);
				};
				_freshRun = fresh =>
				{
					WriteBack(fresh);
					return FreshRun(fresh);
				};
				break;
		}

		_checkedOut = fresh => ChangeCheckout(what, fresh, pipe);

		// Act
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(
			() => MergeGateAsync(_tested.Path, push: push != "no push asked for"));

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Passed = true,
			Pushed = push == "pushed",
			Held = push == "held for a person",
			ErrorCode = (string?)null,
			Tests = 13,
		});
		(await GateLogAsync()).Should().Be(WorktreeLog);
		(await ReadRecordAsync()).Should().Be(EarlierRecord);
		AddedWorktrees().Should().ContainSingle();
		_checkCalls.Should().Equal($"--merge --in {Worktree}");
	}

	private static void WriteBack(string fresh)
	{
		File.WriteAllText(Path.Combine(fresh, TestFile), JudgedFiles.Single(file => file.Path == TestFile).Content);
	}

	// Makes the one difference that row is about in the files git's worktree add wrote.
	private void ChangeCheckout(string what, string fresh, string pipe)
	{
		string tests = Path.Combine(fresh, "tests", "A.Tests");
		string test = Path.Combine(fresh, TestFile);
		string content = File.ReadAllText(test);
		switch (what)
		{
			case "one byte of a file changed":
				File.WriteAllText(test, content.Replace("ATests", "BTests", StringComparison.Ordinal));
				break;
			case "a file missing":
			case "a missing file the checks would write back":
				File.Delete(test);
				break;
			case "an extra test file":
				File.WriteAllText(Path.Combine(tests, "BTests.cs"), "class BTests;\n");
				break;
			case "an extra file in an obj folder":
				Directory.CreateDirectory(Path.Combine(tests, "obj"));
				File.WriteAllText(Path.Combine(tests, "obj", "A.Tests.csproj.extra.props"), "<Project />\n");
				break;
			case "an extra file named .git in a subfolder":
				File.WriteAllText(Path.Combine(tests, ".git"), "gitdir: /elsewhere\n");
				break;
			case "a file made executable":
				SetExecutable(test, true);
				break;
			case "the script no longer executable":
				SetExecutable(Path.Combine(fresh, ScriptFile), false);
				break;
			case "a link to the right bytes":
				string target = Path.Combine(_pushes.Path, "ATests.cs");
				File.Move(test, target);
				File.CreateSymbolicLink(test, target);
				break;
			case "a file moved to another folder":
				File.Move(test, Path.Combine(fresh, "tests", "ATests.cs"));
				break;
			case "a name in another letter case":
				File.Move(test, Path.Combine(tests, "atests.cs"));
				break;
			case "a file with CRLF for LF":
				File.WriteAllText(test, content.Replace("\n", "\r\n", StringComparison.Ordinal));
				break;
			case "a named pipe in a file's place":
				File.Delete(test);
				File.Move(pipe, test);
				break;
			case "a file without read permission":
				if (!OperatingSystem.IsWindows())
				{
					File.SetUnixFileMode(test, UnixFileMode.None);
				}

				break;
			case "a judged tree that differs in its last digit":
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(what), what, "No such row.");
		}
	}

	private static void SetExecutable(string file, bool executable)
	{
		if (!OperatingSystem.IsWindows())
		{
			UnixFileMode mode = File.GetUnixFileMode(file);
			File.SetUnixFileMode(
				file, executable ? mode | UnixFileMode.UserExecute : mode & ~UnixFileMode.UserExecute);
		}
	}

	// What git answers every command run in the fresh checkout: a clean status, no difference, and the judged tree.
	private void GitSaysTheFreshCheckoutIsUntouched()
	{
		static CommandResult Answer(IReadOnlyList<string> args)
		{
			bool asksTheTree = CommandOf(args) is "rev-parse" or "write-tree";
			return new CommandResult(0, asksTheTree ? Tree + "\n" : string.Empty, string.Empty);
		}

		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => RunsInAFreshCheckout(args)), Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>()));
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => RunsInAFreshCheckout(args)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>()));
	}

	private bool RunsInAFreshCheckout(IReadOnlyList<string> args)
	{
		const string GitDir = "--git-dir=";
		return (args[0] == "-C" && IsFresh(args[1]))
			|| args.Any(arg => arg.StartsWith(GitDir, StringComparison.Ordinal)
				&& IsFresh(Path.GetDirectoryName(arg[GitDir.Length..]) ?? string.Empty));
	}

	// With real git, which checks out what the main checkout's .git says, and a job's commands can write that.
	[Theory]
	[InlineData("nothing")]
	[InlineData("sparse patterns that leave out a test file")]
	[InlineData("attributes that give a file CRLF line endings")]
	[InlineData("a loose object with other contents")]
	public async Task GateJobAsync_FilesChangedThroughTheCheckoutsGit_RecordsNothing(string planted)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no executable file and makes few links.");
		using TempDirectory folder = new();
		RealJob real = await RealJobAsync(folder.Path);
		string judged = await CommitJudgedFilesAsync(real);
		string tree = (await RealGit(real.Git, real.Job.Worktree, "rev-parse", judged + "^{tree}")).Trim();
		await WriteAsync(Path.Combine(real.Root, ChecksPath), GitHubsChecks);
		await RecordAsync(EarlierRecord);
		await PlantAsync(real, planted);

		string plain = Path.Combine(folder.Path, "plain");
		await RealGit(real.Git, real.Root, "worktree", "add", "--detach", plain, judged);
		string? checkedOut = File.Exists(Path.Combine(plain, TestFile))
			? await File.ReadAllTextAsync(Path.Combine(plain, TestFile), TestContext.Current.CancellationToken)
			: null;
		checkedOut.Should().Be(
			planted switch
			{
				"nothing" => RealTest,
				"sparse patterns that leave out a test file" => null,
				"attributes that give a file CRLF line endings" => RealTest.Replace("\n", "\r\n", StringComparison.Ordinal),
				_ => OtherTest,
			},
			"a plain git worktree add shows what the plant does");

		_branches.ReadAsync(real.Job.Worktree, real.Main, Arg.Any<CancellationToken>()).Returns(
			Outcome<BranchChanges>.Ok(new BranchChanges(
				judged, real.Main, Clean: true, GitDiff.ParseNameStatus("A\0docs/notes.md\0"), [], [])));
		List<string> calls = [];
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
		{
			IReadOnlyList<string> args = call.Arg<IReadOnlyList<string>>();
			calls.Add(string.Join(' ', args));
			if (args[^1] == real.Job.Worktree)
			{
				return new CommandResult(0, WorktreeLog, string.Empty);
			}

			return args[0] == "--list" ? ListedAfterItsRestore(args[^1], _list) : FreshRun(args[^1]);
		});
		Gate sut = new(
			real.Git, _branches, _checks, ["factory/**"], [], real.Folders, new FixedTime(FixedTime.Noon),
			FixedOrigin.At(real.Main, new Dictionary<string, string> { [ChecksPath] = GitHubsChecksId }),
			scratchFolder: _scratch.Path, testedTreeFolder: _tested.Path);

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			Issue, merge: true, push: false, TestContext.Current.CancellationToken);

		// Assert
		bool records = planted == "nothing";
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, ErrorCode = (string?)null, Tests = records ? 12 : 13 });
		(await ReadRecordAsync()).Should().Be(records ? $"{tree} 12\n" : EarlierRecord);
		calls.Should().HaveCount(records ? 2 : 1);
	}

	// A test file of a real judged commit, and one of the same length a job's commands could plant.
	private const string RealTest = "public sealed class ATests\n{\n}\n";
	private const string OtherTest = "public sealed class BTests\n{\n}\n";

	// Adds a commit to a real job's worktree with nested folders, an executable file, a link and GitHub's checks.sh.
	private static async Task<string> CommitJudgedFilesAsync(RealJob real)
	{
		string worktree = real.Job.Worktree;
		await WriteAsync(Path.Combine(worktree, ProjectFile), "<Project />\n");
		await WriteAsync(Path.Combine(worktree, TestFile), RealTest);
		await WriteAsync(Path.Combine(worktree, "docs", "guide", "deep", "notes.txt"), "deep\n");
		await WriteAsync(Path.Combine(worktree, ScriptFile), "#!/bin/sh\necho run\n");
		SetExecutable(Path.Combine(worktree, ScriptFile), true);
		await WriteAsync(Path.Combine(worktree, ChecksPath), GitHubsChecks);
		File.CreateSymbolicLink(Path.Combine(worktree, "docs", "latest"), "guide/deep/notes.txt");
		await RealGit(real.Git, worktree, "add", "tests", "docs", "scripts", "factory");
		await RealGit(real.Git, worktree, "commit", "-m", "judged");
		return (await RealGit(real.Git, worktree, "rev-parse", "HEAD")).Trim();
	}

	// Writes that into the main checkout's .git, as a job's sandboxed commands could.
	private static async Task PlantAsync(RealJob real, string planted)
	{
		string info = Path.Combine(real.Root, ".git", "info");
		switch (planted)
		{
			case "nothing":
				break;
			case "sparse patterns that leave out a test file":
				await RealGit(real.Git, real.Root, "config", "core.sparseCheckout", "true");
				await WriteAsync(Path.Combine(info, "sparse-checkout"), $"/*\n!/{TestFile}\n");
				break;
			case "attributes that give a file CRLF line endings":
				await WriteAsync(Path.Combine(info, "attributes"), $"/{TestFile} text eol=crlf\n");
				break;
			case "a loose object with other contents":
				await WriteAsync(Path.Combine(real.Root, "other.cs"), OtherTest);
				string other = (await RealGit(real.Git, real.Root, "hash-object", "-w", "other.cs")).Trim();
				File.Delete(Path.Combine(real.Root, "other.cs"));
				string id = (await RealGit(real.Git, real.Job.Worktree, "rev-parse", $"HEAD:{TestFile}")).Trim();
				string Loose(string blob) => Path.Combine(real.Root, ".git", "objects", blob[..2], blob[2..]);
				File.Delete(Loose(id));
				File.Copy(Loose(other), Loose(id));
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(planted), planted, "No such row.");
		}
	}

	[Theory]
	[InlineData("a remove that fails")]
	[InlineData("a prune that fails")]
	[InlineData("a folder that can't be deleted")]
	[UnsupportedOSPlatform("windows")]
	public async Task GateJobAsync_FreshCheckoutCantBeRemoved_ChangesNothingAboutTheRun(string why)
	{
		// Arrange
		bool stays = why == "a folder that can't be deleted";
		Assert.SkipWhen(
			stays && Environment.IsPrivilegedProcess, "Root changes a folder without write permission too.");
		await RecordableRunAsync(ListHead + FastProjects);
		_failingWorktreeCommand = why == "a prune that fails" ? "prune" : "remove";
		_freshRun = fresh =>
		{
			if (stays)
			{
				string locked = Directory.CreateDirectory(Path.Combine(fresh, "locked")).FullName;
				File.WriteAllText(Path.Combine(locked, "kept.txt"), "kept");
				Writable(locked, false);
			}

			return FreshResults(fresh, fresh, reports: true);
		};

		try
		{
			// Act
			Outcome<GateRun> outcome = await MergeGateAsync(_tested.Path, push: true);

			// Assert
			outcome.Value.Should().BeEquivalentTo(
				new { Passed = true, Pushed = true, Held = false, ErrorCode = (string?)null, Tests = 12 });
			(await GateLogAsync()).Should().Be(FreshLog);
			(await ReadRecordAsync()).Should().Be($"{Tree} 12\n");
			FilesIn(Path.Combine(Worktree, "TestResults")).Should().Equal(
				".started", "attachments/checks-files", "checks-files.txt", "coverage/Cobertura.xml", "flaky.tsv",
				"summary.md");
			string fresh = AddedWorktrees().Should().ContainSingle().Subject;
			_checkCalls.Should().Equal($"--list --in {fresh}", $"--merge --in {fresh}");
			Recorded("remove").Should().ContainSingle();
			Recorded("prune").Should().ContainSingle();
			Directory.EnumerateDirectories(_scratch.Path)
				.Should().Equal(stays ? [Path.GetDirectoryName(fresh)!] : []);
		}
		finally
		{
			foreach (string folder in Directory.EnumerateDirectories(_scratch.Path))
			{
				Writable(Path.Combine(folder, "main", "locked"), true);
			}
		}
	}

	// What an earlier run left in the worktree: its report, with every line of the changed file hit this often, another
	// flaky test, another summary and a file no run writes now.
	private void EarlierResults(string results, int hits)
	{
		WriteReport(Worktree, Worktree, hits, hits);
		File.WriteAllText(Path.Combine(results, "flaky.tsv"), "Domain.Tests.Unit\tDomain.Tests.Unit.ClockTests.Ticks\n");
		File.WriteAllText(Path.Combine(results, "summary.md"), "## An earlier run\n");
		File.WriteAllText(Path.Combine(results, "leftover.txt"), "leftover");
	}

	// A passing fresh run with everything checks.sh leaves, its report naming files under this root, or with no report,
	// and two files of the tests' own that are named much like a pass record.
	private static CommandResult FreshResults(string fresh, string root, bool reports)
	{
		string results = Directory.CreateDirectory(Path.Combine(fresh, "TestResults")).FullName;
		if (reports)
		{
			WriteReport(fresh, root, 1, 1, 1, 1, 0);
		}

		File.WriteAllText(Path.Combine(results, ".started"), string.Empty);
		File.WriteAllText(Path.Combine(results, "flaky.tsv"), "UI.Tests.Unit\tUI.Tests.Unit.PageTests.Loads\n");
		File.WriteAllText(Path.Combine(results, "summary.md"), "## The fresh run\n");
		File.WriteAllText(Path.Combine(results, "checks-passed"), $"full {Head}\n");
		File.WriteAllText(Path.Combine(results, "checks-ignored"), string.Empty);
		File.WriteAllText(Path.Combine(results, "checks-files"), "1000000000.000000000 7 src/UI/Program.cs\0");
		File.WriteAllText(Path.Combine(results, "checks-files.txt"), "the tests' own");
		string attachments = Directory.CreateDirectory(Path.Combine(results, "attachments")).FullName;
		File.WriteAllText(Path.Combine(attachments, "checks-files"), "the tests' own");
		return new CommandResult(0, FreshLog, string.Empty);
	}

	// A new folder in /dev/shm, which is a filesystem of its own.
	private static string InSharedMemory()
	{
		string folder = $"/dev/shm/workshop-tests-{Guid.NewGuid():N}";
		try
		{
			Assert.SkipUnless(Directory.Exists("/dev/shm"), "There's no /dev/shm here.");
			return Directory.CreateDirectory(folder).FullName;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			Assert.Skip("/dev/shm can't be written here.");
			throw;
		}
	}

	// The files in a folder and below it, as paths relative to it.
	private static string[] FilesIn(string folder)
	{
		return [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
			.Select(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'))
			.Order(StringComparer.Ordinal)];
	}

	[Theory]
	[InlineData("passes")]
	[InlineData("a fresh run that fails")]
	[InlineData("cancelled during the fresh run")]
	[InlineData("a worktree add that fails")]
	[InlineData("a checkout with one file missing")]
	[InlineData("a nuget.config above from the start")]
	[InlineData("a nuget.config above since the fresh run")]
	[InlineData("a slow test project")]
	[InlineData("a list that fails")]
	public async Task GateJobAsync_FreshCheckout_IsMadeAsTheBaselinesAndRemoved(string end)
	{
		// Arrange
		await RecordableRunAsync(ListHead + FastProjects);
		_origin.Answer = Outcome<OriginMain>.Ok(
			new OriginMain(Verified, new Dictionary<string, string> { [ChecksPath] = GitHubsChecksId }));
		using CancellationTokenSource stop = new();
		string config = Path.Combine(_scratch.Path, "nuget.config");
		List<string[]> beside = [];
		Func<string, CommandResult> run = FreshRun;
		_freshRun = fresh =>
		{
			beside.Add([.. Directory.EnumerateFiles(Path.GetDirectoryName(fresh)!)
				.Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)]);
			return run(fresh);
		};
		switch (end)
		{
			case "a fresh run that fails":
				run = fresh => FreshRun(fresh) with { ExitCode = 1 };
				break;
			case "cancelled during the fresh run":
				run = _ =>
				{
					stop.Cancel();
					throw new OperationCanceledException(stop.Token);
				};
				break;
			case "a nuget.config above since the fresh run":
				run = fresh =>
				{
					File.WriteAllText(config, "<configuration />");
					return FreshRun(fresh);
				};
				break;
			case "a worktree add that fails":
				FreshCheckoutsAreMade(addExitCode: 128);
				break;
			case "a checkout with one file missing":
				_checkedOut = fresh => File.Delete(Path.Combine(fresh, TestFile));
				break;
			case "a nuget.config above from the start":
				await WriteAsync(config, "<configuration />");
				break;
			case "a slow test project":
				_list = _ => new CommandResult(
					0, ListHead + "slow\tdocker\ttests/AppHost.Tests/AppHost.Tests.csproj\n", string.Empty);
				break;
			case "a list that fails":
				_list = _ => new CommandResult(1, ListHead + FastProjects, "no restore");
				break;
		}

		Gate sut = GateRecording(_tested.Path);
		Task<Outcome<GateRun>> GateOnceAsync() => sut.GateJobAsync(Issue, merge: true, push: false, stop.Token);

		// Act
		Exception? thrown = await Record.ExceptionAsync(GateOnceAsync);

		// Assert
		bool cancelled = end == "cancelled during the fresh run";
		(thrown is OperationCanceledException).Should().Be(cancelled, thrown?.ToString());
		Directory.EnumerateFileSystemEntries(_scratch.Path).Select(entry => Path.GetFileName(entry))
			.Should().Equal(
				end is "a nuget.config above from the start" or "a nuget.config above since the fresh run"
					? ["nuget.config"]
					: []);
		bool ran = end is "passes" or "a fresh run that fails" || cancelled;
		if (ran)
		{
			beside.Should().ContainSingle().Which.Should().Equal(
				"Directory.Build.props", "Directory.Build.rsp", "Directory.Build.targets", "Directory.Packages.props",
				"Directory.Solution.props", "Directory.Solution.targets", "dotnet-tools.json", "global.json",
				"pnpm-workspace.yaml");
		}

		if (ran || end == "a checkout with one file missing")
		{
			string fresh = AddedWorktrees().Should().ContainSingle().Subject;
			string read = $"-C|{_root.Path}|{WorktreeGitTests.Options}";
			string git = $"{read}-c|core.hooksPath=/dev/null|worktree|";

			// The worktrees are listed before the prune, which drops a record only where that listing shows no worktree
			// whose folder is still there without its .git.
			Recorded("worktree").Should().Equal(
				($"{git}add|--detach|{fresh}|{Head}", WorktreeGitTests.Variables),
				($"{git}remove|--force|--force|{fresh}", WorktreeGitTests.Variables),
				($"{read}worktree|list|--porcelain|-z", WorktreeGitTests.Variables),
				($"{git}prune", WorktreeGitTests.Variables));
		}

		if (end == "passes")
		{
			File.Delete(Path.Combine(Folder.Path, "gate.json"));
			(await GateOnceAsync()).Value!.Passed.Should().BeTrue();
			AddedWorktrees().Select(added => Path.GetDirectoryName(added)).Should().HaveCount(2)
				.And.OnlyHaveUniqueItems();
		}
	}

	// Makes the one difference that row is about, and gives the origin check to run with.
	private async Task<IOriginCheck> ChecksDifferAsync(string what)
	{
		switch (what)
		{
			case "the judged commit's differs":
				// Any other read of the path, as at HEAD or with plain git, answers GitHub's.
				OtherReadsOf(ChecksPath, new CommandResult(0, GitHubsChecksId + "\n", string.Empty));
				ScriptRead(new CommandResult(0, OtherChecksId + "\n", string.Empty));
				break;
			case "the running copy differs":
				await WriteAsync(RunningChecks, OtherChecks);
				await WriteAsync(Path.Combine(Worktree, "factory", "checks.sh"), GitHubsChecks);
				break;
			case "both are the same, and not GitHub's":
				await WriteAsync(RunningChecks, OtherChecks);
				ScriptRead(new CommandResult(0, OtherChecksId + "\n", string.Empty));
				IOriginCheck origin = Substitute.For<IOriginCheck>();
				origin.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
					GitHubNames((ChecksPath, GitHubsChecksId)), GitHubNames((ChecksPath, OtherChecksId)));
				return origin;
			case "GitHub names none":
				_origin.Answer = GitHubNames();
				break;
			case "GitHub names only one at the root":
				_origin.Answer = GitHubNames(("checks.sh", GitHubsChecksId));
				break;
			case "a rev-parse that fails after it printed GitHub's id":
				ScriptRead(new CommandResult(128, GitHubsChecksId + "\n", "fatal: bad object"));
				break;
			case "a rev-parse that answers the id without its last digit":
				ScriptRead(new CommandResult(0, GitHubsChecksId[..^1] + "\n", string.Empty));
				break;
			case "a running copy made GitHub's while the checks ran":
				await WriteAsync(RunningChecks, OtherChecks);
				_freshRun = fresh =>
				{
					File.WriteAllText(RunningChecks, GitHubsChecks);
					return FreshRun(fresh);
				};
				_worktreeRun = () =>
				{
					File.WriteAllText(RunningChecks, GitHubsChecks);
					return new CommandResult(0, WorktreeLog, string.Empty);
				};
				break;
			case "a running copy changed while the list was read":
				_list = _ =>
				{
					File.WriteAllText(RunningChecks, OtherChecks);
					return new CommandResult(0, ListHead + FastProjects, string.Empty);
				};
				break;
			case "a running copy changed during the fresh run":
				_freshRun = fresh =>
				{
					File.WriteAllText(RunningChecks, OtherChecks);
					return FreshRun(fresh);
				};
				break;
			default:
				await ReplaceRunningChecksAsync(what);
				break;
		}

		return _origin;
	}

	// Takes the running copy away, or puts something in its place that isn't a plain file.
	private async Task ReplaceRunningChecksAsync(string what)
	{
		File.Delete(RunningChecks);
		switch (what)
		{
			case "no running copy":
				break;
			case "a folder in the running copy's place":
				Directory.CreateDirectory(RunningChecks);
				break;
			case "a link to a file with the right bytes":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a link only for some users.");
				string target = Path.Combine(_scratch.Path, "checks.sh");
				await WriteAsync(target, GitHubsChecks);
				File.CreateSymbolicLink(RunningChecks, target);
				break;
			case "a named pipe in the running copy's place":
				await PipeAsync(RunningChecks);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(what), what, "No such row.");
		}
	}

	// The tests' Gate, keeping its record of the tested tree in this folder.
	private Gate GateRecording(string testedTreeFolder, IOriginCheck? origin = null)
	{
		return new Gate(
			_git, _branches, _checks, ["factory/**", "global.json", ".github/**"], ["src/UI/Security/**"], _folders,
			new FixedTime(FixedTime.Noon), origin ?? _origin, ownedFiles: ["factory/bin/"], protectedPatch: _patch,
			scripts: _scripts, scratchFolder: _freshIn ?? _scratch.Path,
			branchPush: new GitBranchPush(_git, Repository, [Repository], _pushes.Path),
			testedTreeFolder: testedTreeFolder)
		{
			AtResultsStep = (step, path) => _atResultsStep(step, path),
		};
	}

	// gate.cs <issue> --merge, with --push --head <head> when it pushes.
	private Task<Outcome<GateRun>> MergeGateAsync(string testedTreeFolder, bool push, IOriginCheck? origin = null)
	{
		return GateRecording(testedTreeFolder, origin).GateJobAsync(
			Issue, merge: true, push, TestContext.Current.CancellationToken, push ? Head : null);
	}

	// What the checks print in the fresh checkout, 12 tests, and in the job's worktree, 13, where the baseline has 10:
	// both pass, so only the count tells which run was judged.
	private static readonly string FreshLog = PassingChecks(7, 5);
	private static readonly string WorktreeLog = PassingChecks(8, 5);

	// How the checks answer each call a recording run may make, given the fresh checkout where it's in one; a test
	// replaces the one it's about.
	private readonly List<string> _checkCalls = [];
	private Func<string, CommandResult> _list = _ => new CommandResult(0, ListHead + FastProjects, string.Empty);
	private Func<string, CommandResult> _freshRun = FreshRun;
	private Func<CommandResult> _worktreeRun = () => new CommandResult(0, WorktreeLog, string.Empty);

	// What a test does while the Gate brings a fresh checkout's results over, given the path the step is about.
	private Action<Gate.ResultsStep, string> _atResultsStep = (_, _) => { };

	// The scratch folder of a recording run, when it isn't the tests' own.
	private string? _freshIn;

	// What a test does to the files git's worktree add wrote, right after it, and the git worktree command that fails.
	private Action<string> _checkedOut = _ => { };
	private string? _failingWorktreeCommand;

	// Everything a passing --merge run needs to record, over an earlier record: a git that makes the fresh checkout,
	// checks that pass there with this list of its tiers, the judged commit's tree, and one factory/checks.sh in
	// GitHub's main, the judged commit and the main checkout. Any other call of the checks, any other read of a tree or
	// of that path, and a read of any other folder's branch, fails.
	private async Task RecordableRunAsync(string list)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no executable file, so no checkout of one records.");
		await RecordAsync(EarlierRecord);
		_list = _ => new CommandResult(0, list, string.Empty);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => ChecksOf(call.Arg<IReadOnlyList<string>>()));
		FreshCheckoutsAreMade();
		BranchRead(() => Outcome<BranchChanges>.Ok(_changes));
		CommandResult refused = new(128, string.Empty, "fatal: not the read this test answers");
		OtherReadsOf("^{tree}", refused);
		OtherReadsOf(ChecksPath, refused);
		_origin.Answer = GitHubNames((ChecksPath, GitHubsChecksId));
		ScriptRead(new CommandResult(0, GitHubsChecksId + "\n", string.Empty));
		await WriteAsync(RunningChecks, GitHubsChecks);
		TreeRead(new CommandResult(0, Tree + "\n", string.Empty));
		WorktreeHead(Head);
		Git("push", new CommandResult(0, string.Empty, string.Empty));
	}

	private CommandResult ChecksOf(IReadOnlyList<string> args)
	{
		_checkCalls.Add(string.Join(' ', args));
		string folder = args[^1];
		return args.SkipLast(1).ToArray() switch
		{
			["--list", "--in"] when IsFresh(folder) => ListedAfterItsRestore(folder, _list),
			["--merge", "--in"] when IsFresh(folder) => _freshRun(folder),
			["--merge", "--in"] or ["--in"] when folder == Worktree => _worktreeRun(),
			_ => new CommandResult(2, string.Empty, "checks.sh: not a call this test answers"),
		};
	}

	// checks.sh --list restores first, so it leaves files in an obj folder of the checkout it's asked about.
	private static CommandResult ListedAfterItsRestore(string fresh, Func<string, CommandResult> list)
	{
		string obj = Directory.CreateDirectory(Path.Combine(fresh, "tests", "A.Tests", "obj")).FullName;
		File.WriteAllText(Path.Combine(obj, "project.assets.json"), "{}\n");
		return list(fresh);
	}

	// Whether this is a checkout in a workshop-merge-tests- folder directly in the scratch folder.
	private bool IsFresh(string checkout)
	{
		string? folder = Path.GetDirectoryName(checkout);
		return folder is not null
			&& Path.GetFileName(folder).StartsWith("workshop-merge-tests-", StringComparison.Ordinal)
			&& Path.GetDirectoryName(folder) == (_freshIn ?? _scratch.Path);
	}

	// git's worktree commands and the lookups before them, each stopped by a cancelled token, as a real git is. The add
	// writes the judged commit's files, whatever its exit code, and then the test changes them.
	private void FreshCheckoutsAreMade(int addExitCode = 0)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "config" || CommandOf(args) == "worktree"),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				call.Arg<CancellationToken>().ThrowIfCancellationRequested();
				IReadOnlyList<string> args = call.Arg<IReadOnlyList<string>>();
				if (CommandOf(args) == "config")
				{
					return new CommandResult(1, string.Empty, string.Empty);
				}

				if (IsWorktreeAdd(args))
				{
					CheckOutJudgedFiles(args[^2]);
					_checkedOut(args[^2]);
					return new CommandResult(addExitCode, string.Empty, addExitCode == 0 ? string.Empty : "fatal: no space");
				}

				return _failingWorktreeCommand is string failing && args.Contains(failing)
					? new CommandResult(128, string.Empty, "fatal: not now")
					: new CommandResult(0, string.Empty, string.Empty);
			});
	}

	private static void CheckOutJudgedFiles(string checkout)
	{
		foreach ((string path, string content) in JudgedFiles)
		{
			string file = Path.Combine(checkout, path);
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			File.WriteAllText(file, content);
		}

		SetExecutable(Path.Combine(checkout, ScriptFile), true);
	}

	// A passing run in the fresh checkout, which leaves its coverage there.
	private static CommandResult FreshRun(string fresh)
	{
		WriteReport(fresh, fresh, 1, 1, 1, 1, 0);
		return new CommandResult(0, FreshLog, string.Empty);
	}

	// Writes the merged coverage of src/UI/Program.cs into a tree's TestResults.
	private static void WriteReport(string tree, string root, params int[] hits)
	{
		string file = Path.Combine(tree, "TestResults", "coverage", "Cobertura.xml");
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, Report(root, hits));
	}

	// Puts the DTD a real report names into a tree's report, right after its XML declaration.
	private static void NameDtd(string tree)
	{
		const string Declaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n";
		string file = Path.Combine(tree, "TestResults", "coverage", "Cobertura.xml");
		string report = File.ReadAllText(file);
		report.Should().StartWith(Declaration);
		File.WriteAllText(file, report.Insert(
			Declaration.Length,
			"<!DOCTYPE coverage SYSTEM \"http://cobertura.sourceforge.net/xml/coverage-04.dtd\">\n"));
	}

	// The merged coverage as a run in this folder names the file it measured.
	private static string Report(string root, params int[] hits)
	{
		IEnumerable<string> lines = hits.Select((hit, line) => $"<line number=\"{line + 1}\" hits=\"{hit}\" />");
		return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<coverage><packages><package name=\"UI\"><classes>"
			+ $"<class name=\"C\" filename=\"{root}/src/UI/Program.cs\"><lines>{string.Concat(lines)}</lines></class>"
			+ "</classes></package></packages></coverage>\n";
	}

	// What a read of the job's worktree answers; one of any other folder fails.
	private void BranchRead(Func<Outcome<BranchChanges>> answer)
	{
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(call => call.ArgAt<string>(0) == Worktree
				? answer()
				: Outcome<BranchChanges>.Fail("Git.Failed", "not the job's worktree"));
	}

	private Task<string> GateLogAsync()
	{
		return File.ReadAllTextAsync(Folder.GateLogPath, TestContext.Current.CancellationToken);
	}

	// A held run changes a protected file its intake names; any other needs nothing more than what's set up.
	private async Task HeldWhenAskedAsync(string push)
	{
		if (push == "held for a person")
		{
			await ProtectedFilesAsync(CiPath);
			Diff($"M\0{CiPath}\0M\0src/UI/Program.cs\0");
		}
	}

	// What git answers every read of an object whose name ends in this, until a test answers one of them by itself.
	private void OtherReadsOf(string ending, CommandResult result)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => ReadsOneOf(args, ending)),
				Arg.Any<CancellationToken>())
			.Returns(result);
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => ReadsOneOf(args, ending)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	private static bool ReadsOneOf(IReadOnlyList<string> args, string ending)
	{
		return args[^1].EndsWith(ending, StringComparison.Ordinal);
	}

	// What git answers the read of the judged commit's tree by its id, with a worktree read's options and variables.
	private void TreeRead(CommandResult result, Action? then = null)
	{
		JudgedCommitRead("^{tree}", result, then);
	}

	// What git answers the read of the judged commit's factory/checks.sh, asked the same way.
	private void ScriptRead(CommandResult result, Action? then = null)
	{
		JudgedCommitRead(":" + ChecksPath, result, then);
	}

	private void JudgedCommitRead(string what, CommandResult result, Action? then)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args.SequenceEqual(Protected(Worktree, "rev-parse", "--verify", Head + what))),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables => AreTheVariables(variables)),
				Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				then?.Invoke();
				return result;
			});
	}

	// GitHub's main at the head, with these files' blob ids.
	private static Outcome<OriginMain> GitHubNames(params (string Path, string Id)[] blobs)
	{
		return Outcome<OriginMain>.Ok(new OriginMain(Head, blobs.ToDictionary(blob => blob.Path, blob => blob.Id)));
	}

	// Runs it on a thread of its own, so a read that waits on a named pipe for ever fails the test and doesn't hang it.
	private static Task<T> WithinPipeWaitAsync<T>(Func<Task<T>> run)
	{
		return Task.Run(run, TestContext.Current.CancellationToken)
			.WaitAsync(PipeWait, TestContext.Current.CancellationToken);
	}

	// A named pipe nobody writes to, so a reader that opens it waits for ever.
	private static async Task PipeAsync(string path)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no named pipes in a folder.");
		CommandResult made = await new ProcessCommandRunner("mkfifo").RunAsync(
			[path], TestContext.Current.CancellationToken);
		made.ExitCode.Should().Be(0, made.Error);
	}

	private static Task WriteAsync(string file, string content)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		return File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);
	}

	private void GitHubsMain(string commit, string? tree)
	{
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(commit, new Dictionary<string, string>(), tree));
	}

	private Task RecordAsync(string content)
	{
		return File.WriteAllTextAsync(RecordPath, content, TestContext.Current.CancellationToken);
	}

	// With gate.jobsMayAddFiles on, a job whose issue's author can write may change protected files its issue doesn't
	// name, and gate.json lists exactly those. A path that only starts like a safety file is no safety file, and neither
	// is one whose name only isn't ASCII.
	[Theory]
	[InlineData("", "M\0.github/workflows/ci.yml\0", ".github/workflows/ci.yml")]
	[InlineData(
		".github/workflows/ci.yml", "M\0global.json\0M\0.github/workflows/ci.yml\0A\0factory/notes.md\0",
		"global.json,factory/notes.md")]
	[InlineData("", "A\0factory/notes.md\0", "factory/notes.md")]
	[InlineData("", "D\0global.json\0", "global.json")]
	[InlineData("", "M\0.claude/größe.md\0", ".claude/größe.md")]
	[InlineData("", "M\0.claude/hooks-old/x.py\0", ".claude/hooks-old/x.py")]
	[InlineData("", "M\0.claude/settings.json.bak\0", ".claude/settings.json.bak")]
	[InlineData("", "M\0sub/.claude/settings.json\0", "sub/.claude/settings.json")]
	[InlineData("", "M\0.claude/Hooks-old/x.py\0", ".claude/Hooks-old/x.py")]
	[InlineData("", "M\0factory/workshop.json.bak\0", "factory/workshop.json.bak")]
	[InlineData("", "M\0.github/hooks-old/x\0", ".github/hooks-old/x")]
	[InlineData("", "M\0personal/settings.json.bak\0", "personal/settings.json.bak")]
	[InlineData("", "M\0factory/bin-old/x.sh\0", "factory/bin-old/x.sh")]
	public async Task GateJobAsync_JobsMayAddFilesAndUnnamedProtectedFiles_PassesAndListsThemAsAdded(
		string named, string changed, string added)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		ArgumentNullException.ThrowIfNull(added);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		Diff(changed + "M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("addedFiles")).Should().Equal(added.Split(','));
	}

	[Fact]
	public async Task GateJobAsync_JobsMayAddFilesAndAnUnnamedProtectedFile_ListsItInProtectedChangedToo()
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync("global.json");
		Diff("M\0.github/workflows/ci.yml\0M\0global.json\0M\0src/UI/Program.cs\0");
		FileAt(Base, CiPath, CiWorkflow);
		FileAt(Head, CiPath, CiWorkflow + "      issues: write\n");

		// Act
		await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		(await ListInGateJsonAsync("protectedChanged")).Should()
			.BeEquivalentTo(".github/workflows/ci.yml", "global.json");
		IReadOnlyList<TighteningVerdict> verdicts = Folder.ReadGate().Value!.Tightening!;
		verdicts.Select(verdict => verdict.Path).Should().BeEquivalentTo(".github/workflows/ci.yml", "global.json");
		verdicts.Single(verdict => verdict.Path == CiPath).Should().BeEquivalentTo(
			new TighteningVerdict(".github/workflows/ci.yml", "loosens", ["job build widens issues to write"]));
	}

	// Its own settings and hooks are what holds an agent back, and factory/workshop.json what lists the owned files, so
	// only the issue can name one of them. A file system that ignores letter case reads another case as the same file,
	// and an entry in a folder's place, such as a link, replaces every file under it. GateAdding's config lists the
	// last five's patterns in gate.issueMustName, which the settings handed to the Gate leave out.
	[Theory]
	[InlineData("M", ".claude/settings.json")]
	[InlineData("M", ".claude/settings.local.json")]
	[InlineData("M", ".claude/hooks/on-stop.py")]
	[InlineData("A", ".claude/hooks/lib/x.py")]
	[InlineData("D", ".claude/hooks/on-stop.py")]
	[InlineData("A", ".claude/Settings.json")]
	[InlineData("A", ".claude/settings.LOCAL.json")]
	[InlineData("A", ".claude/HOOKS/on-stop.py")]
	[InlineData("A", ".claude/hooks")]
	[InlineData("A", ".claude/Hooks")]
	[InlineData("M", "factory/workshop.json")]
	[InlineData("A", "factory/Workshop.json")]
	[InlineData("M", ".github/hooks/pre-push")]
	[InlineData("A", ".github/Hooks/pre-push")]
	[InlineData("A", ".github/hooks")]
	[InlineData("M", "personal/settings.json")]
	[InlineData("A", "personal/Settings.json")]
	public async Task GateJobAsync_JobsMayAddFilesAndAnUnnamedSafetyFile_StillFailsNamingIt(string status, string path)
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync();
		Diff($"{status}\0{path}\0M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(path)]);
		(await ListInGateJsonAsync("addedFiles")).Should().Equal(".github/workflows/ci.yml");
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal(".github/workflows/ci.yml");
	}

	[Theory]
	[InlineData(".claude/settings.json")]
	[InlineData(".claude/hooks/on-stop.py")]
	public async Task GateJobAsync_JobsMayAddFilesAndASafetyFileTheIssueNames_PassesAndIsNotAdded(string path)
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync(path);
		Diff($"M\0{path}\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal(path);
		(await ListInGateJsonAsync("addedFiles")).Should().BeNull();
	}

	// Owned here are the folder factory/bin/ and the file factory/engine.json, each in any letter case, and an entry in
	// the folder's place.
	[Theory]
	[InlineData("factory/bin/tool.sh", "factory/bin/tool.sh")]
	[InlineData("factory/Bin/tool.sh", "factory/Bin/tool.sh")]
	[InlineData("Factory/bin/tool.sh", "Factory/bin/tool.sh")]
	[InlineData("", "factory/bin/tool.sh")]
	[InlineData("", "factory/Bin/tool.sh")]
	[InlineData("", "factory/engine.json")]
	[InlineData("", "factory/Engine.json")]
	[InlineData("", "factory/bin")]
	[InlineData("", "factory/BIN")]
	public async Task GateJobAsync_JobsMayAddFilesAndAnOwnedFile_StillFailsNamingIt(string named, string changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		Diff($"M\0{changed}\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(changed)]);
		(await ListInGateJsonAsync("addedFiles")).Should().BeNull();
		(await ListInGateJsonAsync("protectedChanged")).Should().BeEmpty();
	}

	// The author's write access alone lets a job add nothing: the repository has to say so. The settings handed to the
	// Gate have to say it too, though the main checkout's config is GitHub's and says true.
	[Theory]
	[InlineData(false, false)]
	[InlineData(null, false)]
	[InlineData(false, true)]
	[InlineData(null, true)]
	public async Task GateJobAsync_JobsMayAddFilesOffOrLeftOut_FailsAnUnnamedProtectedFileAsBefore(
		bool? mayAdd, bool configsSayTrue)
	{
		// Arrange
		Gate sut = GateAdding(mayAdd);
		if (configsSayTrue)
		{
			string config = ConfigAdding(true, false);
			MainCheckoutHas(config, onGitHub: config);
		}

		await MarkedJobAsync();
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([new GateFailure(
			"Gate.ProtectedPath",
			"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: "
			+ ".github/workflows/ci.yml.")]);
		(await GateJsonAsync()).Should().NotContain("addedFiles");
	}

	[Theory]
	[InlineData("", "")]
	[InlineData("global.json", "M\0global.json\0")]
	public async Task GateJobAsync_JobsMayAddFilesAndNothingAdded_LeavesTheListOut(string named, string changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		Diff(changed + "M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
		(await GateJsonAsync()).Should().Contain("\"protectedChanged\"").And.NotContain("addedFiles");
	}

	// Sandboxed commands can write the config gate.cs read the setting from, so it counts only while that file is the
	// one GitHub's main holds and says so itself, as for the person's review.
	[Theory]
	[InlineData("missing", false)]
	[InlineData("empty", false)]
	[InlineData("malformed", false)]
	[InlineData("differs", false)]
	[InlineData("a link to the right bytes", false)]
	[InlineData("a named pipe", false)]
	[InlineData("no blob on GitHub", false)]
	[InlineData("only the worktree's copy matches", false)]
	[InlineData("GitHub's, and says false", false)]
	[InlineData("GitHub's, and says nothing", false)]
	[InlineData("CRLF of GitHub's LF", true)]
	public async Task GateJobAsync_JobsMayAddFiles_CountsOnlyWhenTheCheckoutsConfigIsGitHubs(string config, bool counts)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Rows put a link and a named pipe in the file's place.");
		Gate sut = GateAdding();
		string good = ConfigAdding(true, false);
		switch (config)
		{
			case "missing":
				File.Delete(MainCheckoutsConfig);
				GitAnswersBlob(good);
				break;
			case "empty":
				MainCheckoutHas(string.Empty, onGitHub: good);
				break;
			case "malformed":
				MainCheckoutHas("{ \"gate\": { \"jobsMayAddFiles\": true }", onGitHub: good);
				break;
			case "differs":
				MainCheckoutHas(good + "\n", onGitHub: good);
				break;
			case "a link to the right bytes":
				string elsewhere = Path.Combine(_tested.Path, "config.json");
				File.Move(MainCheckoutsConfig, elsewhere);
				File.CreateSymbolicLink(MainCheckoutsConfig, elsewhere);
				GitAnswersBlob(good);
				break;
			case "a named pipe":
				// Nothing ever writes to it, so a Gate that opens it waits for ever.
				File.Delete(MainCheckoutsConfig);
				CommandResult pipe = await new ProcessCommandRunner("mkfifo").RunAsync(
					[MainCheckoutsConfig], TestContext.Current.CancellationToken);
				pipe.ExitCode.Should().Be(0, pipe.Error);
				GitAnswersBlob(good);
				break;
			case "no blob on GitHub":
				_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(Head, new Dictionary<string, string>()));
				break;
			case "only the worktree's copy matches":
				MainCheckoutHas(good + "\n", onGitHub: good);
				string own = Path.Combine(Worktree, "factory", "config.json");
				Directory.CreateDirectory(Path.GetDirectoryName(own)!);
				await File.WriteAllTextAsync(own, good, TestContext.Current.CancellationToken);
				break;
			case "GitHub's, and says false":
				MainCheckoutHas(ConfigAdding(false, false), onGitHub: ConfigAdding(false, false));
				break;
			case "GitHub's, and says nothing":
				MainCheckoutHas(ConfigWithoutAPersonsReview, onGitHub: ConfigWithoutAPersonsReview);
				break;
			default:
				MainCheckoutHas(good.Replace("\n", "\r\n", StringComparison.Ordinal), onGitHub: good);
				break;
		}

		await MarkedJobAsync();
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act: on another thread and under a time limit, which only a Gate that opens the named pipe runs into
		Outcome<GateRun> outcome = await Task
			.Run(() => sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Failures.Should().BeEquivalentTo(
			counts ? Array.Empty<GateFailure>() : [NotNamed(".github/workflows/ci.yml")]);
		(await ListInGateJsonAsync("addedFiles")).Should().BeEquivalentTo(
			counts ? [".github/workflows/ci.yml"] : (string[]?)null);
	}

	// Sandboxed commands can write the factory/workshop.json gate.cs read the owned files from too, and a missing one
	// reads as nothing owned, so a job adds files, and changes the ones its issue names, only while it's the one GitHub's
	// main holds and says what is owned, or GitHub's main has none. A real git lists the main checkout's trees, but in
	// the last two rows, where it answers as a git would that didn't look whether an object those commands wrote is the
	// one its id names.
	[Theory]
	[InlineData("GitHub's", true)]
	[InlineData("CRLF of GitHub's LF", true)]
	[InlineData("none on GitHub, none here", true)]
	[InlineData("none on GitHub, one here", true)]
	[InlineData("missing", false)]
	[InlineData("empty", false)]
	[InlineData("differs", false)]
	[InlineData("a link to the right bytes", false)]
	[InlineData("a named pipe", false)]
	[InlineData("GitHub's, and isn't JSON", false)]
	[InlineData("GitHub's, and lists nothing owned", false)]
	[InlineData("GitHub names no tree", false)]
	[InlineData("GitHub's tree isn't here", false)]
	[InlineData("another root tree listed for GitHub's id", false)]
	[InlineData("another factory tree listed for GitHub's id", false)]
	public async Task GateJobAsync_JobsMayAddFiles_CountsOnlyWhenTheCheckoutsOwnedFilesAreGitHubs(
		string record, bool counts)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Rows put a link and a named pipe in the file's place.");
		ArgumentNullException.ThrowIfNull(record);
		string? onGitHub = record switch
		{
			"GitHub's, and isn't JSON" => "{ \"owned\": [\"factory/bin/\"]",
			"GitHub's, and lists nothing owned" => "{ \"version\": \"v0.3.13\" }\n",
			_ when record.StartsWith("none on GitHub", StringComparison.Ordinal) => null,
			_ => OwnedRecord,
		};
		Gate sut = await GateAddingWithOwnedAsync(onGitHub);
		switch (record)
		{
			case "CRLF of GitHub's LF":
				await WriteOwnedAsync(OwnedRecord.Replace("\n", "\r\n", StringComparison.Ordinal));
				break;
			case "none on GitHub, one here":
				await WriteOwnedAsync(OwnedRecord);
				break;
			case "missing":
				File.Delete(MainCheckoutsOwned);
				break;
			case "empty":
				await WriteOwnedAsync(string.Empty);
				break;
			case "differs":
				await WriteOwnedAsync("{ \"owned\": [] }\n");
				break;
			case "a link to the right bytes":
				string elsewhere = Path.Combine(_tested.Path, "workshop.json");
				File.Move(MainCheckoutsOwned, elsewhere);
				File.CreateSymbolicLink(MainCheckoutsOwned, elsewhere);
				break;
			case "a named pipe":
				File.Delete(MainCheckoutsOwned);
				CommandResult pipe = await new ProcessCommandRunner("mkfifo").RunAsync(
					[MainCheckoutsOwned], TestContext.Current.CancellationToken);
				pipe.ExitCode.Should().Be(0, pipe.Error);
				break;
			case "GitHub names no tree":
				MainsTreeIs(null);
				break;
			case "GitHub's tree isn't here":
				MainsTreeIs("1111111111111111111111111111111111111111");
				break;
			case "another root tree listed for GitHub's id":
				ListsNoOwnedFiles(_mainsTree!);
				break;
			case "another factory tree listed for GitHub's id":
				ListsNoOwnedFiles(await MainCheckoutsGitAsync("rev-parse", $"{_mainsTree}:factory"));
				break;
			default:
				break;
		}

		await MarkedJobAsync("global.json");
		Diff("M\0.github/workflows/ci.yml\0M\0global.json\0M\0src/UI/Program.cs\0");

		// Act: on another thread and under a time limit, which only a Gate that opens the named pipe runs into
		Outcome<GateRun> outcome = await WithinPipeWaitAsync(
			() => sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken));

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Failures.Should().BeEquivalentTo(
			counts ? Array.Empty<GateFailure>() : [NotNamed(".github/workflows/ci.yml, global.json")]);
		(await ListInGateJsonAsync("protectedChanged")).Should().BeEquivalentTo(
			counts ? [".github/workflows/ci.yml", "global.json"] : Array.Empty<string>());
		(await ListInGateJsonAsync("addedFiles")).Should().BeEquivalentTo(
			counts ? [".github/workflows/ci.yml"] : (string[]?)null);
	}

	// The list gate.cs read is empty when the file was missing at that moment, so GitHub's own list counts too, also
	// for a file the issue names.
	[Theory]
	[InlineData("", "factory/engine/run.cs")]
	[InlineData("factory/engine/run.cs", "factory/engine/run.cs")]
	[InlineData("", "Factory/engine/run.cs")]
	[InlineData("Factory/engine/run.cs", "Factory/engine/run.cs")]
	public async Task GateJobAsync_JobsMayAddFilesAndAFileOnlyGitHubsRecordOwns_StillFailsNamingIt(
		string named, string changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = await GateAddingWithOwnedAsync(OnlyGitHubOwnsTheEngine);
		await MarkedJobAsync(Listed(named));
		Diff($"M\0{changed}\0M\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(changed)]);
		(await ListInGateJsonAsync("addedFiles")).Should().Equal("global.json");
	}

	// No protected path matches one of these by its exact name: a folder in another letter case, and deploy/key.txt,
	// which only gate.issueMustName lists. Each kind of path an unnamed change may not reach is here: the ones every
	// repository keeps back, this one's own, and the owned folder and file. .Claude-old is only close.
	// The issue naming an owned one, as in the last two rows, changes nothing.
	[Theory]
	[InlineData("", ".Claude/settings.json")]
	[InlineData("", ".CLAUDE/settings.local.json")]
	[InlineData("", ".Claude/hooks/on-stop.py")]
	[InlineData("", ".Claude/hooks")]
	[InlineData("", "Factory/workshop.json")]
	[InlineData("", ".GitHub/hooks/pre-push")]
	[InlineData("", "Personal/settings.json")]
	[InlineData("", "deploy/key.txt")]
	[InlineData("", "Factory/bin/tool.sh")]
	[InlineData("", "FACTORY/BIN")]
	[InlineData("", "Factory/engine.json")]
	[InlineData("Factory/bin/tool.sh", "Factory/bin/tool.sh")]
	[InlineData("FACTORY/BIN", "FACTORY/BIN")]
	public async Task GateJobAsync_JobsMayAddFilesAndAKeptBackPathNoProtectedPathMatches_FailsNamingIt(
		string named, string path)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		Diff($"A\0{path}\0A\0.Claude-old/settings.json\0M\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(path)]);
		(await ListInGateJsonAsync("addedFiles")).Should().Equal("global.json");
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal("global.json");
	}

	// It stands for a protected file, so the reviewers are told of it as of any other the issue names.
	[Fact]
	public async Task GateJobAsync_JobsMayAddFilesAndANamedKeptBackPathInAnotherFolderCase_PassesAndListsIt()
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync(".Claude/settings.json");
		Diff("A\0.Claude/settings.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal(".Claude/settings.json");
		(await ListInGateJsonAsync("addedFiles")).Should().BeNull();
	}

	// The setting, not the author's write access, turns both checks on: a job GitHub says may add nothing is held to them
	// too. No protected path stands behind deploy/key.txt, so only the kept-back paths refuse it.
	[Theory]
	[InlineData("", ".Claude/settings.json")]
	[InlineData("", "deploy/key.txt")]
	[InlineData("factory/engine/run.cs", "factory/engine/run.cs")]
	public async Task GateJobAsync_JobsMayAddFilesAndAnUnmarkedJob_StillFailsAKeptBackOrOwnedPath(
		string named, string changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = await GateAddingWithOwnedAsync(OnlyGitHubOwnsTheEngine);
		await ProtectedFilesAsync(Listed(named));
		GhAnswers(Printed("read"));
		Diff($"M\0{changed}\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(changed)]);
	}

	// With the setting off both are judged as before it existed: by protectedPaths alone, and by the owned files gate.cs
	// read alone.
	[Theory]
	[InlineData(false)]
	[InlineData(null)]
	public async Task GateJobAsync_JobsMayAddFilesOffOrLeftOut_JudgesFolderCaseAndOwnedFilesAsBefore(bool? mayAdd)
	{
		// Arrange
		Gate sut = await GateAddingWithOwnedAsync(OnlyGitHubOwnsTheEngine, mayAdd);
		await MarkedJobAsync("factory/engine/run.cs");
		Diff("A\0.Claude/settings.json\0M\0factory/engine/run.cs\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal("factory/engine/run.cs");
	}

	// Sandboxed commands can write the main checkout's config, so one that turns the setting off and empties the list
	// doesn't turn the check off while GitHub's says otherwise. Only GitHub's list keeps either path back, and no
	// protected path stands behind Deploy/key.txt.
	[Theory]
	[InlineData(".GitHub/hooks/pre-push")]
	[InlineData("Deploy/key.txt")]
	public async Task GateJobAsync_JobsMayAddFilesOnlyInGitHubsConfig_StillFailsAKeptBackPathInAnotherFolderCase(
		string changed)
	{
		// Arrange
		Gate sut = GateAdding(mayAdd: null);
		MainCheckoutHas(ConfigAdding(null, false), onGitHub: ConfigAdding(true, false));
		await MarkedJobAsync();
		Diff($"A\0{changed}\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(changed)]);
	}

	// Another name some file system reads as a protected file's, or an entry in the place of a folder above one, counts
	// as that file. intake's list still goes by the exact name, so an issue that names global.json doesn't name
	// Global.json.
	// secrets/** is only in the protectedPaths of GitHub's config.
	[Theory]
	[InlineData("", "Global.json")]
	[InlineData("", ".GitHub/workflows/ci.yml")]
	[InlineData("", "Secrets/note.txt")]
	[InlineData("", "global.j\u017fon")]
	[InlineData("", "\uff50ersonal/notes.md")]
	[InlineData("", "glo\u200cbal.json")]
	[InlineData("", "docs/agents")]
	[InlineData("", "Docs/Agents")]
	[InlineData("", "docs")]
	[InlineData("Global.json", "Global.json")]
	[InlineData("global.json", "Global.json")]
	[InlineData("global.json", "global.j\u017fon")]
	public async Task GateJobAsync_JobsMayAddFilesAndAPathStandingForAProtectedOne_ListsItAsAdded(
		string named, string changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		Diff($"A\0{changed}\0{NearProtectedPaths}M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal(changed);
		(await ListInGateJsonAsync("addedFiles")).Should().BeEquivalentTo(named == changed ? null : new[] { changed });
	}

	// The same paths by an author who can't write. A message shows a hidden character as a space.
	[Theory]
	[InlineData("", "Global.json", "Global.json")]
	[InlineData("", ".GitHub/workflows/ci.yml", ".GitHub/workflows/ci.yml")]
	[InlineData("", "Secrets/note.txt", "Secrets/note.txt")]
	[InlineData("", "global.j\u017fon", "global.j\u017fon")]
	[InlineData("", "\uff50ersonal/notes.md", "\uff50ersonal/notes.md")]
	[InlineData("", "glo\u200cbal.json", "glo bal.json")]
	[InlineData("", "docs/agents", "docs/agents")]
	[InlineData("", "Docs/Agents", "Docs/Agents")]
	[InlineData("", "docs", "docs")]
	[InlineData("global.json", "Global.json", "Global.json")]
	[InlineData("global.json", "global.j\u017fon", "global.j\u017fon")]
	public async Task
		GateJobAsync_JobsMayAddFilesAndAPathStandingForAProtectedOneByAnAuthorWhoCantWrite_FailsNamingIt(
			string named, string changed, string shown)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		GhAnswers(Printed("read"));
		Diff($"A\0{changed}\0{NearProtectedPaths}M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(shown)]);
		(await ListInGateJsonAsync("protectedChanged")).Should().BeEmpty();
		(await GateJsonAsync()).Should().NotContain("addedFiles");
	}

	// Either config turns the comparison on, and only both let a job add a file, so the path is refused.
	[Theory]
	[InlineData("only the handed one, and GitHub's says false")]
	[InlineData("only the handed one, and GitHub has none")]
	[InlineData("only GitHub's")]
	public async Task GateJobAsync_JobsMayAddFilesInOneConfigOnly_FailsAPathStandingForAProtectedOne(string turnsItOn)
	{
		// Arrange
		Gate sut = GateAddingInOneConfig(turnsItOn);
		await MarkedJobAsync();
		Diff("A\0Global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed("Global.json")]);
		(await ListInGateJsonAsync("protectedChanged")).Should().BeEmpty();
	}

	// GitHub's config lists access/** in humanPaths and the list handed to the Gate has logins/**. Who the author is
	// doesn't matter here: the list only says what a person, or the approver, decides on.
	[Theory]
	[InlineData("both", "write", "Access/rules.md")]
	[InlineData("both", "write", "Logins/rules.md")]
	[InlineData("both", "write", "acce\u017fs/rules.md")]
	[InlineData("both", "write", "Access")]
	[InlineData("both", "read", "Access/rules.md")]
	[InlineData("only the handed one, and GitHub's says false", "write", "Access/rules.md")]
	[InlineData("only GitHub's", "write", "Access/rules.md")]
	public async Task GateJobAsync_JobsMayAddFilesAndAPathStandingForAHumanOne_ListsItInHumanPaths(
		string turnsItOn, string permission, string changed)
	{
		// Arrange
		Gate sut = GateAddingInOneConfig(turnsItOn);
		await MarkedJobAsync();
		GhAnswers(Printed(permission));
		string[] listed = changed == "Access" ? [changed] : [changed, "access/exact.md"];
		Diff(string.Concat(
			listed.Concat(["access-old/rules.md", "sub/access/rules.md"]).Select(path => $"A\0{path}\0")));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("humanPaths")).Should().Equal(listed);
	}

	[Theory]
	[InlineData(false, JobTrack.Workshop)]
	[InlineData(null, JobTrack.Workshop)]
	[InlineData(true, JobTrack.Manual)]
	public async Task GateJobAsync_JobsMayAddFilesOffOrAManualJob_ComparesProtectedAndHumanPathsExactly(
		bool? mayAdd, JobTrack track)
	{
		// Arrange
		Gate sut = GateAdding(mayAdd);
		await MarkedJobAsync();
		Folder.WriteJob(Folder.ReadJob().Value! with { Track = track });
		Diff("A\0Global.json\0A\0docs/agents\0A\0Access/rules.md\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("protectedChanged")).Should().BeEmpty();
		(await ListInGateJsonAsync("humanPaths")).Should().BeEmpty();
		(await GateJsonAsync()).Should().NotContain("addedFiles");
	}

	// While nothing says what the Workshop owns, a protected path in another letter case may stand for an owned file.
	[Fact]
	public async Task GateJobAsync_JobsMayAddFilesAndOwnedFilesUnknown_FailsAProtectedPathInAnotherFolderCase()
	{
		// Arrange
		Gate sut = GateAdding();
		MainsTreeIs(null);
		await MarkedJobAsync();
		Diff("M\0Factory/engine/run.cs\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed("Factory/engine/run.cs")]);
	}

	// GitHub's answer when the Gate asks decides, not the mark the move to Spec left on the job, which its own commands
	// can write. A listed file that move recorded needs no such answer. Where no job.json can be read, nothing vouches
	// for the listed file either, and both are refused though the author can write.
	[Theory]
	[InlineData("marked", "read", true)]
	[InlineData("marked", "triage", true)]
	[InlineData("marked", "none", true)]
	[InlineData("marked", null, true)]
	[InlineData("no job.json", "write", false)]
	[InlineData("a job.json that isn't JSON", "write", false)]
	public async Task GateJobAsync_JobsMayAddFilesWithoutTheAuthorsWriteAccess_StillFails(
		string job, string? permission, bool recorded)
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync("global.json");
		GhAnswers(permission is null
			? new CommandResult(1, string.Empty, "gh: octocat is not a user (HTTP 404)\n")
			: Printed(permission));
		string file = Path.Combine(Folder.Path, "job.json");
		switch (job)
		{
			case "no job.json":
				File.Delete(file);
				break;
			case "a job.json that isn't JSON":
				await File.WriteAllTextAsync(file, "not json", TestContext.Current.CancellationToken);
				break;
			default:
				break;
		}

		Diff("M\0global.json\0M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Where(failure => failure.Code == "Gate.ProtectedPath").Should().BeEquivalentTo(
			[NotNamed(recorded ? ".github/workflows/ci.yml" : "global.json, .github/workflows/ci.yml")]);
		(await ListInGateJsonAsync("protectedChanged")).Should().Equal(recorded ? ["global.json"] : []);
		(await GateJsonAsync()).Should().NotContain("addedFiles");
	}

	// The mark is only a record, so a job without it, or that no move to Spec was saved for, adds files all the same.
	[Theory]
	[InlineData("marked", "admin")]
	[InlineData("marked", "write")]
	[InlineData("the latest move has no mark", "write")]
	[InlineData("only an earlier move has the mark", "write")]
	[InlineData("no move to Spec", "write")]
	public async Task GateJobAsync_JobsMayAddFilesAndAnAuthorWhoCanWrite_AddsThemWhateverTheMarkSays(
		string job, string permission)
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync();
		GhAnswers(Printed(permission));
		Job marked = Folder.ReadJob().Value!;
		JobEvent unmarked = marked.History[^1] with { AuthorCanWrite = false };
		Folder.WriteJob(marked with
		{
			History = job switch
			{
				"the latest move has no mark" => [unmarked],
				"only an earlier move has the mark" => [.. marked.History, unmarked],
				"no move to Spec" => [],
				_ => marked.History,
			},
		});
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("addedFiles")).Should().Equal(".github/workflows/ci.yml");
	}

	// Why the author's access couldn't be read, or null where the lookup is cancelled, which is no answer at all.
	[Theory]
	[InlineData("the issue isn't read", "GitHub.Failed: gh: Bad credentials (HTTP 401)")]
	[InlineData("the permission isn't read", "GitHub.Failed: gh: Bad credentials (HTTP 401)")]
	[InlineData("no login", "GitHub.BadResponse: GitHub named no author for #42.")]
	[InlineData("no permission", "GitHub.BadResponse: GitHub gave no permission for octocat.")]
	[InlineData("no repository",
		"GitHub.Failed: factory/config.json names no repository on GitHub, so GitHub isn't asked. "
		+ "Add \"repository\": \"<owner>/<name>\" to it.")]
	[InlineData("an untrusted repository",
		"GitHub.Failed: factory/config.json names octo/other, which WORKSHOP_TRUSTED_REPOSITORIES doesn't list, so "
		+ "GitHub isn't asked. If that's this repository, add it to WORKSHOP_TRUSTED_REPOSITORIES in your shell.")]
	[InlineData("cancelled", null)]
	public async Task GateJobAsync_JobsMayAddFilesAndTheAuthorCantBeRead_FailsSayingSo(string lookup, string? why)
	{
		// Arrange
		CommandResult refused = new(1, string.Empty, "gh: Bad credentials (HTTP 401)\n");
		Gate sut = GateAdding(repository: lookup switch
		{
			"no repository" => null,
			"an untrusted repository" => "octo/other",
			_ => Repository,
		});
		await MarkedJobAsync();
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		switch (lookup)
		{
			case "the issue isn't read":
				GhAnswers(Printed("write"), opened: refused);
				break;
			case "the permission isn't read":
				GhAnswers(refused);
				break;
			case "no login":
				GhAnswers(Printed("write"), opened: Printed(string.Empty));
				break;
			case "no permission":
				GhAnswers(Printed(string.Empty));
				break;
			case "cancelled":
				_gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
					.Returns(Task.FromException<CommandResult>(new OperationCanceledException()));
				break;
			default:
				break;
		}

		// Act
		Task<Outcome<GateRun>> gated = sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		if (why is null)
		{
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gated);
			File.Exists(Path.Combine(Folder.Path, "gate.json")).Should().BeFalse();
			return;
		}

		(await gated).Value!.Failures.Should().BeEquivalentTo([new GateFailure(
			"Gate.ProtectedPath",
			"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: "
			+ ".github/workflows/ci.yml. The issue author's access couldn't be read, so the job could add none: " + why)]);
		(await GateJsonAsync()).Should().NotContain("addedFiles");
		if (lookup.EndsWith("repository", StringComparison.Ordinal))
		{
			_gh.ReceivedCalls().Should().BeEmpty("gh would ask the repository origin names");
		}
	}

	// The endpoints are whole: with {owner} or {repo} left in one, gh would fill it from the checkout's origin.
	[Fact]
	public async Task GateJobAsync_JobsMayAddFiles_AsksForTheAuthorInTheConfigsRepository()
	{
		// Arrange
		Gate sut = GateAdding(trusted: ["Octo/APP"]);
		await MarkedJobAsync();
		Diff("M\0.github/workflows/ci.yml\0M\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		_gh.ReceivedCalls().Select(call => string.Join(' ', (IReadOnlyList<string>)call.GetArguments()[0]!)).Should()
			.Equal(
				"api repos/octo/app/issues/42 --jq .user.login",
				"api repos/octo/app/collaborators/octocat/permission --jq .permission");
	}

	[Theory]
	[InlineData("the setting is off", ".github/workflows/ci.yml")]
	[InlineData("a manual job", ".github/workflows/ci.yml")]
	[InlineData("a config that isn't GitHub's", ".github/workflows/ci.yml")]
	[InlineData("nothing protected", "src/UI/Home.razor")]
	[InlineData("only a listed file", "global.json")]
	[InlineData("only a kept-back file", ".claude/settings.json")]
	[InlineData("only an owned file", "factory/bin/tool.sh")]
	public async Task GateJobAsync_JobsMayAddFilesAndNothingToAdd_DoesntAskWhoOpenedTheIssue(string why, string changed)
	{
		// Arrange
		Gate sut = GateAdding(mayAdd: why != "the setting is off");
		await MarkedJobAsync("global.json");
		if (why == "a manual job")
		{
			Folder.WriteJob(Folder.ReadJob().Value! with { Track = JobTrack.Manual });
		}
		else if (why == "a config that isn't GitHub's")
		{
			MainCheckoutHas(ConfigAdding(true, false) + "\n", onGitHub: ConfigAdding(true, false));
		}

		Diff($"M\0{changed}\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		_gh.ReceivedCalls().Should().BeEmpty();
	}

	// A link in the place of a folder replaces every file under it, however far above the kept-back or owned file it
	// is: only owned files stand under tools, and kept-back ones under factory too. The issue naming it changes nothing
	// for one above an owned file. .claude-old is only close.
	[Theory]
	[InlineData("", ".claude")]
	[InlineData("", ".Claude")]
	[InlineData("", ".GitHub")]
	[InlineData("", "Personal")]
	[InlineData("", "factory")]
	[InlineData("", "Factory")]
	[InlineData("", "vault")]
	[InlineData("", "Vault/Keys")]
	[InlineData("", "tools")]
	[InlineData("", "Tools/run")]
	[InlineData("factory", "factory")]
	[InlineData("tools", "tools")]
	public async Task GateJobAsync_JobsMayAddFilesAndAnEntryAboveAKeptBackPath_FailsNamingIt(string named, string path)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding();
		await MarkedJobAsync(Listed(named));
		Diff($"A\0{path}\0A\0.claude-old\0M\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(path)]);
		(await ListInGateJsonAsync("addedFiles")).Should().Equal("global.json");
	}

	// Some file systems read each of these as the plain name it looks like: a long s, full-width letters, a zero-width
	// character, a Kelvin sign and a sharp s, in a kept-back file, a hook, an owned file and a folder above one.
	[Theory]
	[InlineData(".claude/\u017fettings.json", ".claude/\u017fettings.json")]
	[InlineData("per\u017fonal/settings.json", "per\u017fonal/settings.json")]
	[InlineData("\uff50ersonal/settings.json", "\uff50ersonal/settings.json")]
	[InlineData(".claude/set\u200ctings.json", ".claude/set tings.json")]
	[InlineData(".claude/hoo\u212as/x.py", ".claude/hoo\u212as/x.py")]
	[InlineData("deploy/pa\u00df.txt", "deploy/pa\u00df.txt")]
	[InlineData("\uff46actory/bin/tool.sh", "\uff46actory/bin/tool.sh")]
	[InlineData(".\uff43laude", ".\uff43laude")]
	public async Task GateJobAsync_JobsMayAddFilesAndALookAlikeOfAKeptBackPath_FailsNamingIt(string path, string shown)
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync();
		Diff($"A\0{path}\0M\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(shown)]);
		(await ListInGateJsonAsync("addedFiles")).Should().Equal("global.json");
	}

	// Half a surrogate pair is no text Unicode can normalize, so such a name is compared by letter case alone.
	[Fact]
	public void StandingFor_ANameThatIsntValidUnicode_ComparesItByLetterCaseAlone()
	{
		// Arrange
		string half = ((char)0xD800).ToString();
		string otherHalf = ((char)0xDC00).ToString();

		// Act
		IReadOnlyList<string> standing = ProtectedPaths.StandingFor(
			[".claude/hooks/**", $"rules/{half}.md"],
			[$".Claude/hooks/{half}.py", $"notes/{half}.md", $"rules/{otherHalf}.md"]);

		// Assert
		standing.Should().Equal($".Claude/hooks/{half}.py");
	}

	// An owned file, or one gate.issueMustName lists, may hold such a character itself, and a capital sharp s is one too.
	[Theory]
	[InlineData("stra\u00dfe/**", "STRASSE/x.txt")]
	[InlineData("\uff50ersonal/set\u200ctings.json", "Personal/settings.json")]
	[InlineData("strasse/**", "STRA\u1e9eE/x.txt")]
	public void StandingFor_ALookAlikeCharacterInThePatternOrThePath_ReadsBothAsThePlainName(string pattern, string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> standing = ProtectedPaths.StandingFor([pattern], [path, "street/x.txt"]);

		// Assert
		standing.Should().Equal(path);
	}

	// A folder's own wildcard matches one there, and a pattern that starts with one names no folder to stand above it.
	[Theory]
	[InlineData("vault/*/key.txt", "vault", true)]
	[InlineData("vault/*/key.txt", "vault/prod", true)]
	[InlineData("vault/**/key.txt", "vault", true)]
	[InlineData("vault/**/key.txt", "vault/notes.md", false)]
	[InlineData("**/keys/key.txt", "notes.md", false)]
	[InlineData("*/key.txt", "notes.md", false)]
	public void StandingFor_AnEntryAboveAPatternWithAWildcard_StandsForItOnlyBelowANamedFolder(
		string pattern, string path, bool stands)
	{
		// Arrange

		// Act
		IReadOnlyList<string> standing = ProtectedPaths.StandingFor([pattern], [path]);

		// Assert
		standing.Should().Equal(stands ? [path] : []);
	}

	// The compatibility form of \u2100 is a/c, whose slash a * doesn't match, so the name as it is has to count too.
	[Fact]
	public void StandingFor_AnExactMatchWhosePlainNameHoldsASlash_StillStandsForIt()
	{
		// Arrange
		const string path = "notes/\u2100.md";

		// Act
		IReadOnlyList<string> standing = ProtectedPaths.StandingFor(["notes/*.md"], [path]);

		// Assert
		standing.Should().Equal(path);
	}

	// What gate.cs read turns the checks on though GitHub's config doesn't, and its own list counts whatever GitHub's
	// config says. The exact letter case of factory/bin is one the older check of a listed file already refuses.
	[Theory]
	[InlineData("says false", "", ".Claude/settings.json")]
	[InlineData("says false", "factory/Bin/tool.sh", "factory/Bin/tool.sh")]
	[InlineData("says false", "", "deploy/handed.txt")]
	[InlineData("isn't there", "", ".Claude/settings.json")]
	[InlineData("isn't there", "factory/Bin/tool.sh", "factory/Bin/tool.sh")]
	[InlineData("isn't there", "", "deploy/handed.txt")]
	[InlineData("says true", "", "deploy/handed.txt")]
	public async Task GateJobAsync_JobsMayAddFilesOnlyInTheHandedSettings_StillFailsAKeptBackOrOwnedPath(
		string onGitHub, string named, string changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		Gate sut = GateAdding(handedMustName: ["deploy/handed.txt"]);
		if (onGitHub == "says false")
		{
			MainCheckoutHas(ConfigAdding(true, false), onGitHub: ConfigAdding(false, false));
		}
		else if (onGitHub == "isn't there")
		{
			_origin.Answer = Outcome<OriginMain>.Ok(
				new OriginMain(Head, new Dictionary<string, string>(), _mainsTree));
		}

		await MarkedJobAsync(Listed(named));
		Diff($"A\0{changed}\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEquivalentTo([NotNamed(changed)]);
	}

	// GitHub would say the issue's author can write, so the track alone has to keep the list out.
	[Fact]
	public async Task GateJobAsync_JobsMayAddFilesOnAManualJob_ListsNothingAsAdded()
	{
		// Arrange
		Gate sut = GateAdding();
		await MarkedJobAsync();
		Folder.WriteJob(Folder.ReadJob().Value! with { Track = JobTrack.Manual });
		Diff("M\0.github/workflows/ci.yml\0M\0.claude/settings.json\0A\0.Claude/settings.json\0"
			+ "M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().BeEmpty();
		(await ListInGateJsonAsync("protectedChanged")).Should()
			.Equal(".github/workflows/ci.yml", ".claude/settings.json");
		(await GateJsonAsync()).Should().NotContain("addedFiles");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(null)]
	public async Task GateJobAsync_PushWithOnlyAnAddedFileWhereAPersonReviews_HoldsIt(bool? personReviews)
	{
		// Arrange
		Gate sut = GateAdding(personReviews: personReviews);
		await MarkedJobAsync();
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = false, Held = true, ErrorCode = (string?)null });
		Folder.ReadGate().Value!.Held.Should().BeTrue();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// The go-ahead was given on global.json, which the issue names, and ci.yml, which the job added, each at version 1.
	[Theory]
	[InlineData("the same changes", true)]
	[InlineData("the added file changed since", false)]
	[InlineData("another file added since", false)]
	public async Task GateJobAsync_PushWithAGoAheadOnAnAddedFile_PushesOnlyTheChangesThePersonSaw(
		string since, bool pushed)
	{
		// Arrange
		Gate sut = GateAdding(personReviews: true);
		await MarkedJobAsync("global.json");
		GoAhead(Head, "global.json@1|.github/workflows/ci.yml@1");
		PatchByFiles(changedSince: since == "the added file changed since" ? CiPath : null);
		Diff("M\0.github/workflows/ci.yml\0M\0global.json\0M\0src/UI/Program.cs\0"
			+ (since == "another file added since" ? "A\0factory/notes.md\0" : string.Empty));
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = pushed, Held = !pushed, ErrorCode = (string?)null });
		await _git.Received(pushed ? 1 : 0).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_PushWithOnlyAnAddedFileWhereNoPersonReviews_PushesIt()
	{
		// Arrange
		Gate sut = GateAdding(personReviews: false);
		await MarkedJobAsync();
		Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(Issue, false, true, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new { Passed = true, Pushed = true, Held = false, ErrorCode = (string?)null });
		(await GateJsonAsync()).Should().NotContain("\"held\"");
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == "push"), Arg.Any<CancellationToken>());
	}

	// What git mktree names a tree that holds only an empty README.md.
	private const string TreeWithNoOwnedFiles = "f93e3a1a1525fb5b91020da86e44810c87a2d7bc";
	// Added files whose names only start or end like a protected one's, or resemble none.
	private const string NearProtectedPaths =
		"A\0Global.json.bak\0A\0sub/Global.json\0A\0docs/agents-old/x.md\0A\0docs-old\0A\0docs/größe.md\0";
	private const string OnlyGitHubOwnsTheEngine = "{ \"owned\": [null, \"\", \"factory/engine/\"] }\n";
	private const string OwnedRecord = "{\n\t\"owned\": [\"factory/bin/\"]\n}\n";

	private string? _mainsTree;

	private string MainCheckoutsOwned => Path.Combine(_root.Path, "factory", "workshop.json");

	private Task WriteOwnedAsync(string content)
	{
		return File.WriteAllTextAsync(MainCheckoutsOwned, content, TestContext.Current.CancellationToken);
	}

	// GitHub's answer for main, with this id for its tree.
	private void MainsTreeIs(string? tree)
	{
		_mainsTree = tree;
		_origin.Answer = Outcome<OriginMain>.Ok(_origin.Answer.Value! with { Tree = tree });
	}

	// GateAdding in a main checkout that is a real repository, with this factory/workshop.json, or none, in it and in
	// the tree GitHub's main names.
	private async Task<Gate> GateAddingWithOwnedAsync(string? record, bool? mayAdd = true)
	{
		Gate sut = GateAdding(mayAdd);
		ProcessCommandRunner real = new("git");
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("ls-tree")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(call => real.RunAsync(
				call.Arg<IReadOnlyList<string>>(), call.Arg<IReadOnlyDictionary<string, string>>(),
				call.Arg<CancellationToken>()));
		await MainCheckoutsGitAsync("init", "--quiet");
		await MainCheckoutsGitAsync("add", "factory/config.json");
		if (record is not null)
		{
			await WriteOwnedAsync(record);
			await MainCheckoutsGitAsync("add", "factory/workshop.json");
		}

		MainsTreeIs(await MainCheckoutsGitAsync("write-tree"));
		return sut;
	}

	// git's answer for this tree: a listing of one with no factory folder, and so with no factory/workshop.json.
	private void ListsNoOwnedFiles(string tree)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args[1] == _root.Path && args.Contains("ls-tree") && args[args.Count - 1] == tree),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(
				0, "100644 blob e69de29bb2d1d6434b8b29ae775ad8c2e48c5391\tREADME.md\0", string.Empty));
	}

	private async Task<string> MainCheckoutsGitAsync(params string[] args)
	{
		CommandResult result = await new ProcessCommandRunner("git").RunAsync(
			["-C", _root.Path, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output.Trim();
	}

	// A Gate that protects the agents' files too and is handed gate.jobsMayAddFiles, or no gate settings at all, in a
	// main checkout whose config is GitHub's and says the same, beside a gate.issueMustName the Gate isn't handed.
	// GitHub's main has no factory/workshop.json.
	// Its gh says that octocat, who can write, opened the issue; without handsInGh, it gets the person's own.
	internal Gate GateAdding(
		bool? mayAdd = true, bool? personReviews = false, string? repository = Repository,
		IReadOnlyList<string>? trusted = null, IReadOnlyList<string>? handedMustName = null, bool handsInGh = true)
	{
		GhAnswers(Printed("write"));
		_mainsTree = TreeWithNoOwnedFiles;
		ListsNoOwnedFiles(TreeWithNoOwnedFiles);
		string config = ConfigAdding(mayAdd, personReviews, repository);
		MainCheckoutHas(config, onGitHub: config);
		return new Gate(
			_git, _branches, _checks,
			["factory/**", "global.json", ".github/**", "**/.claude/**", "personal/**", "docs/agents/**"], ["logins/**"],
			_folders, new FixedTime(FixedTime.Noon), _origin,
			mayAdd is bool on ? new GateSettings { JobsMayAddFiles = on, IssueMustName = handedMustName ?? [] } : null,
			ownedFiles: ["factory/bin/", "factory/engine.json", "tools/run/"], protectedPatch: _patch, scripts: _scripts,
			scratchFolder: _scratch.Path,
			branchPush: new GitBranchPush(_git, Repository, [Repository], _pushes.Path),
			personReviewsProtected: personReviews ?? true, gh: handsInGh ? _gh : null,
			trustedRepositories: handsInGh ? trusted ?? [Repository] : null);
	}

	// GateAdding with the setting on in both configs, or in only one of the handed settings and GitHub's.
	private Gate GateAddingInOneConfig(string turnsItOn)
	{
		Gate sut = GateAdding(mayAdd: turnsItOn == "only GitHub's" ? null : true);
		switch (turnsItOn)
		{
			case "only the handed one, and GitHub's says false":
				MainCheckoutHas(ConfigAdding(true, false), onGitHub: ConfigAdding(false, false));
				break;
			case "only the handed one, and GitHub has none":
				_origin.Answer = Outcome<OriginMain>.Ok(
					new OriginMain(Head, new Dictionary<string, string>(), _mainsTree));
				break;
			case "only GitHub's":
				MainCheckoutHas(ConfigAdding(null, false), onGitHub: ConfigAdding(true, false));
				break;
			default:
				break;
		}

		return sut;
	}

	// What gh prints for who opened issue 42 in octo/app, octocat unless a test says otherwise, and for that login's
	// permission there. Any other call is one no test expects, and fails.
	private void GhAnswers(CommandResult permission, CommandResult? opened = null)
	{
		_gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => string.Join(' ', call.Arg<IReadOnlyList<string>>()) switch
			{
				"api repos/octo/app/issues/42 --jq .user.login" => opened ?? Printed("octocat"),
				"api repos/octo/app/collaborators/octocat/permission --jq .permission" => permission,
				string other => new CommandResult(1, string.Empty, $"unexpected: gh {other}\n"),
			});
		_gh.ClearReceivedCalls();
	}

	private static CommandResult Printed(string line)
	{
		return new CommandResult(0, line + "\n", string.Empty);
	}

	// A whole config with these settings, each left out when it's null, and with the gate section the paths it keeps
	// back. It protects and lists for a person a folder each that the lists handed to the Gate leave out.
	private static string ConfigAdding(bool? mayAdd, bool? personReviews, string? repository = Repository)
	{
		const string saysFalse = "\"personReviewsProtected\": false,";
		const string keptBack =
			"\"issueMustName\": [\".github/hooks/**\", \"personal/settings.json\", \"deploy/key.txt\", "
			+ "\"deploy/pass.txt\", \"vault/keys/prod.txt\"]";
		string gate = mayAdd is bool on
			? $"\"gate\": {{ {keptBack}, \"jobsMayAddFiles\": {(on ? "true" : "false")} }},"
			: string.Empty;
		string review = personReviews is bool reviews
			? $"\"personReviewsProtected\": {(reviews ? "true" : "false")},"
			: string.Empty;
		string asked = repository is null ? string.Empty : $"\"repository\": \"{repository}\",";
		return ConfigWithoutAPersonsReview.Replace(saysFalse, gate + review + asked, StringComparison.Ordinal)
			.Replace("[ \"factory/**\" ]", "[ \"factory/**\", \"secrets/**\" ]", StringComparison.Ordinal)
			.Replace("\"humanPaths\": []", "\"humanPaths\": [ \"access/**\" ]", StringComparison.Ordinal);
	}

	// A Workshop job whose move to Spec checked these files and found that the issue's author can write.
	internal async Task MarkedJobAsync(params string[] files)
	{
		await ProtectedFilesAsync(files);
		Job job = Folder.ReadJob().Value!;
		Folder.WriteJob(job with { History = [job.History[^1] with { AuthorCanWrite = true }] });
	}

	internal static GateFailure NotNamed(string files)
	{
		return new GateFailure(
			"Gate.ProtectedPath",
			$"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: {files}.");
	}

	// The protected changes' id as the files it was asked for, each with its version, so a file left out, or a change to
	// one, gives another id.
	private void PatchByFiles(string? changedSince)
	{
		_patch.ReadAsync(
				Worktree, Arg.Any<string>(), Head, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<string>.Ok(string.Join(
				'|', call.Arg<IReadOnlyList<string>>().Select(file => $"{file}@{(file == changedSince ? 2 : 1)}"))));
	}

	// A list of gate.json by its name there, or null when the file doesn't have it.
	internal async Task<string?[]?> ListInGateJsonAsync(string name)
	{
		using JsonDocument report = JsonDocument.Parse(await GateJsonAsync());
		return report.RootElement.TryGetProperty(name, out JsonElement list)
			? [.. list.EnumerateArray().Select(entry => entry.GetString())]
			: null;
	}

	private Task<string> ReadRecordAsync()
	{
		return File.ReadAllTextAsync(RecordPath, TestContext.Current.CancellationToken);
	}
}

// A Gate that is handed neither a gh nor the trusted repositories, as gate.cs builds it, so it takes both from this
// process's environment. The Gate and its job are GateTests' own.
[Collection(typeof(SetsTheEnvironment))]
public sealed class GateInheritedEnvironmentTests : IDisposable
{
	private readonly GateTests _job = new();
	private readonly TempDirectory _programs = new();
	private readonly string? _path = Environment.GetEnvironmentVariable("PATH");
	private readonly string? _trusted = Environment.GetEnvironmentVariable("WORKSHOP_TRUSTED_REPOSITORIES");

	private string Ran => Path.Combine(_programs.Path, "ran");

	public void Dispose()
	{
		Environment.SetEnvironmentVariable("PATH", _path);
		Environment.SetEnvironmentVariable("WORKSHOP_TRUSTED_REPOSITORIES", _trusted);
		_job.Dispose();
		_programs.Dispose();
	}

	[Theory]
	[InlineData("octo/app", true)]
	[InlineData("octo/other", false)]
	public async Task GateJobAsync_JobsMayAddFilesWithNoRunnerHandedIn_AsksThePersonsGh(string trusted, bool added)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		await PersonsGhAsync();
		Environment.SetEnvironmentVariable("PATH", _programs.Path + Path.PathSeparator + _path);
		Environment.SetEnvironmentVariable("WORKSHOP_TRUSTED_REPOSITORIES", trusted);
		Gate sut = _job.GateAdding(handsInGh: false);
		await _job.MarkedJobAsync();
		_job.Diff("M\0.github/workflows/ci.yml\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateRun> outcome = await sut.GateJobAsync(
			GateTests.Issue, false, false, TestContext.Current.CancellationToken);

		// Assert
		GateFailure refused = GateTests.NotNamed(".github/workflows/ci.yml");
		outcome.Value!.Failures.Should().BeEquivalentTo(added
			? Array.Empty<GateFailure>()
			: [refused with
			{
				Message = refused.Message + " The issue author's access couldn't be read, so the job could add none: "
					+ "GitHub.Failed: factory/config.json names octo/app, which WORKSHOP_TRUSTED_REPOSITORIES doesn't list, "
					+ "so GitHub isn't asked. If that's this repository, add it to WORKSHOP_TRUSTED_REPOSITORIES in your "
					+ "shell.",
			}]);
		(await _job.ListInGateJsonAsync("addedFiles")).Should().BeEquivalentTo(
			added ? [".github/workflows/ci.yml"] : (string[]?)null);
		File.Exists(Ran).Should().Be(added);
	}

	// A gh that answers who opened the issue and that login's permission, by their exact endpoints, and nothing else,
	// and leaves a file that says it ran.
	private async Task PersonsGhAsync()
	{
		string gh = Path.Combine(_programs.Path, "gh");
		await File.WriteAllTextAsync(
			gh,
			$"""
			#!/bin/sh
			: > '{Ran}'
			case "$*" in
			'api repos/octo/app/issues/42 --jq .user.login') echo octocat ;;
			'api repos/octo/app/collaborators/octocat/permission --jq .permission') echo write ;;
			*) echo "unexpected: gh $*" >&2; exit 1 ;;
			esac

			""",
			TestContext.Current.CancellationToken);
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(gh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}
	}
}
