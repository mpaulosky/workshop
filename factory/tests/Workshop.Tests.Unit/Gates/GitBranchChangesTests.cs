// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitBranchChangesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Buffers.Binary;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

public sealed class GitBranchChangesTests
{
	private const string Worktree = "/repo/.worktrees/42";
	private const string Head = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
	private const string Base = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";

	// What every command of a read starts with, after -C <worktree>: no replace refs, no fetch of a missing object, no
	// index refresh, no commit-graph, no hint about the grafts file GIT_GRAFT_FILE names, no file monitor, no shallow
	// file.
	private static readonly string[] AsStored =
	[
		"--no-replace-objects", "--no-lazy-fetch", "--no-optional-locks", "-c", "core.commitGraph=false",
		"-c", "advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false", "--shallow-file", "",
	];

	// The status a read asks for, which states its own untracked-files mode.
	private static readonly string[] StatusCommand =
	[
		"status", "--porcelain", "--ignore-submodules=dirty", "--untracked-files=normal",
	];

	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly GitBranchChanges _sut;

	public GitBranchChangesTests()
	{
		_sut = new GitBranchChanges(_git);
		Git(
			[.. AsStored, "config", "-z", "--name-only", "--get-regexp", WorktreeGitTests.FilterNames],
			new CommandResult(1, string.Empty, string.Empty));
		Git([.. AsStored, "config", "--get-all", "core.worktree"], new CommandResult(1, string.Empty, string.Empty));
		Git(
			[.. AsStored, "rev-parse", "--path-format=absolute", "--git-path", "info/attributes"],
			new CommandResult(0, "/repo/.git/no-such-folder/info/attributes\n", string.Empty));
		Git(
			[.. AsStored, "rev-parse", "--git-path", "info/attributes"],
			new CommandResult(0, ".git/no-such-folder/info/attributes\n", string.Empty));
		Git(
			[
				.. AsStored, "config", "-z", "--show-scope", "--name-only", "--get-regexp",
				@"^core\.(attributesfile|autocrlf|eol)$",
			],
			new CommandResult(1, string.Empty, string.Empty));
		Git([.. AsStored, "ls-files", "--stage", "-z"], new CommandResult(0, string.Empty, string.Empty), shared: true);
		Git([.. AsStored, .. StatusCommand], new CommandResult(0, string.Empty, string.Empty), shared: true, plain: true);
		Git([.. AsStored, "ls-files", "-v", "-z"], new CommandResult(0, string.Empty, string.Empty), shared: true);
		Git(
			[.. AsStored, "ls-files", "--others", "--ignored", "--exclude-standard", "-z"],
			new CommandResult(0, string.Empty, string.Empty), shared: true, plain: true);
		Git([.. AsStored, "rev-parse", "HEAD"], new CommandResult(0, Head + "\n", string.Empty));
		Git(
			[.. AsStored, "rev-parse", "--git-path", "info/grafts"],
			new CommandResult(0, ".git/no-such-folder/info/grafts\n", string.Empty));
		Git(
			[.. AsStored, "rev-parse", "--path-format=absolute", "--git-path", "info/grafts"],
			new CommandResult(0, "/repo/.git/no-such-folder/info/grafts\n", string.Empty));
		Git(
			[
				.. AsStored, "diff", "-z", "--name-status", "--no-renames", "--no-ext-diff", "--no-textconv",
				"--ignore-submodules=none", $"origin/main...{Head}",
			],
			new CommandResult(0, "M\0src/UI/Program.cs\0A\0tests/UI.Tests.Unit/Program Tests.cs\0", string.Empty));
		Git(
			[
				.. AsStored, "diff", "-U0", "--no-color", "--no-ext-diff", "--no-textconv", "--submodule=short", "--no-renames",
				"--text", "--src-prefix=a/", "--dst-prefix=b/", "--inter-hunk-context=0",
				$"origin/main...{Head}", "--", "*.cs", "*.razor",
			],
			new CommandResult(0, "--- a/src/UI/Program.cs\n+++ b/src/UI/Program.cs\n@@ -4,0 +5 @@\n+app.Run();\n", string.Empty));
		Git([.. AsStored, "merge-base", "origin/main", Head], new CommandResult(0, Base + "\n", string.Empty));
		Git(
			[.. AsStored, "rev-list", "--reverse", "--no-merges", $"origin/main..{Head}"],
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
			[
				.. AsStored, "diff", "-z", "--name-status", "--no-renames", "--no-ext-diff", "--no-textconv",
				"--ignore-submodules=none", $"{main}...{Head}",
			],
			new CommandResult(0, string.Empty, string.Empty));
		Git(
			[
				.. AsStored, "diff", "-U0", "--no-color", "--no-ext-diff", "--no-textconv", "--submodule=short", "--no-renames",
				"--text", "--src-prefix=a/", "--dst-prefix=b/", "--inter-hunk-context=0",
				$"{main}...{Head}", "--", "*.cs", "*.razor",
			],
			new CommandResult(0, string.Empty, string.Empty));
		Git([.. AsStored, "merge-base", main, Head], new CommandResult(0, main + "\n", string.Empty));
		Git(
			[.. AsStored, "rev-list", "--reverse", "--no-merges", $"{main}..{Head}"],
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
		Git(
			[.. AsStored, .. StatusCommand],
			new CommandResult(0, " M src/UI/Program.cs\n?? notes.txt\n", string.Empty), shared: true, plain: true);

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
			[
				.. AsStored, "diff", "-z", "--name-status", "--no-renames", "--no-ext-diff", "--no-textconv",
				"--ignore-submodules=none", $"origin/main...{Head}",
			],
			new CommandResult(0, string.Empty, string.Empty));
		Git(
			[.. AsStored, "rev-list", "--reverse", "--no-merges", $"origin/main..{Head}"],
			new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Changed.Should().BeEmpty();
		outcome.Value.Commits.Should().BeEmpty();
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff-tree")),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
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
		CommandResult failure = new(128, string.Empty, "fatal: bad revision 'origin/main...HEAD'\n");
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => CommandOf(args) == command),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(failure);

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
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("-U0")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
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

	[Theory]
	[MemberData(nameof(AwkwardFileNames.All), MemberType = typeof(AwkwardFileNames))]
	public async Task ReadAsync_FileWithAnAwkwardName_ReportsItUnderItsRealNameOrRefusesOneNotUtf8(string name)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string main = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "-b", "branch");
		try
		{
			await AwkwardFileNames.WriteAsync(root, name, "added\n");
			await RealGit(git, root, "add", "-A");
			await RealGit(git, root, "commit", "-m", "awkward");
			string head = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
			GitBranchChanges sut = new(git);

			// Act
			Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

			// Assert
			if (!AwkwardFileNames.IsUtf8(name))
			{
				// Such a file can't be asked about by name, so whether it was edited can't be told.
				outcome.Value.Should().BeNull();
				outcome.ErrorCode.Should().Be("Git.Failed");
				outcome.Message.Should().Be(
					$"{root} has a tracked file whose path isn't UTF-8 (li\uFFFDb.log), so its changes can't be read.");
				return;
			}

			outcome.ErrorCode.Should().BeNull(outcome.Message);
			outcome.Value!.Changed.Should().Equal(new ChangedFile("A", name));
			BranchCommit commit = outcome.Value.Commits.Should().ContainSingle().Which;
			commit.Sha.Should().Be(head);
			commit.Paths.Should().Equal(name);
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(root);
		}
	}

	[Fact]
	public async Task ReadAsync_CommitGraphGivingMainAnotherParent_ReportsTheBranchsOwnChanges()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string start = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "-b", "branch");
		string head = await CommitFileAsync(git, root, "branch.txt", "branch");
		await RealGit(git, root, "checkout", "main");
		string mainsParent = await CommitFileAsync(git, root, "m.txt", "main");
		string main = await CommitFileAsync(git, root, "m2.txt", "main again");
		await RealGit(git, root, "checkout", "branch");
		await RealGit(git, root, "commit-graph", "write", "--reachable");

		// Read through this graph, the branch's head is an ancestor of main, so the merge base is the head and the
		// three-dot diff is empty. merge-base follows the parent main's own commit gets. diff reads the two commits it
		// is given from their objects and only their ancestors from the graph, so it follows the one main's parent gets.
		ForgeCommitGraph(root, head, main, mainsParent);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Changed.Should().Equal(new ChangedFile("A", "branch.txt"));
		outcome.Value.MergeBase.Should().Be(start);
	}

	[Fact]
	public async Task ReadAsync_GraftsFileHoldingAnything_FailsAsGitFailedNamingIt()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string start = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "-b", "branch");
		string head = await CommitFileAsync(git, root, "branch.txt", "branch");
		await RealGit(git, root, "checkout", "main");
		string main = await CommitFileAsync(git, root, "m.txt", "main");
		await RealGit(git, root, "checkout", "branch");

		// The folder as git names it, which is its resolved path where the temporary folder is a symbolic link.
		string resolved = (await RealGit(git, root, "rev-parse", "--show-toplevel")).Trim();
		string grafts = Path.Combine(resolved, ".git", "info", "grafts");
		Directory.CreateDirectory(Path.GetDirectoryName(grafts)!);
		await File.WriteAllTextAsync(grafts, $"{main} {start} {head}\n", TestContext.Current.CancellationToken);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"{grafts} gives commits other parents than their own, so the diff can't be trusted.");
	}

	[Fact]
	public async Task ReadAsync_GraftsFileAPipeThatFeedsAGraft_FailsAsGitFailedNamingIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no named pipes in a folder.");
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, string graft, string grafts) = await RepositoryWithAGraftAsync(git, folder);

		// A pipe has no length, and a command the job left running hands each reader the graft.
		CommandResult made = await new ProcessCommandRunner("mkfifo").RunAsync(
			[grafts], TestContext.Current.CancellationToken);
		made.ExitCode.Should().Be(0, made.Error);
		using CancellationTokenSource stop = new();
		Task feeder = Task.Run(() => FeedPipe(grafts, graft, stop.Token), TestContext.Current.CancellationToken);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		await stop.CancelAsync();
		using (File.OpenHandle(grafts, FileMode.Open, FileAccess.ReadWrite))
		{
			// A reader, which lets the feeder's open return and see it's stopped.
			await feeder;
		}

		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"{grafts} isn't a plain file, so what git reads from it can't be checked.");
	}

	[Fact]
	public async Task ReadAsync_GraftsFileALinkToAnEmptyFile_FailsAsGitFailedNamingIt()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, _, _) = await RepositoryWithAGraftAsync(git, folder);

		// The file the link names is empty now, as a /proc/<pid>/cmdline file always says it is, whatever it holds.
		// Git names the grafts file by what the link leads to, so the link is named as the worktree's own path has it.
		string target = Path.Combine(folder.Path, "empty");
		await File.WriteAllTextAsync(target, string.Empty, TestContext.Current.CancellationToken);
		string link = Path.Combine(root, ".git", "info", "grafts");
		File.CreateSymbolicLink(link, target);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"{link} isn't a plain file, so what git reads from it can't be checked.");
	}

	[Fact]
	public async Task ReadAsync_GraftsFileAFolder_FailsAsGitFailedNamingIt()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, _, string grafts) = await RepositoryWithAGraftAsync(git, folder);
		Directory.CreateDirectory(grafts);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"{grafts} isn't a plain file, so what git reads from it can't be checked.");
	}

	[Theory]
	[InlineData("odd\nfolder", "odd folder")]
	[InlineData("odd\u001b[31mfolder", "odd [31mfolder")]
	[InlineData("odd\u2028\u202efolder", "odd  folder")]
	public async Task ReadAsync_GraftsFileHoldingAnythingInAFolderWithHiddenCharacters_ShowsThemAsSpaces(
		string odd, string shown)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name with a line break or an escape.");
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, string graft, string grafts) = await RepositoryWithAGraftAsync(git, folder, odd);
		await File.WriteAllTextAsync(grafts, graft, TestContext.Current.CancellationToken);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		string named = grafts.Replace(odd, shown, StringComparison.Ordinal);
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"{named} gives commits other parents than their own, so the diff can't be trusted.");
	}

	[Theory]
	[InlineData("a link", "odd\nfolder", "odd folder")]
	[InlineData("a link", "odd\u001b[31mfolder", "odd [31mfolder")]
	[InlineData("a link", "odd\u2028\u202efolder", "odd  folder")]
	[InlineData("a folder", "odd\nfolder", "odd folder")]
	[InlineData("a folder", "odd\u001b[31mfolder", "odd [31mfolder")]
	[InlineData("a folder", "odd\u2028\u202efolder", "odd  folder")]
	public async Task ReadAsync_GraftsFileNotPlainInAFolderWithHiddenCharacters_ShowsThemAsSpaces(
		string planted, string odd, string shown)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name with a line break or an escape.");
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, _, string grafts) = await RepositoryWithAGraftAsync(git, folder, odd);

		// The link is named as the worktree's own path has it, and its target is in a folder with an ordinary name.
		string path = planted == "a link" ? Path.Combine(root, ".git", "info", "grafts") : grafts;
		if (planted == "a link")
		{
			string target = Path.Combine(folder.Path, "empty");
			await File.WriteAllTextAsync(target, string.Empty, TestContext.Current.CancellationToken);
			File.CreateSymbolicLink(path, target);
		}
		else
		{
			Directory.CreateDirectory(path);
		}

		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		string named = path.Replace(odd, shown, StringComparison.Ordinal);
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"{named} isn't a plain file, so what git reads from it can't be checked.");
	}

	[Fact]
	public async Task ReadAsync_GraftsFileEmpty_ReportsTheBranchsOwnChanges()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, _, string grafts) = await RepositoryWithAGraftAsync(git, folder);
		await File.WriteAllTextAsync(grafts, string.Empty, TestContext.Current.CancellationToken);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Changed.Should().Equal(new ChangedFile("A", "branch.txt"));
	}

	[Fact]
	public async Task ReadAsync_ShallowFileCuttingABranchCommitsParents_ReportsTheBranchsOwnChanges()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string start = await CommitFileAsync(git, root, "start.txt", "start");
		string main = await CommitFileAsync(git, root, "m.txt", "main");
		await RealGit(git, root, "checkout", "-b", "side", start);
		await CommitFileAsync(git, root, "other.txt", "side");
		await RealGit(git, root, "checkout", "-b", "branch", main);
		string first = await CommitFileAsync(git, root, "branch.txt", "branch");
		await RealGit(git, root, "merge", "-s", "ours", "-m", "merge side", "side");

		// Read through this file, the branch's first commit has no parent, so the branch meets main only at start,
		// through the side branch, and the diff from there holds main's m.txt too.
		await File.WriteAllTextAsync(
			Path.Combine(root, ".git", "shallow"), first + "\n", TestContext.Current.CancellationToken);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Changed.Should().Equal(new ChangedFile("A", "branch.txt"));
		outcome.Value.MergeBase.Should().Be(main);
	}

	[Fact]
	public async Task ReadAsync_GraftsLookupFails_FailsAsGitFailedWithItsError()
	{
		// Arrange
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("--git-path")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: not a git repository\n"));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "Git.Failed", Message = "fatal: not a git repository" });
	}

	[Fact]
	public async Task ReadAsync_GraftsLookupAsWrittenFails_FailsAsGitFailedWithItsError()
	{
		// Arrange
		Git(
			[.. AsStored, "rev-parse", "--git-path", "info/grafts"],
			new CommandResult(128, string.Empty, "fatal: no path\n"));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "Git.Failed", Message = "fatal: no path" });
	}

	[Fact]
	public async Task ReadAsync_GraftsLookupAsWrittenPrintsNoPath_FailsAsGitFailed()
	{
		// Arrange
		Git([.. AsStored, "rev-parse", "--git-path", "info/grafts"], new CommandResult(0, "\n", string.Empty));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Git.Failed",
			Message = "git rev-parse printed no path for the grafts file.",
		});
	}

	[Fact]
	public async Task ReadAsync_GraftsLookupPrintsNoPath_FailsAsGitFailed()
	{
		// Arrange
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("--git-path")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "\n", string.Empty));

		// Act
		Outcome<BranchChanges> outcome = await _sut.ReadAsync(
			Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "Git.Failed",
			Message = "git rev-parse printed no path for the grafts file.",
		});
	}

	[Fact]
	public async Task ReadAsync_ReadsObjects_IgnoresReplaceRefsOnEveryObjectRead()
	{
		// Arrange
		// Every call is answered, whatever its options, so a read that lost some still runs and is judged below.
		List<IReadOnlyList<string>> calls = [];
		RecordEveryCall((args, _) => calls.Add(args));

		// Act
		await _sut.ReadAsync(Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		string[] objectReads = ["diff", "merge-base", "rev-list", "diff-tree"];
		List<IReadOnlyList<string>> reads = [.. calls.Where(args => objectReads.Contains(CommandOf(args)))];
		reads.Select(CommandOf).Should().Equal("diff", "diff", "merge-base", "rev-list", "diff-tree", "diff-tree");
		reads.Should().AllSatisfy(args => args.Skip(2).Take(11).Should().Equal(
			[
				"--no-replace-objects", "--no-lazy-fetch", "--no-optional-locks", "-c", "core.commitGraph=false",
				"-c", "advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false", "--shallow-file", "",
			],
			string.Join(' ', args)));
	}

	[Fact]
	public async Task ReadAsync_CleanBranch_SetsTheGraftFileOnEveryReadButTheGraftsLookups()
	{
		// Arrange
		List<(string? Command, string? GraftFile)> calls = [];
		RecordEveryCall((args, environment) =>
			calls.Add((CommandOf(args), environment?.GetValueOrDefault("GIT_GRAFT_FILE"))));

		// Act
		await _sut.ReadAsync(Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		calls.Should().Equal(
			("config", "/dev/null"),
			("config", "/dev/null"),
			("rev-parse", "/dev/null"),
			("rev-parse", "/dev/null"),
			("config", "/dev/null"),
			("ls-files", "/dev/null"),
			("config", "/dev/null"),
			("status", "/dev/null"),
			("ls-files", "/dev/null"),
			("ls-files", "/dev/null"),
			("rev-parse", "/dev/null"),
			("rev-parse", null),
			("rev-parse", null),
			("diff", "/dev/null"),
			("diff", "/dev/null"),
			("merge-base", "/dev/null"),
			("rev-list", "/dev/null"),
			("diff-tree", "/dev/null"),
			("diff-tree", "/dev/null"));
	}

	[Fact]
	public async Task ReadAsync_GraftsFileWrittenAfterTheCheck_ReportsTheBranchsOwnChanges()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main, string graft, string grafts) = await RepositoryWithAGraftAsync(git, folder);
		string start = (await RealGit(git, root, "rev-parse", $"{main}^")).Trim();
		string head = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
		GitBranchChanges sut = new(new GraftsWrittenBeforeTheFirstDiff(git, grafts, graft));

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Changed.Should().Equal(new ChangedFile("A", "branch.txt"));
		outcome.Value.MergeBase.Should().Be(start);
		outcome.Value.Commits.Should().BeEquivalentTo(
			[new BranchCommit(head, ["branch.txt"])], options => options.WithStrictOrdering());

		// The graft was in place by then: read as git reads it by default, main has the branch's head as a parent.
		(await RealGit(git, root, "merge-base", main, "HEAD")).Trim().Should().Be(head);
	}

	[Fact]
	public async Task ReadAsync_BranchSharesNoCommitWithMain_FailsWithOnlyGitsError()
	{
		// Arrange
		using TempDirectory folder = new();
		UntranslatedGit git = new(new ProcessCommandRunner("git"));
		string root = await NewRepositoryAsync(git, folder);
		string main = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "--orphan", "lone");
		string head = await CommitFileAsync(git, root, "lone.txt", "lone");
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().Be($"fatal: {main}...{head}: no merge base");
	}

	// A process a job's commands left running, or a test during the checks, can move HEAD between two of the reads.
	[Fact]
	public async Task ReadAsync_HeadMovedAfterItWasRead_ReportsTheFirstCommitsChanges()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string start = await CommitFileAsync(git, root, "start.txt", "start");
		string main = await CommitFileAsync(git, root, "m.txt", "main");
		await RealGit(git, root, "checkout", "-b", "decoy", start);
		await CommitFileAsync(git, root, "other.cs", "other");
		await RealGit(git, root, "checkout", "-b", "judged", main);
		string judged = await CommitFileAsync(git, root, "branch.cs", "branch");

		// On the decoy each of the four later reads answers otherwise: other.cs in both diffs, start as the merge base
		// and the decoy's commit.
		GitBranchChanges sut = new(new HeadMovedOnceItWasRead(git, "refs/heads/decoy"));

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Head.Should().Be(judged);
		outcome.Value.MergeBase.Should().Be(main);
		outcome.Value.Changed.Should().Equal(new ChangedFile("A", "branch.cs"));
		outcome.Value.Added.Should().Equal(new AddedLine("branch.cs", 1, "branch"));
		outcome.Value.Commits.Should().BeEquivalentTo(
			[new BranchCommit(judged, ["branch.cs"])], options => options.WithStrictOrdering());

		// HEAD had moved by then.
		(await RealGit(git, root, "symbolic-ref", "HEAD")).Trim().Should().Be("refs/heads/decoy");
	}

	// With -diff, git calls the file binary and prints none of its lines, so a line too long would go unjudged.
	[Fact]
	public async Task ReadAsync_CommittedAttributeTurnsTheDiffOff_ReadsTheLongAddedLine()
	{
		// Arrange
		const string line = "// 45678901234567890123456789012345678901234567890123456789"
			+ "0123456789012345678901234567890123456789012345678901234567890!";
		line.Length.Should().Be(121, "the line is one column over the limit of 120");
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		await WorktreeGitTests.Planted.CommitAttributeAsync(git, root, "*.cs -diff");
		string main = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
		await RealGit(git, root, "checkout", "-b", "branch");
		await CommitFileAsync(git, root, "branch.cs", line);
		(await PlainDiffLinesAsync(git, root, main))
			.Should().Contain("Binary files /dev/null and b/branch.cs differ", "the attribute is in force")
			.And.NotContain(printed => printed.StartsWith('+'), "plain git prints no added line");
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Added.Should().Equal(new AddedLine("branch.cs", 1, line));
	}

	// The file is in a folder named b, since one b/ is taken off the path git prints: with diff.noprefix, a file
	// anywhere else is read under its real path either way.
	[Theory]
	[InlineData("diff.dstPrefix", "other/", "+++ other/b/branch.cs")]
	[InlineData("diff.noprefix", "true", "+++ b/branch.cs")]
	public async Task ReadAsync_ConfigChangesTheDiffsPrefixes_ReadsTheLineUnderItsRealPath(
		string setting, string value, string plainHeader)
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string main = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "-b", "branch");
		Directory.CreateDirectory(Path.Combine(root, "b"));
		await CommitFileAsync(git, root, "b/branch.cs", "branch");
		await RealGit(git, root, "config", setting, value);
		(await PlainDiffLinesAsync(git, root, main))
			.Should().Contain(plainHeader, "the setting is in force");
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Added.Should().Equal(new AddedLine("b/branch.cs", 1, "branch"));
	}

	// With diff.interHunkContext, git joins nearby hunks and prints the unchanged lines between them, which would give
	// the lines after them another number, and the next file's lines this file's path.
	[Fact]
	public async Task ReadAsync_ConfigJoinsNearbyHunks_ReadsEachLineUnderItsOwnPathAndNumber()
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main) = await RepositoryWithNearbyChangesAsync(git, folder);
		await RealGit(git, root, "config", "diff.interHunkContext", "5");
		(await PlainDiffLinesAsync(git, root, main))
			.Should().Contain(" three", "the setting is in force");
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Added.Should().Equal(
			new AddedLine("a.cs", 2, "TWO"), new AddedLine("a.cs", 4, "FOUR"), new AddedLine("b.cs", 1, "second"));
	}

	// An inherited GIT_DIFF_OPTS overrides -U0 and brings the unchanged lines back, with the same harm as joined hunks.
	[Theory]
	[InlineData("-u3")]
	[InlineData("--unified=3")]
	public async Task ReadAsync_InheritedDiffOptionsAskForContext_ReadsEachLineUnderItsOwnPathAndNumber(string options)
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main) = await RepositoryWithNearbyChangesAsync(git, folder);
		(await PlainDiffLinesAsync(git, root, main, options))
			.Should().Contain(" one", "the variable is in force");
		GitBranchChanges sut = new(new InheritingDiffOptions(git, options));

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Added.Should().Equal(
			new AddedLine("a.cs", 2, "TWO"), new AddedLine("a.cs", 4, "FOUR"), new AddedLine("b.cs", 1, "second"));
	}

	// A submodule git is told to ignore is left out of a diff, so one under a protected path would pass unnamed.
	[Theory]
	[InlineData("diff.ignoreSubmodules", false)]
	[InlineData("diff.ignoreSubmodules", true)]
	[InlineData("submodule.lib.ignore", false)]
	[InlineData("submodule.lib.ignore", true)]
	[InlineData(".gitmodules", false)]
	[InlineData(".gitmodules", true)]
	public async Task ReadAsync_SettingIgnoresSubmodules_ReportsTheSubmoduleAmongTheChangedFiles(string place, bool moved)
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main) = await RepositoryIgnoringItsSubmoduleAsync(git, folder, place, moved);
		(await PlainDiffAsync(git, root, main, string.Empty, "--name-status", "--no-renames"))
			.Should().NotContain(printed => printed.EndsWith("\tlib"), "the setting is in force");
		ChangedFile[] expected = moved
			? [new ChangedFile("M", "lib")]
			: [new ChangedFile("A", ".gitmodules"), new ChangedFile("A", "lib")];
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Changed.Should().Equal(expected);
	}

	// git diff-tree doesn't read diff.ignoreSubmodules, but it does read what the config and .gitmodules say of one
	// submodule.
	[Theory]
	[InlineData("diff.ignoreSubmodules", false)]
	[InlineData("diff.ignoreSubmodules", true)]
	[InlineData("submodule.lib.ignore", false)]
	[InlineData("submodule.lib.ignore", true)]
	[InlineData(".gitmodules", false)]
	[InlineData(".gitmodules", true)]
	public async Task ReadAsync_SettingIgnoresSubmodules_ReportsTheSubmoduleAmongItsCommitsFiles(string place, bool moved)
	{
		// Arrange
		using TempDirectory folder = new();
		ProcessCommandRunner git = new("git");
		(string root, string main) = await RepositoryIgnoringItsSubmoduleAsync(git, folder, place, moved);
		string head = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
		string[] files = moved ? ["lib"] : [".gitmodules", "lib"];
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Commits.Should().BeEquivalentTo(
			[new BranchCommit(head, files)], options => options.WithStrictOrdering());
	}

	// The Gate reads a branch outside the sandbox, and a job's commands can write the worktree's git config, which
	// names programs git runs by itself: none of them runs, and the read answers as it would without them.
	[Theory]
	[InlineData("fsmonitor")]
	[InlineData("clean filter")]
	[InlineData("process filter")]
	[InlineData("textconv")]
	[InlineData("hook")]
	public async Task ReadAsync_ProgramsInTheWorktreesConfig_ReadsTheBranchWithoutRunningThem(string program)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		await CommitFileAsync(git, root, "start.txt", "start");

		// The attributes are main's own, committed before any program is named: a status refuses one no commit holds,
		// and the branch's changes stay the one file it adds.
		await WorktreeGitTests.Planted.CommitAttributeAsync(git, root, "start.txt filter=planted\n*.cs diff=planted");
		string main = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
		await RealGit(git, root, "checkout", "-b", "branch");
		await CommitFileAsync(git, root, "branch.cs", "branch");
		string marker = program;
		switch (program)
		{
			case "fsmonitor":
				await planted.FsmonitorAsync(git, root);
				await planted.ControlAsync(git, root, [marker], []);
				break;
			case "clean filter":
				marker = "planted";
				await planted.FilterProgramAsync(git, root, "start.txt");
				await planted.ControlAsync(git, root, [marker], ["start.txt"]);
				break;
			case "process filter":
				marker = "planted";
				await planted.FilterProgramAsync(git, root, "start.txt", kind: "process");
				await planted.ControlAsync(git, root, [marker], ["start.txt"]);
				break;
			case "textconv":
				await RealGit(git, root, "config", "diff.planted.textconv", planted.Program("textconv", "cat \"$1\""));
				await planted.ControlAsync(git, root, [marker], [], "diff", main, "HEAD");
				break;
			default:
				await planted.HookAsync(git, root);
				WorktreeGitTests.Planted.Touch(Path.Combine(root, "start.txt"));
				await planted.ControlAsync(git, root, [marker], ["start.txt"]);
				break;
		}

		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		planted.Ran(marker).Should().BeFalse("the read runs no program the worktree's git config names");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Clean.Should().BeTrue();
		outcome.Value.Changed.Should().Equal(new ChangedFile("A", "branch.cs"));
		outcome.Value.Added.Should().Equal(new AddedLine("branch.cs", 1, "branch"));
	}

	// git fetches an object the repository lacks from a promisor remote by itself, with the program the config names
	// for it: the status, which needs the head's tree, and the first diff, which needs main's commit, fail instead.
	[Theory]
	[InlineData("the head's tree")]
	[InlineData("main's commit")]
	public async Task ReadAsync_PromisorRemoteProgramAndAMissingObject_FailsWithoutRunningIt(string missing)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, folder);
		string main = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "-b", "branch");
		await CommitFileAsync(git, root, "branch.cs", "branch");
		await planted.PromisorAsync(git, root, "planted");
		bool tree = missing == "the head's tree";
		await WorktreeGitTests.DeleteObjectAsync(git, root, tree ? "HEAD^{tree}" : main);
		string[] control = tree ? ["status"] : ["diff", "--name-status", $"{main}...HEAD"];
		await planted.ControlAsync(git, root, ["promisor"], [], control);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		planted.Ran("promisor").Should().BeFalse("the read fetches no missing object");
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Git.Failed");
		outcome.Message.Should().NotBeNullOrWhiteSpace();
	}

	[Fact]
	public async Task ReadAsync_CleanBranch_RunsEveryCommandWithTheProtections()
	{
		// Arrange
		// Every call is answered, whatever its options, so a read that lost some still runs and is judged below.
		const string Read = $"-C|{Worktree}|{WorktreeGitTests.Options}";
		const string Diff = "--no-ext-diff|--no-textconv";
		const string Files = "diff-tree|--no-commit-id|--name-only|-r|-z|--no-textconv|--ignore-submodules=none";

		// What a command that reads the index or the worktree runs with: the seven shared overrides, beside the two of
		// every read, and LC_ALL=C too where its warning about a folder it couldn't open is read. The first one's place
		// is 0 unless this process inherited settings of its own, as in a sandbox.
		_ = int.TryParse(Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT"), out int place);
		bool windows = OperatingSystem.IsWindows();
		(string Key, string Value)[] overrides =
		[
			("core.excludesFile", string.Empty),
			("core.fileMode", windows ? "false" : "true"),
			("core.trustctime", "true"),
			("core.checkStat", "default"),
			("core.untrackedCache", "false"),
			("core.ignoreCase", windows || OperatingSystem.IsMacOS() ? "true" : "false"),
			("core.symlinks", windows ? "false" : "true"),
		];
		string shared = string.Join('|', overrides
			.SelectMany((setting, at) => new[]
			{
				$"GIT_CONFIG_KEY_{place + at}={setting.Key}", $"GIT_CONFIG_VALUE_{place + at}={setting.Value}",
			})
			.Append($"GIT_CONFIG_COUNT={place + overrides.Length}")
			.Append("GIT_GRAFT_FILE=/dev/null")
			.Append("GIT_NO_LAZY_FETCH=1")
			.Order(StringComparer.Ordinal));
		List<(string Line, string? Variables)> calls = [];
		RecordEveryCall((args, environment) => calls.Add((
			string.Join('|', args),
			environment is null ? null : string.Join('|', environment
				.OrderBy(variable => variable.Key, StringComparer.Ordinal)
				.Select(variable => $"{variable.Key}={variable.Value}")))));

		// Act
		await _sut.ReadAsync(Worktree, "origin/main", TestContext.Current.CancellationToken);

		// Assert
		calls.Should().Equal(
			(Read + WorktreeGitTests.FiltersLookup, WorktreeGitTests.Variables),
			(Read + "config|--get-all|core.worktree", "GIT_GRAFT_FILE=/dev/null|GIT_NO_LAZY_FETCH=1"),
			(Read + "rev-parse|--path-format=absolute|--git-path|info/attributes", WorktreeGitTests.Variables),
			(Read + "rev-parse|--git-path|info/attributes", WorktreeGitTests.Variables),
			(Read + WorktreeGitTests.ConversionsLookup, WorktreeGitTests.Variables),
			(Read + WorktreeGitTests.SubmodulesLookup, shared),
			(Read + WorktreeGitTests.FiltersLookup, WorktreeGitTests.Variables),
			(Read + WorktreeGitTests.Status, shared + "|LC_ALL=C"),
			(Read + "ls-files|-v|-z", shared),
			(Read + "ls-files|--others|--ignored|--exclude-standard|-z", shared + "|LC_ALL=C"),
			(Read + "rev-parse|HEAD", WorktreeGitTests.Variables),
			(Read + "rev-parse|--path-format=absolute|--git-path|info/grafts", null),
			(Read + "rev-parse|--git-path|info/grafts", null),
			(
				Read + $"diff|-z|--name-status|--no-renames|{Diff}|--ignore-submodules=none|origin/main...",
				WorktreeGitTests.Variables),
			(
				Read + $"diff|-U0|--no-color|{Diff}|--submodule=short|--no-renames|--text|--src-prefix=a/|--dst-prefix=b/"
					+ "|--inter-hunk-context=0|origin/main...|--|*.cs|*.razor",
				"GIT_DIFF_OPTS=|GIT_GRAFT_FILE=/dev/null|GIT_NO_LAZY_FETCH=1"),
			(Read + "merge-base|origin/main|", WorktreeGitTests.Variables),
			(Read + "rev-list|--reverse|--no-merges|origin/main..", WorktreeGitTests.Variables),
			(Read + Files + "|t1", WorktreeGitTests.Variables),
			(Read + Files + "|c1", WorktreeGitTests.Variables));
	}

	// A submodule has a git config of its own, which a job's commands can write too, and git status asks each
	// submodule for its changes by itself. The status asks none that way and reads each one as it reads the worktree.
	[Theory]
	[InlineData("fsmonitor", false)]
	[InlineData("fsmonitor", true)]
	[InlineData("clean filter", false)]
	[InlineData("clean filter", true)]
	public async Task ReadAsync_ProgramInASubmodulesConfig_ReadsWhetherItIsCleanWithoutRunningIt(
		string program, bool edited)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		ProcessCommandRunner git = new("git");
		string root = await RepositoryWithSubmodulesAsync(git, folder, nested: false);
		string main = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
		string marker = await PlantInSubmoduleAsync(git, new(outside.Path), root, "lib", "lib.txt", program, edited);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		new WorktreeGitTests.Planted(outside.Path).Ran(marker).Should()
			.BeFalse("the read runs no program a submodule's git config names");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Clean.Should().Be(!edited);
	}

	// git run in a folder with no repository of its own answers for the one around it, so asking a submodule's empty
	// folder would ask the worktree again, for ever. And a link there leads out of the worktree, to a repository whose
	// config is anyone's: neither is asked anything.
	[Theory]
	[InlineData("an empty folder", true)]
	[InlineData("a link", false)]
	public async Task ReadAsync_SubmodulesPlaceIsEmptyOrALink_AsksNothingThere(string place, bool clean)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows() && place == "a link", "A link needs a right Windows may not give.");
		using TempDirectory folder = new();
		ProcessCommandRunner real = new("git");
		string target = await WorktreeGitTests.NewRepositoryAsync(real, Path.Combine(folder.Path, "target"), "lib.txt");
		string recorded = (await RealGit(real, target, "rev-parse", "HEAD")).Trim();
		string root = await NewRepositoryAsync(real, folder);
		await CommitFileAsync(real, root, "start.txt", "start");
		await RealGit(real, root, "update-index", "--add", "--cacheinfo", $"160000,{recorded},lib");
		await RealGit(real, root, "commit", "-m", "a submodule");
		string main = (await RealGit(real, root, "rev-parse", "HEAD")).Trim();
		string lib = Path.Combine(root, "lib");
		if (place == "a link")
		{
			Directory.CreateSymbolicLink(lib, target);
		}
		else
		{
			Directory.CreateDirectory(lib);
		}

		string[] refused = [lib, target];
		WorktreeGitTests.RecordingGit git = new(real)
		{
			Answer = args => refused.Contains(args[1])
				? new CommandResult(128, string.Empty, $"fatal: asked in {args[1]}\n")
				: null,
		};
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Clean.Should().Be(clean);
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => refused.Contains(call.Line.Split('|')[1]), "nothing is asked there");
	}

	// A link in a folder above a submodule leads out of the worktree as one in its place does.
	[Fact]
	public async Task ReadAsync_SubmodulesParentFolderIsALink_AsksNothingThere()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "A link needs a right Windows may not give.");
		using TempDirectory folder = new();
		ProcessCommandRunner real = new("git");
		string outside = Path.Combine(folder.Path, "outside");
		string target = await WorktreeGitTests.NewRepositoryAsync(real, Path.Combine(outside, "lib"), "lib.txt");
		string recorded = (await RealGit(real, target, "rev-parse", "HEAD")).Trim();
		string root = await NewRepositoryAsync(real, folder);
		await CommitFileAsync(real, root, "start.txt", "start");
		await RealGit(real, root, "update-index", "--add", "--cacheinfo", $"160000,{recorded},libs/lib");
		await RealGit(real, root, "commit", "-m", "a submodule");
		string main = (await RealGit(real, root, "rev-parse", "HEAD")).Trim();
		Directory.CreateSymbolicLink(Path.Combine(root, "libs"), outside);
		string[] refused = [Path.Combine(root, "libs", "lib"), target];
		WorktreeGitTests.RecordingGit git = new(real)
		{
			Answer = args => refused.Contains(args[1])
				? new CommandResult(128, string.Empty, $"fatal: asked in {args[1]}\n")
				: null,
		};
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Clean.Should().BeFalse();
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => refused.Contains(call.Line.Split('|')[1]), "nothing is asked there");
	}

	// A submodule can hold submodules, each with a config of its own again.
	[Theory]
	[InlineData("fsmonitor", false)]
	[InlineData("fsmonitor", true)]
	[InlineData("clean filter", false)]
	[InlineData("clean filter", true)]
	public async Task ReadAsync_ProgramInANestedSubmodulesConfig_ReadsWhetherItIsCleanWithoutRunningIt(
		string program, bool edited)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		ProcessCommandRunner git = new("git");
		string root = await RepositoryWithSubmodulesAsync(git, folder, nested: true);
		string main = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
		string marker = await PlantInSubmoduleAsync(
			git, new(outside.Path), root, Path.Combine("lib", "inner"), "inner.txt", program, edited);
		GitBranchChanges sut = new(git);

		// Act
		Outcome<BranchChanges> outcome = await sut.ReadAsync(root, main, TestContext.Current.CancellationToken);

		// Assert
		new WorktreeGitTests.Planted(outside.Path).Ran(marker).Should()
			.BeFalse("the read runs no program a nested submodule's git config names");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Clean.Should().Be(!edited);
	}

	// A real repository with the submodule lib, which holds lib.txt, checked out in it. Nested, lib has a submodule of
	// its own, inner, which holds inner.txt, checked out too. Each submodule's own commit gives its file the filter
	// "planted", which no config names yet.
	private static async Task<string> RepositoryWithSubmodulesAsync(ICommandRunner git, TempDirectory folder, bool nested)
	{
		string[] fromAFile = ["-c", "protocol.file.allow=always"];
		string lib = await WorktreeGitTests.NewRepositoryAsync(git, Path.Combine(folder.Path, "lib-origin"), "lib.txt");
		await WorktreeGitTests.Planted.CommitAttributeAsync(git, lib, "lib.txt filter=planted");
		if (nested)
		{
			string inner =
				await WorktreeGitTests.NewRepositoryAsync(git, Path.Combine(folder.Path, "inner-origin"), "inner.txt");
			await WorktreeGitTests.Planted.CommitAttributeAsync(git, inner, "inner.txt filter=planted");
			await RealGit(git, lib, [.. fromAFile, "submodule", "add", inner, "inner"]);
			await RealGit(git, lib, "commit", "-m", "inner");
		}

		string root = await NewRepositoryAsync(git, folder);
		await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, [.. fromAFile, "submodule", "add", lib, "lib"]);
		await RealGit(git, root, [.. fromAFile, "submodule", "update", "--init", "--recursive"]);
		await RealGit(git, root, "commit", "-m", "lib");
		return root;
	}

	// Plants a program in one submodule's own config, with a file of it touched, or edited and left uncommitted, shows
	// that a plain git status of the worktree runs it, and answers its marker.
	private static async Task<string> PlantInSubmoduleAsync(
		ICommandRunner git, WorktreeGitTests.Planted planted, string root, string submodule, string file, string program,
		bool edited)
	{
		string folder = Path.Combine(root, submodule);
		string marker = "fsmonitor";
		if (program == "fsmonitor")
		{
			await planted.FsmonitorAsync(git, folder);
			WorktreeGitTests.Planted.Touch(Path.Combine(folder, file));
		}
		else
		{
			marker = "planted";
			await planted.FilterProgramAsync(git, folder, file);
		}

		await planted.ControlAsync(git, root, [marker], [Path.Combine(submodule, file)]);
		if (edited)
		{
			await File.WriteAllTextAsync(Path.Combine(folder, file), "edited\n", TestContext.Current.CancellationToken);
		}

		return marker;
	}

	private void Commit(string sha, string files)
	{
		Git(
			[
				.. AsStored, "diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "--no-textconv",
				"--ignore-submodules=none", sha,
			],
			new CommandResult(0, files, string.Empty));
	}

	// Answers exactly this git command run in the worktree: a read, the lookup of the file of attributes included,
	// only when it runs with GIT_GRAFT_FILE=/dev/null, GIT_NO_LAZY_FETCH=1 and nothing else, but for the diff that
	// reads the added lines, which runs with an empty GIT_DIFF_OPTS as well, and a lookup of the grafts file only when
	// it runs with no variables. A command of the status that reads the index or the worktree runs with the seven shared
	// overrides more, and only those, but for the two that can warn about a folder they couldn't open: git status and
	// the listing of the ignored files run with LC_ALL=C as well, the one language that warning is known in.
	private void Git(string[] args, CommandResult result, bool shared = false, bool plain = false)
	{
		string[] expected = ["-C", Worktree, .. args];
		string variables = WorktreeGitTests.SharedVariables + (plain ? "|LC_ALL=C" : string.Empty);
		bool addedLines = args.Contains("-U0");
		if (!args.Contains("info/grafts"))
		{
			_git.RunAsync(
					Arg.Is<IReadOnlyList<string>>(actual => actual.SequenceEqual(expected)),
					Arg.Is<IReadOnlyDictionary<string, string>>(environment =>
						environment.Count == (shared ? 17 : 2) + (plain ? 1 : 0) + (addedLines ? 1 : 0)
						&& environment.GetValueOrDefault("GIT_GRAFT_FILE") == "/dev/null"
						&& environment.GetValueOrDefault("GIT_NO_LAZY_FETCH") == "1"
						&& (!addedLines || environment.GetValueOrDefault("GIT_DIFF_OPTS") == string.Empty)
						&& (!shared || string.Join(
							'|', environment.OrderBy(variable => variable.Key, StringComparer.Ordinal)
								.Select(variable => $"{variable.Key}={variable.Value}")) == variables)),
					Arg.Any<CancellationToken>())
				.Returns(result);
			return;
		}

		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(actual => actual.SequenceEqual(expected)), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	// Answers every call, through either overload and whatever its options, so a read that lost some still runs and
	// is judged by what was recorded: its arguments, and its variables when it ran with any.
	private void RecordEveryCall(Action<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?> record)
	{
		CommandResult Answer(IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? environment)
		{
			record(args, environment);
			string output = args.Contains("rev-list") ? "t1\nc1\n"
				: args.Contains("--git-path") ? "/repo/.git/no-such-folder/info/grafts\n"
				: string.Empty;
			return new CommandResult(0, output, string.Empty);
		}

		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>(), null));
		_git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>(), call.Arg<IReadOnlyDictionary<string, string>>()));
	}

	// The git command after -C <folder> and any options before it. The whole of a read's options is skipped,
	// and nothing less, so a call with only a part of them answers no command's name.
	private static string? CommandOf(IReadOnlyList<string> args)
	{
		IEnumerable<string> rest = args.Skip(2);
		if (rest.Take(AsStored.Length).SequenceEqual(AsStored))
		{
			rest = rest.Skip(AsStored.Length);
		}

		return rest.FirstOrDefault(arg => !arg.StartsWith("--", StringComparison.Ordinal));
	}

	// A new real repository in the folder, or in one below it, on main, that commits without a person's settings.
	private static async Task<string> NewRepositoryAsync(ICommandRunner git, TempDirectory folder, string below = "")
	{
		string root = Path.Combine(folder.Path, below, "repo");
		await RealGit(git, folder.Path, "init", "--initial-branch=main", root);
		await RealGit(git, root, "config", "user.email", "tests@example.invalid");
		await RealGit(git, root, "config", "user.name", "Tests");
		await RealGit(git, root, "config", "commit.gpgsign", "false");
		await RealGit(git, root, "config", "core.hooksPath", "no-hooks");
		return root;
	}

	// A real repository whose branch adds branch.txt and whose main moved on, with the folder of its grafts file made:
	// its root, main's commit, the line that gives that commit the branch's head as another parent, and the grafts
	// file's path as git names it, which is the resolved one where the temporary folder is a symbolic link.
	private static async Task<(string Root, string Main, string Graft, string Grafts)> RepositoryWithAGraftAsync(
		ICommandRunner git, TempDirectory folder, string below = "")
	{
		string root = await NewRepositoryAsync(git, folder, below);
		string start = await CommitFileAsync(git, root, "start.txt", "start");
		await RealGit(git, root, "checkout", "-b", "branch");
		string head = await CommitFileAsync(git, root, "branch.txt", "branch");
		await RealGit(git, root, "checkout", "main");
		string main = await CommitFileAsync(git, root, "m.txt", "main");
		await RealGit(git, root, "checkout", "branch");
		string resolved = (await RealGit(git, root, "rev-parse", "--show-toplevel")).Trim();
		string grafts = Path.Combine(resolved, ".git", "info", "grafts");
		Directory.CreateDirectory(Path.GetDirectoryName(grafts)!);
		return (root, main, $"{main} {start} {head}\n", grafts);
	}

	// Writes the line to each reader that opens the pipe, until it's stopped. Opening waits for a reader, and a
	// reader that leaves before the line is written breaks the pipe, which only means the next one gets it.
	private static void FeedPipe(string pipe, string line, CancellationToken stop)
	{
		while (true)
		{
			try
			{
				using FileStream writer = new(pipe, FileMode.Open, FileAccess.Write);
				if (stop.IsCancellationRequested)
				{
					return;
				}

				writer.Write(System.Text.Encoding.ASCII.GetBytes(line));
			}
			catch (IOException)
			{
			}
		}
	}

	// Rewrites the commit-graph file git just wrote, as a job's command could: each child also gets the parent as its
	// second one. The format is git's gitformat-commit-graph: an 8-byte header, a table of each chunk's id and offset,
	// the chunks, and a checksum only "git commit-graph verify" reads.
	private static void ForgeCommitGraph(string root, string parent, params string[] children)
	{
		const int Oid = 20;
		const int Record = Oid + 16;
		string file = Path.Combine(root, ".git", "objects", "info", "commit-graph");
		byte[] graph = File.ReadAllBytes(file);
		int ChunkAt(string id)
		{
			int entry = Enumerable.Range(0, graph[6])
				.Select(chunk => 8 + (12 * chunk))
				.First(entry => System.Text.Encoding.ASCII.GetString(graph, entry, 4) == id);
			return (int)BinaryPrimitives.ReadUInt64BigEndian(graph.AsSpan(entry + 4));
		}

		int names = ChunkAt("OIDL");
		int data = ChunkAt("CDAT");
		int count = (int)BinaryPrimitives.ReadUInt32BigEndian(graph.AsSpan(ChunkAt("OIDF") + (255 * 4)));
		int PlaceOf(string commit)
		{
			return Enumerable.Range(0, count)
				.First(place => Convert.ToHexStringLower(graph.AsSpan(names + (Oid * place), Oid)) == commit);
		}

		// A commit's record: its tree, its first and second parent's places, and 8 bytes of its level and date.
		foreach (string child in children)
		{
			BinaryPrimitives.WriteUInt32BigEndian(
				graph.AsSpan(data + (Record * PlaceOf(child)) + Oid + 4), (uint)PlaceOf(parent));
		}

		// Git writes the file read-only, so it's replaced, not written over.
		File.Delete(file);
		File.WriteAllBytes(file, graph);
	}

	// Commits one new file in a real repository, and answers the commit's id.
	private static async Task<string> CommitFileAsync(ICommandRunner git, string root, string file, string message)
	{
		await File.WriteAllTextAsync(Path.Combine(root, file), message + "\n", TestContext.Current.CancellationToken);
		await RealGit(git, root, "add", file);
		await RealGit(git, root, "commit", "-m", message);
		return (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
	}

	// The lines a plain git diff prints of the branch's changed lines, with the options GIT_DIFF_OPTS gives it.
	private static Task<string[]> PlainDiffLinesAsync(
		ProcessCommandRunner git, string root, string main, string diffOptions = "")
	{
		return PlainDiffAsync(git, root, main, diffOptions, "-U0");
	}

	// The lines a plain git diff prints of the branch, with the repository's own config and attributes but without a
	// person's git environment: their config, whose diff.noprefix or color.ui, say, would change them, the settings and
	// the external diff their variables name, and their GIT_DIFF_OPTS.
	private static async Task<string[]> PlainDiffAsync(
		ProcessCommandRunner git, string root, string main, string diffOptions, params string[] options)
	{
		Dictionary<string, string> withoutAPersonsEnvironment = new(StringComparer.Ordinal)
		{
			["GIT_CONFIG_GLOBAL"] = "/dev/null",
			["GIT_CONFIG_NOSYSTEM"] = "1",
			["GIT_CONFIG_PARAMETERS"] = string.Empty,
			["GIT_CONFIG_COUNT"] = "0",
			["GIT_DIFF_OPTS"] = diffOptions,
		};
		CommandResult result = await git.RunAsync(
			["-C", root, "diff", "--no-ext-diff", .. options, main, "HEAD"], withoutAPersonsEnvironment,
			TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output.Split('\n');
	}

	// A real repository whose branch changes two lines of a.cs, one line apart, and adds b.cs: its root and main's
	// commit.
	private static async Task<(string Root, string Main)> RepositoryWithNearbyChangesAsync(
		ICommandRunner git, TempDirectory folder)
	{
		string root = await NewRepositoryAsync(git, folder);
		string main = await CommitFileAsync(git, root, "a.cs", "one\ntwo\nthree\nfour\nfive");
		await RealGit(git, root, "checkout", "-b", "branch");
		await CommitFileAsync(git, root, "a.cs", "one\nTWO\nthree\nFOUR\nfive");
		await CommitFileAsync(git, root, "b.cs", "second");
		return (root, main);
	}

	// A real repository whose branch adds the submodule lib in one commit, or moves the one main has to another commit,
	// with git told to ignore all of it in one place: a setting of the repository's config, or the committed
	// .gitmodules. Answers its root and main's commit.
	private static async Task<(string Root, string Main)> RepositoryIgnoringItsSubmoduleAsync(
		ICommandRunner git, TempDirectory folder, string place, bool moved)
	{
		string root = await NewRepositoryAsync(git, folder);
		string main = await CommitFileAsync(git, root, "start.txt", "start");
		if (!moved)
		{
			await RealGit(git, root, "checkout", "-b", "branch");
		}

		await File.WriteAllTextAsync(
			Path.Combine(root, ".gitmodules"),
			"[submodule \"lib\"]\n\tpath = lib\n\turl = ./lib\n"
				+ (place == ".gitmodules" ? "\tignore = all\n" : string.Empty),
			TestContext.Current.CancellationToken);
		await RealGit(git, root, "add", ".gitmodules");
		await RealGit(git, root, "update-index", "--add", "--cacheinfo", $"160000,{Base},lib");
		await RealGit(git, root, "commit", "-m", "lib");
		if (moved)
		{
			main = (await RealGit(git, root, "rev-parse", "HEAD")).Trim();
			await RealGit(git, root, "checkout", "-b", "branch");
			await RealGit(git, root, "update-index", "--cacheinfo", $"160000,{Head},lib");

			// git commit finds nothing to commit when it ignores the submodule, so it's told to commit anyway.
			await RealGit(git, root, "commit", "--allow-empty", "-m", "move lib");
		}

		if (place != ".gitmodules")
		{
			await RealGit(git, root, "config", place, "all");
		}

		return (root, main);
	}

	private static async Task<string> RealGit(ICommandRunner git, string folder, params string[] args)
	{
		CommandResult result = await git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}

	// A git that writes the graft to the grafts file just before the first diff runs, as a process a job's commands
	// left running could: after the grafts file was looked at, and before any object is read.
	private sealed class GraftsWrittenBeforeTheFirstDiff(ICommandRunner git, string grafts, string graft) : ICommandRunner
	{
		private bool _written;

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			WriteBeforeTheFirstDiff(args);
			return git.RunAsync(args, cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			WriteBeforeTheFirstDiff(args);
			return git.RunAsync(args, environment, cancellationToken);
		}

		private void WriteBeforeTheFirstDiff(IReadOnlyList<string> args)
		{
			if (_written || !args.Contains("diff"))
			{
				return;
			}

			File.WriteAllText(grafts, graft);
			_written = true;
		}
	}

	// A git that points HEAD at another branch as soon as rev-parse HEAD has answered, as a process a job's commands
	// left running could: after the head was read, and before any object is.
	private sealed class HeadMovedOnceItWasRead(ICommandRunner git, string branch) : ICommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return git.RunAsync(args, cancellationToken);
		}

		public async Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			CommandResult result = await git.RunAsync(args, environment, cancellationToken);
			if (args[^2] == "rev-parse" && args[^1] == "HEAD")
			{
				CommandResult moved = await git.RunAsync(["-C", args[1], "symbolic-ref", "HEAD", branch], cancellationToken);
				moved.ExitCode.Should().Be(0, moved.Error);
			}

			return result;
		}
	}

	// A git that inherits GIT_DIFF_OPTS: every call gets it, through both overloads, but one whose own variables name
	// it, since a call's value replaces an inherited one.
	private sealed class InheritingDiffOptions(ICommandRunner git, string options) : ICommandRunner
	{
		private const string Variable = "GIT_DIFF_OPTS";

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return RunAsync(args, new Dictionary<string, string>(StringComparer.Ordinal), cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal);
			both.TryAdd(Variable, options);
			return git.RunAsync(args, both, cancellationToken);
		}
	}

	// A git that prints its messages untranslated, whatever the machine's language: git translates its errors, and
	// LC_ALL=C turns that off, LANGUAGE included. Both overloads get it, with the caller's variables kept.
	private sealed class UntranslatedGit(ICommandRunner git) : ICommandRunner
	{
		private static readonly Dictionary<string, string> Untranslated = new(StringComparer.Ordinal) { ["LC_ALL"] = "C" };

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return git.RunAsync(args, Untranslated, cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal) { ["LC_ALL"] = "C" };
			return git.RunAsync(args, both, cancellationToken);
		}
	}
}
