// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubOriginCheckTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Issues;
using Workshop.Tests.Unit.Setup;

namespace Workshop.Tests.Unit.Gates;

// The check of the local origin/main against GitHub's main: a real repository for the local side, and gh scripted.
public sealed class GitHubOriginCheckTests : IAsyncLifetime, IDisposable
{
	private const string Repo = "owner/app";
	private const string CommitQuery = ".commit.sha + \" \" + .commit.commit.tree.sha";
	private const string TreeQuery = ".tree[] | .type + \" \" + .sha + \" \" + .path";
	private const string Tree = "1111111111111111111111111111111111111111";
	private const string ConfigTree = "2222222222222222222222222222222222222222";
	private const string NuGetBlob = "3333333333333333333333333333333333333333";
	private const string ToolsBlob = "4444444444444444444444444444444444444444";
	private const string FactoryTree = "7777777777777777777777777777777777777777";
	private const string ChecksBlob = "8888888888888888888888888888888888888888";
	private const string ConfigBlob = "9999999999999999999999999999999999999999";
	private const string RootConfigBlob = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

	private readonly TempDirectory _folder = new();
	private readonly ProcessCommandRunner _git = new("git");
	private readonly ScriptedCommands _gh = new();
	private string _main = string.Empty;

	private string Root => Path.Combine(_folder.Path, "repo");

	public async ValueTask InitializeAsync()
	{
		await Git("-C", _folder.Path, "init", "--initial-branch=main", Root);
		await Git("-C", Root, "config", "user.email", "tests@example.invalid");
		await Git("-C", Root, "config", "user.name", "Tests");
		await Git("-C", Root, "config", "commit.gpgsign", "false");
		await File.WriteAllTextAsync(
			Path.Combine(Root, "nuget.config"), "<configuration />\n", TestContext.Current.CancellationToken);
		await Git("-C", Root, "add", ".");
		await Git("-C", Root, "commit", "-q", "-m", "start");
		_main = (await Git("-C", Root, "rev-parse", "HEAD")).Trim();
		await Git("-C", Root, "update-ref", "refs/remotes/origin/main", _main);
		GitHubMain(_main);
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
		GitHubOriginCheckTests instance = new();
		await instance.InitializeAsync();

		// Act
		await instance.DisposeAsync();

		// Assert
		Directory.Exists(instance._folder.Path).Should().BeFalse();
	}

	[Fact]
	public async Task ReadAsync_LocalOriginMainIsGitHubs_GivesItsCommitAndRootBlobs()
	{
		// Arrange

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Commit.Should().Be(_main);
		outcome.Value.RootBlobs.Should().BeEquivalentTo(new Dictionary<string, string>
		{
			["nuget.config"] = NuGetBlob,
			["a b.md"] = "5555555555555555555555555555555555555555",
			["config.json"] = RootConfigBlob,
			[".config/dotnet-tools.json"] = ToolsBlob,
			["factory/checks.sh"] = ChecksBlob,
			["factory/config.json"] = ConfigBlob,
		});
		_gh.Calls.Should().OnlyContain(call => call.StartsWith($"api repos/{Repo}/", StringComparison.Ordinal));
	}

	// The checkout's own tree for that commit is another one here, so a tree read with git would show.
	[Fact]
	public async Task ReadAsync_LocalOriginMainIsGitHubs_GivesTheTreeGitHubNames()
	{
		// Arrange
		string local = (await Git("-C", Root, "rev-parse", "origin/main^{tree}")).Trim();

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Tree.Should().Be("1111111111111111111111111111111111111111").And.NotBe(local);
	}

	[Fact]
	public async Task ReadAsync_LocalOriginMainMoved_FailsWithOriginMismatchNamingBoth()
	{
		// Arrange
		await File.WriteAllTextAsync(
			Path.Combine(Root, "nuget.config"), "<configuration><packageSources /></configuration>\n",
			TestContext.Current.CancellationToken);
		await Git("-C", Root, "commit", "-q", "-am", "elsewhere");
		string moved = (await Git("-C", Root, "rev-parse", "HEAD")).Trim();
		await Git("-C", Root, "update-ref", "refs/remotes/origin/main", moved);

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginMismatch");
		outcome.Message.Should().Contain(moved).And.Contain(_main).And.Contain("git fetch origin main");
	}

	[Fact]
	public async Task ReadAsync_NoLocalOriginMain_FailsWithOriginMismatch()
	{
		// Arrange
		await Git("-C", Root, "update-ref", "-d", "refs/remotes/origin/main");

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginMismatch");
		outcome.Message.Should().Contain(_main);
	}

	[Fact]
	public async Task ReadAsync_GitHubUnreachable_FailsWithOriginUnverifiedSayingSo()
	{
		// Arrange
		_gh.Fail($"api repos/{Repo}/branches/main --jq {CommitQuery}", "error connecting to api.github.com");

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Contain("couldn't reach GitHub").And.Contain("error connecting to api.github.com");
	}

