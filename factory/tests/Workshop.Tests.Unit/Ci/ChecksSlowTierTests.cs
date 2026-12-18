// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksSlowTierTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics;
using System.Runtime.Versioning;

namespace Workshop.Tests.Unit.Ci;

// checks.sh's time limit on the slow tier: this copy of checks.sh, copied into a scratch folder with the config each
// test writes beside it, runs on a scratch tree whose dotnet and docker are fakes first on PATH. The fake dotnet runs
// each project's tests as a file in its folder says: pass, fail, hang (a child sleep it waits for) or slow (5 seconds,
// then a pass); a rerun of failed tests reads <Project>.rerun instead.
[UnsupportedOSPlatform("windows")]
public sealed class ChecksSlowTierTests : IDisposable
{
	private const string Slow = "tests/AppHost.Tests.Integration/AppHost.Tests.Integration.csproj";
	private const string Fast = "tests/Domain.Tests.Unit/Domain.Tests.Unit.csproj";

	private const string FakeDotnet = """
		#!/usr/bin/env bash
		fake="$(dirname "$0")"
		case "$1" in
		sln)
			printf 'Project(s)\n----------\n'
			cat "$fake/projects"
			;;
		msbuild)
			echo '{"Properties":{"IsTestProject":"true","IsTestingPlatformApplication":"false"}}'
			;;
		run)
			for arg in "$@"; do
				[[ "$arg" == --failed ]] && echo Tests.A.Hangs
			done
			;;
		test)
			project=""
			rerun=""
			previous=""
			for arg in "$@"; do
				[[ "$previous" == --project ]] && project="$arg"
				[[ "$arg" == --filter-method ]] && rerun=.rerun
				previous="$arg"
			done
			name="$(basename "$project" .csproj)"
			echo "test $name$rerun" >>"$fake/calls"
			case "$(cat "$fake/$name$rerun" 2>/dev/null)" in
			hang)
				sleep 300 &
				wait $!
				;;
			fail) exit 1 ;;
			slow) sleep 5 ;;
			esac
			;;
		esac
		exit 0
		""";

	private readonly TempDirectory _scratch = new();

	private string Copy => Path.Combine(_scratch.Path, "copy");

	private string Tree => Path.Combine(_scratch.Path, "tree");

	private string FakeBin => Path.Combine(_scratch.Path, "fake");

	public void Dispose()
	{
		_scratch.Dispose();
	}

	[Fact]
	public async Task Checks_SlowProjectHangs_FailsWithinTheLimitNamingTheProject()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 3 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", "hang");

