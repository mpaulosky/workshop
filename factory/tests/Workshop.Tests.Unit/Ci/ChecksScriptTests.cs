// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksScriptTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics;
using System.Text.Json;

namespace Workshop.Tests.Unit.Ci;

// checks.sh's line-width step: this copy of checks.sh runs on a scratch repository, which has no .slnx or package.json,
// so every other step skips. The width is this copy's gate.maxLineWidth, or the Gate's 120 where it has no config.
public sealed class ChecksScriptTests : IDisposable
{
	private readonly TempDirectory _scratch = new();
	private readonly string _copy = FindCopy();
	private readonly int _width;

	public ChecksScriptTests()
	{
		_width = ReadWidth(_copy);
	}

	private string Tree => Path.Combine(_scratch.Path, "tree");

	public void Dispose()
	{
		_scratch.Dispose();
	}

	[Fact]
	public async Task Checks_BranchAddsALineOverTheWidth_FailsNamingTheFileLineAndWidth()
	{
		// Arrange
		await RepositoryAsync(withOrigin: true, ("src/A.cs", "class A\n{\n}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain($"Gate.LongLine: These added lines are over {_width} columns, counting a tab as 2: "
			+ $"src/A.cs:3 ({_width + 1}).");
	}

	[Fact]
	public async Task Checks_LongLineAlreadyOnMain_Passes()
	{
		// Arrange
		await RepositoryAsync(withOrigin: true, ("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n\tint B;\n}}\n"), ("src/C.cs", "class C\n{\n}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
	}

	[Fact]
	public async Task Checks_TreesOwnConfigTurnsTheRuleOff_StillFailsByThisCopysWidth()
	{
		// Arrange
		await RepositoryAsync(
			withOrigin: true,
			("src/A.cs", "class A\n{\n}\n"),
			("factory/config.json", """{ "gate": { "maxLineWidth": 0 } }"""));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain($"src/A.cs:3 ({_width + 1})");
	}

	[Fact]
	public async Task Checks_NoOriginMain_SkipsTheLineWidthStep()
	{
		// Arrange
		await RepositoryAsync(withOrigin: false, ("src/A.cs", "class A\n{\n}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step =>
			step.StartsWith("skipped\t", StringComparison.Ordinal) && step.Contains("Line width"));
	}

	[Fact]
	public async Task Checks_ShallowCloneThatFetchedOriginMain_SkipsTheLineWidthStep()
	{
		// Arrange: CI's one-commit checkout of the branch, where a build step then fetched origin, so origin/main
		// resolves but shares no history with HEAD.
		await RepositoryAsync(withOrigin: true, ("src/A.cs", "class A\n{\n}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));
		await GitAsync("push", "-q", "origin", "feature/1-test");
		string shallow = Path.Combine(_scratch.Path, "shallow");
		string origin = new Uri(Path.Combine(_scratch.Path, "origin.git")).AbsoluteUri;
		(int cloned, string cloneOutput) = await RunAsync(
			_scratch.Path, "git", "clone", "-q", "--depth", "1", "--branch", "feature/1-test", origin, shallow);
		cloned.Should().Be(0, cloneOutput);
		// actions/checkout's remote fetches every branch, unlike a single-branch clone's.
		(int configured, string configOutput) = await RunAsync(
			shallow, "git", "config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*");
		configured.Should().Be(0, configOutput);
		(int fetched, string fetchOutput) = await RunAsync(shallow, "git", "fetch", "-q", "origin");
		fetched.Should().Be(0, fetchOutput);
		(int resolved, string resolveOutput) = await RunAsync(shallow, "git", "rev-parse", "--verify", "origin/main");
		resolved.Should().Be(0, resolveOutput);

		// Act
		(int exitCode, string output) = await ChecksAsync(shallow);

		// Assert
		exitCode.Should().Be(0, output);
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(shallow, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step =>
			step.StartsWith("skipped\t", StringComparison.Ordinal) && step.Contains("Line width"));
	}

	// One column over the width.
	private string Long => new('x', _width + 1);

	// A repository on main with the given files committed, pushed to a bare origin when asked.
	private async Task RepositoryAsync(bool withOrigin, params (string Path, string Text)[] files)
	{
		Assert.SkipWhen(_width == 0, "This copy's gate.maxLineWidth is 0, so the line rule is off.");
		Directory.CreateDirectory(Tree);
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", files);
		if (withOrigin)
		{
			await RunAsync(_scratch.Path, "git", "init", "-q", "--bare", "origin.git");
			await GitAsync("remote", "add", "origin", "../origin.git");
			await GitAsync("push", "-q", "origin", "main");
		}
	}

	// A feature branch off main with the given files changed.
	private async Task BranchAsync(params (string Path, string Text)[] files)
	{
		await GitAsync("checkout", "-q", "-b", "feature/1-test");
		await CommitAsync("branch", files);
	}

	private async Task CommitAsync(string message, (string Path, string Text)[] files)
	{
		foreach ((string path, string text) in files)
		{
			string full = Path.Combine(Tree, path);
			Directory.CreateDirectory(Path.GetDirectoryName(full)!);
			await File.WriteAllTextAsync(full, text, TestContext.Current.CancellationToken);
		}

		await GitAsync("add", "-A");
		await GitAsync("commit", "-q", "-m", message);
	}

	private async Task GitAsync(params string[] args)
	{
		(int exitCode, string output) = await RunAsync(Tree, "git", args);
		exitCode.Should().Be(0, output);
	}

	private Task<(int ExitCode, string Output)> ChecksAsync(string? tree = null)
	{
		tree ??= Tree;
		return RunAsync(tree, "bash", Path.Combine(_copy, "factory", "checks.sh"), "--in", tree);
	}

	private static async Task<(int ExitCode, string Output)> RunAsync(string folder, string program, params string[] args)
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

		// The scratch repository is the only one git may touch: drop any repository the test run inherited, and any user
		// or system git config.
		string[] inherited = [.. start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal))];
		foreach (string name in inherited)
		{
			start.Environment.Remove(name);
		}

		start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
		start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
		start.Environment["GIT_AUTHOR_NAME"] = "test";
		start.Environment["GIT_AUTHOR_EMAIL"] = "test@example.invalid";
		start.Environment["GIT_COMMITTER_NAME"] = "test";
		start.Environment["GIT_COMMITTER_EMAIL"] = "test@example.invalid";

		using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start.");
		Task<string> stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
		Task<string> stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
		await process.WaitForExitAsync(TestContext.Current.CancellationToken);
		return (process.ExitCode, await stdout + await stderr);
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

	private static int ReadWidth(string copy)
	{
		string config = Path.Combine(copy, "factory", "config.json");
		if (!File.Exists(config))
		{
			return 120;
		}

		using JsonDocument document = JsonDocument.Parse(File.ReadAllText(config));
		return document.RootElement.TryGetProperty("gate", out JsonElement gate)
			&& gate.TryGetProperty("maxLineWidth", out JsonElement width)
				? width.GetInt32()
				: 120;
	}
}