	[Fact]
	public async Task ReadAsync_TreeUnreadable_FailsWithOriginUnverified()
	{
		// Arrange
		_gh.Fail($"api repos/{Repo}/git/trees/{Tree} --jq {TreeQuery}", "HTTP 502");

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Contain("HTTP 502");
	}

	[Theory]
	[InlineData("")]
	[InlineData("not an id\n")]
	[InlineData("abc def\n")]
	public async Task ReadAsync_GitHubsAnswerUnexpected_FailsWithOriginUnverified(string answer)
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/branches/main --jq {CommitQuery}", answer);

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	public async Task ReadAsync_NoRepositoryNamed_FailsWithOriginUnverifiedWithoutAskingGitHub(string? repository)
	{
		// Arrange
		GitHubOriginCheck check = new(_git, _gh, repository, [Repo]);

		// Act
		Outcome<OriginMain> outcome = await check.ReadAsync(Root, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Contain("factory/config.json").And.Contain("\"repository\"");
		_gh.Calls.Should().BeEmpty();
	}

	[Theory]
	[InlineData("")]
	[InlineData("owner/other")]
	public async Task ReadAsync_RepositoryNotTrusted_FailsWithOriginUnverifiedWithoutAskingGitHub(string trusted)
	{
		// Arrange
		GitHubOriginCheck check = new(_git, _gh, Repo, TrustedRepositories.Parse(trusted));

		// Act
		Outcome<OriginMain> outcome = await check.ReadAsync(Root, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Contain(Repo).And.Contain("WORKSHOP_TRUSTED_REPOSITORIES");
		_gh.Calls.Should().BeEmpty();
	}

	// dotnet run takes a file-based app's environment variables from a launch profile beside it, which sandboxed commands
	// can write, so one there could set WORKSHOP_TRUSTED_REPOSITORIES or WORKSHOP_TRUSTED_BUILD_FILES for the gate.
	[Theory]
	[InlineData("factory/bin/gate.run.json")]
	[InlineData("factory/bin/doctor.run.json")]
	[InlineData("factory/bin/Properties/launchSettings.json")]
	public async Task ReadAsync_LaunchProfileInBin_FailsWithOriginUnverifiedNamingItWithoutAskingGitHub(string profile)
	{
		// Arrange
		string path = Path.Combine(Root, profile);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, "{}", TestContext.Current.CancellationToken);
		GitHubOriginCheck check = new(_git, _gh, Repo, [Repo]);

		// Act
		Outcome<OriginMain> outcome = await check.ReadAsync(Root, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Contain(profile).And.Contain("--no-launch-profile");
		_gh.Calls.Should().BeEmpty();
	}

	// Sandboxed commands can write factory/bin, so a file's name there can hold a line break or a terminal escape.
	[Theory]
	[InlineData(new[] { "a\nb.run.json" }, "factory/bin/a b.run.json")]
	[InlineData(new[] { "a\u001b[31mb.run.json" }, "factory/bin/a [31mb.run.json")]
	[InlineData(new[] { "a\u2028\u202eb.run.json" }, "factory/bin/a  b.run.json")]
	[InlineData(
		new[] { "a\nb.run.json", "c\u001b[31md.run.json" }, "factory/bin/a b.run.json, factory/bin/c [31md.run.json")]
	public async Task ReadAsync_LaunchProfileNameWithHiddenCharacters_ShowsThemAsSpaces(string[] files, string shown)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(files);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name with a line break or an escape.");
		string bin = Path.Combine(Root, "factory", "bin");
		Directory.CreateDirectory(bin);
		foreach (string file in files)
		{
			await File.WriteAllTextAsync(Path.Combine(bin, file), "{}", TestContext.Current.CancellationToken);
		}

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Be(
			$"{shown} can set the gate's environment, WORKSHOP_TRUSTED_REPOSITORIES and WORKSHOP_TRUSTED_BUILD_FILES "
			+ "included, and sandboxed commands can write it, so no job is judged. Delete it, run the gate with dotnet run "
			+ "--no-launch-profile, and gate again.");
		_gh.Calls.Should().BeEmpty();
	}

	// The answer is split at \n, so a path with a line break ends its entry there and its rest reads as one of its own.
	[Theory]
	[InlineData("blob not-an-id a\rb.md\n", "blob not-an-id a b.md")]
	[InlineData("blob not-an-id a\u001b[31mb.md\n", "blob not-an-id a [31mb.md")]
	[InlineData("blob not-an-id a\u2028\u202eb.md\n", "blob not-an-id a  b.md")]
	[InlineData("blob\u001b[31mPASS\n", "blob [31mPASS")]
	[InlineData("blob 3333333333333333333333333333333333333333 a\n\u001b[31mPASS\n", " [31mPASS")]
	public async Task ReadAsync_UnreadableTreeEntryWithHiddenCharacters_ShowsThemAsSpaces(string answer, string shown)
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/git/trees/{Tree} --jq {TreeQuery}", answer);

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		outcome.Message.Should().Be(
			"GitHub's tree 1111111111111111111111111111111111111111 of owner/app has an entry the gate can't read: "
			+ shown);
	}