		// Act
		(int exitCode, string output) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain("checks.sh: AppHost.Tests.Integration timed out after 3 seconds\n");
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step =>
			step.StartsWith("failed\t", StringComparison.Ordinal)
			&& step.EndsWith("\tdotnet test AppHost.Tests.Integration", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Checks_SlowProjectTimesOut_DoesNotRerunIt()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 3 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", "hang");

		// Act
		(int exitCode, string output) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output);
		string[] calls = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
		calls.Should().Equal("test AppHost.Tests.Integration");
		output.Should().NotContain("rerunning its failed tests");
	}

	[Fact]
	public async Task Checks_SlowProjectsRerunHangs_FailsWithinTheLimitNamingTheProject()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 3 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", "fail");
		await BehaveAsync("AppHost.Tests.Integration.rerun", "hang");

		// Act
		(int exitCode, string output) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain("checks.sh: AppHost.Tests.Integration timed out after 3 seconds\n");
		string[] calls = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
		calls.Should().Equal("test AppHost.Tests.Integration", "test AppHost.Tests.Integration.rerun");
	}

	[Fact]
	public async Task Checks_FastProjectRunsPastTheLimit_Passes()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 2 } }""", Fast);
		await BehaveAsync("Domain.Tests.Unit", "slow");

		// Act
		(int exitCode, string output) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output);
		output.Should().NotContain("timed out");
	}

	[Theory]
	[InlineData(null, "1800")]
	[InlineData("""{ "gate": { "maxLineWidth": 120 } }""", "1800")]
	[InlineData("""{ "checks": { "slowTestTimeoutSeconds": 90 } }""", "90")]
	public async Task List_CopysConfig_PrintsTheSlowTestTimeout(string? config, string expected)
	{
		// Arrange
		await SetUpAsync(config, Slow);

		// Act
		(int exitCode, string output) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output);
		output.Split('\n').Should().Contain($"slowTestTimeout\t{expected}");
	}

	[Fact]
	public async Task List_TreesOwnConfigSetsALimit_PrintsThisCopysLimit()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 90 } }""", Slow);
		Directory.CreateDirectory(Path.Combine(Tree, "factory"));
		await File.WriteAllTextAsync(
			Path.Combine(Tree, "factory", "config.json"),
			"""{ "checks": { "slowTestTimeoutSeconds": 5 } }""",
			TestContext.Current.CancellationToken);

		// Act
		(int exitCode, string output) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output);
		output.Split('\n').Should().Contain("slowTestTimeout\t90");
	}

	[Theory]
	[InlineData("0", "0")]
	[InlineData("-5", "-5")]
	[InlineData("\"abc\"", "abc")]
	[InlineData("1.5", "1.5")]
	public async Task List_SlowTestTimeoutNotAPositiveWholeNumber_FailsNamingTheKey(string json, string shown)
	{
		// Arrange
		await SetUpAsync($$"""{ "checks": { "slowTestTimeoutSeconds": {{json}} } }""", Slow);

		// Act
		(int exitCode, string output) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Split('\n').Should().Contain("checks.sh: checks.slowTestTimeoutSeconds in factory/config.json must be a "
			+ $"whole number of seconds above 0, not '{shown}'");
	}

	// The copy of checks.sh with its config (none when null), the tree with its .slnx and projects, and the fakes.
	private async Task SetUpAsync(string? config, params string[] projects)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		Directory.CreateDirectory(Path.Combine(Copy, "factory"));
		File.Copy(Path.Combine(FindCopy(), "factory", "checks.sh"), Path.Combine(Copy, "factory", "checks.sh"));
		if (config is not null)
		{
			await File.WriteAllTextAsync(Path.Combine(Copy, "factory", "config.json"), config, cancellationToken);
		}

		Directory.CreateDirectory(Tree);
		(int initialised, string initOutput) = await RunAsync(Tree, "git", ["init", "-q", "-b", "main"]);
		initialised.Should().Be(0, initOutput);
		await File.WriteAllTextAsync(Path.Combine(Tree, "Tree.slnx"), "<Solution />\n", cancellationToken);
		foreach (string project in projects)
		{
			string full = Path.Combine(Tree, project);
			Directory.CreateDirectory(Path.GetDirectoryName(full)!);
			string reference = project == Slow ? "<PackageReference Include=\"Aspire.Hosting.Testing\" />" : "";
			await File.WriteAllTextAsync(
				full, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{reference}</ItemGroup></Project>\n", cancellationToken);
		}

		Directory.CreateDirectory(FakeBin);
		await File.WriteAllTextAsync(
			Path.Combine(FakeBin, "projects"), string.Join('\n', projects) + "\n", cancellationToken);
		await ExecutableAsync("dotnet", FakeDotnet + "\n");
		await ExecutableAsync("docker", "#!/usr/bin/env bash\nexit 0\n");
	}

	private Task BehaveAsync(string name, string behaviour)
	{
		return File.WriteAllTextAsync(Path.Combine(FakeBin, name), behaviour, TestContext.Current.CancellationToken);
	}

	private async Task ExecutableAsync(string name, string text)
	{
		string path = Path.Combine(FakeBin, name);
		await File.WriteAllTextAsync(path, text.ReplaceLineEndings("\n"), TestContext.Current.CancellationToken);
		File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
	}

	private Task<(int ExitCode, string Output)> ChecksAsync(params string[] args)
	{
		return RunAsync(Tree, "bash", [Path.Combine(Copy, "factory", "checks.sh"), .. args]);
	}

	// Waits at most 60 seconds for the run to exit and close its output, then kills what's left of it and fails, so a
	// limit that leaves a process holding the output open fails the test instead of hanging it.
	private async Task<(int ExitCode, string Output)> RunAsync(string folder, string program, string[] args)
	{
		ProcessStartInfo start = new(program)
		{
			WorkingDirectory = folder,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		foreach (string arg in args)
		{
			start.ArgumentList.Add(arg);
		}

		string[] inherited = [.. start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal))];
		foreach (string name in inherited)
		{
			start.Environment.Remove(name);
		}

		start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
		start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
		start.Environment["GITHUB_ACTIONS"] = null;
		start.Environment["PATH"] = $"{FakeBin}:{Environment.GetEnvironmentVariable("PATH")}";

		using CancellationTokenSource bound = CancellationTokenSource.CreateLinkedTokenSource(
			TestContext.Current.CancellationToken);
		bound.CancelAfter(TimeSpan.FromSeconds(60));
		using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start.");
		try
		{
			Task<string> stdout = process.StandardOutput.ReadToEndAsync(bound.Token);
			Task<string> stderr = process.StandardError.ReadToEndAsync(bound.Token);
			await process.WaitForExitAsync(bound.Token);
			return (process.ExitCode, await stdout + await stderr);
		}
		catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException($"{program} {string.Join(' ', args)} didn't exit and close its output in 60 seconds.");
		}
	}

	// The repository this copy of checks.sh lives in, found by walking up from the test's build output.
	private static string FindCopy()
	{
		DirectoryInfo? folder = new(AppContext.BaseDirectory);
		while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "factory", "checks.sh")))
		{
			folder = folder.Parent;
		}

		return folder?.FullName ?? throw new InvalidOperationException("No factory/checks.sh above the test's output.");
	}
}
