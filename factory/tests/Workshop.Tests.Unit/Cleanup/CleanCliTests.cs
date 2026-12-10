// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CleanCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Cleanup;
using Workshop.Issues;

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
