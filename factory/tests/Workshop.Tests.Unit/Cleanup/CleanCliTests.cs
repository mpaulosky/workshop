// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CleanCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Cleanup;
using Workshop.Issues;
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Cleanup;

// Real git in a throwaway repository, because this command deletes things; only GitHub is substituted.
public sealed class CleanCliTests : IAsyncLifetime, IDisposable
{
	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly ProcessCommandRunner _git = new("git");
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly Dictionary<string, List<BranchPull>> _branchPulls = [];
	private string _origin = string.Empty;
	private string _clone = string.Empty;

	public async ValueTask InitializeAsync()
	{
		_pulls.ListForBranchAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<IReadOnlyList<BranchPull>>.Ok(
				_branchPulls.TryGetValue(call.Arg<string>(), out List<BranchPull>? found) ? found : []));
		_origin = Path.Combine(_folder.Path, "origin.git");
		_clone = Path.Combine(_folder.Path, "clone");
		await GitIn(_folder.Path, "init", "--bare", "--initial-branch=main", _origin);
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
		return ValueTask.CompletedTask;
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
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

		// Act
		await Clean("--dry-run");

		// Assert
		(await Branches()).Should().Equal("feature/7-dry", "main");
		(await OriginBranches()).Should().Equal("feature/7-dry", "main");
		_output.ToString().Should().Contain("WOULD DELETE local feature/7-dry").And.Contain("WOULD DELETE origin feature/7-dry");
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
		string head = await BranchWithAFile("feature/7-hidden", "7");
		Pull("feature/7-hidden", new BranchPull(20, Open: false, Merged: true, head));
		await GitIn(
			worktree, "config", "filter.planted.clean", planted.Program("planted", "cat > /dev/null\nprintf 'work\\n'"));
		await WorktreeGitTests.Planted.AttributeAsync(_git, worktree, "work.txt filter=planted");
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
		string head = await BranchWithAFile("feature/8-done", "8");
		Pull("feature/8-done", new BranchPull(21, Open: false, Merged: true, head));
		string marker = program switch { "fsmonitor" or "hook" => program, _ => "planted" };

		// Planted once the fetch from origin is over, since what that runs isn't this test's.
		WhenAskedFor("feature/8-done", async () =>
		{
			string[] touched = ["work.txt"];
			switch (program)
			{
				case "fsmonitor":
					await planted.FsmonitorAsync(_git, worktree);
					touched = [];
					break;
				case "clean filter":
					await planted.FilterAsync(_git, worktree, "work.txt");
					break;
				case "hook":
					await planted.HookAsync(_git, worktree);
					WorktreeGitTests.Planted.Touch(Path.Combine(worktree, "work.txt"));
					break;
				default:
					await Git("config", "extensions.worktreeConfig", "true");
					await planted.FilterAsync(_git, worktree, "work.txt", worktreeConfig: true);
					break;
			}

			await planted.ControlAsync(_git, worktree, [marker], touched);
		});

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
		string head = await BranchWithAFile("feature/8-done", "8");
		Pull("feature/8-done", new BranchPull(21, Open: false, Merged: true, head));

		// Planted once the fetch from origin is over, since what that runs isn't this test's.
		WhenAskedFor("feature/8-done", async () =>
		{
			await planted.FilterAsync(_git, worktree, "work.txt", filter: string.Empty, marker: "empty");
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

		// Once the fetch from origin is over, since what that runs isn't this test's.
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

	private Task<int> CleanWith(ICommandRunner git, params string[] args)
	{
		return new CleanCli(_clone, git, _pulls, _output, _error).RunAsync(args, TestContext.Current.CancellationToken);
	}

	// Runs something when clean.cs asks GitHub for a branch's pull requests, which is after its fetch from origin and
	// before it reads or removes anything.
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

	private Task<int> Clean(params string[] args)
	{
		return new CleanCli(_clone, _git, _pulls, _output, _error).RunAsync(args, TestContext.Current.CancellationToken);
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
