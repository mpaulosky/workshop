// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitBranchChangesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

public sealed class GitBranchChangesTests
{
	private const string Worktree = "/repo/.worktrees/42";
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
	private const string Base = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";

	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly GitBranchChanges _sut;

	public GitBranchChangesTests()
	{
		_sut = new GitBranchChanges(_git);
		Git(["status", "--porcelain"], new CommandResult(0, string.Empty, string.Empty));
		Git(["rev-parse", "HEAD"], new CommandResult(0, Head + "\n", string.Empty));
		Git(
			["--no-replace-objects", "diff", "-z", "--name-status", "--no-renames", "origin/main...HEAD"],
			new CommandResult(0, "M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/Program Tests.cs\0", string.Empty));
		Git(
			[
				"--no-replace-objects", "diff", "-U0", "--no-color", "--no-ext-diff", "--no-renames",
				"origin/main...HEAD", "--", "*.cs", "*.razor",
			],
			new CommandResult(0, "--- a/src/UI/Program.cs\n+++ b/src/UI/Program.cs\n@@ -4,0 +5 @@\n+app.Run();\n", string.Empty));
		Git(["--no-replace-objects", "merge-base", "origin/main", "HEAD"], new CommandResult(0, Base + "\n", string.Empty));
		Git(
			["--no-replace-objects", "rev-list", "--reverse", "--no-merges", "origin/main..HEAD"],
			new CommandResult(0, "t1\nc1\n", string.Empty));
		Commit("t1", "tests/UI.Tests.Unit/Program Tests.cs\0");
		Commit("c1", "src/UI/Program.cs\0tests/UI.Tests.Unit/Program Tests.cs\0");
	}

	[Fact]
	public async Task ReadAsync_CleanBranch_ReadsItsHeadBaseChangedFilesAndCommitsOldestFirst()
	{
		// Arrange

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(new
		{
			Head,
			MergeBase = Base,
			Clean = true,
			Changed = new[]
			{
				new ChangedFile("M", "src/UI/Program.cs"),
				new ChangedFile("A", "tests/UI.Tests.Unit/Program Tests.cs"),
			},
			Commits = new[]
			{
				new BranchCommit("t1", ["tests/UI.Tests.Unit/Program Tests.cs"]),
				new BranchCommit("c1", ["src/UI/Program.cs", "tests/UI.Tests.Unit/Program Tests.cs"]),
			},
			Added = new[] { new AddedLine("src/UI/Program.cs", 5, "app.Run();") },
		}, options => options.WithStrictOrdering());
	}

