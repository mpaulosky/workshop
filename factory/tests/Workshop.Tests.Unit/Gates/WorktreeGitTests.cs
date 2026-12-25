// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorktreeGitTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

// The status WorktreeGit reads, against real git where a planted program could run and against a scripted one where a
// command has to fail. The fixtures the other classes' tests of planted programs share are nested here too.
public sealed class WorktreeGitTests : IDisposable
{
	// What every git read of a worktree carries after -C <folder>, as one recorded line's part.
	internal const string Options =
		"--no-replace-objects|--no-lazy-fetch|--no-optional-locks|-c|core.commitGraph=false|"
		+ "-c|advice.graftFileDeprecated=false|-c|core.fsmonitor=false|--shallow-file||";

	// The variables every such read runs with, as RecordingGit writes them.
	internal const string Variables = "GIT_GRAFT_FILE=/dev/null|GIT_NO_LAZY_FETCH=1";

	// The two lookups a status makes before it asks git status, and the status itself.
	internal const string FilterNames = @"^filter\.";
	internal const string FiltersLookup = "config|-z|--name-only|--get-regexp|" + FilterNames;
	internal const string SubmodulesLookup = "ls-files|--stage|-z";

	// The lookups of the hooks the config names by itself and of the includes, plain and conditional, by their
	// patterns.
	internal const string HookNames = @"^hook\.";
	internal const string IncludeNames = @"^include(if)?\.";

	// What the add answers a checkout whose own config holds a conditional include.
	internal static string ConditionalInclude(string checkout)
	{
		return $"{checkout}'s git config holds a conditional include, which can name a program only the new worktree's "
			+ "git would run, so nothing was added. Remove the include, then try again.\n";
	}

	// What the add answers a checkout whose own config.worktree holds a plain include, and no conditional one.
	internal static string IncludeInConfigWorktree(string checkout)
	{
		return $"{checkout}'s config.worktree holds an include, which can name a program only the new worktree's "
			+ "git would run, so nothing was added. Remove the include, then try again.\n";
	}
	internal const string Status = "status|--porcelain|--ignore-submodules=dirty";

	// The locale git runs in where a test says so: in a UTF-8 one, a pattern's "." matches no byte that isn't UTF-8.
	private static readonly Dictionary<string, string> Utf8Locale =
		new(StringComparer.Ordinal) { ["LC_ALL"] = "C.UTF-8" };

	private readonly TempDirectory _folder = new();
	private readonly TempDirectory _outside = new();
	private readonly Planted _planted;

	public WorktreeGitTests()
	{
		_planted = new Planted(_outside.Path);
	}

	public void Dispose()
	{
		_folder.Dispose();
		_outside.Dispose();
	}

	[Theory]
	[InlineData("two filters")]
	[InlineData("a name with an equals sign")]
	[InlineData("required")]
	[InlineData("the worktree's own config")]
	public async Task StatusAsync_FiltersInTheConfig_RunsNoneAndReportsATouchedFileAsUnchanged(string filters)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt", "two.txt");
		string worktree = root;
		string[] names = ["planted"];
		switch (filters)
		{
			case "two filters":
				names = ["one", "two"];
				await _planted.FilterAsync(git, root, "one.txt", filter: "one");
				await _planted.FilterAsync(git, root, "two.txt", filter: "two");
				break;
			case "a name with an equals sign":
				names = ["a=b.C"];
				await _planted.FilterAsync(git, root, "one.txt", filter: "a=b.C");
				break;
			case "required":
				await _planted.FilterAsync(git, root, "one.txt");
				await GitAsync(git, root, "config", "filter.planted.required", "true");
				break;
			default:
				worktree = Path.Combine(_folder.Path, "linked");
				await GitAsync(git, root, "worktree", "add", worktree, "-b", "feature/7-x");
				await GitAsync(git, root, "config", "extensions.worktreeConfig", "true");
				await _planted.FilterAsync(git, worktree, "one.txt", worktreeConfig: true);
				break;
		}

