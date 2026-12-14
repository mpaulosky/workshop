// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CiCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Ci;

namespace Workshop.Tests.Unit.Ci;

public sealed class CiCliTests : IDisposable
{
	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly CiCli _cli;

	public CiCliTests()
	{
		_cli = new CiCli(_output, _error, _root.Path);
	}

	private string EnvFile => Path.Combine(_root.Path, "github-env");

	private string OutputFile => Path.Combine(_root.Path, "github-output");

	private string SetupFile => Path.Combine(_root.Path, "setup.sh");

	private string[] Args => ["--env", EnvFile, "--output", OutputFile, "--setup", SetupFile];

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
	}

	[Fact]
	public async Task RunAsync_CiSection_WritesEnvOutputsAndSetup()
	{
		// Arrange
		WriteConfig(
			"\"ci\": { \"env\": { \"COREPACK_ENABLE_DOWNLOAD_PROMPT\": \"0\" }, \"setup\": [ \"bash .github/ci/x.sh\" ], "
				+ "\"prePull\": [ { \"image\": \"redis:8\" }, { \"image\": \"nginx:1\" } ], \"prePullTimeoutMinutes\": 3 }");
		await File.WriteAllTextAsync(EnvFile, "EARLIER=1\n", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(Args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(EnvFile, TestContext.Current.CancellationToken))
			.Should().Be("EARLIER=1\nCOREPACK_ENABLE_DOWNLOAD_PROMPT=0\n");
		(await File.ReadAllTextAsync(OutputFile, TestContext.Current.CancellationToken))
			.Should().Be("setup=true\nimages=redis:8 nginx:1\npull_timeout=3\n");
		(await File.ReadAllTextAsync(SetupFile, TestContext.Current.CancellationToken))
			.Should().Be("set -euo pipefail\nbash .github/ci/x.sh\n");
	}

	[Fact]
	public async Task RunAsync_NoCiSection_SaysThereIsNothingToSetUp()
	{
		// Arrange
		WriteConfig(null);

		// Act
		int exitCode = await _cli.RunAsync(Args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(OutputFile, TestContext.Current.CancellationToken))
			.Should().Be("setup=false\nimages=\npull_timeout=10\n");
		File.Exists(EnvFile).Should().BeFalse();
		File.Exists(SetupFile).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_TagNotFound_FailsAndSaysWhy()
	{
		// Arrange
		WriteConfig(
			"\"ci\": { \"prePull\": [ { \"image\": \"app:{tag}\", "
				+ "\"tag\": { \"file\": \"v.txt\", \"pattern\": \"v(\\\\d+)\" } } ] }");
		await File.WriteAllTextAsync(Path.Combine(_root.Path, "v.txt"), "none\n", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(Args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Ci.NoTag").And.Contain("v.txt");
		File.Exists(OutputFile).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_InvalidConfig_FailsWithItsCode()
	{
		// Arrange
		WriteConfig("\"ci\": { \"prePullTimeoutMinutes\": 0 }");

		// Act
		int exitCode = await _cli.RunAsync(Args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Config.Invalid");
	}

	[Theory]
	[InlineData]
	[InlineData("--env", "a")]
	[InlineData("--env", "a", "--output", "b", "--setup")]
	[InlineData("--env", "a", "--output", "b", "--other", "c")]
	public async Task RunAsync_BadArguments_PrintsUsage(params string[] args)
	{
		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: ci");
	}

	private void WriteConfig(string? ci)
	{
		string json = $$"""
			{
				"concurrency": 1,
				"maxBuildRounds": 3,
				"labels": { "queue": "workshop", "inProgress": "w:p", "needsInfo": "w:i", "needsHuman": "w:h" },
				"protectedPaths": [ "factory/**" ],
				"humanPaths": [],
				"routing": {
					"code": { "low": "haiku", "medium": "sonnet", "high": "sonnet" },
					"security": "opus", "ux": "sonnet", "ui": "haiku",
					"spec": { "default": "opus", "overrides": [] }
				},
				{{(ci is null ? "" : ci + ",")}}
				"browser": { "portBase": 5100, "portStride": 10, "palettes": [ "blue" ] }
			}
			""";
		Directory.CreateDirectory(Path.Combine(_root.Path, "factory"));
		File.WriteAllText(Path.Combine(_root.Path, "factory", "config.json"), json);
	}
}