	[Fact]
	public async Task ReadAsync_MainAsACommit_ComparesTheBranchWithThatCommit()
	{
		// Arrange
		const string main = "e1f2a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4";
		Git(
			["--no-replace-objects", "diff", "-z", "--name-status", "--no-renames", $"{main}...HEAD"],
			new CommandResult(0, string.Empty, string.Empty));
		Git(
			[
				"--no-replace-objects", "diff", "-U0", "--no-color", "--no-ext-diff", "--no-renames",
				$"{main}...HEAD", "--", "*.cs", "*.razor",
			],
			new CommandResult(0, string.Empty, string.Empty));
		Git(["--no-replace-objects", "merge-base", main, "HEAD"], new CommandResult(0, main + "\n", string.Empty));
		Git(
			["--no-replace-objects", "rev-list", "--reverse", "--no-merges", $"{main}..HEAD"],
			new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(Worktree, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.MergeBase.Should().Be(main);
		outcome.Value.Commits.Should().BeEmpty();
	}

	[Fact]
	public async Task ReadAsync_UncommittedOrUntrackedFiles_IsNotClean()
	{
		// Arrange
		Git(["status", "--porcelain"], new CommandResult(0, " M src/UI/Program.cs\n?? notes.txt\n", string.Empty));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Clean.Should().BeFalse();
	}

	[Fact]
	public async Task ReadAsync_NoCommitsSinceMain_HasNoCommitsOrChanges()
	{
		// Arrange
		Git(
			["--no-replace-objects", "diff", "-z", "--name-status", "--no-renames", "origin/main...HEAD"],
			new CommandResult(0, string.Empty, string.Empty));
		Git(
			["--no-replace-objects", "rev-list", "--reverse", "--no-merges", "origin/main..HEAD"],
			new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Changed.Should().BeEmpty();
		outcome.Value.Commits.Should().BeEmpty();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff-tree")), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("status")]
	[InlineData("rev-parse")]
	[InlineData("diff")]
	[InlineData("merge-base")]
	[InlineData("rev-list")]
	[InlineData("diff-tree")]
	public async Task ReadAsync_GitFails_FailsAsGitFailedWithItsError(string command)
	{
		// Arrange
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == command),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: bad revision 'origin/main...HEAD'\n"));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Git.Failed",
			Message = "fatal: bad revision 'origin/main...HEAD'",
		});
	}

	[Fact]
	public async Task ReadAsync_AddedLinesDiffFails_FailsAsGitFailedWithItsError()
	{
		// Arrange
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("-U0")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: bad pathspec\n"));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "Git.Failed", Message = "fatal: bad pathspec" });
	}

	[Fact]
	public async Task ReadAsync_MainReplacedByAnotherCommit_ReportsOnlyTheBranchsOwnChanges()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = Path.Combine(folder.Path, "repo");
		await RealGit(git, folder.Path, "init", "--initial-branch=main", root);
		await RealGit(git, root, "config", "user.email", "tests@example.invalid");
		await RealGit(git, root, "config", "user.name", "Tests");
		await RealGit(git, root, "config", "commit.gpgsign", "false");
		await RealGit(git, root, "config", "core.hooksPath", "no-hooks");
		string start = await CommitFileAsync(git, root, "start.txt", "start");
		string main = await CommitFileAsync(git, root, "m.txt", "main");
		await RealGit(git, root, "checkout", "-b", "replacement", start);
		string replacement = await CommitFileAsync(git, root, "other.txt", "replacement");
		await RealGit(git, root, "checkout", "-b", "branch", main);
		await CommitFileAsync(git, root, "branch.txt", "branch");
		await RealGit(git, root, "replace", main, replacement);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Changed.Should().Equal(new ChangedFile("A", "branch.txt"));
	}

	[Fact]
	public async Task ReadAsync_ReadsObjects_IgnoresReplaceRefsOnEveryObjectRead()
	{
		// Arrange
		List<IReadOnlyList<string>> calls = [];
		_git.When(git => git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()))
			.Do(call => calls.Add(call.Arg<IReadOnlyList<string>>()));

		// Act
		await _sut.ReadAsync(Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		string[] objectReads = ["diff", "rev-list", "diff-tree"];
		List<IReadOnlyList<string>> reads = [.. calls.Where(args => objectReads.Contains(CommandOf(args)))];
		reads.Select(CommandOf).Should().BeEquivalentTo(["diff", "diff", "rev-list", "diff-tree", "diff-tree"]);
		reads.Should().AllSatisfy(args => args[2].Should().Be("--no-replace-objects", string.Join(' ', args)));
	}

	private void Commit(string sha, string files)
	{
		Git(
			["--no-replace-objects", "diff-tree", "--no-commit-id", "--name-only", "-r", "-z", sha],
			new CommandResult(0, files, string.Empty));
	}

	// Answers exactly this git command run in the worktree.
	private void Git(string[] args, CommandResult result)
	{
		string[] expected = ["-C", Worktree, .. args];
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(actual => actual.SequenceEqual(expected)), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// The git command after -C <folder> and any options before it.
	private static string? CommandOf(IReadOnlyList<string> args)
	{
		return args.Skip(2).FirstOrDefault(arg => !arg.StartsWith("--", StringComparison.Ordinal));
	}

	// Commits one new file in a real repository, and answers the commit's id.
	private static async Task<string> CommitFileAsync(ICommandRunner git, string root, string file, string message)
	{
		await File.WriteAllTextAsync(Path.Combine(root, file), message + "\n", TestContext.Current.CancellationToken);
		await RealGit(git, root, "add", file);
		await RealGit(git, root, "commit", "-m", message);
		return (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
	}

	private static async Task<string> RealGit(ICommandRunner git, string folder, params string[] args)
	{
		CommandResult result = await git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}
}
