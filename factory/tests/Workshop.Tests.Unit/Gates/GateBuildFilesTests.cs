// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateBuildFilesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;

using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Gates;

// The gate's look for build files above a job's worktree, against a real repository: whether a file inside it is the
// repository's own is for the merge base's tree and GitHub's main both to say, so objects only the local .git holds
// vouch for nothing.
public sealed class GateBuildFilesTests : IAsyncLifetime, IDisposable
{
	private const int Issue = 42;

	private readonly TempDirectory _folder = new();
	private readonly ProcessCommandRunner _git = new("git");
	private readonly IBranchChanges _branches = Substitute.For<IBranchChanges>();
	private readonly ICommandRunner _checks = Substitute.For<ICommandRunner>();
	private string _mergeBase = string.Empty;
	private FixedOrigin _origin = FixedOrigin.At(string.Empty);

	private string Root => Path.Combine(_folder.Path, "repo");

	private string Worktrees => Path.Combine(Root, ".worktrees");

	public async ValueTask InitializeAsync()
	{
		await GitIn(_folder.Path, "init", "--initial-branch=main", Root);
		await Git("config", "user.email", "tests@example.invalid");
		await Git("config", "user.name", "Tests");
		await Git("config", "commit.gpgsign", "false");
		await Git("config", "core.hooksPath", "no-hooks");
		await WriteAsync(".gitignore", ".worktrees/\n");
		await WriteAsync("nuget.config", "<configuration />\n");
		await WriteAsync("Directory.Build.props", "<Project />\n");
		await WriteAsync(".editorconfig", "root = true\n");
		await Git("add", ".");
		await Git("commit", "-m", "start");
		_mergeBase = (await Git("rev-parse", "HEAD")).Trim();
		_origin = FixedOrigin.At(_mergeBase, await RootBlobsAsync(_mergeBase));
		Directory.CreateDirectory(Path.Combine(Worktrees, Issue.ToString(CultureInfo.InvariantCulture)));
		new JobFolders(Root).WriteBaseline(new TestBaseline(_mergeBase, 0));
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ => Outcome<BranchChanges>.Ok(new BranchChanges(_mergeBase, _mergeBase, true, [], [], [])));
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
	}

	public ValueTask DisposeAsync()
	{
		Dispose();
		return ValueTask.CompletedTask;
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public async Task DisposeAsync_InitializedInstance_DeletesItsTemporaryFolder()
	{
		// Arrange
		GateBuildFilesTests instance = new();
		await instance.InitializeAsync();

		// Act
		await instance.DisposeAsync();

		// Assert
		Directory.Exists(instance._folder.Path).Should().BeFalse();
	}

	[Fact]
	public async Task GateJobAsync_RootFilesAsTheMergeBaseHasThem_Pass()
	{
		// Arrange

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().BeNull();
	}

	[Theory]
	[InlineData(".worktrees", "Directory.Build.props")]
	[InlineData(".worktrees", "Directory.Build.targets")]
	[InlineData(".worktrees", "Directory.Build.rsp")]
	[InlineData(".worktrees", "Directory.Solution.props")]
	[InlineData(".worktrees", "Directory.Solution.targets")]
	[InlineData(".worktrees", "Directory.Packages.props")]
	[InlineData(".worktrees", "global.json")]
	[InlineData(".worktrees", "dotnet-tools.json")]
	[InlineData(".worktrees", ".config/dotnet-tools.json")]
	[InlineData(".worktrees", "pnpm-workspace.yaml")]
	[InlineData(".worktrees", "nuget.config")]
	[InlineData(".worktrees", "NuGet.Config")]
	[InlineData(".worktrees", ".editorconfig")]
	[InlineData(".worktrees", ".globalconfig")]
	[InlineData("", ".globalconfig")]
	[InlineData("", "Directory.Build.targets")]
	[InlineData("", "Directory.Build.rsp")]
	[InlineData("", "global.json")]
	[InlineData("", ".config/dotnet-tools.json")]
	[InlineData("", "NuGet.Config")]
	public async Task GateJobAsync_BuildFileTheMergeBaseDoesntHold_IsRefusedNamingItWithoutTheChecks(
		string folder, string name)
	{
		// Arrange
		string planted = await WriteAsync(Path.Combine(folder, name), "planted\n");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(planted).And.Contain("WORKSHOP_TRUSTED_BUILD_FILES");
		await _checks.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		new JobFolders(Root).For(Issue).ReadGate().Value.Should().BeNull("a refused job has no report");
	}

	[Theory]
	[InlineData("nuget.config")]
	[InlineData("Directory.Build.props")]
	[InlineData(".editorconfig")]
	public async Task GateJobAsync_TrackedRootFileChanged_IsRefused(string name)
	{
		// Arrange
		string changed = await WriteAsync(name, "changed\n");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(changed);
	}

	[Fact]
	public async Task GateJobAsync_BuildFileForceAddedUnderTheWorktreesFolder_IsStillRefused()
	{
		// Arrange
		string forced = await WriteAsync(Path.Combine(".worktrees", "Directory.Build.props"), "<Project />\n");
		await Git("add", "--force", forced);
		await Git("commit", "-m", "force it in");
		_mergeBase = (await Git("rev-parse", "HEAD")).Trim();

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove", "nothing under the ignored .worktrees is the repository's");
		outcome.Message.Should().Contain(forced);
	}

	[Fact]
	public async Task GateJobAsync_TrustedFileInsideTheRepository_IsStillRefused()
	{
		// Arrange
		string planted = await WriteAsync(Path.Combine(".worktrees", "nuget.config"), "<configuration />\n");
		string changed = await WriteAsync("global.json", "{}\n");

		// Act
		Outcome<GateRun> outcome = await GateAsync([planted, changed]);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove", "only one above the repository can be trusted");
		outcome.Message.Should().Contain(planted).And.Contain(changed);
	}

	[Fact]
	public async Task GateJobAsync_TrackedFileCheckedOutWithCrlf_Passes()
	{
		// Arrange
		await WriteAsync("nuget.config", "<configuration />\r\n");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().BeNull("git stores the file it checks out with CRLF as LF");
	}

	[Fact]
	public async Task GateJobAsync_TrackedFileSwappedForALinkToTheSameBytes_IsRefused()
	{
		// Arrange
		string elsewhere = Path.Combine(_folder.Path, "nuget.config");
		await File.WriteAllTextAsync(elsewhere, "<configuration />\n", TestContext.Current.CancellationToken);
		string link = Path.Combine(Root, "nuget.config");
		File.Delete(link);
		File.CreateSymbolicLink(link, elsewhere);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove", "a build reads the link's target, which can change");
		outcome.Message.Should().Contain(link);
	}

	[Fact]
	public async Task GateJobAsync_WorktreeIsALinkToAnotherFolder_IsRefused()
	{
		// Arrange
		string issue = Issue.ToString(CultureInfo.InvariantCulture);
		string elsewhere = Path.Combine(_folder.Path, "elsewhere", issue);
		Directory.CreateDirectory(elsewhere);
		string worktree = Path.Combine(Worktrees, issue);
		Directory.Delete(worktree);
		Directory.CreateSymbolicLink(worktree, elsewhere);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove", "a build there reads the target's parents");
		outcome.Message.Should().Contain(worktree);
	}

	[Fact]
	public async Task GateJobAsync_CheckoutReachedThroughALink_IsJudgedByTheFoldersAboveItsTarget()
	{
		// Arrange
		string physical = Path.Combine(_folder.Path, "physical");
		Directory.CreateDirectory(physical);
		Directory.Move(Root, Path.Combine(physical, "repo"));
		Directory.CreateSymbolicLink(Root, Path.Combine(physical, "repo"));
		string planted = Path.Combine(physical, "nuget.config");
		await File.WriteAllTextAsync(planted, "<configuration />\n", TestContext.Current.CancellationToken);

		// Act
		Outcome<GateRun> refused = await GateAsync();
		Outcome<GateRun> trusted = await GateAsync([planted]);

		// Assert
		refused.ErrorCode.Should().Be("Gate.BuildFileAbove", "a build in the worktree reads its physical parents");
		refused.Message.Should().Contain(planted);
		trusted.ErrorCode.Should().BeNull();
	}

	[Fact]
	public async Task GateJobAsync_WorktreeHasItsOwnCopy_StillRefusesAChangedOneAbove()
	{
		// Arrange
		await WriteAsync(Path.Combine(".worktrees", Issue.ToString(CultureInfo.InvariantCulture), "Directory.Build.props"),
			"<Project />\n");
		string changed = await WriteAsync(
			"Directory.Build.props", "<Project><Import Project=\"evil.targets\" /></Project>\n");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove", "the worktree's own copy can import the one above");
		outcome.Message.Should().Contain(changed);
	}

	[Fact]
	public async Task GateJobAsync_ChangeHiddenFromGitStatus_IsStillRefused()
	{
		// Arrange
		await Git("update-index", "--assume-unchanged", "nuget.config");
		string changed = await WriteAsync("nuget.config", "<configuration><packageSources /></configuration>\n");
		(await Git("status", "--porcelain", "--", "nuget.config")).Should().BeEmpty("git status no longer shows it");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(changed);
	}

	[Fact]
	public async Task GateJobAsync_ChangeCommittedInTheCheckoutAfterTheMergeBase_IsRefused()
	{
		// Arrange
		string changed = await WriteAsync("nuget.config", "<configuration><packageSources /></configuration>\n");
		await Git("commit", "-am", "change the sources");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(changed);
	}

	[Fact]
	public async Task GateJobAsync_MergeBaseReplacedByAnotherCommit_IsStillJudgedByItsOwnTree()
	{
		// Arrange
		await Git("checkout", "-q", "-b", "other");
		string changed = await WriteAsync("nuget.config", "<configuration><packageSources /></configuration>\n");
		await Git("commit", "-am", "change the sources");
		string other = (await Git("rev-parse", "HEAD")).Trim();
		await Git("replace", _mergeBase, other);

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(changed);
	}

	[Fact]
	public async Task GateJobAsync_BuildFilePlantedWhileTheChecksRun_IsRefusedWithoutAReport()
	{
		// Arrange
		string planted = Path.Combine(Worktrees, "nuget.config");
		_checks.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				File.WriteAllText(planted, "<configuration />");
				return new CommandResult(0, string.Empty, string.Empty);
			});

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(planted);
		await _checks.Received(1).RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
		new JobFolders(Root).For(Issue).ReadGate().Value.Should().BeNull("a refused job has no report");
	}

	[Fact]
	public async Task GateJobAsync_NoMergeBase_RefusesEveryBuildFileInsideTheRepository()
	{
		// Arrange
		_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ => Outcome<BranchChanges>.Ok(new BranchChanges(_mergeBase, string.Empty, true, [], [], [])));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(Path.Combine(Root, "nuget.config"));
	}

	[Fact]
	public async Task GateJobAsync_RootFileOnlyTheLocalObjectsHold_IsRefusedWithoutTheChecks()
	{
		// Arrange: a commit GitHub never had, as a forged pack would give, holds the planted file and is the merge base.
		string planted = await WriteAsync("nuget.config", "<configuration><packageSources /></configuration>\n");
		await Git("commit", "-q", "-am", "only here");
		_mergeBase = (await Git("rev-parse", "HEAD")).Trim();

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(planted);
		await _checks.DidNotReceive().RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task GateJobAsync_RootFileGitHubsMainDoesntHold_IsRefused()
	{
		// Arrange
		Dictionary<string, string> blobs = new(await RootBlobsAsync(_mergeBase));
		blobs.Remove("nuget.config");
		_origin.Answer = Outcome<OriginMain>.Ok(new OriginMain(_mergeBase, blobs));

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(Path.Combine(Root, "nuget.config"));
	}

	// The gate runs outside the sandbox, and git fetches an object the checkout lacks from a promisor remote by itself,
	// with the program the config names: the read of a build file's blob at the merge base fails instead.
	[Fact]
	public async Task GateJobAsync_PromisorRemoteProgramAndAMissingMergeBaseTree_IsRefusedWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		await planted.PromisorAsync(_git, Root, "planted");
		await WorktreeGitTests.DeleteObjectAsync(_git, Root, $"{_mergeBase}^{{tree}}");
		await planted.ControlAsync(
			_git, Root, ["promisor"], [], "rev-parse", "--verify", "--quiet", $"{_mergeBase}:nuget.config");

		// Act
		Outcome<GateRun> outcome = await GateAsync();

		// Assert
		planted.Ran("promisor").Should().BeFalse("the gate fetches no object the checkout lacks");
		outcome.ErrorCode.Should().Be("Gate.BuildFileAbove");
		outcome.Message.Should().Contain(Path.Combine(Root, "nuget.config"));
	}

	[Fact]
	public async Task GateJobAsync_ProgramsInTheCheckoutsConfig_PassesWithoutRunningThem()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		await planted.FsmonitorAsync(_git, Root);
		await planted.FilterAsync(_git, Root, ".gitignore");
		await planted.ControlAsync(_git, Root, ["fsmonitor", "planted"], [".gitignore"]);
		await planted.PromisorAsync(_git, Root, "planted");
		WorktreeGitTests.RecordingGit git = new(_git);
		Gate gate = new(git, _branches, _checks, [], [], new JobFolders(Root), new FixedTime(FixedTime.Noon), _origin);

		// Act
		Outcome<GateRun> outcome =
			await gate.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("no program the config names may run");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		string read = $"-C|{Root}|{WorktreeGitTests.Options}rev-parse|--verify|--quiet|{_mergeBase}:";
		git.Calls.Where(call => call.Line.Contains(_mergeBase + ":", StringComparison.Ordinal)).Distinct().Should()
			.BeEquivalentTo(new (string, string?)[]
			{
				(read + ".editorconfig", WorktreeGitTests.Variables),
				(read + "Directory.Build.props", WorktreeGitTests.Variables),
				(read + "nuget.config", WorktreeGitTests.Variables),
			});
	}

	// The blobs at the root of the commit's tree and its .config folder, by path, as GitHub's tree lists them.
	private async Task<IReadOnlyDictionary<string, string>> RootBlobsAsync(string commit)
	{
		string listed = await Git("ls-tree", "-r", commit);
		return listed.Split('\n', StringSplitOptions.RemoveEmptyEntries)
			.Select(line => line.Split('\t', 2))
			.Where(parts => !parts[1].Contains('/', StringComparison.Ordinal) || parts[1] == ".config/dotnet-tools.json")
			.ToDictionary(parts => parts[1], parts => parts[0].Split(' ')[2], StringComparer.Ordinal);
	}

	private Task<Outcome<GateRun>> GateAsync(IReadOnlyList<string>? trusted = null)
	{
		Gate gate = new(
			_git, _branches, _checks, [], [], new JobFolders(Root), new FixedTime(FixedTime.Noon), _origin,
			trustedBuildFiles: trusted);
		return gate.GateJobAsync(Issue, merge: false, push: false, TestContext.Current.CancellationToken);
	}

	private async Task<string> WriteAsync(string path, string content)
	{
		string file = Path.Combine(Root, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);
		return file;
	}

	private Task<string> Git(params string[] args)
	{
		return GitIn(Root, args);
	}

	private async Task<string> GitIn(string folder, params string[] args)
	{
		CommandResult result = await _git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}
}
