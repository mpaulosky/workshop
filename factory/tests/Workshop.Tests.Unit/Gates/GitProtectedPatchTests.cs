// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitProtectedPatchTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

// These run git in a scratch repository, as the Gate does in a job's worktree.
public sealed class GitProtectedPatchTests : IDisposable
{
	private const string Workflow = ".github/workflows/ci.yml";

	private readonly TempDirectory _scratch = new();
	private readonly GitProtectedPatch _sut = new(new ScratchGit());

	private string Tree => _scratch.Path;

	public void Dispose()
	{
		_scratch.Dispose();
	}

	// A person's go-ahead holds across a clean merge of main, so main moving on doesn't need a second one.
	[Fact]
	public async Task ReadAsync_AfterACleanMergeOfMain_KeepsTheId()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync("HEAD")).Value!;
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("main moves on", ("src/Other.cs", "class Other {}\n"));
		await GitAsync("update-ref", "refs/remotes/origin/main", "main");
		await GitAsync("checkout", "-q", "feature/1-ci");
		await GitAsync("merge", "-q", "--no-edit", "main");

		// Act
		Outcome<string> after = await ReadAsync("HEAD");

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().Be(before);
	}

	[Fact]
	public async Task ReadAsync_AnotherChangeToAProtectedFile_ChangesTheId()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync("HEAD")).Value!;
		await CommitAsync("more", (Workflow, "on: push\njobs: { other: {} }\n"));

		// Act
		Outcome<string> after = await ReadAsync("HEAD");

		// Assert
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// A space can change what a command or a workflow does, so the id keeps every byte of the protected changes.
	[Fact]
	public async Task ReadAsync_WhitespaceOnlyChangeToAProtectedFile_ChangesTheId()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync("HEAD")).Value!;
		await CommitAsync("spaces", (Workflow, "on:  [push, pull_request]\n"));

		// Act
		Outcome<string> after = await ReadAsync("HEAD");

		// Assert
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// patch-id ignores line numbers, so the same lines added inside another copy of the same block would keep it.
	[Fact]
	public async Task ReadAsync_SameLinesAddedAtAnotherPlace_ChangesTheId()
	{
		// Arrange
		const string Block = "a\nb\nc\nd\ne\nf\n";
		const string File = "scripts/run.sh";
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (File, Block + "1\n2\n3\n4\n5\n6\n7\n8\n" + Block));
		await GitAsync("update-ref", "refs/remotes/origin/main", "main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		await CommitAsync("first", (File, "a\nb\nc\nrm x\nd\ne\nf\n1\n2\n3\n4\n5\n6\n7\n8\n" + Block));
		string before = (await _sut.ReadAsync(Tree, "HEAD", [File], TestContext.Current.CancellationToken)).Value!;
		await CommitAsync("moved", (File, Block + "1\n2\n3\n4\n5\n6\n7\n8\na\nb\nc\nrm x\nd\ne\nf\n"));

		// Act
		Outcome<string> after = await _sut.ReadAsync(Tree, "HEAD", [File], TestContext.Current.CancellationToken);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// An entry is a file's name: one written as git's pathspec magic can't leave a protected file out of the id.
	[Fact]
	public async Task ReadAsync_EntryWrittenAsAPathspecPattern_IsTakenAsAFileName()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();
		IReadOnlyList<string> files = [Workflow, ":(exclude).github/workflows/ci.yml"];
		string before = (await _sut.ReadAsync(Tree, "HEAD", files, TestContext.Current.CancellationToken)).Value!;
		await CommitAsync("more", (Workflow, "on: push\njobs: { other: {} }\n"));

		// Act
		Outcome<string> after = await _sut.ReadAsync(Tree, "HEAD", files, TestContext.Current.CancellationToken);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	[Fact]
	public async Task ReadAsync_ChangeOutsideTheProtectedFiles_KeepsTheId()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync("HEAD")).Value!;
		await CommitAsync("code", ("src/App.cs", "class App { int x; }\n"));

		// Act
		Outcome<string> after = await ReadAsync("HEAD");

		// Assert
		after.Value.Should().Be(before);
	}

	[Fact]
	public async Task ReadAsync_NoProtectedFilesNamed_IsEmpty()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();

		// Act
		Outcome<string> outcome = await _sut.ReadAsync(Tree, "HEAD", [], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEmpty();
	}

	[Fact]
	public async Task ReadAsync_UnknownHead_FailsWithGitsError()
	{
		// Arrange
		await BranchWithAProtectedChangeAsync();

		// Act
		Outcome<string> outcome = await ReadAsync("no-such-commit");

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().NotBeEmpty();
	}

	private Task<Outcome<string>> ReadAsync(string head)
	{
		return _sut.ReadAsync(Tree, head, [Workflow], TestContext.Current.CancellationToken);
	}

	// main with a workflow and some code, origin/main at it, and a branch that changes both.
	private async Task BranchWithAProtectedChangeAsync()
	{
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (Workflow, "on: push\n"), ("src/App.cs", "class App {}\n"));
		await GitAsync("update-ref", "refs/remotes/origin/main", "main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		await CommitAsync("branch", (Workflow, "on: [push, pull_request]\n"), ("src/App.cs", "class App { }\n"));
	}

	private async Task CommitAsync(string message, params (string Path, string Text)[] files)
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
		CommandResult result =
			await new ScratchGit().RunAsync(["-C", Tree, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
	}

	// git with no repository, user or system config inherited from the test run, as ChecksScriptTests runs it.
	private sealed class ScratchGit : IInputCommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return RunCoreAsync(args, null, cancellationToken);
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			return RunCoreAsync(args, input, cancellationToken);
		}

		private static async Task<CommandResult> RunCoreAsync(
			IReadOnlyList<string> args, string? input, CancellationToken cancellationToken)
		{
			ProcessStartInfo start = new("git")
			{
				RedirectStandardInput = true,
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
			start.Environment["GIT_AUTHOR_NAME"] = "test";
			start.Environment["GIT_AUTHOR_EMAIL"] = "test@example.invalid";
			start.Environment["GIT_COMMITTER_NAME"] = "test";
			start.Environment["GIT_COMMITTER_EMAIL"] = "test@example.invalid";

			using Process process = Process.Start(start) ?? throw new InvalidOperationException("git didn't start.");
			Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
			await process.StandardInput.WriteAsync((input ?? string.Empty).AsMemory(), cancellationToken);
			process.StandardInput.Close();
			await process.WaitForExitAsync(cancellationToken);
			return new CommandResult(process.ExitCode, await output, await error);
		}
	}
}