	[Fact]
	public async Task ReadAsync_OtherJsonInBin_AsksGitHub()
	{
		// Arrange
		string path = Path.Combine(Root, "factory", "bin", "notes.json");
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, "{}", TestContext.Current.CancellationToken);
		GitHubOriginCheck check = new(_git, _gh, Repo, [Repo]);

		// Act
		Outcome<OriginMain> outcome = await check.ReadAsync(Root, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
	}

	[Fact]
	public async Task ReadAsync_RepositoryTrustedInAnotherCase_AsksGitHub()
	{
		// Arrange
		GitHubOriginCheck check = new(_git, _gh, Repo, ["OWNER/App"]);

		// Act
		Outcome<OriginMain> outcome = await check.ReadAsync(Root, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
	}

	// The gate runs outside the sandbox, and git fetches a commit the checkout lacks from a promisor remote by itself,
	// with the program the config names: the check of origin/main fails instead, as for one that's missing.
	[Fact]
	public async Task ReadAsync_PromisorRemoteProgramAndAMissingOriginMain_FailsWithOriginMismatchWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		await planted.PromisorAsync(_git, Root, "planted");
		await WorktreeGitTests.DeleteObjectAsync(_git, Root, "origin/main");
		await planted.ControlAsync(
			_git, Root, ["promisor"], [], "rev-parse", "--verify", "--quiet", "origin/main^{commit}");

		// Act
		Outcome<OriginMain> outcome = await ReadAsync();

		// Assert
		planted.Ran("promisor").Should().BeFalse("the check fetches no commit the checkout lacks");
		outcome.ErrorCode.Should().Be("Gate.OriginMismatch");
		outcome.Message.Should().Contain("origin/main is missing").And.Contain(_main);
	}

	[Fact]
	public async Task ReadAsync_ProgramsInTheCheckoutsConfig_GivesTheCommitWithoutRunningThem()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		await planted.FsmonitorAsync(_git, Root);
		await planted.FilterAsync(_git, Root, "nuget.config");
		await planted.ControlAsync(_git, Root, ["fsmonitor", "planted"], ["nuget.config"]);
		await planted.PromisorAsync(_git, Root, "planted");
		WorktreeGitTests.RecordingGit git = new(_git);
		GitHubOriginCheck check = new(git, _gh, Repo, [Repo]);

		// Act
		Outcome<OriginMain> outcome = await check.ReadAsync(Root, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("no program the config names may run");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value!.Commit.Should().Be(_main);
		git.Calls.Should().Equal((
			$"-C|{Root}|{WorktreeGitTests.Options}rev-parse|--verify|--quiet|origin/main^{{commit}}",
			WorktreeGitTests.Variables));
	}

	private Task<Outcome<OriginMain>> ReadAsync()
	{
		return new GitHubOriginCheck(_git, _gh, Repo, [Repo]).ReadAsync(Root, TestContext.Current.CancellationToken);
	}

	// GitHub's main is this commit, with a nuget.config and a .config folder holding a tool manifest at its root. A
	// config.json stands at the root and in .config too, beside the one in factory, each with an id of its own.
	private void GitHubMain(string commit)
	{
		_gh.Answer($"api repos/{Repo}/branches/main --jq {CommitQuery}", $"{commit} {Tree}\n");
		_gh.Answer(
			$"api repos/{Repo}/git/trees/{Tree} --jq {TreeQuery}",
			$"blob {NuGetBlob} nuget.config\ntree {ConfigTree} .config\n"
				+ $"blob 5555555555555555555555555555555555555555 a b.md\ntree {FactoryTree} factory\n"
				+ $"blob {RootConfigBlob} config.json\n");
		_gh.Answer(
			$"api repos/{Repo}/git/trees/{FactoryTree} --jq {TreeQuery}",
			$"blob {ChecksBlob} checks.sh\nblob {ConfigBlob} config.json\n");
		_gh.Answer(
			$"api repos/{Repo}/git/trees/{ConfigTree} --jq {TreeQuery}",
			$"blob {ToolsBlob} dotnet-tools.json\nblob 6666666666666666666666666666666666666666 other.json\n"
				+ "blob bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb config.json\n");
	}

	private async Task<string> Git(params string[] args)
	{
		CommandResult result = await _git.RunAsync(args, TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}
}