		// A plain status runs each filter, so a status that leaves no marker ran none.
		await GitAsync(git, worktree, "--no-optional-locks", "status");
		names.Where(_planted.Ran).Should().Equal(names);
		foreach (string name in names)
		{
			_planted.Forget(name);
		}

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().BeEmpty();
		names.Where(_planted.Ran).Should().BeEmpty("a status runs no filter the config names");
	}

	[Theory]
	[InlineData("config", "fatal: bad config line 3 in file .git/config\n")]
	[InlineData("ls-files", "fatal: index file corrupt\n")]
	public async Task StatusAsync_ALookupFails_FailsWithGitsErrorAndAsksForNoStatus(string lookup, string error)
	{
		// Arrange
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains(lookup) ? new CommandResult(128, string.Empty, error)
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: new CommandResult(0, string.Empty, string.Empty),
		};

		// Act
		CommandResult status = await WorktreeGit
			.StatusAsync(git, "/repo/.worktrees/42", TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(128, string.Empty, error));
		git.Calls.Should().NotBeEmpty().And.NotContain(call => call.Line.Contains("|status|", StringComparison.Ordinal));
	}

	[Fact]
	public async Task StatusAsync_FilterThatMakesAChangedFileLookCommitted_ReportsTheFile()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		// The filter is the person's own, in their config and not the repository's: it's turned off all the same.
		string persons = Path.Combine(_outside.Path, "gitconfig");
		PersonsGit git = new(new ProcessCommandRunner("git"), persons);
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		await GitAsync(
			git, root, "config", "--file", persons, "filter.planted.clean",
			_planted.Program("planted", "cat > /dev/null\nprintf 'one.txt\\n'"));
		await Planted.AttributeAsync(git, root, "one.txt filter=planted");
		await File.WriteAllTextAsync(Path.Combine(root, "one.txt"), "changed\n", TestContext.Current.CancellationToken);

		// The filter prints the committed content, so a plain status runs it and reports nothing.
		(await GitAsync(git, root, "--no-optional-locks", "status", "--porcelain")).Should().BeEmpty();
		_planted.Ran("planted").Should().BeTrue();
		_planted.Forget("planted");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be(" M one.txt\n");
		_planted.Ran("planted").Should().BeFalse("a status runs no filter, whoever's config names it");
	}

	[Theory]
	[InlineData("config", "fatal: bad config line 1 in file config\n")]
	[InlineData("ls-files", "fatal: index file smaller than expected\n")]
	[InlineData("status", "fatal: bad object HEAD\n")]
	public async Task StatusAsync_ACommandInASubmoduleFails_FailsWithGitsError(string command, string error)
	{
		// Arrange
		string root = Path.Combine(_folder.Path, "repo");
		string submodule = Path.Combine(root, "lib");
		Directory.CreateDirectory(Path.Combine(submodule, ".git"));
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args[1] == submodule && args.Contains(command) ? new CommandResult(128, string.Empty, error)
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args[1] == root && args.Contains("ls-files")
					? new CommandResult(0, "160000 3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6 0\tlib\0", string.Empty)
				: new CommandResult(0, string.Empty, string.Empty),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(128);
		status.Error.Should().Be(error);
	}

	[Fact]
	public async Task StatusAsync_FilterWithAnEmptyName_ReportsATouchedFileAsUnchangedWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		await _planted.FilterAsync(git, root, "one.txt", filter: string.Empty, marker: "empty");
		await _planted.ControlAsync(git, root, ["empty"], [], "--no-optional-locks", "status");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().BeEmpty();
		_planted.Ran("empty").Should().BeFalse("a status runs no filter, one with an empty name included");
	}

	[Fact]
	public async Task StatusAsync_FilterWithANameThatIsNotUtf8_FailsWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		await _planted.FilterNotUtf8Async(real, root, "one.txt");
		await _planted.ControlAsync(real, root, ["planted"], [], "--no-optional-locks", "status");
		RecordingGit git = new(real) { Always = Utf8Locale };

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, $"{root}'s git config names a filter whose name isn't UTF-8, so it can't be turned off.\n"));
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => call.Line.Contains(Options + "status", StringComparison.Ordinal));
		_planted.Ran("planted").Should().BeFalse("no status ran, so no filter did");
	}

	[Fact]
	public async Task RemoveUnchangedAsync_FilterWithANameThatIsNotUtf8_RemovesNothingAndDoesNotRunIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		await _planted.FilterNotUtf8Async(real, worktree, "one.txt");
		await _planted.ControlAsync(real, worktree, ["planted"], [], "--no-optional-locks", "status");
		RecordingGit git = new(real) { Always = Utf8Locale };

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

		// Assert
		removed.ExitCode.Should().Be(128);
		removed.Error.Should()
			.Be($"{worktree}'s git config names a filter whose name isn't UTF-8, so it can't be turned off.\n");
		Directory.Exists(worktree).Should().BeTrue();
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
		_planted.Ran("planted").Should().BeFalse("nothing was removed, so git checked nothing");
	}

	[Fact]
	public async Task StatusAsync_SubmoduleWithAPathThatIsNotUtf8_Fails()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The index entry is made by a shell.");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string head = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		await IndexEntryNotUtf8Async(root, "160000", head);
		RecordingGit git = new(real);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, $"{root} has a submodule whose path isn't UTF-8, so its changes can't be read.\n"));
		git.Calls.Should().NotBeEmpty().And.NotContain(call => call.Line.Contains("|status|", StringComparison.Ordinal));
	}

	[Fact]
	public async Task StatusAsync_FileWithAPathThatIsNotUtf8_AnswersAsGitDoes()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The index entry is made by a shell.");
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string blob = (await GitAsync(git, root, "rev-parse", "HEAD:one.txt")).Trim();
		await IndexEntryNotUtf8Async(root, "100644", blob);
		string plain = await GitAsync(git, root, "--no-optional-locks", "status", "--porcelain");
		plain.Should().NotBeEmpty("the index lists a file the worktree lacks");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be(plain);
	}

	[Theory]
	[InlineData("an empty folder")]
	[InlineData("a folder that makes no repository")]
	[InlineData("a file that names no folder")]
	public async Task StatusAsync_SubmodulesGitIsNoRepository_Fails(string own)
	{
		// Arrange
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string head = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
		string lib = Path.Combine(root, "lib");
		Directory.CreateDirectory(lib);
		await File.WriteAllTextAsync(Path.Combine(lib, "edit.txt"), "edit\n", TestContext.Current.CancellationToken);
		string place = Path.Combine(lib, ".git");
		switch (own)
		{
			case "an empty folder":
				Directory.CreateDirectory(place);
				break;
			case "a folder that makes no repository":
				Directory.CreateDirectory(place);
				await File.WriteAllTextAsync(
					Path.Combine(place, "HEAD"), "ref: refs/heads/main\n", TestContext.Current.CancellationToken);
				break;
			default:
				await File.WriteAllTextAsync(place, "gitdir: nowhere\n", TestContext.Current.CancellationToken);
				break;
		}

		RecordingGit git = new(real);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, $"{lib} is no repository of its own, so its changes can't be read.\n"));
		git.Calls.Should().NotBeEmpty().And.NotContain(call => call.Line.Contains("|status|", StringComparison.Ordinal));
	}

	[Fact]
	public async Task RemoveUnchangedAsync_FilterLookupFails_FailsWithGitsErrorAndRemovesNothing()
	{
		// Arrange
		const string Error = "fatal: bad config line 3 in file .git/config\n";
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		RecordingGit git = new(real)
		{
			Answer = args => args[1] == worktree && args.Contains("config")
				? new CommandResult(128, string.Empty, Error)
				: null,
		};

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

		// Assert
		removed.Should().Be(new CommandResult(128, string.Empty, Error));
		Directory.Exists(worktree).Should().BeTrue();
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
	}

	// The baseline adds its worktree outside the sandbox, in a checkout whose git config a job's commands can write: a
	// checkout runs each file's smudge or process filter. The smudge filter here would write other bytes than the
	// stored ones, and the process filter never answers. A conditional include can name a program that only the new
	// worktree's git dir brings in, which no lookup in the checkout lists, and so can a plain relative one in the
	// checkout's own config.worktree, which git copies into that git dir, where the path leads to another file: such a
	// checkout gets no worktree at all. A plain include in .git/config, which the checkout and the new worktree both
	// read, and any include of the person's own, doesn't stop the add.
	[Theory]
	[InlineData("smudge alone")]
	[InlineData("smudge, required")]
	[InlineData("process")]
	[InlineData("a name with an equals sign")]
	[InlineData("smudge in a file a plain include in .git/config leads to")]
	[InlineData("smudge in the person's own config")]
	[InlineData("a smudge filter only a conditional include names")]
	[InlineData("a hook only a conditional include names")]
	[InlineData("a smudge filter only an include in config.worktree names")]
	[InlineData("a hook only an include in config.worktree names")]
	public async Task AddAsync_FilterOrHookInTheConfig_NeverRunsIt(string filter)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(filter);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		string persons = Path.Combine(_outside.Path, "person.gitconfig");
		await File.WriteAllTextAsync(persons, string.Empty, TestContext.Current.CancellationToken);
		PersonsGit real = new(new ProcessCommandRunner("git"), persons);
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string commit = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		string name = filter == "a name with an equals sign" ? "a=b" : "planted";
		string smudge = _planted.Program("planted", "cat > /dev/null\nprintf 'SMUDGED\\n'");
		string program = smudge;
		bool included = filter.EndsWith("only a conditional include names", StringComparison.Ordinal);
		bool copied = filter.EndsWith("only an include in config.worktree names", StringComparison.Ordinal);
		bool hook = filter.StartsWith("a hook", StringComparison.Ordinal);

		// git copies the checkout's config.worktree into the new worktree's git dir, .git/worktrees/<id>, where the
		// relative path ../x.inc leads here. From the checkout's own .git it leads to a file that isn't there.
		string elsewhere = copied
			? Path.Combine(Directory.CreateDirectory(Path.Combine(root, ".git", "worktrees")).FullName, "x.inc")
			: Path.Combine(_outside.Path, "included.gitconfig");
		switch (filter)
		{
			case "process":
				await GitAsync(real, root, "config", $"filter.{name}.process", _planted.Program("planted", "exit 1"));
				break;
			case "smudge in a file a plain include in .git/config leads to":
				// The checkout reads that file too, so its lookups list the filter and turn it off.
				await GitAsync(real, root, "config", "--file", elsewhere, $"filter.{name}.smudge", smudge);
				await GitAsync(real, root, "config", "include.path", elsewhere);
				break;
			case "smudge in the person's own config":
				// The person's own includes, conditional or plain, which a job's commands can't write, don't stop the add.
				await File.WriteAllTextAsync(elsewhere, string.Empty, TestContext.Current.CancellationToken);
				await GitAsync(real, root, "config", "--file", persons, $"filter.{name}.smudge", smudge);
				await GitAsync(real, root, "config", "--file", persons, "includeIf.gitdir:**/worktrees/**.path", elsewhere);
				await GitAsync(real, root, "config", "--file", persons, "include.path", elsewhere);
				break;
			case "a smudge filter only a conditional include names":
			case "a smudge filter only an include in config.worktree names":
				await GitAsync(real, root, "config", "--file", elsewhere, $"filter.{name}.smudge", smudge);
				break;
			case "a hook only a conditional include names":
			case "a hook only an include in config.worktree names":
				// git runs this event in the new worktree's git dir, where the condition holds; post-checkout it runs in
				// the checkout's own, where it doesn't.
				program = _planted.Program("planted", "exit 0");
				await GitAsync(real, root, "config", "--file", elsewhere, "hook.planted.command", program);
				await GitAsync(real, root, "config", "--file", elsewhere, "hook.planted.event", "reference-transaction");
				break;
			default:
				await GitAsync(real, root, "config", $"filter.{name}.smudge", smudge);
				break;
		}

		if (filter == "smudge, required")
		{
			await GitAsync(real, root, "config", $"filter.{name}.required", "true");
		}

		if (included || copied)
		{
			if (included)
			{
				await GitAsync(real, root, "config", "includeIf.gitdir:**/worktrees/**.path", elsewhere);
			}
			else
			{
				await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
				await GitAsync(real, root, "config", "--worktree", "include.path", "../x.inc");
			}

			// The machine's own git config may name filters and hooks of its own, which the lookup lists too, and it
			// exits 1 only when there are none at all. So only the planted one is asked for: no setting of its name,
			// and none of any name whose value is its program.
			CommandResult listed = await real.RunAsync(
				["-C", root, "config", "--get-regexp", hook ? HookNames : FilterNames],
				TestContext.Current.CancellationToken);
			listed.Error.Should().BeEmpty();
			listed.ExitCode.Should().BeOneOf([0, 1], "the lookup lists other settings or none, and never fails");
			listed.Output.Should().NotContain(
				$"{(hook ? "hook" : "filter")}.{name}.", "no lookup in the checkout lists the planted name");
			listed.Output.Should().NotContain(program, "no lookup in the checkout lists the program");
		}

		if (!hook)
		{
			await Planted.AttributeAsync(real, root, $"one.txt filter={name}");
		}

		// A plain add runs the program, and a smudge filter decides the file's bytes.
		string plain = Path.Combine(_folder.Path, "plain");
		await _planted.ControlAsync(real, root, ["planted"], [], "worktree", "add", "--detach", plain, commit);
		if (filter != "process" && !hook)
		{
			(await File.ReadAllTextAsync(Path.Combine(plain, "one.txt"), TestContext.Current.CancellationToken))
				.Should().Be("SMUDGED\n");
		}

		string worktree = Path.Combine(_folder.Path, "added");
		RecordingGit git = new(real);

		// Act
		CommandResult added = await WorktreeGit.AddAsync(
			git, root, worktree, commit, TestContext.Current.CancellationToken);

		// Assert
		_planted.Ran("planted").Should().BeFalse("the add runs no filter and no hook the config names");
		if (included || copied)
		{
			added.Should().Be(new CommandResult(
				128, string.Empty, included ? ConditionalInclude(root) : IncludeInConfigWorktree(root)));
			Directory.Exists(worktree).Should().BeFalse();
			git.Of("add").Should().BeEmpty();
			return;
		}

		added.ExitCode.Should().Be(0, added.Error);
		(await File.ReadAllTextAsync(Path.Combine(worktree, "one.txt"), TestContext.Current.CancellationToken))
			.Should().Be("one.txt\n", "the file is checked out as it's stored");
		(await GitAsync(real, worktree, "rev-parse", "HEAD")).Trim().Should().Be(commit);

		// This git skips a filter's smudge once its process is set to nothing, so only the add's variables show that
		// smudge is set to nothing too, which a git that asked smudge first would need.
		Dictionary<string, string> set = git.Of("add").Should().ContainSingle().Which.Variables!.Split('|')
			.Select(variable => variable.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
		string key = set.Should().ContainSingle(variable => variable.Value == $"filter.{name}.smudge").Which.Key;
		set[key.Replace("_KEY_", "_VALUE_", StringComparison.Ordinal)].Should().BeEmpty();
	}

	[Theory]
	[InlineData("the lookup fails")]
	[InlineData("a name that isn't UTF-8")]
	[InlineData("the includes can't be listed")]
	public async Task AddAsync_FiltersCantBeTurnedOff_FailsAndAddsNothing(string why)
	{
		// Arrange
		const string Error = "fatal: bad config line 3 in file .git/config\n";
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string commit = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		string worktree = Path.Combine(_folder.Path, "added");
		bool lookupFails = why != "a name that isn't UTF-8";
		string failing = why == "the lookup fails" ? FilterNames : IncludeNames;
		if (!lookupFails)
		{
			await _planted.FilterNotUtf8Async(real, root, "one.txt");
		}

		// Only that one lookup fails: the others answer as real git does.
		RecordingGit git = new(real)
		{
			Always = Utf8Locale,
			Answer = args => lookupFails && args.Contains("config") && args.Contains(failing)
				? new CommandResult(128, string.Empty, Error)
				: null,
		};

		// Act
		CommandResult added = await WorktreeGit.AddAsync(
			git, root, worktree, commit, TestContext.Current.CancellationToken);

		// Assert
		added.Should().Be(new CommandResult(
			128, string.Empty,
			lookupFails
				? Error
				: $"{root}'s git config names a filter whose name isn't UTF-8, so it can't be turned off.\n"));
		Directory.Exists(worktree).Should().BeFalse();
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => call.Line.Contains("|worktree|add|", StringComparison.Ordinal));
		_planted.Ran("planted").Should().BeFalse("nothing was added, so git checked nothing out");
	}

	// Whatever the condition says and whether or not it holds in the checkout, it can hold in the new worktree's git
	// dir, and what it brings in there no lookup in the checkout lists.
	[Theory]
	[InlineData("gitdir")]
	[InlineData("gitdir/i")]
	[InlineData("onbranch")]
	[InlineData("in a file the config includes")]
	[InlineData("in the checkout's own config.worktree")]
	public async Task AddAsync_ConditionalIncludeInTheCheckoutsConfig_IsRefusedAndAddsNothing(string include)
	{
		// Arrange
		string persons = Path.Combine(_outside.Path, "person.gitconfig");
		await File.WriteAllTextAsync(persons, string.Empty, TestContext.Current.CancellationToken);
		PersonsGit real = new(new ProcessCommandRunner("git"), persons);
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string commit = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		string elsewhere = Path.Combine(_outside.Path, "included.gitconfig");
		await File.WriteAllTextAsync(elsewhere, string.Empty, TestContext.Current.CancellationToken);
		switch (include)
		{
			case "gitdir":
				await GitAsync(real, root, "config", "includeIf.gitdir:**/worktrees/**.path", elsewhere);
				break;
			case "gitdir/i":
				await GitAsync(real, root, "config", "includeIf.gitdir/i:**/WORKTREES/**.path", elsewhere);
				break;
			case "onbranch":
				await GitAsync(real, root, "config", "includeIf.onbranch:never.path", elsewhere);
				break;
			case "in a file the config includes":
				string nested = Path.Combine(_outside.Path, "nested.gitconfig");
				await GitAsync(real, root, "config", "--file", nested, "includeIf.gitdir:**/worktrees/**.path", elsewhere);
				await GitAsync(real, root, "config", "include.path", nested);
				break;
			default:
				await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
				await GitAsync(real, root, "config", "--worktree", "includeIf.onbranch:never.path", elsewhere);
				break;
		}

		string worktree = Path.Combine(_folder.Path, "added");
		RecordingGit git = new(real);

		// Act
		CommandResult added = await WorktreeGit.AddAsync(
			git, root, worktree, commit, TestContext.Current.CancellationToken);

		// Assert
		added.Should().Be(new CommandResult(128, string.Empty, ConditionalInclude(root)));
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => call.Line.Contains("|worktree|add|", StringComparison.Ordinal));
		Directory.Exists(worktree).Should().BeFalse();
	}

	// git copies the checkout's config.worktree into the new worktree's git dir, where a relative path leads to another
	// file than in the checkout, and one that is missing or empty today can name a program by then. So any plain
	// include there refuses the add, whether or not its file is there.
	[Theory]
	[InlineData("a relative path that leads to no file")]
	[InlineData("the full path of an empty file outside")]
	[InlineData("a relative path, beside a conditional include in .git/config")]
	public async Task AddAsync_IncludeInTheCheckoutsConfigWorktree_IsRefusedAndAddsNothing(string include)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(include);
		string persons = Path.Combine(_outside.Path, "person.gitconfig");
		await File.WriteAllTextAsync(persons, string.Empty, TestContext.Current.CancellationToken);
		PersonsGit real = new(new ProcessCommandRunner("git"), persons);
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string commit = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		string elsewhere = Path.Combine(_outside.Path, "included.gitconfig");
		await File.WriteAllTextAsync(elsewhere, string.Empty, TestContext.Current.CancellationToken);
		bool relative = include.StartsWith("a relative path", StringComparison.Ordinal);
		bool conditional = include.EndsWith("a conditional include in .git/config", StringComparison.Ordinal);
		await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
		await GitAsync(real, root, "config", "--worktree", "include.path", relative ? "../x.inc" : elsewhere);
		if (conditional)
		{
			await GitAsync(real, root, "config", "includeIf.onbranch:never.path", elsewhere);
		}

		File.Exists(Path.Combine(root, "x.inc")).Should().BeFalse("the relative path leads to no file from the checkout");
		string worktree = Path.Combine(_folder.Path, "added");
		RecordingGit git = new(real);

		// Act
		CommandResult added = await WorktreeGit.AddAsync(
			git, root, worktree, commit, TestContext.Current.CancellationToken);

		// Assert
		added.Should().Be(new CommandResult(
			128, string.Empty, conditional ? ConditionalInclude(root) : IncludeInConfigWorktree(root)));
		git.Calls.Should().NotBeEmpty()
			.And.NotContain(call => call.Line.Contains("|worktree|add|", StringComparison.Ordinal));
		Directory.Exists(worktree).Should().BeFalse();
	}

	// git runs neither hook for a removal today, so only the variables of the remove show that both are off: the one
	// only the worktree's own config.worktree names and the one only the checkout's does.
	[Fact]
	public async Task RemoveUnchangedAsync_HooksNamedInTheWorktreeAndTheCheckout_TurnsBothOff()
	{
		// Arrange
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
		foreach ((string folder, string hook) in new[] { (worktree, "inworktree"), (root, "incheckout") })
		{
			await GitAsync(real, folder, "config", "--worktree", $"hook.{hook}.command", "true");
			await GitAsync(real, folder, "config", "--worktree", $"hook.{hook}.event", "post-rewrite");
		}

		RecordingGit git = new(real);

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

		// Assert
		removed.ExitCode.Should().Be(0, removed.Error);
		Directory.Exists(worktree).Should().BeFalse();
		Dictionary<string, string> settings = SettingsOf(git.Of("remove").Should().ContainSingle().Which.Variables);
		settings.Should().Contain("hook.inworktree.enabled", "false").And.Contain("hook.incheckout.enabled", "false");
	}

	// The guard on a command that changes something: a lookup of the hooks that fails isn't a config with no hooks,
	// and a hook whose name can't be handed back to git can't be turned off.
	[Theory]
	[InlineData("add", "the lookup fails")]
	[InlineData("add", "a name that isn't UTF-8")]
	[InlineData("branch -D", "the lookup fails")]
	[InlineData("branch -D", "a name that isn't UTF-8")]
	[InlineData("remove", "the lookup in the checkout fails")]
	[InlineData("remove", "the lookup in the worktree fails")]
	[InlineData("remove", "a name that isn't UTF-8 only in the checkout's own config.worktree")]
	[InlineData("remove", "a name that isn't UTF-8 only in the worktree's config.worktree")]
	public async Task AddChangeOrRemove_HooksCantBeTurnedOff_FailsAndNeverRunsTheCommand(string command, string why)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(why);
		CommandResult failed = new(3, "hook.listed.command\0", "fatal: bad config line 3 in file .git/config\n");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string commit = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		string linked = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", linked, "-b", "feature/7-x");
		await GitAsync(real, root, "branch", "feature/8-y");
		string added = Path.Combine(_folder.Path, "added");
		bool lookupFails = why.EndsWith("fails", StringComparison.Ordinal);
		// The folder whose lookup can't turn the hooks off, which a refusal for a name names.
		string asked = command == "remove" && why.Contains("worktree", StringComparison.Ordinal)
			&& !why.Contains("checkout", StringComparison.Ordinal) ? linked : root;
		if (!lookupFails)
		{
			bool own = command == "remove";
			if (own)
			{
				await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
			}

			await Planted.HookNotUtf8Async(real, asked, own ? "config.worktree" : "config");
		}

		// Only that one lookup fails: the others answer as real git does.
		RecordingGit git = new(real)
		{
			Always = Utf8Locale,
			Answer = args => lookupFails && args[1] == asked && args.Contains("config") && args.Contains(HookNames)
				? failed
				: null,
		};

		// Act
		CommandResult answer = command switch
		{
			"add" => await WorktreeGit.AddAsync(git, root, added, commit, TestContext.Current.CancellationToken),
			"branch -D" => await WorktreeGit.ChangeAsync(
				git, root, ["branch", "-D", "feature/8-y"], TestContext.Current.CancellationToken),
			_ => await WorktreeGit.RemoveUnchangedAsync(git, root, linked, TestContext.Current.CancellationToken),
		};

		// Assert
		answer.Should().Be(lookupFails
			? failed
			: new CommandResult(
				128, string.Empty,
				$"{asked}'s git config names a hook whose name isn't UTF-8, so it can't be turned off.\n"));
		git.Calls.Should().NotBeEmpty().And.NotContain(call =>
			call.Line.Contains("|worktree|add|", StringComparison.Ordinal)
			|| call.Line.Contains("|branch|-D|", StringComparison.Ordinal)
			|| call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
		Directory.Exists(added).Should().BeFalse();
		Directory.Exists(linked).Should().BeTrue();
		(await GitAsync(real, root, "for-each-ref", "--format=%(refname)", "refs/heads")).Split('\n')
			.Should().Contain("refs/heads/feature/7-x").And.Contain("refs/heads/feature/8-y");
	}

	// The settings a command's variables carry through GIT_CONFIG_COUNT and its keys and values, by name. Each has a
	// place below the count, since git reads no setting at or after it.
	internal static Dictionary<string, string> SettingsOf(string? variables)
	{
		variables.Should().NotBeNull("the command runs with variables");
		Dictionary<string, string> set = variables!.Split('|')
			.Select(variable => variable.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
		Dictionary<string, string> settings = new(StringComparer.Ordinal);
		foreach ((string name, string key) in set.Where(variable =>
			variable.Key.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)))
		{
			string place = name["GIT_CONFIG_KEY_".Length..];
			int.Parse(place, CultureInfo.InvariantCulture).Should().BeLessThan(
				int.Parse(set["GIT_CONFIG_COUNT"], CultureInfo.InvariantCulture), $"git reads {key} only below the count");
			settings[key] = set["GIT_CONFIG_VALUE_" + place];
		}

		return settings;
	}

	// Adds an index entry whose path is "li", the byte 0xFF and "b", which is no UTF-8. .NET can't pass that byte as an
	// argument, so a shell's printf makes the entry and git reads it from its input.
	internal static async Task IndexEntryNotUtf8Async(string folder, string mode, string id)
	{
		const string Script =
			"printf '%s %s 0\\tli\\377b\\0' \"$1\" \"$2\" | git -C \"$0\" update-index -z --index-info";
		CommandResult made = await new ProcessCommandRunner("sh")
			.RunAsync(["-c", Script, folder, mode, id], TestContext.Current.CancellationToken);
		made.ExitCode.Should().Be(0, made.Error);
	}

	// A new real repository at the path, on main, that commits without a person's settings and holds these files, each
	// with its own name as its one line.
	internal static async Task<string> NewRepositoryAsync(ICommandRunner git, string root, params string[] files)
	{
		Directory.CreateDirectory(root);
		await GitAsync(git, root, "init", "--initial-branch=main");
		await GitAsync(git, root, "config", "user.email", "tests@example.invalid");
		await GitAsync(git, root, "config", "user.name", "Tests");
		await GitAsync(git, root, "config", "commit.gpgsign", "false");
		foreach (string file in files)
		{
			await CommitFileAsync(git, root, file, file + "\n");
		}

		return root;
	}

	// Commits one file in a real repository or worktree, and answers the commit's id.
	internal static async Task<string> CommitFileAsync(ICommandRunner git, string folder, string file, string content)
	{
		string path = Path.Combine(folder, file);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
		await GitAsync(git, folder, "add", file);
		await GitAsync(git, folder, "commit", "-m", file);
		return (await GitAsync(git, folder, "rev-parse", "HEAD")).Trim();
	}

	// Runs a git command that has to succeed, in a folder, and answers its output.
	internal static async Task<string> GitAsync(ICommandRunner git, string folder, params string[] args)
	{
		CommandResult result = await git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}

	// Deletes one loose object from the repository a folder is in, so a read that needs it either fails or fetches it.
	internal static async Task DeleteObjectAsync(ICommandRunner git, string folder, string revision)
	{
		string id = (await GitAsync(git, folder, "rev-parse", revision)).Trim();
		string common = (await GitAsync(git, folder, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim();
		string file = Path.Combine(common, "objects", id[..2], id[2..]);
		File.Exists(file).Should().BeTrue($"{revision} is a loose object");
		File.Delete(file);
	}

	// A git that keeps every call it gets, with its variables, and passes it on to real git unless a test answers it.
	// A line is the arguments joined by "|", and the variables are "name=value" joined the same way, by name, or null
	// for a call run with none.
	internal sealed class RecordingGit(ICommandRunner git) : IInputCommandRunner
	{
		public List<(string Line, string? Variables)> Calls { get; } = [];

		// Answers a call in real git's place, when it gives a result.
		public Func<IReadOnlyList<string>, CommandResult?> Answer { get; init; } = _ => null;

		// Runs just before a call is passed on, as a process a job's commands left running could.
		public Func<IReadOnlyList<string>, Task> Before { get; init; } = _ => Task.CompletedTask;

		// Variables real git gets on every call that takes any, beside the call's own, which are the ones recorded.
		public IReadOnlyDictionary<string, string> Always { get; init; } =
			new Dictionary<string, string>(StringComparer.Ordinal);

		public async Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), null));
			await Before(args);
			return Answer(args) ?? (Always.Count == 0
				? await git.RunAsync(args, cancellationToken)
				: await git.RunAsync(args, Always, cancellationToken));
		}

		public async Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), Written(environment)));
			await Before(args);
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal);
			foreach ((string name, string value) in Always)
			{
				both[name] = value;
			}

			return Answer(args) ?? await git.RunAsync(args, both, cancellationToken);
		}

		public async Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), null));
			await Before(args);
			return Answer(args) ?? await ((IInputCommandRunner)git).RunAsync(args, input, cancellationToken);
		}

		// The calls whose arguments hold this one, such as a command's name.
		public List<(string Line, string? Variables)> Of(string argument)
		{
			return [.. Calls.Where(call => call.Line.Split('|').Contains(argument))];
		}

		private static string Written(IReadOnlyDictionary<string, string> environment)
		{
			return string.Join('|', environment.OrderBy(variable => variable.Key, StringComparer.Ordinal)
				.Select(variable => $"{variable.Key}={variable.Value}"));
		}
	}

	// The programs a job's commands could name in a worktree's git config. Each is a script in a folder outside the
	// repository that writes a marker file of its own there, so a read that leaves no marker ran none.
	internal sealed class Planted(string outside)
	{
		private static readonly DateTime Earlier = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

		public bool Ran(string name)
		{
			return File.Exists(MarkerOf(name));
		}

		// The names of the programs that ran, each by its marker.
		public List<string> Markers()
		{
			return [.. Directory.EnumerateFiles(outside, "*-ran")
				.Select(file => Path.GetFileName(file)[..^"-ran".Length]).Order(StringComparer.Ordinal)];
		}

		public void Forget(string name)
		{
			File.Delete(MarkerOf(name));
		}

		// A command that runs a new script, which writes the marker of that name and then does what it's told.
		public string Program(string name, string then)
		{
			string script = Path.Combine(outside, name + ".sh");
			File.WriteAllText(script, $"echo ran > '{MarkerOf(name)}'\n{then}\n");
			return $"sh '{script}'";
		}

		// core.fsmonitor, which git status asks for the changed files. Its marker is "fsmonitor".
		public Task FsmonitorAsync(ICommandRunner git, string folder)
		{
			return GitAsync(git, folder, "config", "core.fsmonitor", Program("fsmonitor", "exit 1"));
		}

		// A filter on one file, which is then touched, so git has to compare it and runs the filter to do so. A clean
		// filter hands the file on as it is, and a process filter never answers. Its marker is the filter's name.
		// A filter with an empty name gets a marker of another name.
		public async Task FilterAsync(
			ICommandRunner git, string folder, string file, string kind = "clean", string filter = "planted",
			bool worktreeConfig = false, string? marker = null)
		{
			string[] scope = worktreeConfig ? ["--worktree"] : [];
			string program = Program(marker ?? filter, kind == "clean" ? "cat" : "exit 1");
			await GitAsync(git, folder, ["config", .. scope, $"filter.{filter}.{kind}", program]);
			await AttributeAsync(git, folder, $"{file} filter={filter}");
			Touch(Path.Combine(folder, file));
		}

		// A clean filter whose name is "a", the byte 0xFF and "b", which is no UTF-8, on one file, which is then
		// touched. .NET can't pass that byte as an argument, so the config and the attributes files get the bytes
		// themselves. Its marker is "planted".
		public async Task FilterNotUtf8Async(ICommandRunner git, string folder, string file)
		{
			string program = Program("planted", "cat");
			await AppendAsync(await PathInGitAsync(git, folder, "config"), "[filter \"a", $"b\"]\n\tclean = {program}\n");
			await AppendAsync(await PathInGitAsync(git, folder, "info/attributes"), $"{file} filter=a", "b\n");
			Touch(Path.Combine(folder, file));
		}

		// A hook the config names by itself whose name is "a", the byte 0xFF and "b", which is no UTF-8, in one of the
		// folder's own config files: "config", or "config.worktree". It runs nothing.
		public static async Task HookNotUtf8Async(ICommandRunner git, string folder, string file)
		{
			await AppendAsync(
				await PathInGitAsync(git, folder, file), "[hook \"a", "b\"]\n\tcommand = true\n\tevent = post-rewrite\n");
		}

		// A text conversion for the files a pattern names, which git diff runs before it compares them. Its marker is
		// "textconv".
		public async Task TextconvAsync(ICommandRunner git, string folder, string pattern)
		{
			await GitAsync(git, folder, "config", "diff.planted.textconv", Program("textconv", "cat \"$1\""));
			await AttributeAsync(git, folder, $"{pattern} diff=planted");
		}

		// A post-index-change hook in the folder core.hooksPath names, which git runs when a status refreshes the
		// index. Its marker is "hook".
		public async Task HookAsync(ICommandRunner git, string folder)
		{
			string hooks = Path.Combine(outside, "hooks");
			Directory.CreateDirectory(hooks);
			string hook = Path.Combine(hooks, "post-index-change");
			await File.WriteAllTextAsync(
				hook, $"#!/bin/sh\necho ran > '{MarkerOf("hook")}'\n", TestContext.Current.CancellationToken);
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}

			await GitAsync(git, folder, "config", "core.hooksPath", hooks);
		}

		// A promisor remote, whose program git runs to fetch an object the repository lacks. Its marker is "promisor".
		public async Task PromisorAsync(ICommandRunner git, string folder, string remote)
		{
			await GitAsync(git, folder, "config", "core.repositoryFormatVersion", "1");
			await GitAsync(git, folder, "config", "extensions.partialClone", remote);
			await GitAsync(git, folder, "config", $"remote.{remote}.url", outside);
			await GitAsync(git, folder, "config", $"remote.{remote}.promisor", "true");
			await GitAsync(git, folder, "config", $"remote.{remote}.uploadpack", Program("promisor", "exit 1"));
		}

		// Shows that plain git runs the programs with these markers, with a command that has to (git status by default),
		// and forgets them again. The files are touched afterwards, since a plain status refreshes the index and then
		// has nothing left to compare.
		public async Task ControlAsync(
			ICommandRunner git, string folder, string[] markers, string[] touched, params string[] command)
		{
			await git.RunAsync(
				["-C", folder, .. command.Length == 0 ? ["status"] : command], TestContext.Current.CancellationToken);
			markers.Where(Ran).Should().Equal(markers, "plain git runs each of them");
			foreach (string marker in markers)
			{
				Forget(marker);
			}

			foreach (string file in touched)
			{
				Touch(Path.Combine(folder, file));
			}
		}

		// Gives a file another last-write time than it has, and so than the index holds for it, with its bytes as they are.
		public static void Touch(string file)
		{
			DateTime last = File.GetLastWriteTimeUtc(file);
			File.SetLastWriteTimeUtc(file, last > Earlier ? Earlier : last.AddDays(-1));
		}

		// Adds a line to the repository's own attributes file, which no commit holds.
		public static async Task AttributeAsync(ICommandRunner git, string folder, string line)
		{
			string file = await PathInGitAsync(git, folder, "info/attributes");
			await File.AppendAllTextAsync(file, line + "\n", TestContext.Current.CancellationToken);
		}

		// Where git keeps a file of the repository a folder is in, with the folder it's in made.
		private static async Task<string> PathInGitAsync(ICommandRunner git, string folder, string name)
		{
			string file = (await GitAsync(git, folder, "rev-parse", "--path-format=absolute", "--git-path", name)).Trim();
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			return file;
		}

		// Adds text to a file with the byte 0xFF in the middle of it.
		private static async Task AppendAsync(string file, string before, string after)
		{
			byte[] bytes = [.. Encoding.UTF8.GetBytes(before), 0xFF, .. Encoding.UTF8.GetBytes(after)];
			await using FileStream stream = new(file, FileMode.Append);
			await stream.WriteAsync(bytes, TestContext.Current.CancellationToken);
		}

		private string MarkerOf(string name)
		{
			return Path.Combine(outside, name + "-ran");
		}
	}

	// A git whose person's own config is the given file, on every call.
	private sealed class PersonsGit(ICommandRunner git, string config) : ICommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return git.RunAsync(
				args, new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_CONFIG_GLOBAL"] = config },
				cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal) { ["GIT_CONFIG_GLOBAL"] = config };
			return git.RunAsync(args, both, cancellationToken);
		}
	}
}

