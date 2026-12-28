// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CleanCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text;
using System.Text.RegularExpressions;

using Workshop.Cleanup;
using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Cleanup;

// Real git in a throwaway repository, because this command deletes things; only GitHub is substituted. git runs with
// a person's config of the test's own, in which the trusted address leads to the test's origin.git: that bare
// repository is "the trusted repository".
public sealed class CleanCliTests : IAsyncLifetime, IDisposable
{
	private readonly TempDirectory _folder = new();

	// Where clean.cs makes its own repository, never the person's own cache.
	private readonly TempDirectory _scratch = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly GitBranchPushTests.PersonsGit _git;
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly Dictionary<string, List<BranchPull>> _branchPulls = [];
	private string _origin = string.Empty;
	private string _clone = string.Empty;

	public CleanCliTests()
	{
		_git = new GitBranchPushTests.PersonsGit(Path.Combine(_folder.Path, "person.gitconfig"));
	}

	public async ValueTask InitializeAsync()
	{
		_pulls.ListForBranchAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<IReadOnlyList<BranchPull>>.Ok(
				_branchPulls.TryGetValue(call.Arg<string>(), out List<BranchPull>? found) ? found : []));
		_origin = Path.Combine(_folder.Path, "origin.git");
		_clone = Path.Combine(_folder.Path, "clone");
		await GitIn(_folder.Path, "init", "--bare", "--initial-branch=main", _origin);
		// GitHub runs none of the person's hooks, but on disk the receive-pack git starts there would.
		await GitIn(_origin, "config", "core.hooksPath", "/dev/null");
		await _git.LeadsToAsync(_origin);
		await GitIn(_folder.Path, "clone", _origin, _clone);
		await Git("config", "user.email", "tests@example.invalid");
		await Git("config", "user.name", "Tests");
		await Git("config", "commit.gpgsign", "false");
		await Git("config", "core.hooksPath", "no-hooks");
		await File.WriteAllTextAsync(
			Path.Combine(_clone, ".gitignore"), ".worktrees/\n", TestContext.Current.CancellationToken);
		await Git("add", ".gitignore");
		await Git("commit", "-m", "start");
		await Git("push", "origin", "HEAD:main");
	}

	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
		_scratch.Dispose();
	}

	[Fact]
	public async Task DisposeAsync_InitializedInstance_DeletesBothTemporaryFolders()
	{
		// Arrange
		CleanCliTests instance = new();
		await instance.InitializeAsync();

		// Act
		await instance.DisposeAsync();

		// Assert
		Directory.Exists(instance._folder.Path).Should().BeFalse();
		Directory.Exists(instance._scratch.Path).Should().BeFalse();
	}

	[Fact]
	public async Task DisposeAsync_InitializedInstance_DisposesBothWriters()
	{
		// Arrange
		CleanCliTests instance = new();
		await instance.InitializeAsync();
		Action writeOutput = () => instance._output.Write("text");
		Action writeError = () => instance._error.Write("text");

		// Act
		await instance.DisposeAsync();

		// Assert
		writeOutput.Should().Throw<ObjectDisposedException>();
		writeError.Should().Throw<ObjectDisposedException>();
	}

	[Fact]
	public async Task RunAsync_MergedBranchWithACleanWorktree_RemovesItEverywhere()
	{
		// Arrange
		string head = await Branch("feature/1-done", worktree: "1");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(0);
		(await Branches()).Should().Equal("main");
		(await OriginBranches()).Should().Equal("main");
		Directory.Exists(Path.Combine(_clone, ".worktrees", "1")).Should().BeFalse();
		_output.ToString().Should().Contain($"DELETED local feature/1-done (was {head})")
			.And.Contain($"DELETED origin feature/1-done (was {head})");
	}

	[Fact]
	public async Task RunAsync_LocalBranchBehindTheMergedHead_IsDeleted()
	{
		// Arrange
		string first = await Branch("feature/2-behind");
		await Git("switch", "feature/2-behind");
		string head = await Commit("more");
		await Git("push", "origin", "feature/2-behind");
		await Git("reset", "--hard", first);
		await Git("switch", "main");
		Pull("feature/2-behind", new BranchPull(8, Open: false, Merged: true, head));

		// Act
		await Clean();

		// Assert
		(await Branches()).Should().Equal("main");
		(await OriginBranches()).Should().Equal("main");
	}

	[Theory]
	[InlineData(null, false, "no pull request")]
	[InlineData("closed", false, "#9 was closed without merging")]
	[InlineData("open", false, "#9 is open")]
	public async Task RunAsync_BranchThatIsNotMerged_IsKeptAndSaysWhy(string? state, bool merged, string reason)
	{
		// Arrange
		string head = await Branch("feature/3-work", worktree: "3");
		if (state is not null)
		{
			Pull("feature/3-work", new BranchPull(9, Open: state == "open", merged, head));
		}

		// Act
		await Clean();

		// Assert
		(await Branches()).Should().Equal("feature/3-work", "main");
		(await OriginBranches()).Should().Equal("feature/3-work", "main");
		_output.ToString().Should().Contain($"KEPT local feature/3-work: {reason}");
	}

	[Fact]
	public async Task RunAsync_BranchWithCommitsAfterItsMerge_IsKept()
	{
		// Arrange
		string merged = await Branch("feature/4-more");
		await Git("switch", "feature/4-more");
		await Commit("after the merge");
		await Git("push", "origin", "feature/4-more");
		await Git("switch", "main");
		Pull("feature/4-more", new BranchPull(10, Open: false, Merged: true, merged));

		// Act
		await Clean();

		// Assert
		(await Branches()).Should().Equal("feature/4-more", "main");
		(await OriginBranches()).Should().Equal("feature/4-more", "main");
		_output.ToString().Should().Contain("KEPT local feature/4-more: has commits that #10 didn't merge");
	}

	[Fact]
	public async Task RunAsync_MergedBranchWithUncommittedWork_KeepsItsWorktree()
	{
		// Arrange
		string head = await Branch("feature/5-dirty", worktree: "5");
		await File.WriteAllTextAsync(
			Path.Combine(_clone, ".worktrees", "5", "unsaved.txt"), "work", TestContext.Current.CancellationToken);
		Pull("feature/5-dirty", new BranchPull(11, Open: false, Merged: true, head));

		// Act
		await Clean();

		// Assert
		(await Branches()).Should().Equal("feature/5-dirty", "main");
		File.Exists(Path.Combine(_clone, ".worktrees", "5", "unsaved.txt")).Should().BeTrue();
		_output.ToString().Should().Contain("KEPT local feature/5-dirty: its worktree has uncommitted changes");
	}

	// A job's commands can write the settings and the index marks that hide work from git status, in a worktree
	// clean.cs is about to remove: the worktree is kept, and a dry run says so too.
	[Theory]
	[InlineData("status.showUntrackedFiles=no")]
	[InlineData("core.excludesFile")]
	[InlineData("info/exclude")]
	[InlineData("assume-unchanged")]
	[InlineData("skip-worktree")]
	[InlineData("an untracked .gitignore that names itself and the file")]
	[InlineData("info/exclude", true)]
	[InlineData("the worktree's own .git deleted")]
	[InlineData("the worktree's own .git deleted", true)]
	public async Task RunAsync_UncommittedWorkAGitSettingHides_KeepsTheWorktree(string hidden, bool dryRun = false)
	{
		// Arrange
		const string Branch = "feature/30-hidden";
		string worktree = Path.Combine(_clone, ".worktrees", "30");
		string head = await BranchWithAFile(Branch, "30");
		Pull(Branch, new BranchPull(30, Open: false, Merged: true, head));
		string file = Path.Combine(worktree, "notes.txt");
		switch (hidden)
		{
			case "status.showUntrackedFiles=no":
				await GitIn(worktree, "config", "status.showUntrackedFiles", "no");
				break;
			case "core.excludesFile":
				string ignores = Path.Combine(_folder.Path, "ignores");
				await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
				await GitIn(worktree, "config", "core.excludesFile", ignores);
				break;
			case "info/exclude":
				await WorktreeGitTests.ExcludeAsync(_git, worktree, "notes.txt");
				break;
			case "assume-unchanged":
			case "skip-worktree":
				file = Path.Combine(worktree, "work.txt");
				await GitIn(worktree, "update-index", "--" + hidden, "work.txt");
				break;
			case "the worktree's own .git deleted":
				// git then answers for the checkout around the worktree, which ignores .worktrees/.
				file = Path.Combine(worktree, "work.txt");
				File.Delete(Path.Combine(worktree, ".git"));
				break;
			default:
				file = Path.Combine(worktree, "sub", "notes.txt");
				await WorktreeGitTests.WriteAsync(worktree, "sub/.gitignore", ".gitignore\nnotes.txt\n");
				break;
		}

		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		await File.WriteAllTextAsync(file, "hidden work\n", TestContext.Current.CancellationToken);
		(await GitIn(worktree, "--no-optional-locks", "status", "--porcelain")).Should()
			.BeEmpty("the work is hidden from a plain status");
		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		await CleanWith(git, dryRun ? ["--dry-run"] : []);

		// Assert
		Directory.Exists(worktree).Should().BeTrue("the worktree holds uncommitted work");
		(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Should().Be("hidden work\n");
		(await Branches()).Should().Equal(Branch, "main");
		Lines(_output.ToString()).Where(line => line.Contains($" local {Branch}", StringComparison.Ordinal)).Should()
			.Equal($"KEPT local {Branch}: its worktree has uncommitted changes");
		git.Calls.Should().NotBeEmpty().And.NotContain(call =>
			call.Line.Contains("|worktree|remove|", StringComparison.Ordinal)
			|| call.Line.Contains("|branch|-D|", StringComparison.Ordinal));
		if (hidden == "the worktree's own .git deleted")
		{
			// git asked there would answer for the checkout around it, so the worktree is kept without asking it.
			git.Calls.Should().NotContain(
				call => call.Line.StartsWith($"-C|{worktree}|", StringComparison.Ordinal),
				"the checkout's own git answers in a folder with no .git");
		}
	}

	// A process a job's commands left running can hide work after clean.cs asked the status. The removal asks it
	// again, right before git removes the worktree, so work hidden up to then still keeps it.
	[Theory]
	[InlineData("status.showUntrackedFiles=no")]
	[InlineData("core.excludesFile")]
	[InlineData("info/exclude")]
	[InlineData("assume-unchanged")]
	[InlineData("skip-worktree")]
	[InlineData("an untracked .gitignore that names itself and the file")]
	public async Task RunAsync_WorkHiddenAfterTheFirstStatus_KeepsTheWorktree(string hidden)
	{
		// Arrange
		const string Branch = "feature/32-later";
		string worktree = Path.Combine(_clone, ".worktrees", "32");
		string head = await BranchWithAFile(Branch, "32");
		Pull(Branch, new BranchPull(32, Open: false, Merged: true, head));
		string file = Path.Combine(worktree, "notes.txt");
		async Task HideAsync()
		{
			switch (hidden)
			{
				case "status.showUntrackedFiles=no":
					await GitIn(worktree, "config", "status.showUntrackedFiles", "no");
					break;
				case "core.excludesFile":
					string ignores = Path.Combine(_folder.Path, "ignores");
					await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
					await GitIn(worktree, "config", "core.excludesFile", ignores);
					break;
				case "info/exclude":
					await WorktreeGitTests.ExcludeAsync(_git, worktree, "notes.txt");
					break;
				case "assume-unchanged":
				case "skip-worktree":
					file = Path.Combine(worktree, "work.txt");
					await GitIn(worktree, "update-index", "--" + hidden, "work.txt");
					break;
				default:
					file = Path.Combine(worktree, "sub", "notes.txt");
					await WorktreeGitTests.WriteAsync(worktree, "sub/.gitignore", ".gitignore\nnotes.txt\n");
					break;
			}

			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllTextAsync(file, "hidden work\n", TestContext.Current.CancellationToken);
			(await GitIn(worktree, "--no-optional-locks", "status", "--porcelain")).Should()
				.BeEmpty("the work is hidden from a plain status");
		}

		// Only the removal asks git for the worktree's status a second time, so the first one has already answered
		// that nothing changed.
		int hides = 0;
		WorktreeGitTests.RecordingGit? recording = null;
		WorktreeGitTests.RecordingGit git = recording = new(_git)
		{
			Before = async args =>
			{
				if (args[1] == worktree && args.Contains("status") && recording!.Of("status").Count(
					call => call.Line.StartsWith($"-C|{worktree}|", StringComparison.Ordinal)) == 2)
				{
					hides++;
					await HideAsync();
				}
			},
		};

		// Act
		await CleanWith(git);

		// Assert
		hides.Should().Be(1, "the work was hidden once, right before the removal's own status");
		Directory.Exists(worktree).Should().BeTrue("the worktree holds uncommitted work");
		(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Should().Be("hidden work\n");
		(await Branches()).Should().Equal(Branch, "main");
		Lines(_output.ToString()).Where(line => line.Contains($" local {Branch}", StringComparison.Ordinal)).Should()
			.Equal($"KEPT local {Branch}: its worktree has uncommitted changes");
		git.Calls.Should().NotContain(call =>
			call.Line.Contains("|worktree|remove|", StringComparison.Ordinal)
			|| call.Line.Contains("|branch|-D|", StringComparison.Ordinal));
	}

	// After the removal's own status nothing of the Workshop's looks again, so git's own check for changes, the one
	// git worktree remove makes, gets the settings that hide nothing too.
	[Theory]
	[InlineData("status.showUntrackedFiles=no")]
	[InlineData("core.excludesFile")]
	[InlineData("core.fileMode=false and a changed mode")]
	public async Task RunAsync_WorkHiddenAsTheWorktreeIsRemoved_KeepsTheWorktree(string hidden)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no file modes.");
		const string Branch = "feature/33-last";
		string worktree = Path.Combine(_clone, ".worktrees", "33");
		string head = await BranchWithAFile(Branch, "33");
		Pull(Branch, new BranchPull(33, Open: false, Merged: true, head));
		string file = Path.Combine(worktree, "notes.txt");
		string work = Path.Combine(worktree, "work.txt");
		string committed = await File.ReadAllTextAsync(work, TestContext.Current.CancellationToken);
		async Task HideAsync()
		{
			switch (hidden)
			{
				case "status.showUntrackedFiles=no":
					await GitIn(worktree, "config", "status.showUntrackedFiles", "no");
					await File.WriteAllTextAsync(file, "hidden work\n", TestContext.Current.CancellationToken);
					break;
				case "core.excludesFile":
					string ignores = Path.Combine(_folder.Path, "ignores");
					await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
					await GitIn(worktree, "config", "core.excludesFile", ignores);
					await File.WriteAllTextAsync(file, "hidden work\n", TestContext.Current.CancellationToken);
					break;
				default:
					file = work;
					await GitIn(worktree, "config", "core.fileMode", "false");
					if (!OperatingSystem.IsWindows())
					{
						File.SetUnixFileMode(work, File.GetUnixFileMode(work) | UnixFileMode.UserExecute);
					}

					break;
			}

			(await GitIn(worktree, "--no-optional-locks", "status", "--porcelain")).Should()
				.BeEmpty("the work is hidden from a plain status");
		}

		int hides = 0;
		List<int> statusesBefore = [];
		WorktreeGitTests.RecordingGit? recording = null;
		WorktreeGitTests.RecordingGit git = recording = new(_git)
		{
			Before = async args =>
			{
				if (args.Contains("worktree") && args.Contains("remove") && hides++ == 0)
				{
					statusesBefore.Add(recording!.Of("status").Count);
					await HideAsync();
				}
			},
		};

		// Act
		await CleanWith(git);

		// Assert
		hides.Should().Be(1, "the work was hidden as git was asked to remove the worktree");
		statusesBefore.Should().Equal([2], "both statuses had already answered");
		Directory.Exists(worktree).Should().BeTrue("the worktree holds uncommitted work");
		(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Should()
			.Be(file == work ? committed : "hidden work\n");
		(await Branches()).Should().Equal(Branch, "main");
		Lines(_output.ToString()).Where(line => line.Contains($" local {Branch}", StringComparison.Ordinal)).Should()
			.ContainSingle().Which.Should().StartWith($"KEPT local {Branch}: ");
		git.Calls.Should().NotContain(call => call.Line.Contains("|branch|-D|", StringComparison.Ordinal));
		(string _, string? variables) = git.Calls
			.Where(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal))
			.Should().ContainSingle().Subject;
		Dictionary<string, string> settings = WorktreeGitTests.SettingsOf(variables);
		settings.Should().Contain("status.showUntrackedFiles", "normal")
			.And.Contain("core.excludesFile", string.Empty)
			.And.Contain("core.fileMode", "true")
			.And.Contain("core.trustctime", "true")
			.And.Contain("core.checkStat", "default")
			.And.Contain("core.untrackedCache", "false")
			.And.Contain("core.ignoreCase", OperatingSystem.IsMacOS() ? "true" : "false")
			.And.Contain("core.symlinks", "true");
	}

	// The fixture's committed .gitignore names .worktrees/, so a file under a folder of that name inside the worktree
	// is ignored by a committed rule, as a worktree's build output is.
	[Fact]
	public async Task RunAsync_OnlyFilesACommittedGitignoreNames_RemovesTheWorktree()
	{
		// Arrange
		string worktree = Path.Combine(_clone, ".worktrees", "31");
		string head = await Branch("feature/31-built", worktree: "31");
		Pull("feature/31-built", new BranchPull(31, Open: false, Merged: true, head));
		await WorktreeGitTests.WriteAsync(worktree, ".worktrees/out/built.dll", "built\n");
		(await GitIn(worktree, "--no-optional-locks", "status", "--porcelain")).Should().BeEmpty();

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		Directory.Exists(worktree).Should().BeFalse();
		Lines(_output.ToString()).Should().Contain($"DELETED local feature/31-built (was {head})");
	}

	[Fact]
	public async Task RunAsync_MergedBranchCheckedOutInTheMainCheckout_IsKeptThere()
	{
		// Arrange
		string head = await Branch("feature/6-current");
		await Git("switch", "feature/6-current");
		Pull("feature/6-current", new BranchPull(12, Open: false, Merged: true, head));

		// Act
		await Clean();

		// Assert
		(await Branches()).Should().Equal("feature/6-current", "main");
	}

	[Fact]
	public async Task RunAsync_DryRun_ReportsWithoutDeleting()
	{
		// Arrange
		string head = await Branch("feature/7-dry", worktree: "7");
		Pull("feature/7-dry", new BranchPull(13, Open: false, Merged: true, head));
		// A remote-tracking ref of a branch the trusted repository no longer has, which a fetch with --prune would remove.
		await Git("update-ref", "refs/remotes/origin/feature/gone", head);
		string checkoutRefs = await Git("for-each-ref");
		string trustedRefs = await GitIn(_origin, "for-each-ref");
		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		await CleanWith(git, "--dry-run");

		// Assert
		(await Branches()).Should().Equal("feature/7-dry", "main");
		(await OriginBranches()).Should().Equal("feature/7-dry", "main");
		_output.ToString().Should().Contain("WOULD DELETE local feature/7-dry").And.Contain("WOULD DELETE origin feature/7-dry");
		(await Git("for-each-ref")).Should().Be(checkoutRefs).And.Contain("refs/remotes/origin/feature/gone");
		(await GitIn(_origin, "for-each-ref")).Should().Be(trustedRefs);
		Directory.Exists(Path.Combine(_clone, ".worktrees", "7")).Should().BeTrue();
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty("clean.cs removes its own repository");
		git.Of("push").Should().BeEmpty();
		git.Of("prune").Should().BeEmpty("a dry run leaves git's records of the worktrees as they were too");
		git.Of("ls-remote").Should().ContainSingle("the trusted repository's branches are still listed");
		ReadsTheCheckoutProtected(git);
	}

	[Fact]
	public async Task RunAsync_WhenGitHubFails_DeletesNothing()
	{
		// Arrange
		string head = await Branch("feature/8-a");
		await Branch("feature/9-b");
		Pull("feature/8-a", new BranchPull(14, Open: false, Merged: true, head));
		_pulls.ListForBranchAsync("feature/9-b", Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<BranchPull>>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Be("Clean.GitHubFailed: HTTP 502" + Environment.NewLine);
		(await Branches()).Should().Equal("feature/8-a", "feature/9-b", "main");
		(await OriginBranches()).Should().Equal("feature/8-a", "feature/9-b", "main");
	}

	// clean.cs runs outside the sandbox, and a job's commands can write a worktree's git config and its files: a clean
	// filter that prints the committed content hides a changed file from git, so the status asks with every filter off.
	// The check git worktree remove makes by itself is asked the same way, for a change made after the status passed.
	[Theory]
	[InlineData("before the status")]
	[InlineData("as the worktree is removed")]
	public async Task RunAsync_UncommittedChangeAFilterHides_KeepsTheWorktreeWithoutRunningIt(string changed)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string worktree = Path.Combine(_clone, ".worktrees", "7");
		string file = Path.Combine(worktree, "work.txt");
		await BranchWithAFile("feature/7-hidden", "7");
		string head = await CommitAttribute("feature/7-hidden", worktree, "work.txt filter=planted");
		Pull("feature/7-hidden", new BranchPull(20, Open: false, Merged: true, head));
		await GitIn(
			worktree, "config", "filter.planted.clean", planted.Program("planted", "cat > /dev/null\nprintf 'work\\n'"));
		bool before = changed == "before the status";
		if (before)
		{
			// The filter prints the committed content, so a plain status runs it and reports nothing.
			await File.WriteAllTextAsync(file, "WORK\n", TestContext.Current.CancellationToken);
			(await GitIn(worktree, "--no-optional-locks", "status", "--porcelain")).Should().BeEmpty();
			planted.Ran("planted").Should().BeTrue();
			planted.Forget("planted");
		}

		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Before = args => before || !args.Contains("remove")
				? Task.CompletedTask
				: File.WriteAllTextAsync(file, "WORK\n", TestContext.Current.CancellationToken),
		};

		// Act
		await CleanWith(git);

		// Assert
		planted.Ran("planted").Should().BeFalse("clean.cs runs no filter the worktree's config names");
		(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Should().Be("WORK\n");
		(await Branches()).Should().Equal("feature/7-hidden", "main");
		string kept = Lines(_output.ToString()).Should()
			.ContainSingle(line => line.StartsWith("KEPT local feature/7-hidden: ", StringComparison.Ordinal)).Subject;
		if (before)
		{
			kept.Should().Be("KEPT local feature/7-hidden: its worktree has uncommitted changes");
		}
		else
		{
			git.Calls.Should().Contain(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
		}
	}

	[Theory]
	[InlineData("fsmonitor")]
	[InlineData("clean filter")]
	[InlineData("clean filter in the worktree's own config")]
	[InlineData("hook")]
	public async Task RunAsync_ProgramsInTheConfigOfACleanWorktree_RemovesItWithoutRunningThem(string program)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string worktree = Path.Combine(_clone, ".worktrees", "8");
		await BranchWithAFile("feature/8-done", "8");
		string head = await CommitAttribute("feature/8-done", worktree, "work.txt filter=planted");
		Pull("feature/8-done", new BranchPull(21, Open: false, Merged: true, head));
		string marker = program switch { "fsmonitor" or "hook" => program, _ => "planted" };

		string[] touched = ["work.txt"];
		switch (program)
		{
			case "fsmonitor":
				await planted.FsmonitorAsync(_git, worktree);
				touched = [];
				break;
			case "clean filter":
				await planted.FilterProgramAsync(_git, worktree, "work.txt");
				break;
			case "hook":
				await planted.HookAsync(_git, worktree);
				WorktreeGitTests.Planted.Touch(Path.Combine(worktree, "work.txt"));
				break;
			default:
				await Git("config", "extensions.worktreeConfig", "true");
				await planted.FilterProgramAsync(_git, worktree, "work.txt", worktreeConfig: true);
				break;
		}

		await planted.ControlAsync(_git, worktree, [marker], touched);

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		planted.Ran(marker).Should().BeFalse("clean.cs runs no program the worktree's config names");
		Directory.Exists(worktree).Should().BeFalse(_output.ToString());
	}

	[Fact]
	public async Task RunAsync_FilterWithAnEmptyNameInACleanWorktree_RemovesItWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string worktree = Path.Combine(_clone, ".worktrees", "8");
		await BranchWithAFile("feature/8-done", "8");
		string head = await CommitAttribute("feature/8-done", worktree, "work.txt filter=");
		Pull("feature/8-done", new BranchPull(21, Open: false, Merged: true, head));

		// Planted once the trusted repository's branches are listed, before anything in the checkout is looked at.
		WhenAskedFor("feature/8-done", async () =>
		{
			await planted.FilterProgramAsync(_git, worktree, "work.txt", filter: string.Empty, marker: "empty");
			await planted.ControlAsync(_git, worktree, ["empty"], ["work.txt"]);
		});
		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		int exitCode = await CleanWith(git);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		planted.Ran("empty").Should().BeFalse("clean.cs runs no filter, one with an empty name included");
		Directory.Exists(worktree).Should().BeFalse(_output.ToString());

		// git runs no clean command of a filter whose process is set, to nothing too, so the marker alone doesn't show
		// that the remove was given all three overrides.
		git.Calls.Where(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal)).Should()
			.ContainSingle().Which.Variables.Should()
			.Contain("=filter..clean|").And.Contain("=filter..process|").And.Contain("=filter..required|");
	}

	[Fact]
	public async Task RunAsync_PromisorRemoteProgramAndAnUnknownMergedHead_KeepsTheBranchWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		const string Unknown = "0123456789abcdef0123456789abcdef01234567";
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string tip = await Branch("feature/9-unknown");
		Pull("feature/9-unknown", new BranchPull(22, Open: false, Merged: true, Unknown));
		WhenAskedFor("feature/9-unknown", async () =>
		{
			await planted.PromisorAsync(_git, _clone, "planted");
			await planted.ControlAsync(_git, _clone, ["promisor"], [], "merge-base", "--is-ancestor", tip, Unknown);
		});

		// Act
		await Clean();

		// Assert
		planted.Ran("promisor").Should().BeFalse("clean.cs fetches no commit the clone lacks");
		(await Branches()).Should().Equal("feature/9-unknown", "main");
		_output.ToString().Should().Contain("KEPT local feature/9-unknown: has commits that #22 didn't merge");
	}

	// A status that failed says nothing about the worktree, so it isn't removed.
	[Theory]
	[InlineData("config")]
	[InlineData("ls-files")]
	public async Task RunAsync_ALookupOfTheWorktreesStatusFails_KeepsTheWorktree(string lookup)
	{
		// Arrange
		string worktree = Path.Combine(_clone, ".worktrees", "25");
		string head = await BranchWithAFile("feature/25-unread", "25");
		Pull("feature/25-unread", new BranchPull(23, Open: false, Merged: true, head));
		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Answer = args => Path.GetFileName(args[1]) == "25" && args.Contains(lookup)
				? new CommandResult(128, string.Empty, "fatal: unreadable\n")
				: null,
		};

		// Act
		await CleanWith(git);

		// Assert
		Directory.Exists(worktree).Should().BeTrue();
		(await GitIn(worktree, "status", "--porcelain")).Should().BeEmpty();
		(await Branches()).Should().Equal("feature/25-unread", "main");
		Lines(_output.ToString()).Should().Contain("KEPT local feature/25-unread: its worktree has uncommitted changes");
		git.Calls.Should().Contain(call => call.Line.Contains($"|{lookup}|", StringComparison.Ordinal))
			.And.NotContain(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
	}

	// With an object of the head missing git can't tell whether the worktree has changes: it's kept, and nothing is
	// fetched from the promisor remote the config names, in the status or in the check git worktree remove makes.
	[Theory]
	[InlineData("the head's commit", "before the status")]
	[InlineData("the head's tree", "before the status")]
	[InlineData("the head's tree", "as the worktree is removed")]
	public async Task RunAsync_PromisorRemoteProgramAndAMissingObject_KeepsTheWorktreeWithoutRunningIt(
		string missing, string deleted)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string worktree = Path.Combine(_clone, ".worktrees", "26");
		string head = await BranchWithAFile("feature/26-missing", "26", push: false);
		Pull("feature/26-missing", new BranchPull(24, Open: false, Merged: true, head));
		bool beforeTheStatus = deleted == "before the status";
		async Task DeleteAsync()
		{
			await planted.PromisorAsync(_git, worktree, "planted");
			await WorktreeGitTests.DeleteObjectAsync(_git, worktree, missing == "the head's tree" ? "HEAD^{tree}" : "HEAD");
			await planted.ControlAsync(_git, worktree, ["promisor"], []);
		}

		// Once the trusted repository's branches are listed, before anything in the checkout is looked at.
		WhenAskedFor("feature/26-missing", () => beforeTheStatus ? DeleteAsync() : Task.CompletedTask);
		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Before = args => beforeTheStatus || !args.Contains("remove") ? Task.CompletedTask : DeleteAsync(),
		};

		// Act
		await CleanWith(git);

		// Assert
		planted.Ran("promisor").Should().BeFalse("clean.cs fetches no object the clone lacks");
		Directory.Exists(worktree).Should().BeTrue();
		(await Branches()).Should().Equal("feature/26-missing", "main");
		string kept = Lines(_output.ToString()).Should()
			.ContainSingle(line => line.StartsWith("KEPT local feature/26-missing: ", StringComparison.Ordinal)).Subject;
		bool removeAsked = git.Calls.Any(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
		if (beforeTheStatus)
		{
			kept.Should().EndWith(": its worktree has uncommitted changes");
		}

		removeAsked.Should().Be(!beforeTheStatus);
	}

	[Fact]
	public async Task RunAsync_ProgramsInTheConfigAndABranchBehindTheMergedHead_FindsItMergedWithoutRunningThem()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string tip = await Branch("feature/31-behind");
		await Git("switch", "feature/31-behind");
		string head = await Commit("more");
		await Git("switch", "main");
		await Git("branch", "-f", "feature/31-behind", tip);
		Pull("feature/31-behind", new BranchPull(25, Open: false, Merged: true, head));
		WhenAskedFor("feature/31-behind", async () =>
		{
			await planted.FsmonitorAsync(_git, _clone);
			await planted.FilterAsync(_git, _clone, ".gitignore");
			await planted.ControlAsync(_git, _clone, ["fsmonitor", "planted"], [".gitignore"]);
			await planted.PromisorAsync(_git, _clone, "planted");
		});
		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		await CleanWith(git, "--dry-run");

		// Assert
		Lines(_output.ToString()).Should().Contain($"WOULD DELETE local feature/31-behind (was {tip})");
		planted.Markers().Should().BeEmpty("no program the config names may run");
		git.Of("merge-base").Should().NotBeEmpty().And.AllBeEquivalentTo((
			$"-C|{_clone}|{WorktreeGitTests.Options}merge-base|--is-ancestor|{tip}|{head}", WorktreeGitTests.Variables));
	}

	// clean.cs runs outside the sandbox, and sandboxed commands can write the checkout's git config: where origin
	// leads, and what the trusted address is rewritten to. The person's config leads all of GitHub somewhere, a shorter
	// match than a planted one for the trusted address: git takes the longest match, and of two as long the one it
	// read first, which is the person's.
	[Theory]
	[InlineData("remote.origin.url")]
	[InlineData("remote.origin.pushurl")]
	[InlineData("url.insteadOf")]
	[InlineData("url.pushInsteadOf")]
	[InlineData("remote.origin.url that runs a program")]
	public async Task RunAsync_OtherAddressInTheCheckout_ReadsAndDeletesOnlyAtTheTrustedRepository(string planted)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(planted);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script, and the address a link.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted programs = new(outside.Path);
		string head = await Branch("feature/1-done");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		string other = await GitBranchPushTests.BareAsync(_git, Path.Combine(_folder.Path, "other.git"));
		await Git("push", other, "main", "feature/1-done");

		// A branch only the other repository holds: a listing read there would name it.
		await Git("push", other, "main:refs/heads/feature/9-elsewhere");
		string github = Path.Combine(_folder.Path, "github");
		Directory.CreateDirectory(Path.Combine(github, "octo"));
		Directory.CreateSymbolicLink(Path.Combine(github, "octo", "app.git"), _origin);
		await File.WriteAllTextAsync(_git.Config, string.Empty, TestContext.Current.CancellationToken);
		await _git.SetAsync($"url.{github}/.insteadOf", "https://github.com/");
		bool program = planted == "remote.origin.url that runs a program";
		switch (planted)
		{
			case "remote.origin.url":
				await Git("remote", "set-url", "origin", other);
				break;
			case "remote.origin.pushurl":
				await Git("config", "remote.origin.pushurl", other);
				break;
			case "url.insteadOf":
				await Git("config", $"url.{other}.insteadOf", GitBranchPushTests.Address);
				break;
			case "url.pushInsteadOf":
				await Git("config", $"url.{other}.pushInsteadOf", GitBranchPushTests.Address);
				break;
			default:
				// An ext:: address splits its command at spaces and knows no quotes, so the script is named as it is.
				_ = programs.Program("planted", "exit 1");
				await Git("remote", "set-url", "origin", "ext::sh " + Path.Combine(outside.Path, "planted.sh"));
				await Git("config", "protocol.ext.allow", "always");
				break;
		}

		if (program)
		{
			// A plain listing of origin runs the program.
			await programs.ControlAsync(_git, _clone, ["planted"], [], "ls-remote", "origin");
		}
		else
		{
			// A plain push in the checkout, to the remote for a planted remote and to the trusted address for a planted
			// rewrite of it, reaches the other repository and not the trusted one.
			string pushedTo = planted.StartsWith("remote.", StringComparison.Ordinal) ? "origin" : GitBranchPushTests.Address;
			await Git("push", pushedTo, "main:refs/heads/reached");
			(await GitBranchPushTests.RefAsync(_git, other, "refs/heads/reached")).Should().NotBeEmpty();
			(await GitBranchPushTests.RefAsync(_git, _origin, "refs/heads/reached")).Should().BeEmpty();
			await GitIn(other, "update-ref", "-d", "refs/heads/reached");
		}

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		(await OriginBranches()).Should().Equal("main");
		Lines(await GitIn(other, "for-each-ref", "--format=%(refname) %(objectname)", "refs/heads")).Should()
			.Contain($"refs/heads/feature/1-done {head}", "the other repository is never read or changed");
		programs.Markers().Should().BeEmpty("no program the checkout's config names may run");
		Lines(_output.ToString()).Should().Contain($"DELETED origin feature/1-done (was {head})")
			.And.NotContain(
				line => line.Contains("feature/9-elsewhere", StringComparison.Ordinal),
				"only the trusted repository's branches are listed");
	}

	// git picks the program that makes an SSH connection from core.sshCommand, which the checkout's config can set.
	[Fact]
	public async Task RunAsync_SshCommandInTheCheckout_RunsOnlyThePersonsOwnAndDeletesNothing()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string worktree = Path.Combine(_clone, ".worktrees", "1");
		string head = await Branch("feature/1-done", worktree: "1");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		await File.WriteAllTextAsync(_git.Config, string.Empty, TestContext.Current.CancellationToken);
		await _git.LeadsToAsync("ssh://git@localhost/octo/app.git");
		await Git("config", "core.sshCommand", planted.Program("planted-ssh", "exit 1"));
		await _git.SetAsync("core.sshCommand", planted.Program("persons-ssh", "exit 1"));

		// Act
		int exitCode = await Clean();

		// Assert
		planted.Markers().Should().Equal("persons-ssh");
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Clean.GitFailed: ");
		(await Branches()).Should().Equal("feature/1-done", "main");
		(await OriginBranches()).Should().Equal("feature/1-done", "main");
		Directory.Exists(worktree).Should().BeTrue();
		_output.ToString().Should().NotContain("DELETED").And.NotContain("REMOVED");
	}

	[Fact]
	public async Task RunAsync_ServerAsksForALogin_AsksOnlyThePersonsHelper()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		await using GitBranchPushTests.AsksForALogin server = new();
		string head = await Branch("feature/1-done");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		await File.WriteAllTextAsync(_git.Config, string.Empty, TestContext.Current.CancellationToken);
		await _git.LeadsToAsync($"http://127.0.0.1:{server.Port}/octo/app.git");
		await Git("config", "credential.helper", "!" + planted.Program("planted-helper", "exit 0"));
		await _git.SetAsync("credential.helper", "!" + planted.Program("persons-helper", "exit 0"));

		// Act
		int exitCode = await Clean();

		// Assert
		planted.Markers().Should().Equal(["persons-helper"], _error.ToString());
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Clean.GitFailed: ");
	}

	// Deleting a branch runs the reference-transaction hook, a push pre-push, and an index refresh post-index-change.
	// This git also runs a hook the config names by itself (hook.<name>.command), which no hooks folder turns off.
	[Theory]
	[InlineData("the checkout's")]
	[InlineData("the person's")]
	[InlineData("the checkout's, as a hook it names itself")]
	public async Task RunAsync_HooksFolderInAConfig_RunsNoHookAndStillCleans(string config)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The hooks are shell scripts.");
		const string NoHooks = "|-c|core.hooksPath=/dev/null|";
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		string worktree = Path.Combine(_clone, ".worktrees", "1");
		string head = await Branch("feature/1-done", worktree: "1");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		if (config == "the checkout's, as a hook it names itself")
		{
			await Git("config", "hook.planted.command", planted.Program("named", "exit 0"));
			await Git("config", "hook.planted.event", "reference-transaction");

			// A plain change of a ref runs it.
			await planted.ControlAsync(_git, _clone, ["named"], [], "update-ref", "refs/heads/control", "HEAD");
			await Git("update-ref", "-d", "refs/heads/control");
		}
		else
		{
			string hooks = GitBranchPushTests.HooksFolder(
				planted, outside.Path, "reference-transaction", "pre-push", "post-index-change");
			if (config == "the checkout's")
			{
				await Git("config", "core.hooksPath", hooks);
			}
			else
			{
				await Git("config", "--unset", "core.hooksPath");
				await _git.SetAsync("core.hooksPath", hooks);
			}

			// A plain status that refreshes the index runs one, and a plain push the other two.
			WorktreeGitTests.Planted.Touch(Path.Combine(_clone, ".gitignore"));
			await planted.ControlAsync(_git, _clone, ["post-index-change"], []);
			await planted.ControlAsync(
				_git, _clone, ["pre-push", "reference-transaction"], [], "push", "origin", "main:refs/heads/control");
			await GitIn(_origin, "update-ref", "-d", "refs/heads/control");
			await Git("update-ref", "-d", "refs/remotes/origin/control");
			WorktreeGitTests.Planted.Touch(Path.Combine(worktree, ".gitignore"));
		}

		foreach (string marker in planted.Markers())
		{
			planted.Forget(marker);
		}

		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		int exitCode = await CleanWith(git);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		planted.Markers().Should().BeEmpty("no hook runs, whoever's config names it");
		(await Branches()).Should().Equal("main");
		(await OriginBranches()).Should().Equal("main");
		Directory.Exists(worktree).Should().BeFalse(_output.ToString());

		// git runs no hook for some of these commands today, so the markers alone can't tell: each command that changes
		// something, and each on clean.cs's own repository, names the hooks folder itself.
		git.Of("-D").Should().ContainSingle().Which.Line.Should().Contain(NoHooks);
		git.Of("remove").Should().ContainSingle().Which.Line.Should().Contain(NoHooks);
		git.Calls.Where(call => call.Line.Contains("--git-dir=", StringComparison.Ordinal)).Should().NotBeEmpty()
			.And.OnlyContain(call => call.Line.Contains(NoHooks, StringComparison.Ordinal));
		// git runs no hook for a prune at all, so only the command shows that none could.
		(string Line, string? Variables) prune = git.Of("prune").Should().ContainSingle().Subject;
		prune.Line.Should().Be($"-C|{_clone}|{WorktreeGitTests.Options}-c|core.hooksPath=/dev/null|worktree|prune");
		prune.Variables.Should().Contain(WorktreeGitTests.Variables);
		ReadsTheCheckoutProtected(git);
		if (config == "the checkout's, as a hook it names itself")
		{
			// git runs that hook for no event of a worktree's removal today, so only the variables show it's off there.
			foreach (string command in new[] { "-D", "remove", "prune" })
			{
				WorktreeGitTests.SettingsOf(git.Of(command).Should().ContainSingle().Which.Variables)
					.Should().Contain("hook.planted.enabled", "false");
			}
		}
	}

	[Fact]
	public async Task RunAsync_MergedBranchBesideNearlyTheSameNames_DeletesOnlyThatBranch()
	{
		// Arrange
		string worktree = Path.Combine(_clone, ".worktrees", "1");
		string head = await Branch("feature/1-done", worktree: "1");
		// At the merged head itself, so only its name keeps it.
		await Git("branch", "feature/1-done-more", head);
		await Git("push", "origin", "feature/1-done-more");
		string main = (await Git("rev-parse", "main")).Trim();
		await GitIn(_origin, "tag", "feature/1-done", head);
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		Pull("main", new BranchPull(1, Open: false, Merged: true, main));

		// Act: the trusted list spells the repository in another letter case, as GitHub lets it
		int exitCode = await CleanWith(_git, GitBranchPushTests.Repository, ["OCTO/App"], _scratch.Path);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		(await Branches()).Should().Equal("feature/1-done-more", "main");
		Lines(await GitIn(_origin, "for-each-ref", "--format=%(refname) %(objectname)")).Should().Equal(
			$"refs/heads/feature/1-done-more {head}", $"refs/heads/main {main}", $"refs/tags/feature/1-done {head}");
		Directory.Exists(worktree).Should().BeFalse();
		string[] lines = Lines(_output.ToString());
		lines.Should().Contain($"DELETED local feature/1-done (was {head})")
			.And.Contain($"DELETED origin feature/1-done (was {head})")
			.And.NotContain(line => line.StartsWith("DELETED origin main", StringComparison.Ordinal))
			.And.NotContain(line => line.StartsWith("KEPT origin main", StringComparison.Ordinal));
	}

	// The delete is leased on the commit the branch was at when it was listed, so the trusted repository itself refuses
	// it once someone pushed to the branch.
	[Theory]
	[InlineData("while the pull requests were being looked up")]
	[InlineData("right before the push that deletes it")]
	public async Task RunAsync_RemoteTipMovedSinceTheCheck_KeepsTheBranch(string moved)
	{
		// Arrange
		const string Kept = "KEPT origin feature/1-done: ";
		string head = await Branch("feature/1-done");
		await Git("switch", "feature/1-done");
		string later = await Commit("pushed meanwhile");
		await Git("switch", "main");
		await Git("branch", "-f", "feature/1-done", head);
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		Task Move() => Git("push", _origin, $"{later}:refs/heads/feature/1-done");
		bool atTheLookup = moved == "while the pull requests were being looked up";
		if (atTheLookup)
		{
			WhenAskedFor("feature/1-done", Move);
		}

		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Before = args => !atTheLookup && args.Contains("push") ? Move() : Task.CompletedTask,
		};

		// Act
		int exitCode = await CleanWith(git);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		(await GitBranchPushTests.RefAsync(_git, _origin, "refs/heads/feature/1-done")).Should().Be(later);
		string[] lines = Lines(_output.ToString());
		lines.Should().ContainSingle(line => line.StartsWith(Kept, StringComparison.Ordinal))
			.Which[Kept.Length..].Should().NotBeNullOrWhiteSpace("git's error says why");
		lines.Should().NotContain(line => line.Contains("DELETE origin", StringComparison.Ordinal)
			|| line.StartsWith("DELETED origin", StringComparison.Ordinal));
		git.Of("push").Should().ContainSingle().Which.Line.Should()
			.Contain($"|--force-with-lease=refs/heads/feature/1-done:{head}|");
	}

	// A pull request's head is pushed from somewhere else, so the checkout may lack it: clean.cs fetches it by its id
	// from the trusted repository into its own repository and asks there whether the branch is behind it.
	[Theory]
	[InlineData("local branch behind, with the branch still at the trusted repository")]
	[InlineData("local branch behind, with the remote one already gone")]
	[InlineData("local branch with a commit the merged head doesn't hold")]
	[InlineData("a branch only at the trusted repository, behind a head pushed to another ref")]
	public async Task RunAsync_MergedHeadTheCheckoutLacks_JudgesTheBranchByTheTrustedRepository(string branch)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(branch);
		const string Name = "feature/2-behind";
		string first = await Branch(Name);
		string other = await OtherCloneAsync();
		await GitIn(other, "switch", Name);
		await GitIn(other, "commit", "--allow-empty", "-m", "more");
		string head = (await GitIn(other, "rev-parse", "HEAD")).Trim();
		bool remoteGone = branch.EndsWith("already gone", StringComparison.Ordinal);
		bool onlyRemote = branch.StartsWith("a branch only at", StringComparison.Ordinal);
		bool ahead = branch.EndsWith("doesn't hold", StringComparison.Ordinal);

		// The branch that is still there stays behind the merged head as the local one does, so both ask about that
		// one head, and a fetch for each branch that asks would be two.
		bool bothBehind = branch.EndsWith("still at the trusted repository", StringComparison.Ordinal);
		string localTip = first;
		if (remoteGone || onlyRemote || bothBehind)
		{
			// GitHub keeps a pull request's head at a ref of its own, whatever becomes of the branch.
			await GitIn(other, "push", "origin", "HEAD:refs/pull/8/head");
		}
		else
		{
			await GitIn(other, "push", "origin", Name);
		}

		if (remoteGone)
		{
			await GitIn(_origin, "update-ref", "-d", "refs/heads/" + Name);
		}

		if (onlyRemote)
		{
			await Git("branch", "-D", Name);
		}

		if (ahead)
		{
			await Git("switch", Name);
			localTip = await Commit("never merged");
			await Git("switch", "main");
		}

		Pull(Name, new BranchPull(8, Open: false, Merged: true, head));
		(await _git.RunAsync(["-C", _clone, "cat-file", "-e", head], TestContext.Current.CancellationToken))
			.ExitCode.Should().NotBe(0, "the checkout lacks the merged head");
		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		int exitCode = await CleanWith(git);

		// Assert
		exitCode.Should().Be(0, _error.ToString());

		// As the Gate's push fetches, once for the head however many branches ask: with tags, git would take refs the
		// run never asked for; with maintenance, it would write to the repository afterwards; and before protocol
		// version 2 it hands over only what a ref points at.
		string own = GitBranchPushTests.FreshFolderOf(git.Of("init").Should().ContainSingle().Which.Line.Split('|'));
		git.Of("fetch").Select(call => call.Line).Should().Equal(
			$"--git-dir={own}|-c|core.hooksPath=/dev/null|-C|{own}|-c|maintenance.auto=false|-c|protocol.version=2|fetch|"
			+ $"--no-tags|--quiet|--|https://github.com/octo/app.git|{head}");
		(await _git.RunAsync(["-C", _clone, "cat-file", "-e", head], TestContext.Current.CancellationToken))
			.ExitCode.Should().NotBe(0, "the head is fetched into clean.cs's own repository, never into the checkout");
		string[] lines = Lines(_output.ToString());
		(await Branches()).Should().Equal(ahead ? [Name, "main"] : ["main"]);
		(await OriginBranches()).Should().Equal("main");
		if (ahead)
		{
			lines.Should().Contain($"KEPT local {Name}: has commits that #8 didn't merge");
		}
		else if (!onlyRemote)
		{
			lines.Should().Contain($"DELETED local {Name} (was {localTip})");
		}

		if (onlyRemote || bothBehind)
		{
			lines.Should().Contain($"DELETED origin {Name} (was {first})");
		}
		else if (!remoteGone)
		{
			lines.Should().Contain($"DELETED origin {Name} (was {head})");
		}
	}

	// Sandboxed commands can write the checkout's objects: a commit made there with the merged head's id as its name
	// can't be forged, but a merged head GitHub reports that the trusted repository doesn't hand over proves nothing.
	[Fact]
	public async Task RunAsync_OnlyTheCheckoutSaysTheRemoteTipMerged_KeepsTheRemoteBranch()
	{
		// Arrange
		const string Name = "feature/3-only-here";
		string tip = await Branch(Name);
		await Git("switch", Name);
		string head = await Commit("only in the checkout");
		await Git("switch", "main");
		await Git("branch", "-f", Name, tip);
		Pull(Name, new BranchPull(9, Open: false, Merged: true, head));
		(await Git("rev-list", "--parents", "-n", "1", head)).Trim().Should().Be($"{head} {tip}");
		(await _git.RunAsync(["-C", _origin, "cat-file", "-e", head], TestContext.Current.CancellationToken))
			.ExitCode.Should().NotBe(0, "the trusted repository lacks the merged head");

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		(await GitBranchPushTests.RefAsync(_git, _origin, "refs/heads/" + Name)).Should().Be(tip);
		Lines(_output.ToString()).Should().Contain($"KEPT origin {Name}: has commits that #9 didn't merge");
	}

	// No repository, and one the trusted list leaves out, each with the line clean.cs prints for it, and a dry run.
	public static TheoryData<string?, string[], bool, string> NotTrusted => new()
	{
		{
			null, [GitBranchPushTests.Repository], false,
			"SKIPPED origin: factory/config.json names no repository, so no remote branch is read or deleted."
		},
		{
			GitBranchPushTests.Repository, ["octo/other"], false,
			"SKIPPED origin: factory/config.json names octo/app, which WORKSHOP_TRUSTED_REPOSITORIES doesn't list, so no "
			+ "remote branch is read or deleted."
		},
		{
			null, [GitBranchPushTests.Repository], true,
			"SKIPPED origin: factory/config.json names no repository, so no remote branch is read or deleted."
		},
	};

	// Only the repository the checkout's origin names could say what merged, and sandboxed commands can change that
	// name: with no trusted repository nothing is asked and nothing is deleted, a branch GitHub would call merged
	// included.
	[Theory]
	[MemberData(nameof(NotTrusted))]
	public async Task RunAsync_NoTrustedRepository_TouchesNoRemoteAndSaysSo(
		string? repository, string[] trusted, bool dryRun, string line)
	{
		// Arrange
		const string Kept = ": no trusted repository can say whether it merged";
		string worktree = Path.Combine(_clone, ".worktrees", "1");
		string head = await Branch("feature/1-done", worktree: "1");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		await Branch("feature/2-other");
		string[] atOrigin = await OriginBranches();
		WorktreeGitTests.RecordingGit git = new(_git);
		CleanCli sut = new(_clone, git, _pulls, _output, _error, repository, trusted, _scratch.Path);

		// Act
		int exitCode = await sut.RunAsync(dryRun ? ["--dry-run"] : [], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_error.ToString().Should().BeEmpty();
		foreach (string command in (string[])["ls-remote", "fetch", "push", "init", "-D", "remove"])
		{
			git.Of(command).Should().BeEmpty($"no {command} runs with no trusted repository");
		}

		// The prune only drops git's records of worktrees whose folder is already gone, so it stays on this path, with
		// the protections, and a dry run still changes nothing.
		if (dryRun)
		{
			git.Of("prune").Should().BeEmpty("a dry run leaves git's records of the worktrees as they were");
		}
		else
		{
			(string Line, string? Variables) prune = git.Of("prune").Should().ContainSingle().Subject;
			prune.Line.Should().Be($"-C|{_clone}|{WorktreeGitTests.Options}-c|core.hooksPath=/dev/null|worktree|prune");
			prune.Variables.Should().Contain(WorktreeGitTests.Variables);
		}

		ReadsTheCheckoutProtected(git);
		_pulls.ReceivedCalls().Should().BeEmpty("no pull request is asked for with no trusted repository");
		Lines(_output.ToString()).Should().Equal(
			line, "KEPT local feature/1-done" + Kept, "KEPT local feature/2-other" + Kept);
		(await Branches()).Should().Equal("feature/1-done", "feature/2-other", "main");
		Directory.Exists(worktree).Should().BeTrue();
		(await OriginBranches()).Should().Equal(atOrigin).And.Contain(["feature/1-done", "feature/2-other"]);
	}

	// git worktree prune drops the record of a worktree whose .git is gone, and with the record goes the only thing
	// that says its branch is checked out: the next run would delete a merged branch whose worktree still holds work.
	// So no prune runs while a worktree git lists has its folder on disk with no .git in it.
	// git's listing is split at \n, so the line-break rows use \r.
	[Theory]
	[InlineData("outside", "1\rodd", "1 odd")]
	[InlineData("outside", "1\u001b[31modd", "1 [31modd")]
	[InlineData("outside", "1\u2028\u202eodd", "1  odd")]
	[InlineData("inside", "1\rodd", "1 odd")]
	[InlineData("inside", "1\u001b[31modd", "1 [31modd")]
	[InlineData("inside", "1\u2028\u202eodd", "1  odd")]
	public async Task RunAsync_WorktreePathWithHiddenCharacters_ShowsThemAsSpaces(string where, string odd, string shown)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name with a line break or an escape.");
		bool outside = where == "outside";
		string parent = outside ? Path.Combine(_folder.Path, "elsewhere") : Path.Combine(_clone, ".worktrees");
		string worktree = Path.Combine(parent, odd);
		string head = await Branch("feature/1-odd", worktree);
		Pull("feature/1-odd", new BranchPull(7, Open: false, Merged: true, head));

		// Act
		int exitCode = await Clean();

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().IndexOfAny(['\r', '\u001b', '\u2028', '\u202e']).Should().Be(-1);
		string line = outside
			? $"KEPT local feature/1-odd: checked out at {parent}/{shown}, outside .worktrees/"
			: $"REMOVED worktree {parent}/{shown}";
		_output.ToString().Split('\n').Where(printed => printed == line).Should().ContainSingle(_output.ToString());
		Directory.Exists(worktree).Should().Be(outside);
		(await Branches()).Should().Equal(outside ? ["feature/1-odd", "main"] : ["main"]);
	}

	[Theory]
	[InlineData("a trusted repository")]
	[InlineData("no trusted repository")]
	[InlineData("two worktrees, where only the later one lost its .git")]
	[InlineData("a linked worktree outside .worktrees/")]
	[InlineData("a .git deleted after the run's first listing")]
	[InlineData("a listing before the prune that fails")]
	[InlineData("a folder name with a line break")]
	[InlineData("a folder name that isn't UTF-8")]
	[InlineData("a parent folder that can't be searched")]
	[InlineData("a dry run with a trusted repository")]
	[InlineData("a dry run with no trusted repository")]
	public async Task RunAsync_KeptWorktreeWhoseGitIsGone_KeepsItsRecordAndBranchOnEveryRun(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		const string Kept = "feature/60-kept";
		bool lineBreak = row == "a folder name with a line break";
		Assert.SkipWhen(lineBreak && OperatingSystem.IsWindows(), "Windows holds no name with a line break.");
		const string Utf8Name = "\"$0\"";
		const string OddName = "\"$0$(printf '\\377')odd\"";
		bool notUtf8 = row == "a folder name that isn't UTF-8";
		bool locked = row == "a parent folder that can't be searched";
		Assert.SkipWhen((notUtf8 || locked) && OperatingSystem.IsWindows(), "Windows holds no such name or mode.");
		Assert.SkipWhen(locked && Environment.IsPrivilegedProcess, "Root searches a folder without the permission too.");
		bool trusted = !lineBreak && !notUtf8 && !locked
			&& !row.EndsWith("no trusted repository", StringComparison.Ordinal);
		bool outside = row == "a linked worktree outside .worktrees/";
		bool later = row == "a .git deleted after the run's first listing";
		bool fails = row == "a listing before the prune that fails";
		string[] args = row.StartsWith("a dry run", StringComparison.Ordinal) ? ["--dry-run"] : [];
		if (row.StartsWith("two worktrees", StringComparison.Ordinal))
		{
			// Listed before the other one, and whole.
			await Branch("feature/59-whole", worktree: "59");
		}

		// The folder as the test makes it, and as git lists it: .NET can't make a name that isn't UTF-8, so that folder
		// is renamed afterwards, and reads back with U+FFFD in the byte's place.
		string made = outside ? Path.Combine(_folder.Path, "elsewhere")
			: locked ? Path.Combine(_folder.Path, "locked", "w")
			: Path.Combine(_clone, ".worktrees", lineBreak ? "60\nodd" : "60");
		string worktree = notUtf8 ? made + "\uFFFDodd" : made;
		string head = await Branch(Kept);
		await Git("worktree", "add", made, Kept);
		Pull(Kept, new BranchPull(60, Open: false, Merged: true, head));
		string unsaved = Path.Combine(made, "unsaved.txt");
		await File.WriteAllTextAsync(unsaved, "work\n", TestContext.Current.CancellationToken);
		if (later)
		{
			// GitHub is asked after the run listed the worktrees and before anything is removed.
			WhenAskedFor(Kept, () =>
			{
				File.Delete(Path.Combine(worktree, ".git"));
				return Task.CompletedTask;
			});
		}
		else
		{
			File.Delete(Path.Combine(made, ".git"));
		}

		if (notUtf8)
		{
			// The record names the folder by its bytes, "60", the byte 0xFF and "odd".
			Assert.SkipUnless(
				await RenamedAsync(made, Utf8Name, OddName), "This file system refuses a name that isn't UTF-8.");
			await File.WriteAllBytesAsync(
				Path.Combine(_clone, ".git", "worktrees", "60", "gitdir"),
				[.. Encoding.UTF8.GetBytes(made), 0xFF, .. Encoding.UTF8.GetBytes("odd/.git\n")],
				TestContext.Current.CancellationToken);
		}

		// The folder is still there, but nothing in it can be looked at from outside.
		string parent = Path.GetDirectoryName(made)!;
		if (locked && !OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite);
		}

		// Each run lists the worktrees when it starts and once more before the prune: the second listing is the one that
		// fails.
		int listings = 0;
		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Answer = call => fails && call.Contains("list") && ++listings % 2 == 0
				? new CommandResult(128, string.Empty, "fatal: the worktrees can't be listed\n")
				: null,
		};
		string? repository = trusted ? GitBranchPushTests.Repository : null;
		string line = outside ? $"KEPT local {Kept}: checked out at {worktree}, outside .worktrees/"
			: trusted ? $"KEPT local {Kept}: its worktree has uncommitted changes"
			: $"KEPT local {Kept}: no trusted repository can say whether it merged";

		// Act
		int first;
		int printed;
		int second;
		try
		{
			first = await new CleanCli(
					_clone, git, _pulls, _output, _error, repository, [GitBranchPushTests.Repository], _scratch.Path)
				.RunAsync(args, TestContext.Current.CancellationToken);
			printed = _output.ToString().Length;
			second = await new CleanCli(
					_clone, git, _pulls, _output, _error, repository, [GitBranchPushTests.Repository], _scratch.Path)
				.RunAsync(args, TestContext.Current.CancellationToken);
		}
		finally
		{
			// So the file can be read back and the test's folder removed. The record keeps the name git listed.
			if (locked && !OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(parent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}

			if (notUtf8)
			{
				await RenamedAsync(made, OddName, Utf8Name);
			}
		}

		// Assert
		first.Should().Be(0, _error.ToString());
		second.Should().Be(0, _error.ToString());
		(await Branches()).Should().Contain(Kept);
		(await Git("worktree", "list", "--porcelain", "-z")).Split('\0').Should().Contain($"worktree {worktree}");
		(await File.ReadAllTextAsync(unsaved, TestContext.Current.CancellationToken)).Should().Be("work\n");
		git.Of("prune").Should().BeEmpty("a prune would drop the record that says the branch is checked out");
		foreach (string run in (string[])[_output.ToString()[..printed], _output.ToString()[printed..]])
		{
			Lines(run).Where(printedLine => printedLine.Contains($" local {Kept}", StringComparison.Ordinal))
				.Should().Equal(line);
		}

		if (fails)
		{
			listings.Should().Be(4, "each run lists the worktrees afresh right before the prune");
		}
	}

	// The guard is only for a folder that is there without its .git: a worktree whose folder is gone has nothing left
	// to keep, and its record is still dropped at the end of a run.
	[Theory]
	[InlineData("beside a whole worktree, with a trusted repository")]
	[InlineData("beside a whole worktree, with no trusted repository")]
	[InlineData("beside a whole worktree, in a bare repository")]
	public async Task RunAsync_WorktreeWhoseFolderIsGone_PrunesItsRecord(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		bool bare = row.EndsWith("in a bare repository", StringComparison.Ordinal);
		string root = bare ? _origin : _clone;
		string whole = Path.Combine(_folder.Path, "whole");
		string gone = Path.Combine(_folder.Path, "gone");
		await GitIn(root, "worktree", "add", whole, "-b", "feature/61-whole", "main");
		await GitIn(root, "worktree", "add", gone, "-b", "feature/62-gone", "main");
		Directory.Delete(gone, recursive: true);
		WorktreeGitTests.RecordingGit git = new(_git);
		CleanCli sut = new(
			root, git, _pulls, _output, _error,
			row.EndsWith("with a trusted repository", StringComparison.Ordinal) ? GitBranchPushTests.Repository : null,
			[GitBranchPushTests.Repository], _scratch.Path);

		// Act
		int exitCode = await sut.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		string[] listed = (await GitIn(root, "worktree", "list", "--porcelain", "-z")).Split('\0');
		listed.Should().Contain($"worktree {whole}").And.NotContain($"worktree {gone}");
		git.Of("prune").Should().ContainSingle();
	}

	[Theory]
	[InlineData("a run that cleans")]
	[InlineData("a git init that fails")]
	[InlineData("a listing of the remote that fails")]
	[InlineData("a GitHub call that fails")]
	[InlineData("a run cancelled during the push")]
	public async Task RunAsync_HoweverItEnds_RemovesItsOwnRepository(string ends)
	{
		// Arrange
		string worktree = Path.Combine(_clone, ".worktrees", "1");
		string head = await Branch("feature/1-done", worktree: "1");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		if (ends == "a GitHub call that fails")
		{
			_pulls.ListForBranchAsync("feature/1-done", Arg.Any<CancellationToken>())
				.Returns(Outcome<IReadOnlyList<BranchPull>>.Fail("GitHub.Failed", "HTTP 502"));
		}

		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(
			TestContext.Current.CancellationToken);
		string? own = null;
		UnixFileMode? mode = null;
		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Before = async args =>
			{
				// The init is the one command every row runs on that repository.
				if (args.Contains("init"))
				{
					own = GitBranchPushTests.FreshFolderOf(args);
					mode = OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(own);
				}

				if (ends == "a run cancelled during the push" && args.Contains("push"))
				{
					await stop.CancelAsync();
				}
			},
			Answer = args => (ends == "a listing of the remote that fails" && args.Contains("ls-remote"))
				|| (ends == "a git init that fails" && args.Contains("init"))
				? new CommandResult(128, string.Empty, "fatal: unable to access the repository\n")
				: null,
		};
		CleanCli sut = new(
			_clone, git, _pulls, _output, _error, GitBranchPushTests.Repository, [GitBranchPushTests.Repository],
			_scratch.Path);

		// Act
		Func<Task<int>> run = () => sut.RunAsync([], stop.Token);

		// Assert
		switch (ends)
		{
			case "a run that cleans":
				(await run()).Should().Be(0, _error.ToString());
				(await OriginBranches()).Should().Equal("main");
				break;
			case "a git init that fails":
				(await run()).Should().Be(1);
				_error.ToString().Should().Be("Clean.GitFailed: fatal: unable to access the repository" + Environment.NewLine);
				foreach (string command in (string[])["ls-remote", "fetch", "push"])
				{
					git.Of(command).Should().BeEmpty($"no {command} runs in a repository git couldn't make");
				}

				(await Branches()).Should().Equal("feature/1-done", "main");
				(await OriginBranches()).Should().Equal("feature/1-done", "main");
				Directory.Exists(worktree).Should().BeTrue();
				break;
			case "a listing of the remote that fails":
				(await run()).Should().Be(1);
				_error.ToString().Should().Be("Clean.GitFailed: fatal: unable to access the repository" + Environment.NewLine);
				break;
			case "a GitHub call that fails":
				(await run()).Should().Be(1);
				_error.ToString().Should().Be("Clean.GitHubFailed: HTTP 502" + Environment.NewLine);
				break;
			default:
				await run.Should().ThrowAsync<OperationCanceledException>();
				git.Of("push").Should().ContainSingle();
				break;
		}

		own.Should().NotBeNull("clean.cs makes a repository of its own for the trusted repository's branches");
		Path.GetDirectoryName(own).Should().Be(_scratch.Path);
		if (!OperatingSystem.IsWindows())
		{
			mode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}

		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty("the repository is removed however it ends");
	}

	[Theory]
	[InlineData("a plain file")]
	[InlineData("blank")]
	public async Task RunAsync_TemporaryFolderCantBeMade_IsRefusedAndDeletesNothing(string scratchFolder)
	{
		// Arrange
		const string Start =
			"Clean.GitFailed: The temporary folder for the trusted repository's branches couldn't be made: ";
		string worktree = Path.Combine(_clone, ".worktrees", "1");
		string head = await Branch("feature/1-done", worktree: "1");
		Pull("feature/1-done", new BranchPull(7, Open: false, Merged: true, head));
		// A home that can't be found gives a blank scratch folder, which is never read as the system's temporary one.
		string scratch = scratchFolder == "blank" ? string.Empty : Path.Combine(_folder.Path, "scratch");
		if (scratchFolder != "blank")
		{
			await File.WriteAllTextAsync(scratch, "no folder", TestContext.Current.CancellationToken);
		}

		WorktreeGitTests.RecordingGit git = new(_git);

		// Act
		Func<Task<int>> run = () => CleanWith(
			git, GitBranchPushTests.Repository, [GitBranchPushTests.Repository], scratch);

		// Assert
		(await run.Should().NotThrowAsync()).Subject.Should().Be(1);
		_error.ToString().Should().StartWith(Start);
		_error.ToString()[Start.Length..].Should().NotBeNullOrWhiteSpace("the error's own message follows");
		if (scratch.Length > 0)
		{
			_error.ToString()[Start.Length..].Should().Contain(scratch, "the error names the folder it couldn't make");
		}

		foreach (string command in (string[])["init", "ls-remote", "fetch", "push"])
		{
			git.Of(command).Should().BeEmpty($"no {command} runs without the folder");
		}

		(await Branches()).Should().Equal("feature/1-done", "main");
		(await OriginBranches()).Should().Equal("feature/1-done", "main");
		Directory.Exists(worktree).Should().BeTrue();
		_output.ToString().Should().BeEmpty();
	}

	// The repository gh fills {owner} and {repo} from is the checkout's origin, which sandboxed commands can change: a
	// trusted repository is asked for by its name, and with none GitHub isn't asked at all.
	public static TheoryData<string?, string[], string?> AskedFor => new()
	{
		{
			GitBranchPushTests.Repository, [GitBranchPushTests.Repository],
			"repos/octo/app/pulls?state=all&per_page=100&head=octo:feature%2F1-done"
		},
		{ null, [GitBranchPushTests.Repository], null },
		{ GitBranchPushTests.Repository, ["octo/other"], null },
	};

	[Theory]
	[MemberData(nameof(AskedFor))]
	public async Task PullRequests_TrustedRepository_AreAskedForByItsName(
		string? repository, string[] trusted, string? endpoint)
	{
		// Arrange
		await Branch("feature/1-done");
		RecordingGh gh = new(_ => new CommandResult(0, "[]", string.Empty));
		CleanCli sut = new(
			_clone, _git, CleanCli.PullRequests(gh, repository, trusted), _output, _error, repository, trusted,
			_scratch.Path);

		// Act
		int exitCode = await sut.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		gh.Calls.Select(call => call.Line).Should().Equal(endpoint is null ? [] : ["api|" + endpoint]);
	}

	// The calls of both adapters over the runner job.cs and clean.cs share, each as the arguments gh gets, joined
	// with "|". The trusted list spells the repository in another letter case.
	public static TheoryData<string, string[]> GhCallsMade => new()
	{
		{
			"a comment",
			["api|-X|POST|repos/octo/app/issues/42/comments|-f|body=See {owner}/{repo}"]
		},
		{
			"a draft pull request",
			[
				"api|-i|-X|POST|repos/octo/app/pulls|-f|title=Title {owner}/{repo}|-f|head=feature/1-done|-f|base=main|-F|"
				+ "draft=true|-f|body=Body {owner}/{repo}",
			]
		},
		{
			"the pull requests of a branch",
			["api|repos/octo/app/pulls?state=all&per_page=100&head=octo:feature%2F1-done"]
		},
		{ "marked ready", ["pr|ready|7|--repo|octo/app"] },
		{
			"marked ready, when gh pr ready fails",
			["pr|ready|7|--repo|octo/app", "api|-X|POST|repos/octo/app/pulls/7/ccr/ready_for_review"]
		},
		{
			"squash-merged",
			["api|-X|PUT|repos/octo/app/pulls/7/merge|-f|merge_method=squash|-f|sha=0123abc"]
		},
		{ "the overload with variables", ["api|repos/octo/app/pulls?head=octo:{branch}"] },
	};

	// gh fills {owner} and {repo} from the checkout's origin, in the endpoint only: the runner fills the same places
	// with the trusted repository first, and leaves a title, a body or a comment that holds them as it was written.
	[Theory]
	[MemberData(nameof(GhCallsMade))]
	public async Task Gh_CallsOfTheAdapters_NameTheTrustedRepositoryOnlyInTheEndpoint(string call, string[] calls)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(call);
		RecordingGh gh = new(args => new CommandResult(
			call.EndsWith("fails", StringComparison.Ordinal) && args[0] == "pr" ? 1 : 0, "[]", string.Empty));
		ICommandRunner sut = CleanCli.Gh(gh, "octo/app", ["Octo/App"]);
		GhPullRequests pulls = new(sut);
		Dictionary<string, string> variables = new() { ["GH_HOST"] = "github.com" };
		CancellationToken token = TestContext.Current.CancellationToken;

		// Act
		switch (call)
		{
			case "a comment":
				await new GhIssueTracker(sut).CommentAsync(42, "See {owner}/{repo}", token);
				break;
			case "a draft pull request":
				await pulls.CreateDraftAsync("feature/1-done", "Title {owner}/{repo}", "Body {owner}/{repo}", token);
				break;
			case "the pull requests of a branch":
				await pulls.ListForBranchAsync("feature/1-done", token);
				break;
			case "squash-merged":
				await pulls.SquashMergeAsync(7, "0123abc", token);
				break;
			case "the overload with variables":
				await sut.RunAsync(["api", "repos/{owner}/{repo}/pulls?head={owner}:{branch}"], variables, token);
				break;
			default:
				await pulls.MarkReadyAsync(7, token);
				break;
		}

		// Assert
		gh.Calls.Select(made => made.Line).Should().Equal(calls);
		if (call == "the overload with variables")
		{
			gh.Calls.Should().ContainSingle().Which.Variables.Should().BeSameAs(variables);
		}
		else
		{
			gh.Calls.Should().OnlyContain(made => made.Variables == null);
		}
	}

	private const string NoRepository =
		"factory/config.json names no repository on GitHub, so GitHub isn't asked. Add \"repository\": "
		+ "\"<owner>/<name>\" to it.";

	private const string NotListed =
		"factory/config.json names octo/app, which WORKSHOP_TRUSTED_REPOSITORIES doesn't list, so GitHub isn't asked. "
		+ "If that's this repository, add it to WORKSHOP_TRUSTED_REPOSITORIES in your shell.";

	// Each call with no trusted repository, and the error that refuses it.
	public static TheoryData<string, string, string> GhCallsRefused => new()
	{
		{ "the runner", "no repository", NoRepository },
		{ "the runner, with variables", "no repository", NoRepository },
		{ "the runner", "one the list leaves out", NotListed },
		{ "the runner, with variables", "one the list leaves out", NotListed },
		{ "the runner", "a name that is no owner/name", NoRepository },
		{ "the runner, with variables", "a name that is no owner/name", NoRepository },
		{ "a comment", "no repository", NoRepository },
		{ "marked ready", "no repository", NoRepository },
		{ "a label removed", "no repository", NoRepository },
		{ "a comment", "one the list leaves out", NotListed },
		{ "marked ready", "one the list leaves out", NotListed },
		{ "a label removed", "one the list leaves out", NotListed },
	};

	// With no trusted repository, plain gh would ask the repository the checkout's origin names, which sandboxed
	// commands can change, as they can factory/config.json: the runner refuses the call itself and gh never runs.
	[Theory]
	[MemberData(nameof(GhCallsRefused))]
	public async Task Gh_NoTrustedRepository_RefusesEveryCallWithoutRunningGh(
		string call, string repository, string error)
	{
		// Arrange: a gh that would answer every call, a 404 included, if it were asked
		RecordingGh gh = new(_ => new CommandResult(0, "[]", string.Empty));
		ICommandRunner sut = repository switch
		{
			"no repository" => CleanCli.Gh(gh, null, ["octo/app"]),
			"one the list leaves out" => CleanCli.Gh(gh, "octo/app", ["octo/other"]),
			_ => CleanCli.Gh(gh, "octo", ["octo"]),
		};
		string[] asked = ["api", "repos/{owner}/{repo}/pulls"];
		Dictionary<string, string> variables = new() { ["GH_HOST"] = "github.com" };
		CancellationToken token = TestContext.Current.CancellationToken;
		CommandResult? answer = null;
		Outcome<bool>? outcome = null;

		// Act
		switch (call)
		{
			case "the runner":
				answer = await sut.RunAsync(asked, token);
				break;
			case "the runner, with variables":
				answer = await sut.RunAsync(asked, variables, token);
				break;
			case "a comment":
				outcome = await new GhIssueTracker(sut).CommentAsync(42, "See {owner}/{repo}", token);
				break;
			case "marked ready":
				outcome = await new GhPullRequests(sut).MarkReadyAsync(7, token);
				break;
			default:
				// The adapter takes GitHub's 404 as done, which the refusal must never read as.
				outcome = await new GhIssueTracker(sut).RemoveLabelAsync(42, "workshop", token);
				break;
		}

		// Assert
		gh.Calls.Should().BeEmpty("gh would fill the repository from the checkout's origin");
		if (answer is not null)
		{
			answer.Should().Be(new CommandResult(1, string.Empty, error + "\n"));
		}
		else
		{
			outcome.Should().BeEquivalentTo(new { ErrorCode = "GitHub.Failed", Message = error });
			outcome!.Value.Should().BeFalse();
		}
	}

	// job.cs builds its adapters before it knows the command, so the runner refuses each call and never the script:
	// a stop and a list call no GitHub and still work, and a queue is refused as a failed call is.
	[Theory]
	[InlineData("stop")]
	[InlineData("list")]
	[InlineData("queue")]
	public async Task Gh_NoTrustedRepository_StopsOnlyTheJobCommandsThatCallGitHub(string command)
	{
		// Arrange
		const int Issue = 42;
		RecordingGh gh = new(_ => new CommandResult(0, "[]", string.Empty));
		JobFolders folders = new(_folder.Path);
		folders.For(Issue).WriteJob(Job.Start(Issue, "Pin the CI image"));
		WorkshopConfig config = new(
			1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"),
			[], [],
			new ReviewRouting(
				new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
			new BrowserSettings(5100, 10, ["blue", "rose"]));
		Func<JobCli> build = () =>
		{
			ICommandRunner github = CleanCli.Gh(gh, null, ["octo/app"]);
			Pipeline pipeline = new(
				folders, config, new GhIssueTracker(github), new GhPullRequests(github), new FixedTime(FixedTime.Noon));
			return new JobCli(pipeline, _output, _error);
		};
		string[] args = command == "stop" ? ["stop", "42", "--note", "Wait for the release"] : [command];

		// Act
		JobCli sut = build.Should().NotThrow("a repository that isn't trusted stops no command by itself").Subject;
		Func<Task<int>> run = () => sut.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		int exitCode = (await run.Should().NotThrowAsync()).Subject;
		gh.Calls.Should().BeEmpty();
		switch (command)
		{
			case "stop":
				exitCode.Should().Be(0, _error.ToString());
				_output.ToString().Should().Be("STOPPED 42 at Intake" + Environment.NewLine);
				_error.ToString().Should().BeEmpty();
				folders.For(Issue).ReadJob().Value!.IsStopped.Should().BeTrue();
				break;
			case "list":
				exitCode.Should().Be(0, _error.ToString());
				_output.ToString().Should().Be("42\tIntake\t0\tWorkshop\tPin the CI image" + Environment.NewLine);
				break;
			default:
				exitCode.Should().Be(1);
				_error.ToString().Should().Be("GitHub.Failed: " + NoRepository + Environment.NewLine);
				_output.ToString().Should().BeEmpty();
				break;
		}
	}

	// git deletes a branch before it removes the branch's section from the config, so a locked config leaves the section
	// behind with an error, and git still exits 0.
	[Theory]
	[InlineData(null)]
	[InlineData(
		"  error: could not lock config file .git/config: File exists\nwarning: update of config-file failed\n\n")]
	public async Task RunAsync_BranchDeletedWithAnErrorFromGit_ReportsTheErrorUnderTheDeletedLine(string? scripted)
	{
		// Arrange
		const string First = "feature/60-first";
		const string Second = "feature/61-second";
		string firstTip = await MergedBranch(First, 60, worktree: "60");
		string secondTip = await MergedBranch(Second, 61);
		if (scripted is null)
		{
			await Git("config", $"branch.{First}.remote", "origin");
			await Git("config", $"branch.{Second}.remote", "origin");
			await LockTheConfigAsync();
		}

		List<CommandResult> deletes = [];
		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Always = new Dictionary<string, string>(StringComparer.Ordinal) { ["LC_ALL"] = "C" },
			Answer = args => scripted is not null && IsLocalDelete(args) ? new CommandResult(0, string.Empty, scripted) : null,
			After = (args, result) =>
			{
				if (IsLocalDelete(args))
				{
					deletes.Add(result);
				}

				return result;
			},
		};

		// Act
		int exitCode = await CleanWith(git);

		// Assert
		exitCode.Should().Be(0);
		deletes.Should().HaveCount(2).And.OnlyContain(
			delete => delete.ExitCode == 0 && delete.Error.Contains("config", StringComparison.Ordinal));
		string[] errors = scripted is null
			? [.. deletes.Select(delete => delete.Error.Trim())]
			: [.. Enumerable.Repeat(
				"error: could not lock config file .git/config: File exists\nwarning: update of config-file failed", 2)];
		string output = _output.ToString().ReplaceLineEndings("\n");
		output[output.IndexOf("DELETED local", StringComparison.Ordinal)..].Should().StartWith(
			$"DELETED local {First} (was {firstTip})\nWARNING local {First}: {errors[0]}\n"
			+ $"DELETED local {Second} (was {secondTip})\nWARNING local {Second}: {errors[1]}\n"
			+ $"DELETED origin {First} (was {firstTip})\n");
		Regex.Count(output, " local ").Should().Be(4, "each branch has its two lines and no other");
		(await OriginBranches()).Should().Equal("main");
		if (scripted is null)
		{
			(await Branches()).Should().Equal("main");
			(await Git("config", $"branch.{First}.remote")).Should().Be("origin\n");
			(await Git("config", $"branch.{Second}.remote")).Should().Be("origin\n");
		}
	}

	[Fact]
	public async Task RunAsync_BranchDeleteTheLockBlocked_IsKeptWithGitsError()
	{
		// Arrange
		const string First = "feature/62-first";
		const string Second = "feature/63-second";
		await MergedBranch(First, 62);
		string secondTip = await MergedBranch(Second, 63);
		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Answer = args => IsLocalDelete(args) && args[^1] == First
				? new CommandResult(1, string.Empty, "error: could not lock config file .git/config: File exists\n")
				: null,
		};

		// Act
		int exitCode = await CleanWith(git);

		// Assert
		exitCode.Should().Be(0);
		string output = _output.ToString().ReplaceLineEndings("\n");
		output.Should().StartWith(
			$"KEPT local {First}: error: could not lock config file .git/config: File exists\n"
			+ $"DELETED local {Second} (was {secondTip})\n");
		Regex.Count(output, " local ").Should().Be(2, "each branch has its one line and no other");
		(await Branches()).Should().Equal(First, "main");
	}

	[Theory]
	[InlineData("no lock")]
	[InlineData("a blank error")]
	[InlineData("a dry run with the lock")]
	public async Task RunAsync_NothingToWarnAbout_PrintsNoWarning(string row)
	{
		// Arrange
		const string Branch = "feature/64-quiet";
		bool dryRun = row == "a dry run with the lock";
		string tip = await MergedBranch(Branch, 64);
		await Git("config", $"branch.{Branch}.remote", "origin");
		if (dryRun)
		{
			await LockTheConfigAsync();
		}

		WorktreeGitTests.RecordingGit git = new(_git)
		{
			Answer = args =>
				row == "a blank error" && IsLocalDelete(args) ? new CommandResult(0, string.Empty, " \n") : null,
		};

		// Act
		int exitCode = await CleanWith(git, dryRun ? ["--dry-run"] : []);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().ReplaceLineEndings("\n").Split('\n')
			.Where(line => line.Contains(" local ", StringComparison.Ordinal)).Should()
			.Equal($"{(dryRun ? "WOULD DELETE" : "DELETED")} local {Branch} (was {tip})");
		git.Calls.Count(call => call.Line.Contains("|branch|-D|", StringComparison.Ordinal)).Should().Be(dryRun ? 0 : 1);
		(await Branches()).Contains(Branch).Should().Be(row != "no lock", "only real git deletes it");
	}

	// Whether a call deletes a local branch, whatever options stand before the command.
	private static bool IsLocalDelete(IReadOnlyList<string> args)
	{
		return args.Count > 2 && args[^3] == "branch" && args[^2] == "-D";
	}

	// The clone's git config, locked as a sandboxed command's placeholder locks it: by an empty file.
	private Task LockTheConfigAsync()
	{
		return File.WriteAllBytesAsync(
			Path.Combine(_clone, ".git", "config.lock"), [], TestContext.Current.CancellationToken);
	}

	// A pushed branch whose pull request merged everything on it.
	private async Task<string> MergedBranch(string name, int number, string? worktree = null)
	{
		string head = await Branch(name, worktree);
		Pull(name, new BranchPull(number, Open: false, Merged: true, head));
		return head;
	}

	// A gh that records each call, its arguments joined with "|" and the variables it was given, and answers it.
	private sealed class RecordingGh(Func<IReadOnlyList<string>, CommandResult> answer) : ICommandRunner
	{
		public List<(string Line, IReadOnlyDictionary<string, string>? Variables)> Calls { get; } = [];

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), null));
			return Task.FromResult(answer(args));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), environment));
			return Task.FromResult(answer(args));
		}
	}

	// The two reads every run starts with, of the checkout's branches and of its worktrees: each runs once, in the
	// checkout, with the options and the variables of every other read there. Real git answers a plain one the same,
	// so only the command shows it.
	private void ReadsTheCheckoutProtected(WorktreeGitTests.RecordingGit git)
	{
		string[] reads =
		[
			"for-each-ref|--format=%(refname:lstrip=2) %(objectname)|refs/heads", "worktree|list|--porcelain",
		];
		foreach (string read in reads)
		{
			(string Line, string? Variables) call = git.Calls
				.Where(made => made.Line.EndsWith("|" + read, StringComparison.Ordinal)).Should().ContainSingle(read).Subject;
			call.Line.Should().Be($"-C|{_clone}|{WorktreeGitTests.Options}{read}");
			call.Variables.Should().Be(WorktreeGitTests.Variables, read);
		}
	}

	// A run for the trusted repository, with clean.cs's own repository made in the test's scratch folder.
	private Task<int> CleanWith(ICommandRunner git, params string[] args)
	{
		return new CleanCli(
				_clone, git, _pulls, _output, _error, GitBranchPushTests.Repository, [GitBranchPushTests.Repository],
				_scratch.Path)
			.RunAsync(args, TestContext.Current.CancellationToken);
	}

	// A run for another repository, trusted list or scratch folder.
	private Task<int> CleanWith(ICommandRunner git, string? repository, string[] trusted, string scratchFolder)
	{
		return new CleanCli(_clone, git, _pulls, _output, _error, repository, trusted, scratchFolder)
			.RunAsync([], TestContext.Current.CancellationToken);
	}

	// Another clone of the trusted repository, as the machine a pull request's head was pushed from.
	private async Task<string> OtherCloneAsync()
	{
		string other = Path.Combine(_folder.Path, "other-clone");
		await GitIn(_folder.Path, "clone", _origin, other);
		await GitIn(other, "config", "user.email", "tests@example.invalid");
		await GitIn(other, "config", "user.name", "Tests");
		await GitIn(other, "config", "commit.gpgsign", "false");
		return other;
	}

	// Runs something when clean.cs asks GitHub for a branch's pull requests, which is after the trusted repository's
	// branches are listed and before it reads or removes anything in the checkout.
	private void WhenAskedFor(string branch, Func<Task> run)
	{
		_pulls.ListForBranchAsync(branch, Arg.Any<CancellationToken>())
			.Returns(async _ =>
			{
				await run();
				return Outcome<IReadOnlyList<BranchPull>>.Ok(_branchPulls[branch]);
			});
	}

	// A branch one commit ahead of main, which adds work.txt, checked out in .worktrees/<worktree> and pushed or not.
	private async Task<string> BranchWithAFile(string name, string worktree, bool push = true)
	{
		await Git("switch", "-c", name, "main");
		await File.WriteAllTextAsync(Path.Combine(_clone, "work.txt"), "work\n", TestContext.Current.CancellationToken);
		await Git("add", "work.txt");
		string head = await Commit(name);
		if (push)
		{
			await Git("push", "origin", name);
		}

		await Git("switch", "main");
		await Git("worktree", "add", Path.Combine(".worktrees", worktree), name);
		return head;
	}

	// Commits an attribute on a branch, in its worktree's .gitattributes, and pushes it: a status refuses an attribute
	// no commit holds, and the branch's new head is the one its pull request merged.
	private async Task<string> CommitAttribute(string branch, string worktree, string line)
	{
		await WorktreeGitTests.Planted.AttributeAsync(_git, worktree, line, committed: true);
		await Git("push", "origin", branch);
		return (await GitIn(worktree, "rev-parse", "HEAD")).Trim();
	}

	private Task<int> Clean(params string[] args)
	{
		return CleanWith(_git, args);
	}

	// A pushed branch one commit ahead of main, optionally checked out in .worktrees/<worktree>.
	private async Task<string> Branch(string name, string? worktree = null)
	{
		await Git("switch", "-c", name, "main");
		string head = await Commit(name);
		await Git("push", "origin", name);
		await Git("switch", "main");
		if (worktree is not null)
		{
			await Git("worktree", "add", Path.Combine(".worktrees", worktree), name);
		}

		return head;
	}

	// Renames a folder with the shell, which can spell a name that isn't UTF-8, and answers whether it did. The
	// folder's path is $0 in both names.
	private static async Task<bool> RenamedAsync(string folder, string from, string to)
	{
		CommandResult moved = await new ProcessCommandRunner("sh").RunAsync(
			["-c", $"mv {from} {to}", folder], CancellationToken.None);
		return moved.ExitCode == 0;
	}

	private async Task<string> Commit(string message)
	{
		await Git("commit", "--allow-empty", "-m", message);
		return (await Git("rev-parse", "HEAD")).Trim();
	}

	private async Task<string[]> Branches()
	{
		return Lines(await Git("for-each-ref", "--format=%(refname:lstrip=2)", "refs/heads"));
	}

	private async Task<string[]> OriginBranches()
	{
		return Lines(await GitIn(_origin, "for-each-ref", "--format=%(refname:lstrip=2)", "refs/heads"));
	}

	private static string[] Lines(string text)
	{
		return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private Task<string> Git(params string[] args)
	{
		return GitIn(_clone, args);
	}

	private async Task<string> GitIn(string folder, params string[] args)
	{
		CommandResult result = await _git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}
	private void Pull(string branch, BranchPull pull)
	{
		if (!_branchPulls.TryGetValue(branch, out List<BranchPull>? pulls))
		{
			_branchPulls[branch] = pulls = [];
		}

		pulls.Add(pull);
	}
}
