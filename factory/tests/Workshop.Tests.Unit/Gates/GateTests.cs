using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

public sealed class GateTests
{
	private const string Worktree = "/repo/.worktrees/42";
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";

	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly ICommandRunner _checks = Substitute.For<ICommandRunner>();
	private readonly Gate _sut;

	public GateTests()
	{
		_sut = new Gate(_git, _checks, ["factory/**", "global.json"]);
		Git("status", new CommandResult(0, string.Empty, string.Empty));
		Git("rev-parse", new CommandResult(0, Head + "\n", string.Empty));
		Git("diff", new CommandResult(0, "M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/ProgramTests.cs\0", string.Empty));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "==> dotnet build\n", string.Empty));
	}

	[Fact]
	public async Task RunAsync_CleanBranchWithPassingChecks_PassesAtTheHead()
	{
		// Arrange

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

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
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		await _checks.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[] { "--in", Worktree })),
			Arg.Any<CancellationToken>());
		outcome.Value!.Log.Should().Be("out\n\n==> standard error\nerr\n");
	}

	[Fact]
	public async Task RunAsync_Diff_ComparesTheBranchWithMainWithoutRenames()
	{
		// Arrange

		// Act
		await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		await _git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[]
			{
				"-C", Worktree, "diff", "-z", "--name-status", "--no-renames", "origin/main...HEAD",
			})),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_ProtectedPathsChanged_FailsNamingThemAndStillRunsTheChecks()
	{
		// Arrange
		Git("diff", new CommandResult(0, "M\0factory/checks.sh\0D\0global.json\0M\0src/UI/Program.cs\0", string.Empty));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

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
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Failures.Should().Equal(
			new GateFailure("Gate.ChecksFailed", "factory/checks.sh exited with 1; see gate.log."));
		outcome.Value.Passed.Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_UncommittedChanges_IsRefusedWithoutRunningTheChecks()
	{
		// Arrange
		Git("status", new CommandResult(0, " M src/UI/Program.cs\n?? notes.txt\n", string.Empty));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.DirtyWorktree");
		await _checks.DidNotReceiveWithAnyArgs().RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("status")]
	[InlineData("rev-parse")]
	[InlineData("diff")]
	public async Task RunAsync_GitFails_IsRefusedWithItsError(string command)
	{
		// Arrange
		Git(command, new CommandResult(128, string.Empty, "fatal: bad revision 'origin/main...HEAD'\n"));

		// Act
		Outcome<GateResult> outcome = await _sut.RunAsync(Worktree, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Gate.GitFailed",
			Message = "fatal: bad revision 'origin/main...HEAD'",
		});
	}

	private void Git(string command, CommandResult result)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Count > 2 && args[2] == command), Arg.Any<CancellationToken>())
			.Returns(result);
	}
}