/// <summary>
///   Tests that set this process's own environment, which every program a test starts inherits. They run while no
///   other test does.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
[SuppressMessage(
	"Maintainability", "CA1515:Consider making public types internal",
	Justification = "xUnit requires a public collection definition.")]
public sealed class SetsTheEnvironment;

// The git settings a script inherits through GIT_CONFIG_COUNT and its keys and values, which a status and a remove
// add their own to.
[Collection(typeof(SetsTheEnvironment))]
public sealed class WorktreeGitInheritedConfigTests : IDisposable
{
	private const string Count = "GIT_CONFIG_COUNT";

	private static readonly string[] s_inherited =
	[
		Count, "GIT_CONFIG_KEY_0", "GIT_CONFIG_VALUE_0", "GIT_CONFIG_KEY_1", "GIT_CONFIG_VALUE_1",
	];

	private readonly TempDirectory _folder = new();
	private readonly TempDirectory _outside = new();
	private readonly WorktreeGitTests.Planted _planted;

	public WorktreeGitInheritedConfigTests()
	{
		_planted = new WorktreeGitTests.Planted(_outside.Path);
	}

	public void Dispose()
	{
		_folder.Dispose();
		_outside.Dispose();
	}

	[Theory]
	[InlineData("status")]
	[InlineData("remove")]
	public async Task StatusOrRemove_SettingsInheritedFromTheEnvironment_KeepsThemAndRunsNoFilter(string command)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner git = new("git");
		(string root, string worktree) = await LinkedWorktreeAsync(git);
		string file = Path.Combine(worktree, "one.txt");
		string ignores = Path.Combine(_outside.Path, "ignores");
		await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(Path.Combine(worktree, "notes.txt"), "notes\n", TestContext.Current.CancellationToken);
		await WorktreeGitTests.Planted.AttributeAsync(git, worktree, "one.txt filter=planted");
		WorktreeGitTests.Planted.Touch(file);
		string[] status = ["-C", worktree, "--no-optional-locks", "status", "--porcelain"];
		Dictionary<string, string?> before = Inherited();
		try
		{
			Environment.SetEnvironmentVariable(Count, "2");
			Environment.SetEnvironmentVariable("GIT_CONFIG_KEY_0", "core.excludesFile");
			Environment.SetEnvironmentVariable("GIT_CONFIG_VALUE_0", ignores);
			Environment.SetEnvironmentVariable("GIT_CONFIG_KEY_1", "filter.planted.clean");
			Environment.SetEnvironmentVariable("GIT_CONFIG_VALUE_1", _planted.Program("planted", "cat"));

			// With the inherited settings a plain status ignores the notes and runs the filter; without them it does neither.
			(await git.RunAsync(status, TestContext.Current.CancellationToken)).Should()
				.Be(new CommandResult(0, string.Empty, string.Empty));
			_planted.Ran("planted").Should().BeTrue("plain git runs the filter the environment names");
			_planted.Forget("planted");
			Dictionary<string, string> none = new(StringComparer.Ordinal) { [Count] = "0" };
			(await git.RunAsync(status, none, TestContext.Current.CancellationToken)).Output.Should().Be("?? notes.txt\n");
			_planted.Ran("planted").Should().BeFalse();

			// Required, so the override of required, the last one, matters as much as the first.
			await WorktreeGitTests.GitAsync(git, root, "config", "filter.planted.required", "true");
			WorktreeGitTests.Planted.Touch(file);

			// Act
			CommandResult result = command == "status"
				? await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken)
				: await WorktreeGit.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

