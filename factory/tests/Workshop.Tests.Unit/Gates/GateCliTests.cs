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
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "==> dotnet build\n", string.Empty));
		_cli = new GateCli(new Gate(_git, _checks, ["factory/**"]), _root.Path, new FixedTime(FixedTime.Noon), _output, _error);
	}

	private string JobFolder => Path.Combine(_root.Path, "factory", "jobs", "42");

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

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"PASS 42 at {Head}{Environment.NewLine}");
		(await File.ReadAllTextAsync(Path.Combine(JobFolder, "gate.log"), TestContext.Current.CancellationToken))
			.Should().Be("==> dotnet build\n");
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

	[Theory]
	[InlineData()]
	[InlineData("x")]
	[InlineData("0")]
	[InlineData("42", "extra")]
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
