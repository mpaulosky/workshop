// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DoctorCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Setup;

namespace Workshop.Tests.Unit.Setup;

// Only the parsing and the output: what each check finds is DoctorTests'.
public sealed class DoctorCliTests : IDisposable
{
	private readonly TempDirectory _folder = new();
	private readonly ScriptedCommands _git = new();
	private readonly ScriptedCommands _gh = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();

	public DoctorCliTests()
	{
		// A repository with nothing but a broken config and no origin: config is missing, GitHub's checks are skipped.
		Directory.CreateDirectory(Path.Combine(_folder.Path, "factory", "nested"));
		File.WriteAllText(Path.Combine(_folder.Path, "factory", "config.json"), "{}");
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Theory]
	[InlineData("--repair")]
	[InlineData("--repo")]
	public async Task RunAsync_BadArguments_PrintsUsage(string arg)
	{
		// Arrange

		// Act
		int exitCode = await Run(_folder.Path, false, arg);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: doctor [--fix] [--repo <path>]");
	}

	[Fact]
	public async Task RunAsync_NoRepositoryAbove_Refuses()
	{
		// Arrange
		using TempDirectory elsewhere = new();

		// Act
		int exitCode = await Run(elsewhere.Path, false);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("--repo");
	}

	[Fact]
	public async Task RunAsync_InsideTheRepository_FindsItsRootAndPrintsEachCheck()
	{
		// Arrange

		// Act
		int exitCode = await Run(Path.Combine(_folder.Path, "factory", "nested"), false);

		// Assert
		exitCode.Should().Be(1);
		string printed = _output.ToString();
		printed.Should().Contain($"in {_folder.Path}:")
			.And.MatchRegex(@"\n  MISSING  config +\S")
			.And.Contain("fix: Correct factory/config.json.")
			.And.MatchRegex(@"\n  skipped  labels +the origin isn't a GitHub repository")
			.And.EndWith("5 missing, 0 couldn't be checked." + Environment.NewLine);
		_git.Calls.Should().Contain($"-C {_folder.Path} config --get core.hooksPath");
	}

	[Fact]
	public async Task RunAsync_Repo_ChecksThatRepository()
	{
		// Arrange
		using TempDirectory elsewhere = new();

		// Act
		await Run(elsewhere.Path, false, "--repo", _folder.Path);

		// Assert
		_output.ToString().Should().Contain($"in {_folder.Path}:");
	}

	[Fact]
	public async Task RunAsync_OnCi_SkipsTheClonesChecks()
	{
		// Arrange

		// Act
		await Run(_folder.Path, true);

		// Assert
		_output.ToString().Should().MatchRegex(@"\n  skipped  pre-push hook +on CI");
		_git.Calls.Should().NotContain(call => call.Contains("hooksPath", StringComparison.Ordinal));
	}

	private Task<int> Run(string where, bool onCi, params string[] args)
	{
		return new DoctorCli(where, _git, _gh, onCi, _output, _error).RunAsync(args, TestContext.Current.CancellationToken);
	}
}