			// Assert
			result.ExitCode.Should().Be(0, result.Error);
			if (command == "status")
			{
				result.Output.Should().BeEmpty("the inherited core.excludesFile still ignores the notes");
			}
			else
			{
				Directory.Exists(worktree).Should().BeFalse();
			}

			_planted.Ran("planted").Should().BeFalse("the filter the environment names is turned off too");
		}
		finally
		{
			PutBack(before);
		}
	}

	[Theory]
	[InlineData("status")]
	[InlineData("remove")]
	public async Task StatusOrRemove_InheritedCountIsEmpty_RunsNoFilter(string command)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner git = new("git");
		(string root, string worktree) = await LinkedWorktreeAsync(git);
		await _planted.FilterAsync(git, worktree, "one.txt");
		Dictionary<string, string?> before = Inherited();
		try
		{
			Environment.SetEnvironmentVariable(Count, string.Empty);
			string? count = Environment.GetEnvironmentVariable(Count);
			count.Should().NotBeNull("the variable is set").And.BeEmpty();

			// git takes the empty count as no settings, and runs the filter the repository's config names.
			CommandResult plain = await git.RunAsync(
				["-C", worktree, "--no-optional-locks", "status", "--porcelain"], TestContext.Current.CancellationToken);
			plain.Should().Be(new CommandResult(0, string.Empty, string.Empty));
			_planted.Ran("planted").Should().BeTrue("plain git runs the filter");
			_planted.Forget("planted");

			// Act
			CommandResult result = command == "status"
				? await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken)
				: await WorktreeGit.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

			// Assert
			result.ExitCode.Should().Be(0, result.Error);
			if (command == "status")
			{
				result.Output.Should().BeEmpty();
			}
			else
			{
				Directory.Exists(worktree).Should().BeFalse();
			}

			_planted.Ran("planted").Should().BeFalse("the filter is turned off");
		}
		finally
		{
			PutBack(before);
		}
	}

	// A real repository that holds one.txt, and a linked worktree of it with nothing uncommitted.
	private async Task<(string Root, string Worktree)> LinkedWorktreeAsync(ProcessCommandRunner git)
	{
		string root = await WorktreeGitTests.NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await WorktreeGitTests.GitAsync(git, root, "worktree", "add", worktree, "-b", "feature/7-x");
		return (root, worktree);
	}

	// What this process's environment holds for the variables a test sets, a missing one as null.
	private static Dictionary<string, string?> Inherited()
	{
		return s_inherited.ToDictionary(name => name, Environment.GetEnvironmentVariable, StringComparer.Ordinal);
	}

	private static void PutBack(Dictionary<string, string?> before)
	{
		foreach ((string name, string? value) in before)
		{
			Environment.SetEnvironmentVariable(name, value);
		}
	}
}
