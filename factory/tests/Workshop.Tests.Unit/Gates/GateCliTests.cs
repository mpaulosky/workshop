// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

public sealed class GateCliTests : IDisposable
{
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";

	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly ICommandRunner _checks = Substitute.For<ICommandRunner>();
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
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "  total: 5\n", string.Empty));
		_cli = new GateCli(new Gate(_git, new GitBranchChanges(_git), _checks, ["factory/**"]), _root.Path, new FixedTime(FixedTime.Noon), _output, _error);
	}

	private string JobFolder => Path.Combine(_root.Path, "factory", "jobs", "42");

	private string BaselinePath => Path.Combine(_root.Path, "factory", "jobs", "main-tests.json");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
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

	[Theory]
	[InlineData(0)]
	[InlineData(2)]
	public async Task RunAsync_ChecksWroteASummary_CopiesItToGateMd(int checksExitCode)
	{
		// Arrange
		string results = Path.Combine(_root.Path, ".worktrees", "42", "TestResults");
		Directory.CreateDirectory(results);
		await File.WriteAllTextAsync(
			Path.Combine(results, "summary.md"), "## Checks\n\n| ✅ | Markdown | 0.4 s |\n", TestContext.Current.CancellationToken);
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(checksExitCode, "  total: 5\n", string.Empty));

		// Act
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		(await File.ReadAllTextAsync(Path.Combine(JobFolder, "gate.md"), TestContext.Current.CancellationToken))
			.Should().Be("## Checks\n\n| ✅ | Markdown | 0.4 s |\n");
	}

	[Fact]
	public async Task RunAsync_Refused_RemovesAnEarlierGateMd()
	{
		// Arrange
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "gate.md"), "## Checks\n", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Gate.NoWorktree");
		File.Exists(Path.Combine(JobFolder, "gate.md")).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_ChecksWroteNoSummary_LeavesNoGateMd()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "gate.md"), "## Checks\n", TestContext.Current.CancellationToken);

		// Act
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		File.Exists(Path.Combine(JobFolder, "gate.md")).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_IntakeThatIsntJson_IsRefusedWithUnreadable()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "intake.json"), "not json", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("JobFile.Unreadable:").And.Contain("intake.json");
		File.Exists(Path.Combine(JobFolder, "gate.json")).Should().BeFalse();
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
	public async Task RunAsync_Refused_RemovesAnEarlierReport()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "gate.json"), "{}", TestContext.Current.CancellationToken);
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("status")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "?? notes.txt\n", string.Empty));

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Gate.DirtyWorktree");
		File.Exists(Path.Combine(JobFolder, "gate.json")).Should().BeFalse();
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
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "--in", _root.Path })),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_BaselineRefused_KeepsTheEarlierBaselineAndExitsOne()
	{
		// Arrange
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("status")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "?? notes.txt\n", string.Empty));

		// Act
		int exitCode = await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Gate.DirtyWorktree");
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
	public async Task RunAsync_PushAfterAFailure_PushesNothing()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));

		// Act
		int exitCode = await _cli.RunAsync(["42", "--push"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().Contain("Gate.NoBaseline");
		await _git.DidNotReceive().RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("push")), Arg.Any<CancellationToken>());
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
	[InlineData("""{ "kind": "test-fix" }""", true)]
	[InlineData("""{ "kind": "feature" }""", false)]
	public async Task RunAsync_IntakeKind_IsReadFromTheJobsIntake(string intake, bool kindViolated)
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "M\0src/UI/Program.cs\0", string.Empty));
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "intake.json"), intake, TestContext.Current.CancellationToken);

		// Act
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		_output.ToString().Contains("Gate.KindViolation", StringComparison.Ordinal).Should().Be(kindViolated);
	}

	[Theory]
	[InlineData("""{ "kind": "feature", "surfaces": ["ui"] }""", false)]
	[InlineData("""{ "kind": "feature", "surfaces": ["security"] }""", true)]
	[InlineData("""{ "kind": "feature" }""", true)]
	[InlineData("""{ "kind": "feature", "surfaces": ["ui", "uj"] }""", true)]
	public async Task RunAsync_IntakeSurfaces_DecideWhetherABaselineMayChange(string intake, bool snapshotChanged)
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, ".worktrees", "42"));
		await _cli.RunAsync(["--baseline"], TestContext.Current.CancellationToken);
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "M\0tests/UI.Tests.E2E/HomeTests.Home_Dark.verified.png\0", string.Empty));
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "intake.json"), intake, TestContext.Current.CancellationToken);

		// Act
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		_output.ToString().Contains("Gate.SnapshotChanged", StringComparison.Ordinal).Should().Be(snapshotChanged);
	}

	[Theory]
	[InlineData("42", "--merge")]
	[InlineData("42", "--merge", "--push")]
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

	[Theory]
	[InlineData()]
	[InlineData("x")]
	[InlineData("0")]
	[InlineData("42", "extra")]
	[InlineData("--push", "42")]
	[InlineData("--baseline", "42")]
	[InlineData("42", "--push", "--merge")]
	[InlineData("42", "--merge", "--merge")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: gate");
	}
}
