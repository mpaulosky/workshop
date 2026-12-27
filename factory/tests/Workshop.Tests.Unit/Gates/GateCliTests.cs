// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.RegularExpressions;

using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Gates;

public sealed class GateCliTests : IDisposable
{
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";

	private readonly TempDirectory _root = new();
	private readonly TempDirectory _pushes = new();
	private readonly TempDirectory _scratch = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly ICommandRunner _checks = Substitute.For<ICommandRunner>();
	private readonly FixedOrigin _origin = FixedOrigin.At(Head);
	private readonly GateCli _cli;

	public GateCliTests()
	{
		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Head + "\n", string.Empty));
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse") && args.Contains("origin/main")),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Head + "\n" + Head + "\n", string.Empty));
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("merge-base")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Head + "\n", string.Empty));
		// The branch's object reads, which run with their own variables.
		_git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("merge-base")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Head + "\n", string.Empty));
		// The worktree is on the job's own branch, which a push asks for.
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args[1] == Path.Combine(_root.Path, ".worktrees", "42") && args.Contains("symbolic-ref")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "refs/heads/feature/42-x\n", string.Empty));
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Head + "\n", string.Empty));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "  total: 5\n", string.Empty));
		_cli = new GateCli(
			new Gate(
				_git, new GitBranchChanges(_git), _checks, ["factory/**"], [], new JobFolders(_root.Path),
				new FixedTime(FixedTime.Noon), _origin, scripts: _checks, scratchFolder: _scratch.Path,
				branchPush: TrustedPush()),
			_output,
			_error);
		Directory.CreateDirectory(JobFolder);
		// A Workshop job's spec, whose only criterion asks for no Fails if row.
		File.WriteAllText(
			Path.Combine(JobFolder, "spec.md"),
			"## Acceptance criteria\n\n1. One.\n   Test: unproven by the tests this job may touch\n");
	}

	// A CLI over a branch that changes factory/ci.yml, a protected file, with its tests first.
	private GateCli WithBranch()
	{
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		Directory.CreateDirectory(JobFolder);
		IBranchChanges branches = Substitute.For<IBranchChanges>();
		BranchChanges changes = new(
			Head,
			Head,
			Clean: true,
			GitDiff.ParseNameStatus("M\0factory/ci.yml\0"),
			[new BranchCommit("c1", ["factory/ci.yml"])],
			[]);
		branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Ok(changes));
		return new GateCli(
			new Gate(
				_git, branches, _checks, ["factory/**"], [], new JobFolders(_root.Path), new FixedTime(FixedTime.Noon),
				_origin, branchPush: TrustedPush()),
			_output,
			_error);
	}

	// The push for a repository the tests trust, through the substituted git, which answers its commands too.
	private GitBranchPush TrustedPush()
	{
		return new GitBranchPush(_git, GitBranchPushTests.Repository, [GitBranchPushTests.Repository], _pushes.Path);
	}

	private string JobFolder => Path.Combine(_root.Path, "factory", "jobs", "42");

	private string BaselinePath => Path.Combine(_root.Path, "factory", "jobs", "main-tests.json");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
		_pushes.Dispose();
		_scratch.Dispose();
	}

	[Fact]
	public async Task RunAsync_Pass_WritesTheReportAndLogAndExitsZero()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_output.GetStringBuilder().Clear();

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"PASS 42 at {Head}{Environment.NewLine}");
		(await File.ReadAllTextAsync(Path.Combine(JobFolder, "gate.log"), TestContext.Current.CancellationToken))
			.Should().Be("  total: 5\n");
		(await File.ReadAllTextAsync(Path.Combine(JobFolder, "gate.json"), TestContext.Current.CancellationToken))
			.Should().Contain("\"passed\": true").And.Contain(Head).And.Contain("2026-12-06T12:00:00+00:00");
	}

	[Fact]
	public async Task RunAsync_AgainAtAPassedHead_SaysItReusedTheChecksAndExitsZero()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);
		_output.GetStringBuilder().Clear();

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"PASS 42 at {Head}{Environment.NewLine}"
			+ $"REUSED 42 checks from 2026-12-06T12:00:00Z: same head and main{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_Failure_PrintsEachFailureAndExitsOne()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(2, string.Empty, string.Empty));

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().Be(
			$"FAIL 42 at {Head}{Environment.NewLine}Gate.ChecksFailed: factory/checks.sh exited with 2; see gate.log.{Environment.NewLine}");
		(await File.ReadAllTextAsync(Path.Combine(JobFolder, "gate.json"), TestContext.Current.CancellationToken))
			.Should().Contain("\"passed\": false");
	}

	[Fact]
	public async Task RunAsync_NoWorktree_IsRefused()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Gate.NoWorktree");
	}

	[Fact]
	public async Task RunAsync_Baseline_RecordsMainsTestCountAtItsHead()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"BASELINE 5 tests at {Head}{Environment.NewLine}");
		(await File.ReadAllTextAsync(BaselinePath, TestContext.Current.CancellationToken))
			.Should().Contain("\"tests\": 5").And.Contain(Head);
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.Count == 1 && args[0].EndsWith(Path.Combine("factory", "checks.sh"), StringComparison.Ordinal)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_BaselineWithTheSameTreeRecorded_SaysItReusedTheCountAndExitsZero()
	{
		// Arrange
		const string Tree = "0123456789abcdef0123456789abcdef01234567";
		using TempDirectory tested = new();
		await File.WriteAllTextAsync(
			Path.Combine(tested.Path, "workshop-tested-tree"), $"{Tree} 57\n", TestContext.Current.CancellationToken);
		FixedOrigin origin = new(
			Outcome<OriginMain>.Ok(new OriginMain(Head, new Dictionary<string, string>(), Tree)));
		GateCli cli = new(
			new Gate(
				_git, new GitBranchChanges(_git), _checks, [], [], new JobFolders(_root.Path),
				new FixedTime(FixedTime.Noon), origin, scripts: _checks, scratchFolder: _scratch.Path,
				testedTreeFolder: tested.Path),
			_output,
			_error);

		// Act
		int exitCode = await cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"BASELINE 57 tests at {Head}{Environment.NewLine}"
			+ $"REUSED the count a merge gate recorded for the same files{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_BaselineRefused_KeepsTheEarlierBaselineAndExitsOne()
	{
		// Arrange
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, string.Empty));

		// Act
		int exitCode = await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Gate.ChecksFailed");
		File.Exists(BaselinePath).Should().BeTrue();
	}

	[Fact]
	public async Task RunAsync_PushAfterAPass_PushesTheBranch()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_output.GetStringBuilder().Clear();

		// Act
		int exitCode = await _cli.RunAsync(["42", "--push"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"PASS 42 at {Head}{Environment.NewLine}PUSHED 42{Environment.NewLine}");
		await _git.Received(1).RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_PushRejected_ExitsOneWithItsError()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, "rejected\n"));

		// Act
		int exitCode = await _cli.RunAsync(["42", "--push"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Gate.PushFailed: rejected");
	}

	[Theory]
	[InlineData("42", "--merge")]
	[InlineData("42", "--merge", "--push", "--head", Head)]
	public async Task RunAsync_Merge_RunsTheChecksSlowTier(params string[] args)
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(checkArgs => checkArgs.Contains("--merge")), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_PushHeldForProtectedChanges_PrintsHeldAndExitsZero()
	{
		// Arrange
		GateCli cli = WithBranch();
		JobFolders folders = new(_root.Path);
		folders.WriteBaseline(new TestBaseline(Head, 5));
		Job started = Job.Start(42, "Pin the CI image");
		JobEvent spec = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, null, ProtectedFiles: ["factory/ci.yml"]);
		folders.For(42).WriteJob(started with { History = [.. started.History, spec] });
		await File.WriteAllTextAsync(
			Path.Combine(JobFolder, "intake.json"),
			"""{ "kind": "change", "protectedFiles": ["factory/ci.yml"] }""",
			TestContext.Current.CancellationToken);

		// Act
		int exitCode = await cli.RunAsync(["42", "--push"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"PASS 42 at {Head}{Environment.NewLine}HELD 42{Environment.NewLine}");
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	private const string PassLine = "PASS 42 at " + Head + "\n";
	private const string NoPersonLine = "NO PERSON REVIEW 42\n";

	// The line is the only word /workshop takes on whether a person reviews, so it's printed on every passed run of a
	// Workshop job where none does, pushed or not, and on no other run.
	[Theory]
	[InlineData("passed", PassLine + NoPersonLine, 0)]
	[InlineData(
		"passed again", PassLine + "REUSED 42 checks from 2026-12-06T12:00:00Z: same head and main\n" + NoPersonLine, 0)]
	[InlineData("pushed", PassLine + NoPersonLine + "PUSHED 42\n", 0)]
	[InlineData("push refused", PassLine + NoPersonLine, 1)]
	[InlineData(
		"failed", "FAIL 42 at " + Head + "\nGate.ChecksFailed: factory/checks.sh exited with 2; see gate.log.\n", 1)]
	[InlineData("held", PassLine + "HELD 42\n", 0)]
	[InlineData("manual", PassLine + "PUSHED 42\n", 0)]
	[InlineData("a config that isn't GitHub's", PassLine + "PUSHED 42\n", 0)]
	[InlineData("a person reviews", PassLine + "PUSHED 42\n", 0)]
	public async Task RunAsync_NoPersonReviewsTheJob_PrintsItOnlyOnAPassedWorkshopRun(
		string run, string expectedOutput, int expectedExit)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(expectedOutput);
		const string lists = "\"protectedPaths\": [ \"factory/**\" ], \"humanPaths\": []";
		const string config = "{ \"personReviewsProtected\": false, " + lists + " }\n";
		// What GitHub's main holds where the checkout's config isn't it, which git answers by its id in the checkout.
		const string onGitHub = "{ " + lists + " }\n";
		JobFolders folders = new(_root.Path);
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		Directory.CreateDirectory(Path.Combine(_root.Path, "factory"));
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "factory", "config.json"), config, TestContext.Current.CancellationToken);
		folders.WriteBaseline(new TestBaseline(Head, 5));
		// The held run has a protected change, which only a config that isn't GitHub's still holds.
		bool isGitHubs = run is not ("held" or "a config that isn't GitHub's");
		FixedOrigin origin = FixedOrigin.At(Head, new Dictionary<string, string>
		{
			["factory/config.json"] = GateTests.BlobId(isGitHubs ? config : onGitHub),
		});
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args =>
					args[1] == _root.Path && args.Contains("cat-file") && args[args.Count - 1] == GateTests.BlobId(onGitHub)),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, onGitHub, string.Empty));
		IBranchChanges branches = new GitBranchChanges(_git);
		if (run == "held")
		{
			branches = Substitute.For<IBranchChanges>();
			branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
				.Returns(Outcome<BranchChanges>.Ok(new BranchChanges(
					Head, Head, Clean: true, GitDiff.ParseNameStatus("M\0factory/ci.yml\0"),
					[new BranchCommit("c1", ["factory/ci.yml"])], [])));
			Job started = Job.Start(42, "Pin the CI image");
			JobEvent spec = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, null, ProtectedFiles: ["factory/ci.yml"]);
			folders.For(42).WriteJob(started with { History = [.. started.History, spec] });
			await File.WriteAllTextAsync(
				Path.Combine(JobFolder, "intake.json"),
				"""{ "kind": "change", "protectedFiles": ["factory/ci.yml"] }""",
				TestContext.Current.CancellationToken);
		}

		if (run == "manual")
		{
			folders.For(42).WriteJob(Job.Start(42, "Rotate the release token", JobTrack.Manual));
		}

		if (run == "failed")
		{
			_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
				.Returns(new CommandResult(2, string.Empty, string.Empty));
		}

		if (run == "push refused")
		{
			_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>())
				.Returns(new CommandResult(1, string.Empty, "rejected\n"));
		}

		GateCli cli = new(
			new Gate(
				_git, branches, _checks, ["factory/**"], [], folders, new FixedTime(FixedTime.Noon), origin,
				scripts: _checks, scratchFolder: _scratch.Path, branchPush: TrustedPush(),
				personReviewsProtected: run == "a person reviews"),
			_output,
			_error);
		string[] args = run is "passed" or "passed again" or "failed" ? ["42"] : ["42", "--push"];
		if (run == "passed again")
		{
			await cli.RunAsync(args, TestContext.Current.CancellationToken);
			_output.GetStringBuilder().Clear();
		}

		// Act
		int exitCode = await cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		_output.ToString().Should().Be(expectedOutput.Replace("\n", Environment.NewLine, StringComparison.Ordinal));
		exitCode.Should().Be(expectedExit);
		if (run == "push refused")
		{
			_error.ToString().Should().StartWith("Gate.PushFailed: rejected");
		}
		else
		{
			_error.ToString().Should().BeEmpty();
		}
	}

	[Fact]
	public async Task RunAsync_ReleaseAfterAGoAhead_PushesTheApprovedHead()
	{
		// Arrange
		GateCli cli = WithBranch();
		JobFolder folder = new JobFolders(_root.Path).For(42);
		Job started = Job.Start(42, "Pin the CI image");
		JobEvent given = new(
			JobStage.Escalated, JobStage.Approve, FixedTime.Noon, null, GoAhead: Head, ProtectedPatch: "p1");
		folder.WriteJob(started with { Stage = JobStage.Approve, History = [.. started.History, given] });
		folder.WriteGate(
			new GateReport(42, Head, true, FixedTime.Noon, [], [], ["factory/ci.yml"], Held: true), "log", null);

		// Act
		int exitCode = await cli.RunAsync(["42", "--release"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"PUSHED 42 at {Head}{Environment.NewLine}");
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_ReleaseWithNoGoAhead_ExitsOneWithItsError()
	{
		// Arrange
		GateCli cli = WithBranch();
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Pin the CI image"));

		// Act
		int exitCode = await cli.RunAsync(["42", "--release"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Gate.NoGoAhead: ");
		_output.ToString().Should().BeEmpty();
	}

	[Theory]
	[InlineData()]
	[InlineData("x")]
	[InlineData("0")]
	[InlineData("42", "extra")]
	[InlineData("--push", "42")]
	[InlineData("--baseline", "42")]
	[InlineData("42", "--push", "--merge")]
	[InlineData("42", "--merge", "--merge")]
	[InlineData("42", "--release", "--push")]
	[InlineData("--release", "42")]
	[InlineData("x", "--release")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: gate");
	}

	[Theory]
	[InlineData("42", "--merge", "--push")]
	[InlineData("42", "--merge", "--push", "--head")]
	[InlineData("42", "--merge", "--push", "--head", "c7695bf")]
	[InlineData("42", "--merge", "--push", "--head", Head + "a")]
	[InlineData("42", "--merge", "--push", "--head", "g7695bfe075a996eb6059c6d2713d42fcef2bf2e")]
	[InlineData("42", "--merge", "--push", "--head", "C7695BFE075A996EB6059C6D2713D42FCEF2BF2E")]
	[InlineData("42", "--head", Head)]
	[InlineData("42", "--merge", "--head", Head)]
	[InlineData("42", "--push", "--head", Head)]
	[InlineData("42", "--release", "--head", Head)]
	[InlineData("--baseline", "--head", Head)]
	[InlineData("--long-lines", "/work/tree", "--head", Head)]
	public async Task RunAsync_HeadMissingMalformedOrOnAnotherCommand_PrintsUsageAndChangesNothing(params string[] args)
	{
		// Arrange: a job whose worktree is at the head, with the report of an earlier run
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		new JobFolders(_root.Path).For(42).WriteGate(
			new GateReport(42, Head, true, FixedTime.Noon.AddHours(-1), [], []), "an earlier log", null);
		string reportPath = Path.Combine(JobFolder, "gate.json");
		byte[] before = await File.ReadAllBytesAsync(reportPath, TestContext.Current.CancellationToken);
		_git.ClearReceivedCalls();

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: gate").And.Contain("gate <issue> --merge --push --head <commit>");
		_output.ToString().Should().BeEmpty();
		_checks.ReceivedCalls().Should().BeEmpty();
		_git.ReceivedCalls().Should().BeEmpty();
		(await File.ReadAllBytesAsync(reportPath, TestContext.Current.CancellationToken)).Should().Equal(before);
		File.Exists(BaselinePath).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_MergePushWithA64DigitHead_IsJudgedAgainstTheWorktreesHead()
	{
		// Arrange: the worktree is at the 40-digit head, another commit than the full SHA-256 id given
		const string given = "c7695bfe075a996eb6059c6d2713d42fcef2bf2ec7695bfe075a996eb6059c6d";
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_checks.ClearReceivedCalls();
		_output.GetStringBuilder().Clear();

		// Act
		int exitCode = await _cli.RunAsync(
			["42", "--merge", "--push", "--head", given], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Gate.HeadMoved: ").And.NotContain("usage");
		_checks.ReceivedCalls().Should().BeEmpty();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(121, 1, "Gate.LongLine: These added lines are over 120 columns, counting a tab as 2: src/A.cs:3 (121).")]
	[InlineData(120, 0, "")]
	public async Task RunAsync_LongLines_PrintsTheFailureAndExitsByIt(int width, int expectedExit, string expectedOutput)
	{
		// Arrange
		IBranchChanges branches = Substitute.For<IBranchChanges>();
		BranchChanges changes = new(
			Head, Head, Clean: false, [], [], [new AddedLine("src/A.cs", 3, new string('x', width))]);
		branches.ReadAsync("/work/tree", Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Ok(changes));
		GateCli cli = new(
			new Gate(_git, branches, _checks, [], [], new JobFolders(_root.Path), new FixedTime(FixedTime.Noon), _origin),
			_output,
			_error);

		// Act
		int exitCode = await cli.RunAsync(["--long-lines", "/work/tree"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(expectedExit);
		string printed = string.IsNullOrEmpty(expectedOutput) ? string.Empty : expectedOutput + Environment.NewLine;
		_output.ToString().Should().Be(printed);
		_error.ToString().Should().BeEmpty();
	}

	[Theory]
	[InlineData("--long-lines")]
	[InlineData("--long-lines", "/work/tree", "extra")]
	[InlineData("--long-lines", "/work/tree", "--merge")]
	public async Task RunAsync_LongLinesWithBadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("gate --long-lines <tree>");
	}

	// gate.cs is the only place that builds the Gate a person runs: without the push it would refuse every one, and
	// with the configured repository as its own trusted list a sandboxed command could name where a push goes.
	[Fact]
	public void GateScript_Gate_GetsThePushForTheTrustedRepository()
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
		code.Should().Contain(Construction);
		string construction = code[code.IndexOf(Construction, StringComparison.Ordinal)..];
		construction[..construction.IndexOf(';', StringComparison.Ordinal)].Should().Contain(
			"branchPush:newGitBranchPush(git,settings?.Repository,"
			+ "TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)),"
			+ "GateFolder.Cache())");
	}

	// Without a scratch folder the Gate refuses every baseline count, and in any other folder than the person's cache
	// a sandboxed command could write beside the worktree the count builds in.
	[Fact]
	public void GateScript_Gate_CountsTheBaselineInTheCacheFolder()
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
		code.Should().Contain(Construction);
		string construction = code[code.IndexOf(Construction, StringComparison.Ordinal)..];
		construction = construction[..construction.IndexOf(';', StringComparison.Ordinal)];
		Regex.Matches(construction, "scratchFolder:").Should().ContainSingle();
		Regex.IsMatch(construction, @"scratchFolder:GateFolder\.Cache\(\)[,)]").Should().BeTrue(construction);
	}
}
