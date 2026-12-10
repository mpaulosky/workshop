// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Gates;

public sealed class GateTests : IDisposable
{
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
	private const string Base = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";

	private readonly TempDirectory _worktree = new();
	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly ICommandRunner _checks = Substitute.For<ICommandRunner>();
	private readonly IBranchChanges _branches = Substitute.For<IBranchChanges>();
	private BranchChanges _changes = new(
		Head,
		Base,
		Clean: true,
		GitDiff.ParseNameStatus("M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/ProgramTests.cs\0"),
		[
			new BranchCommit("t1", ["tests/UI.Tests.Unit/ProgramTests.cs"]),
			new BranchCommit("c1", ["src/UI/Program.cs", "tests/UI.Tests.Unit/ProgramTests.cs"]),
		]);
	private readonly Gate _sut;
	private TestBaseline? _baseline = new(Base, 10);
	private GateJob _job = new(JobKind.Feature, Ui: false, Merge: false);

	public GateTests()
	{
		_sut = new Gate(_git, _branches, _checks, ["factory/**", "global.json"]);
		Git("status", new CommandResult(0, string.Empty, string.Empty));
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ => Outcome<BranchChanges>.Ok(_changes));
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, PassingChecks(6, 4), string.Empty));
	}

	private string Worktree => _worktree.Path;

	public void Dispose()
	{
		_worktree.Dispose();
	}

	[Fact]
	public async Task RunAsync_CleanBranchWithPassingChecks_PassesAtTheHead()
	{
		// Arrange

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Head, Passed = true, Failures = Array.Empty<GateFailure>() });
	}

	[Fact]
	public async Task RunAsync_Checks_RunsTheMainCopyInTheWorktreeAndKeepsItsOutput()
	{
		// Arrange
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "out\n", "err\n"));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "--in", Worktree })),
			Arg.Any<CancellationToken>());
		outcome.Value!.Log.Should().Be("out\n\n==> standard error\nerr\n");
	}

	[Fact]
	public async Task RunAsync_Worktree_ReadsItsBranchOnceAndCallsNoGit()
	{
		// Arrange

		// Act
		await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		await _branches.Received(1).ReadAsync(Worktree, Arg.Any<CancellationToken>());
		await _git.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_ProtectedPathsChanged_FailsNamingThemAndStillRunsTheChecks()
	{
		// Arrange
		Diff("M\0factory/checks.sh\0D\0global.json\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure("Gate.ProtectedPath", "The job changed protected paths: factory/checks.sh, global.json."));
		await _checks.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_ChecksFail_FailsWithTheirExitCode()
	{
		// Arrange
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, "error CS1002\n", string.Empty));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure("Gate.ChecksFailed", "factory/checks.sh exited with 1; see gate.log."));
		outcome.Value.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_UncommittedChanges_IsRefusedWithoutRunningTheChecks()
	{
		// Arrange
		_changes = _changes with { Clean = false };

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.DirtyWorktree");
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_BranchCannotBeRead_IsRefusedAsGitFailedWithItsError()
	{
		// Arrange
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Fail("Git.Failed", "fatal: bad revision 'origin/main...HEAD'"));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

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
	public async Task RunAsync_CodeChangedBeforeATestCommit_FailsAsNotTestFirst(string first, string second)
	{
		// Arrange
		Commit("t1", first);
		Commit("c1", second);

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NotTestFirst", "Commit t1 changes src/ before any commit changes tests/; commit the tests first."));
	}

	[Fact]
	public async Task RunAsync_NoCodeChange_NeedsNoTestCommitOrCoverage()
	{
		// Arrange
		Diff("M\0docs/notes.md\0");
		Commits(("d1", "docs/notes.md\0"));
		File.Delete(CoveragePath);

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task RunAsync_ChangedFileUnderCovered_FailsNamingItsCoverage()
	{
		// Arrange
		Diff("M\0src/UI/Program.cs\0A\0src/UI/Other.cs\0");
		Coverage(("src/UI/Program.cs", [1, 0, 0, 0]), ("src/UI/Other.cs", [1, 1, 1, 1, 0]), ("src/UI/Untouched.cs", [0]));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.LowCoverage", "Line coverage of these changed files is under 80%: src/UI/Program.cs (25%)."));
	}

	[Fact]
	public async Task RunAsync_FileUnderSeveralClasses_CountsEachLineOnce()
	{
		// Arrange
		Coverage(("src/UI/Program.cs", [1, 1, 1, 1, 0]), ("src/UI/Program.cs", [1, 1, 1, 1, 0]));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task RunAsync_DeletedCodeFile_IsNotJudgedForCoverage()
	{
		// Arrange
		Diff("D\0src/UI/Old.cs\0M\0src/UI/Program.cs\0");

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Fact]
	public async Task RunAsync_NoCoverageReportAfterPassingChecks_FailsAsNoCoverage()
	{
		// Arrange
		File.Delete(CoveragePath);

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NoCoverage", "checks.sh passed but wrote no TestResults/coverage/Cobertura.xml."));
	}

	[Fact]
	public async Task RunAsync_ChecksFailed_DoesNotJudgeCoverage()
	{
		// Arrange
		File.Delete(CoveragePath);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.ChecksFailed");
	}

	[Fact]
	public async Task RunAsync_FewerTestsThanMain_FailsAsFewerTests()
	{
		// Arrange
		_baseline = new TestBaseline(Base, 11);

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.FewerTests", $"10 tests ran, but main ran 11 at {Base}; a job never removes tests."));
	}

	[Fact]
	public async Task RunAsync_TestCount_SumsEveryProjectsTotal()
	{
		// Arrange

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Tests.Should().Be(10);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RunAsync_NoBaselineForTheBranchsBase_FailsAsNoBaseline(bool atAnotherCommit)
	{
		// Arrange
		_baseline = atAnotherCommit ? new TestBaseline("0123456789abcdef0123456789abcdef01234567", 10) : null;

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(new GateFailure(
			"Gate.NoBaseline",
			$"No test count for main at {Base}, where the branch starts; run gate.cs --baseline on main there."));
	}

	[Fact]
	public async Task RunAsync_ChecksFailed_DoesNotJudgeTheTestCount()
	{
		// Arrange
		_baseline = null;
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.ChecksFailed");
	}

	[Fact]
	public async Task BaselineAsync_CleanMain_CountsItsTestsAtItsHead()
	{
		// Arrange
		Git("rev-parse", new CommandResult(0, Head + "\n" + Head + "\n", string.Empty));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new TestBaseline(Head, 10));
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "-C", Worktree, "rev-parse", "HEAD", "origin/main" })),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task BaselineAsync_CheckoutNotAtOriginMain_IsRefused()
	{
		// Arrange
		Git("rev-parse", new CommandResult(0, Head + "\n" + Base + "\n", string.Empty));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.NotOnMain");
	}

	[Theory]
	[InlineData(" M README.md\n", 0, "Gate.DirtyWorktree")]
	[InlineData("", 1, "Gate.ChecksFailed")]
	public async Task BaselineAsync_DirtyOrFailing_IsRefused(string status, int checksExitCode, string errorCode)
	{
		// Arrange
		Git("status", new CommandResult(0, status, string.Empty));
		Git("rev-parse", new CommandResult(0, Head + "\n" + Head + "\n", string.Empty));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(checksExitCode, PassingChecks(6, 4), string.Empty));

		// Act
		Outcome<TestBaseline> outcome = await _sut.BaselineAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(errorCode);
	}

	[Fact]
	public async Task PushAsync_Worktree_PushesItsBranchToOrigin()
	{
		// Arrange
		Git("push", new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<bool> outcome = await _sut.PushAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "-C", Worktree, "push", "-u", "origin", "HEAD" })),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task PushAsync_PushRejected_FailsWithGitsError()
	{
		// Arrange
		Git("push", new CommandResult(1, string.Empty, "! [rejected] HEAD -> feature/42-x (fetch first)\n"));

		// Act
		Outcome<bool> outcome = await _sut.PushAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Gate.PushFailed",
			Message = "! [rejected] HEAD -> feature/42-x (fetch first)",
		});
	}

	[Theory]
	[InlineData(null)]
	[InlineData(JobKind.Feature)]
	[InlineData(JobKind.Change)]
	[InlineData(JobKind.Fix)]
	public async Task RunAsync_KindThatAddsTests_MustCommitThemFirst(JobKind? kind)
	{
		// Arrange
		_job = _job with { Kind = kind };
		Commit("t1", "src/UI/Program.cs\0");

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Select(failure => failure.Code).Should().Equal("Gate.NotTestFirst");
	}

	[Fact]
	public async Task RunAsync_RefactorWithoutTestChanges_NeedsNoTestCommit()
	{
		// Arrange
		_job = _job with { Kind = JobKind.Refactor };
		Diff("M\0src/UI/Program.cs\0");
		Commits(("c1", "src/UI/Program.cs\0"));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Passed.Should().BeTrue();
	}

	[Theory]
	[InlineData(JobKind.Refactor, "M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/NewTests.cs\0",
		"A refactor job changes no tests, but this one changed: tests/UI.Tests.Unit/NewTests.cs.")]
	[InlineData(JobKind.TestFix, "M\0tests/UI.Tests.Unit/ProgramTests.cs\0D\0src/UI/Old.cs\0",
		"A test-fix job changes no app code, but this one changed: src/UI/Old.cs.")]
	public async Task RunAsync_ChangeTheKindForbids_FailsAsKindViolation(JobKind kind, string diff, string message)
	{
		// Arrange
		_job = _job with { Kind = kind };
		Diff(diff);

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.KindViolation")
			.Which.Message.Should().Be(message);
	}

	[Fact]
	public async Task RunAsync_Merge_RunsTheSlowTierToo()
	{
		// Arrange
		_job = _job with { Merge = true };

		// Act
		await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "--merge", "--in", Worktree })),
			Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RunAsync_ReceivedSnapshotCommitted_FailsWhateverTheSurfaces(bool ui)
	{
		// Arrange
		_job = _job with { Ui = ui };
		Diff("M\0src/UI/Program.cs\0A\0tests/UI.Tests.E2E/HomeTests.Home_Light.received.png\0");

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().ContainSingle(failure => failure.Code == "Gate.ReceivedSnapshot")
			.Which.Message.Should().Contain("tests/UI.Tests.E2E/HomeTests.Home_Light.received.png");
	}

	[Theory]
	[InlineData("M", false, true)]
	[InlineData("A", false, true)]
	[InlineData("D", false, true)]
	[InlineData("M", true, false)]
	public async Task RunAsync_SnapshotBaselineChanged_FailsUnlessIntakeFlaggedUi(string status, bool ui, bool fails)
	{
		// Arrange
		_job = _job with { Ui = ui };
		Diff($"M\0src/UI/Program.cs\0{status}\0tests/UI.Tests.E2E/HomeTests.Home_Dark.verified.png\0");

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, _baseline, _job, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Any(failure => failure.Code == "Gate.SnapshotChanged").Should().Be(fails);
	}

	// What checks.sh prints for each test project Microsoft.Testing.Platform runs.
	private static string PassingChecks(params int[] totals)
	{
		return string.Concat(totals.Select(total => $"Test run summary: Passed!\n  total: {total}\n  failed: 0\n"));
	}

	private string CoveragePath => Path.Combine(Worktree, "TestResults", "coverage", "Cobertura.xml");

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

	// The branch's changed files, written as git diff -z --name-status prints them.
	private void Diff(string nameStatus)
	{
		_changes = _changes with { Changed = GitDiff.ParseNameStatus(nameStatus) };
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

	private void Git(string command, CommandResult result)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Count > 2 && args[2] == command), Arg.Any<CancellationToken>())
			.Returns(result);
	}
}
