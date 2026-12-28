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
using System.Net.Sockets;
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

	// The lookups a status makes before it asks git status: of the filters, of core.worktree, of the index and, right
	// before git status, of the filters once more, whose overrides git status and the commands after it carry. Then the
	// status itself, and the two lookups every status makes after it: of the index marks, and of the untracked files
	// an ignore rule names. A worktree whose config sets core.worktree gets a rev-parse for its top-level folder after
	// that lookup, and one with ignored files or with a marked .gitignore gets more: a check-ignore for each batch of
	// those files, a listing of what the .gitignore files alone ignore, and one hash-object, with a third lookup of
	// the filters right before it, whose overrides the hash-object carries.
	internal const string FilterNames = @"^filter\.";
	internal const string FiltersLookup = "config|-z|--name-only|--get-regexp|" + FilterNames;
	internal const string SubmodulesLookup = "ls-files|--stage|-z";

	// The lookup of the conversions a config can set, which a status makes after the one of core.worktree.
	internal const string ConversionsLookup =
		@"config|-z|--show-scope|--name-only|--get-regexp|^core\.(attributesfile|autocrlf|eol)$";

	// The shared overrides: what every command of a status that reads the index or the worktree sets, and git
	// worktree remove too, each at the value that hides nothing on this platform.
	internal static IReadOnlyDictionary<string, string> SharedOverrides { get; } = OperatingSystem.IsWindows()
		? new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["core.excludesFile"] = string.Empty,
			["core.fileMode"] = "false",
			["core.trustctime"] = "true",
			["core.checkStat"] = "default",
			["core.untrackedCache"] = "false",
			["core.ignoreCase"] = "true",
			["core.symlinks"] = "false",
		}
		: new Dictionary<string, string>(StringComparer.Ordinal)
		{
			["core.excludesFile"] = string.Empty,
			["core.fileMode"] = "true",
			["core.trustctime"] = "true",
			["core.checkStat"] = "default",
			["core.untrackedCache"] = "false",
			["core.ignoreCase"] = OperatingSystem.IsMacOS() ? "true" : "false",
			["core.symlinks"] = "true",
		};

	// The variables of a command that carries the shared overrides, where the config names no filter: the two of
	// every read and the seven settings, in the order they are set. They go after the settings this process
	// inherited, as a sandbox hands some down, so the first one's place is the inherited count, 0 where there is none.
	internal static string SharedVariables
	{
		get
		{
			_ = int.TryParse(Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT"), out int first);
			Dictionary<string, string> set = new(StringComparer.Ordinal)
			{
				["GIT_GRAFT_FILE"] = "/dev/null",
				["GIT_NO_LAZY_FETCH"] = "1",
				["GIT_CONFIG_COUNT"] = (first + SharedOverrides.Count).ToString(CultureInfo.InvariantCulture),
			};
			string[] order =
			[
				"core.excludesFile", "core.fileMode", "core.trustctime", "core.checkStat", "core.untrackedCache",
				"core.ignoreCase", "core.symlinks",
			];
			for (int place = 0; place < order.Length; place++)
			{
				set[$"GIT_CONFIG_KEY_{first + place}"] = order[place];
				set[$"GIT_CONFIG_VALUE_{first + place}"] = SharedOverrides[order[place]];
			}

			return string.Join('|', set.OrderBy(variable => variable.Key, StringComparer.Ordinal)
				.Select(variable => $"{variable.Key}={variable.Value}"));
		}
	}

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
	internal const string Status = "status|--porcelain|--ignore-submodules=dirty|--untracked-files=normal";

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
				await _planted.FilterAsync(git, root, "one.txt", filter: "one", committed: true);
				await _planted.FilterAsync(git, root, "two.txt", filter: "two", committed: true);
				break;
			case "a name with an equals sign":
				names = ["a=b.C"];
				await _planted.FilterAsync(git, root, "one.txt", filter: "a=b.C", committed: true);
				break;
			case "required":
				await _planted.FilterAsync(git, root, "one.txt", committed: true);
				await GitAsync(git, root, "config", "filter.planted.required", "true");
				break;
			default:
				worktree = Path.Combine(_folder.Path, "linked");
				await GitAsync(git, root, "worktree", "add", worktree, "-b", "feature/7-x");
				await GitAsync(git, root, "config", "extensions.worktreeConfig", "true");
				await _planted.FilterAsync(git, worktree, "one.txt", worktreeConfig: true, committed: true);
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
	[InlineData(@"^core\.(attributesfile|autocrlf|eol)$", "fatal: bad config line 5 in file .git/config\n")]
	[InlineData("info/attributes, as a full path", "fatal: not a git repository\n")]
	[InlineData("info/attributes, as written", "fatal: unable to read the git dir\n")]
	public async Task StatusAsync_ALookupFails_FailsWithGitsErrorAndAsksForNoStatus(string lookup, string error)
	{
		// Arrange
		bool Fails(IReadOnlyList<string> args)
		{
			return lookup switch
			{
				"info/attributes, as a full path"
					=> args.Contains("info/attributes") && args.Contains("--path-format=absolute"),
				"info/attributes, as written"
					=> args.Contains("info/attributes") && !args.Contains("--path-format=absolute"),
				_ => args.Contains(lookup),
			};
		}

		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => Fails(args) ? new CommandResult(128, string.Empty, error)
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: Unscripted(args),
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
		await Planted.AttributeAsync(git, root, "one.txt filter=planted", committed: true);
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
				: Unscripted(args),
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
		await _planted.FilterAsync(git, root, "one.txt", filter: string.Empty, marker: "empty", committed: true);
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
		await _planted.FilterNotUtf8Async(real, root, "one.txt", committed: true);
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
		await _planted.FilterNotUtf8Async(real, worktree, "one.txt", committed: true);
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

	// A job's commands can write the settings that hide an untracked file from git status: its untracked-files mode,
	// the person's ignore file the config names, the default one, and the repository's own info/exclude. None of them
	// is a committed .gitignore, so the file counts as uncommitted.
	[Theory]
	[InlineData("status.showUntrackedFiles=no")]
	[InlineData("core.excludesFile in the repository's config")]
	[InlineData("core.excludesFile in the person's own config")]
	[InlineData("core.excludesFile naming another folder's committed .gitignore")]
	[InlineData("the default ignore file")]
	[InlineData("info/exclude")]
	[InlineData("info/exclude naming the folder")]
	[InlineData("info/exclude and status.showUntrackedFiles=no")]
	[InlineData("info/exclude naming a nested repository")]
	public async Task StatusAsync_UntrackedFileAGitSettingHides_ReportsTheFile(string hidden)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(hidden);
		string persons = Path.Combine(_outside.Path, "gitconfig");
		string xdg = Path.Combine(_outside.Path, "xdg");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		bool folder = hidden == "info/exclude naming the folder";
		bool nested = hidden == "info/exclude naming a nested repository";
		if (nested)
		{
			// git lists a repository inside the worktree as one path that ends in a slash, and never looks inside it.
			await NewRepositoryAsync(git, Path.Combine(root, "nested"), "inner.txt");
		}
		else
		{
			await WriteAsync(root, folder ? "notes/notes.txt" : "notes.txt", "notes\n");
		}

		if (folder)
		{
			// A second hidden file there: the folder is still one line.
			await WriteAsync(root, "notes/more.txt", "more\n");
		}
		string ignores = Path.Combine(_outside.Path, "ignores");
		await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
		switch (hidden)
		{
			case "status.showUntrackedFiles=no":
				await GitAsync(git, root, "config", "status.showUntrackedFiles", "no");
				break;
			case "core.excludesFile in the repository's config":
				await GitAsync(git, root, "config", "core.excludesFile", ignores);
				break;
			case "core.excludesFile in the person's own config":
				await GitAsync(git, root, "config", "--file", persons, "core.excludesFile", ignores);
				break;
			case "core.excludesFile naming another folder's committed .gitignore":
				// The rule is a commit's, but only for its own folder: the setting makes it count for the root's file.
				await CommitFileAsync(git, root, "sub/.gitignore", "notes.txt\n");
				await GitAsync(git, root, "config", "core.excludesFile", "sub/.gitignore");
				break;
			case "the default ignore file":
				Directory.CreateDirectory(Path.Combine(xdg, "git"));
				File.Copy(ignores, Path.Combine(xdg, "git", "ignore"));
				break;
			case "info/exclude naming the folder":
				await ExcludeAsync(git, root, "notes/");
				break;
			case "info/exclude naming a nested repository":
				await ExcludeAsync(git, root, "nested/");
				break;
			default:
				await ExcludeAsync(git, root, "notes.txt");
				if (hidden.EndsWith("status.showUntrackedFiles=no", StringComparison.Ordinal))
				{
					await GitAsync(git, root, "config", "status.showUntrackedFiles", "no");
				}

				break;
		}

		(await PlainStatusAsync(git, root)).Should().BeEmpty("the setting hides the file from a plain status");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Error.Should().BeEmpty();
		status.Output.Should().Be(nested ? "?? nested/\n" : folder ? "?? notes/\n" : "?? notes.txt\n");
	}

	// git compares no file that has either index mark with the worktree, so an edit to one never shows. Whether such a
	// file was changed isn't asked: a mark on a file is reported, once, unless git's own status lists the file already.
	[Theory]
	[InlineData("assume-unchanged", "edited")]
	[InlineData("assume-unchanged", "not edited")]
	[InlineData("skip-worktree", "edited")]
	[InlineData("skip-worktree", "not edited")]
	[InlineData("skip-worktree", "deleted")]
	[InlineData("assume-unchanged and skip-worktree", "edited")]
	[InlineData("assume-unchanged", "edited and staged first")]
	[InlineData("assume-unchanged", "renamed into a path with a space")]
	[InlineData("assume-unchanged", "renamed out of a path with a space")]
	[InlineData("assume-unchanged", "renamed from one path with a space to another")]
	[InlineData("assume-unchanged", "a path that isn't ASCII, edited and staged first")]
	[InlineData("assume-unchanged", "a path that holds an arrow, edited and staged first")]
	[InlineData("assume-unchanged", "a submodule on another commit")]
	[InlineData("skip-worktree", "a submodule on another commit")]
	[InlineData("assume-unchanged", "a submodule on another commit, with a file its info/exclude hides")]
	[InlineData("assume-unchanged", "a submodule on another commit, staged, with a file its info/exclude hides")]
	[InlineData("assume-unchanged", "a path with a space and an emoji, staged first, with core.quotePath=false")]
	[InlineData("assume-unchanged", "a path that isn't UTF-8, edited")]
	public async Task StatusAsync_FileWithAnIndexMark_ReportsTheFileOnce(string marks, string change)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(marks);
		ArgumentNullException.ThrowIfNull(change);
		const string Arrow = "x -> y.txt";
		bool arrow = change.StartsWith("a path that holds an arrow", StringComparison.Ordinal);
		Assert.SkipWhen(arrow && OperatingSystem.IsWindows(), "Windows takes no file name that holds \">\".");
		bool notUtf8 = change.StartsWith("a path that isn't UTF-8", StringComparison.Ordinal);
		Assert.SkipWhen(notUtf8 && OperatingSystem.IsWindows(), "The file is made by a shell.");
		bool submodule = change.StartsWith("a submodule", StringComparison.Ordinal);
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "sub/one file.txt", "two.txt");
		string lib = Path.Combine(root, "lib");

		// The file that gets the marks, what a plain status says of it, and what the status has to answer.
		string marked = "sub/one file.txt";
		string plain = string.Empty;
		string expected = " M sub/one file.txt\n";
		switch (change)
		{
			case "edited and staged first":
				// git lists the staged file by itself, with quotes around a path that holds a space.
				await WriteAsync(root, marked, "edited and staged\n");
				await GitAsync(git, root, "add", marked);
				plain = expected = "M  \"sub/one file.txt\"\n";
				break;
			case "renamed into a path with a space":
				// Only the new name is in quotes, and the mark is on the new name.
				await CommitFileAsync(git, root, "a.txt", "a.txt\n");
				await GitAsync(git, root, "mv", "a.txt", "b c.txt");
				marked = "b c.txt";
				plain = expected = "R  a.txt -> \"b c.txt\"\n";
				break;
			case "renamed out of a path with a space":
				// Only the old name is in quotes, so the marked new name is read only from right after the closing one.
				await CommitFileAsync(git, root, "b c.txt", "b c.txt\n");
				await GitAsync(git, root, "mv", "b c.txt", "a.txt");
				marked = "a.txt";
				plain = expected = "R  \"b c.txt\" -> a.txt\n";
				break;
			case "renamed from one path with a space to another":
				// Each name is in quotes of its own, so the old one ends at its own closing quote, not at the line's last.
				await CommitFileAsync(git, root, "b c.txt", "b c.txt\n");
				await GitAsync(git, root, "mv", "b c.txt", "d e.txt");
				marked = "d e.txt";
				plain = expected = "R  \"b c.txt\" -> \"d e.txt\"\n";
				break;
			case "a path that isn't ASCII, edited and staged first":
				// git prints each byte of the name's UTF-8 as an octal escape.
				marked = "café.txt";
				await CommitFileAsync(git, root, marked, "café.txt\n");
				await WriteAsync(root, marked, "edited and staged\n");
				await GitAsync(git, root, "add", marked);
				plain = expected = "M  \"caf\\303\\251.txt\"\n";
				break;
			case "a path that holds an arrow, edited and staged first":
				// One path, though it reads like a rename's two.
				marked = Arrow;
				await CommitFileAsync(git, root, marked, "arrow\n");
				await WriteAsync(root, marked, "edited and staged\n");
				await GitAsync(git, root, "add", marked);
				plain = expected = "M  \"x -> y.txt\"\n";
				break;
			case "a path with a space and an emoji, staged first, with core.quotePath=false":
				// With that setting git prints the emoji as it is, inside the quotes the space asks for: a character
				// outside the basic plane, which is two chars of a .NET string.
				marked = "a \U0001F600.txt";
				await CommitFileAsync(git, root, marked, "emoji\n");
				await GitAsync(git, root, "config", "core.quotePath", "false");
				await WriteAsync(root, marked, "edited and staged\n");
				await GitAsync(git, root, "add", marked);
				plain = expected = "M  \"a \U0001F600.txt\"\n";
				break;
			case "a path that isn't UTF-8, edited":
				// The commit holds the entry "li", the byte 0xFF and "b". The runner reads that byte as one U+FFFD.
				string blob = (await GitAsync(git, root, "hash-object", "-w", "--", "two.txt")).Trim();
				await IndexEntryNotUtf8Async(root, "100644", blob);
				await GitAsync(git, root, "commit", "-m", "a name that isn't UTF-8");
				expected = " M li\uFFFDb\n";
				break;
			default:
				break;
		}

		if (notUtf8)
		{
			// .NET can't pass that byte as an argument, so a shell marks the entry and writes the file, with other
			// contents than the commit's.
			await NotUtf8Async(
				root,
				string.Empty,
				"printf 'li\\377b\\0' | git -C \"$0\" update-index -z --assume-unchanged --stdin"
				+ " && printf 'edited\\n' > \"$0/$(printf 'li\\377b')\"");
			(await GitAsync(git, root, "ls-files", "-v")).Should().Contain("h \"li\\377b\"", "the entry has its mark");
		}

		if (submodule)
		{
			await NewRepositoryAsync(git, lib, "inner.txt");
			string head = (await GitAsync(git, lib, "rev-parse", "HEAD")).Trim();
			await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
			await GitAsync(git, root, "commit", "-m", "lib");
			marked = "lib";
			expected = " M lib\n";
		}

		foreach (string mark in notUtf8 ? [] : marks.Split(" and "))
		{
			await GitAsync(git, root, "update-index", "--" + mark, marked);
		}

		if (change == "edited")
		{
			await WriteAsync(root, marked, "edited\n");
		}
		else if (change == "deleted")
		{
			File.Delete(Path.Combine(root, marked));
		}
		else if (submodule)
		{
			// The submodule's head is no longer the commit the index holds, which the mark keeps git from saying.
			string later = await CommitFileAsync(git, lib, "later.txt", "later\n");
			if (change.Contains("staged", StringComparison.Ordinal))
			{
				// The index now holds the submodule's new commit, which git's own status lists whatever the mark says.
				await GitAsync(git, root, "update-index", "--cacheinfo", $"160000,{later},lib");
				await GitAsync(git, root, "update-index", "--" + marks, "lib");
				(await GitAsync(git, root, "ls-files", "-v", "lib")).Should().Be("h lib\n", "the entry keeps its mark");
				plain = expected = "M  lib\n";
			}

			if (change.EndsWith("hides", StringComparison.Ordinal))
			{
				await ExcludeAsync(git, lib, "notes.txt");
				await WriteAsync(lib, "notes.txt", "notes\n");
			}
			else
			{
				(await WorktreeGit.StatusAsync(git, lib, TestContext.Current.CancellationToken)).Should()
					.Be(new CommandResult(0, string.Empty, string.Empty), "the submodule has nothing uncommitted of its own");
			}
		}

		try
		{
			// git lists a staged or renamed file by itself, and says nothing of any other marked file.
			(await PlainStatusAsync(git, root)).Should().Be(plain);

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.ExitCode.Should().Be(0, status.Error);
			status.Output.Should().Be(expected);
		}
		finally
		{
			if (notUtf8)
			{
				await RemoveNotUtf8Async(root);
			}
		}
	}

	// A submodule has a git config, an info/exclude and an index of its own, which a job's commands can write as well.
	[Theory]
	[InlineData("status.showUntrackedFiles=no")]
	[InlineData("core.excludesFile")]
	[InlineData("info/exclude")]
	[InlineData("assume-unchanged")]
	[InlineData("skip-worktree")]
	[InlineData("an untracked .gitignore that names itself and the file")]
	public async Task StatusAsync_FileHiddenInASubmodule_ReportsTheSubmodule(string hidden)
	{
		// Arrange
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string lib = await NewRepositoryAsync(git, Path.Combine(root, "lib"), "inner.txt");
		string head = (await GitAsync(git, lib, "rev-parse", "HEAD")).Trim();
		await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
		await GitAsync(git, root, "commit", "-m", "lib");
		string ignores = Path.Combine(_outside.Path, "ignores");
		await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
		switch (hidden)
		{
			case "status.showUntrackedFiles=no":
				await GitAsync(git, lib, "config", "status.showUntrackedFiles", "no");
				break;
			case "core.excludesFile":
				await GitAsync(git, lib, "config", "core.excludesFile", ignores);
				break;
			case "info/exclude":
				await ExcludeAsync(git, lib, "notes.txt");
				break;
			case "assume-unchanged":
			case "skip-worktree":
				await GitAsync(git, lib, "update-index", "--" + hidden, "inner.txt");
				await WriteAsync(lib, "inner.txt", "edited\n");
				break;
			default:
				await WriteAsync(lib, ".gitignore", ".gitignore\nnotes.txt\n");
				break;
		}

		await WriteAsync(lib, "notes.txt", "notes\n");
		if (hidden is "assume-unchanged" or "skip-worktree")
		{
			File.Delete(Path.Combine(lib, "notes.txt"));
		}

		(await PlainStatusAsync(git, lib)).Should().BeEmpty("the submodule's own status is told to see nothing");
		(await PlainStatusAsync(git, root)).Should().BeEmpty("git asks the submodule that same way");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be(" M lib\n");
	}

	// Build output and installed packages stay ignored: what a committed .gitignore names, with the file as it's
	// committed, is no uncommitted work, whatever else names it too.
	[Theory]
	[InlineData("a file in bin/, which the root's .gitignore names")]
	[InlineData("a file a committed sub/.gitignore names")]
	[InlineData("an untracked folder that holds only an ignored file")]
	[InlineData("bin/ with an untracked .gitignore of its own inside")]
	[InlineData("a file info/exclude names too")]
	[InlineData("a file info/exclude names too, with status.showUntrackedFiles=no")]
	[InlineData("a committed .gitignore with another last-write time")]
	[InlineData("core.autocrlf=true and the committed .gitignore checked out again")]
	[InlineData("a file a committed .gitignore in a folder whose name isn't ASCII names")]
	[InlineData("a file a pattern with colons and digits names")]
	[InlineData("a file whose name starts with a dash")]
	[InlineData("a file whose name starts with a colon")]
	[InlineData("a file whose name starts with a colon and an exclamation mark")]
	[InlineData("a file whose name globs onto a tracked one")]
	[InlineData("a file in a folder info/exclude names")]
	[InlineData("a file whose name reads as a pattern, in a folder info/exclude names")]
	[InlineData("a file a committed .gitignore in a folder with a quote and an emoji names, core.quotePath=false")]
	[InlineData("a nested repository")]
	[InlineData("files a populated submodule's own committed .gitignore files name")]
	[InlineData("files in vendor/node_modules/, with .gitignore files of its own, where info/exclude names vendor/")]
	[InlineData("files in vendor/node_modules/, one of them tracked, where info/exclude names vendor/")]
	public async Task StatusAsync_FileACommittedGitignoreNames_ReportsNothing(string ignored)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(ignored);
		bool colons = ignored.Contains("colon", StringComparison.Ordinal)
			|| ignored.Contains("quote ", StringComparison.Ordinal);
		Assert.SkipWhen(colons && OperatingSystem.IsWindows(), "Windows takes no file name that holds a colon or a quote.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string rules = ignored switch
		{
			"a file a pattern with colons and digits names" => "bin/\nrun-*:00:*.log\n",
			_ when ignored.StartsWith("a file whose name starts with", StringComparison.Ordinal) => "bin/\n*.log\n",
			"a file whose name globs onto a tracked one" or "a file in a folder info/exclude names" => "bin/\n*.log\n",
			"a file whose name reads as a pattern, in a folder info/exclude names" => "bin/\n*.log\n",
			"a nested repository" => "bin/\nnested/\n",
			_ when ignored.StartsWith("files in vendor/node_modules/", StringComparison.Ordinal) => "bin/\nnode_modules/\n",
			_ => "bin/\n",
		};
		await CommitFileAsync(git, root, ".gitignore", rules);
		await CommitFileAsync(git, root, "sub/.gitignore", "notes.txt\n");
		string gitignore = Path.Combine(root, ".gitignore");
		string file = "bin/out.dll";
		switch (ignored)
		{
			case "a file a committed .gitignore in a folder whose name isn't ASCII names":
				// git prints that .gitignore's path in quotes, with an octal escape for each byte of the "é".
				await CommitFileAsync(git, root, "café/.gitignore", "notes.txt\n");
				file = "café/notes.txt";
				break;
			case "a file a pattern with colons and digits names":
				// The answer ".gitignore:2:run-*:00:*.log" also reads as line 00 of a file ".gitignore:2:run-*".
				file = "run-1:00:2.log";
				break;
			case "a file whose name starts with a dash":
				file = "-q.log";
				break;
			case "a file whose name starts with a colon":
				file = ":x.log";
				break;
			case "a file whose name starts with a colon and an exclamation mark":
				// Read as pathspec magic, the name would leave every other path out.
				file = ":!x.log";
				break;
			case "a file whose name globs onto a tracked one":
				// Read as a pattern, "a[b].log" is the tracked "ab.log", which no ignore rule is asked about.
				await WriteAsync(root, "ab.log", "tracked\n");
				await GitAsync(git, root, "add", "--force", "ab.log");
				await GitAsync(git, root, "commit", "-m", "ab.log");
				file = "a[b].log";
				break;
			case "a file in a folder info/exclude names":
				// git stops at the folder, which only info/exclude names, though the committed rule names the file.
				await ExcludeAsync(git, root, "logs/");
				file = "logs/a.log";
				break;
			case "a file whose name reads as a pattern, in a folder info/exclude names":
				// Read as a pattern, the name is another file's, "logs/ab.log", and not its own.
				await ExcludeAsync(git, root, "logs/");
				file = "logs/a[b].log";
				break;
			case "a file a committed .gitignore in a folder with a quote and an emoji names, core.quotePath=false":
				// git prints that .gitignore's path in quotes for the quote in it, and the emoji as it is.
				await CommitFileAsync(git, root, "d\"\U0001F600/.gitignore", "notes.txt\n");
				await GitAsync(git, root, "config", "core.quotePath", "false");
				file = "d\"\U0001F600/notes.txt";
				break;
			case "a nested repository":
				// git lists it as one ignored path that ends in a slash, as it does no other ignored path.
				await NewRepositoryAsync(git, Path.Combine(root, "nested"), "inner.txt");
				break;
			case "files a populated submodule's own committed .gitignore files name":
				// The submodule's rules are its own commit's: the worktree's index holds no "build/.gitignore", and no
				// .gitignore of the worktree names "dist/" or "out/".
				string lib = await NewRepositoryAsync(git, Path.Combine(root, "lib"), "inner.txt");
				await CommitFileAsync(git, lib, ".gitignore", "dist/\n");
				string libHead = await CommitFileAsync(git, lib, "build/.gitignore", "out/\n");
				await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{libHead},lib");
				await GitAsync(git, root, "commit", "-m", "lib");
				await WriteAsync(lib, "dist/out.dll", "built\n");
				await WriteAsync(lib, "build/out/out.dll", "built\n");
				(await GitAsync(git, root, "ls-files", "--", "build/.gitignore")).Should().BeEmpty();
				(await PlainStatusAsync(git, lib)).Should().BeEmpty();
				break;
			case "files in vendor/node_modules/, with .gitignore files of its own, where info/exclude names vendor/":
				// git stops at vendor/, which only info/exclude names. The committed rule ignores the folder below it,
				// and the untracked .gitignore files inside that one are a package's own, which git never reads.
				await ExcludeAsync(git, root, "vendor/");
				await WriteAsync(root, "vendor/node_modules/.gitignore", "*\n");
				await WriteAsync(root, "vendor/node_modules/pkg/.gitignore", "dist/\n");
				await WriteAsync(root, "vendor/node_modules/pkg/index.js", "built\n");
				file = "vendor/node_modules/pkg/dist/out.js";
				break;
			case "files in vendor/node_modules/, one of them tracked, where info/exclude names vendor/":
				// The index names a file in the ignored folder, so git lists what the folder holds and never the
				// folder alone: the committed rule still ignores it, and the .gitignore files inside aren't read.
				await ExcludeAsync(git, root, "vendor/");
				await WriteAsync(root, "vendor/node_modules/pkg/kept.js", "kept\n");
				await GitAsync(git, root, "add", "--force", "vendor/node_modules/pkg/kept.js");
				await GitAsync(git, root, "commit", "-m", "kept.js");
				await WriteAsync(root, "vendor/node_modules/.gitignore", "*\n");
				await WriteAsync(root, "vendor/node_modules/pkg/.gitignore", "dist/\n");
				await WriteAsync(root, "vendor/node_modules/pkg/index.js", "built\n");
				file = "vendor/node_modules/pkg/dist/out.js";
				break;
			case "a file a committed sub/.gitignore names":
				file = "sub/notes.txt";
				break;
			case "an untracked folder that holds only an ignored file":
				file = "new/bin/out.dll";
				break;
			case "bin/ with an untracked .gitignore of its own inside":
				await WriteAsync(root, "bin/.gitignore", "*\n");
				break;
			case "a file info/exclude names too":
				await ExcludeAsync(git, root, "bin/");
				break;
			case "a file info/exclude names too, with status.showUntrackedFiles=no":
				await ExcludeAsync(git, root, "bin/");
				await GitAsync(git, root, "config", "status.showUntrackedFiles", "no");
				break;
			case "a committed .gitignore with another last-write time":
				Planted.Touch(gitignore);
				break;
			case "core.autocrlf=true and the committed .gitignore checked out again":
				// git writes the file with CRLF and still calls it unchanged, since it compares what it would store.
				// The index keeps the size and the times of the file as checked out (-u), as after any checkout: an
				// older git calls a file modified by its size alone when the index holds another one.
				// The setting is the person's own: one in the repository's config refuses the status.
				await GitAsync(git, root, "config", "--global", "core.autocrlf", "true");
				File.Delete(gitignore);
				await GitAsync(git, root, "checkout-index", "-u", "--", ".gitignore");
				(await File.ReadAllTextAsync(gitignore, TestContext.Current.CancellationToken)).Should().Be("bin/\r\n");
				(await GitAsync(git, root, "cat-file", "-p", "HEAD:.gitignore")).Should().Be("bin/\n");
				Planted.Touch(gitignore);
				break;
			default:
				break;
		}

		await WriteAsync(root, file, "built\n");
		(await PlainStatusAsync(git, root)).Should().BeEmpty();

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, string.Empty, string.Empty));
	}

	// A job's commands can write a .gitignore as easily as a setting. Only the committed one, with neither the index
	// nor the worktree differing from it, hides a file: the rules of any other don't count, and it is reported itself.
	[Theory]
	[InlineData("untracked, naming the file", "?? .gitignore|?? notes.txt")]
	[InlineData("untracked, naming itself and the file", "?? .gitignore|?? notes.txt")]
	[InlineData("untracked, naming itself and the file, with info/exclude naming it too", "?? .gitignore|?? notes.txt")]
	[InlineData("untracked in a folder beside a committed file", "?? sub/.gitignore|?? sub/notes.txt")]
	[InlineData("untracked in an untracked folder", "every line starts with ?? new/")]
	[InlineData("committed, then edited to name the file", " M .gitignore|?? notes.txt")]
	[InlineData("committed, then the same edit staged", "M  .gitignore|?? notes.txt")]
	[InlineData("the same edit staged, then marked assume-unchanged", "M  .gitignore|?? notes.txt")]
	[InlineData("the same edit staged, then marked skip-worktree", "M  .gitignore|?? notes.txt")]
	[InlineData("a staged edit, and the worktree's copy put back", "MM .gitignore|?? notes.txt")]
	[InlineData("new and staged, never committed", "A  .gitignore|?? notes.txt")]
	[InlineData("committed, marked assume-unchanged, then edited to name the file", " M .gitignore|?? notes.txt")]
	[InlineData("committed naming the file, marked assume-unchanged and not changed", " M .gitignore")]
	[InlineData("untracked in a folder, which the committed root .gitignore names", "contains ?? sub/notes.txt")]
	[InlineData("committed, marked skip-worktree, then edited to name the file", " M .gitignore|?? notes.txt")]
	[InlineData("committed naming the file, marked skip-worktree and then deleted from disk", " M .gitignore")]
	[InlineData("committed in a folder whose name starts with a dash, marked and not changed", " M -q/.gitignore")]
	[InlineData("committed, marked skip-worktree and deleted, naming a file that starts with a colon", " M .gitignore")]
	[InlineData("committed naming the file, checked out with CRLF and then marked", " M .gitignore")]
	[InlineData(
		"committed, then renamed into a folder with a space",
		"R  dir/.gitignore -> \"my dir/.gitignore\"|?? my dir/notes.txt")]
	[InlineData(
		"untracked in a folder whose name isn't ASCII", "?? \"caf\\303\\251/.gitignore\"|?? café/notes.txt")]
	[InlineData(
		"untracked, with a pattern that reads as a committed file's rule",
		"?? x/.gitignore|?? x/.gitignore:7:notes.txt")]
	[InlineData("untracked, naming a file in a folder info/exclude names", "?? .gitignore|?? logs/")]
	[InlineData(
		"untracked in vendor/, which info/exclude names, beside a committed file", "?? vendor/.gitignore|?? vendor/dist/")]
	[InlineData(
		"untracked in vendor/, which info/exclude names, where vendor/dist/ holds a committed file",
		"?? vendor/.gitignore|?? vendor/dist/notes.txt")]
	public async Task StatusAsync_FileAnUncommittedGitignoreHides_ReportsBothFiles(string gitignore, string lines)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(gitignore);
		ArgumentNullException.ThrowIfNull(lines);
		Assert.SkipWhen(
			(gitignore.StartsWith("untracked, with a pattern", StringComparison.Ordinal)
				|| gitignore.EndsWith("a colon", StringComparison.Ordinal)) && OperatingSystem.IsWindows(),
			"Windows takes no file name that holds a colon.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string file = "notes.txt";
		switch (gitignore)
		{
			case "untracked, naming the file":
				await WriteAsync(root, ".gitignore", "notes.txt\n");
				break;
			case "untracked, naming itself and the file":
				await WriteAsync(root, ".gitignore", ".gitignore\nnotes.txt\n");
				break;
			case "untracked, naming a file in a folder info/exclude names":
				// Without info/exclude the file is still ignored, but by a rule no commit holds.
				await WriteAsync(root, ".gitignore", "notes.txt\n");
				await ExcludeAsync(git, root, "logs/");
				file = "logs/notes.txt";
				break;
			case "untracked in vendor/, which info/exclude names, beside a committed file":
				// The folder the untracked .gitignore ignores is no folder a committed rule ignores.
				await CommitFileAsync(git, root, "vendor/kept.txt", "kept\n");
				await WriteAsync(root, "vendor/.gitignore", "dist/\n");
				await ExcludeAsync(git, root, "vendor/");
				file = "vendor/dist/notes.txt";
				break;
			case "untracked in vendor/, which info/exclude names, where vendor/dist/ holds a committed file":
				// git lists what vendor/dist/ holds, since the index names a file there. The folder is decided another
				// way then, which still has to ask whether the .gitignore above it is committed.
				await CommitFileAsync(git, root, "vendor/kept.txt", "kept\n");
				await CommitFileAsync(git, root, "vendor/dist/kept.txt", "kept\n");
				await WriteAsync(root, "vendor/.gitignore", "dist/\n");
				await ExcludeAsync(git, root, "vendor/");
				file = "vendor/dist/notes.txt";
				break;
			case "untracked, naming itself and the file, with info/exclude naming it too":
				await WriteAsync(root, ".gitignore", ".gitignore\nnotes.txt\n");
				await ExcludeAsync(git, root, ".gitignore");
				break;
			case "untracked in a folder beside a committed file":
				await CommitFileAsync(git, root, "sub/kept.txt", "kept\n");
				await WriteAsync(root, "sub/.gitignore", "*\n");
				file = "sub/notes.txt";
				break;
			case "untracked in an untracked folder":
				await WriteAsync(root, "new/.gitignore", "*\n");
				file = "new/notes.txt";
				break;
			case "committed, then edited to name the file":
				await CommitFileAsync(git, root, ".gitignore", "bin/\n");
				await WriteAsync(root, ".gitignore", "bin/\nnotes.txt\n");
				break;
			case "committed, then the same edit staged":
				await CommitFileAsync(git, root, ".gitignore", "bin/\n");
				await WriteAsync(root, ".gitignore", "bin/\nnotes.txt\n");
				await GitAsync(git, root, "add", ".gitignore");
				break;
			case "the same edit staged, then marked assume-unchanged":
			case "the same edit staged, then marked skip-worktree":
				// The index holds the edit and the worktree matches it, so only HEAD shows the .gitignore isn't the
				// committed one. git's status still lists it, mark or not.
				await CommitFileAsync(git, root, ".gitignore", "bin/\n");
				await WriteAsync(root, ".gitignore", "bin/\nnotes.txt\n");
				await GitAsync(git, root, "add", ".gitignore");
				await GitAsync(
					git, root, "update-index",
					gitignore.EndsWith("skip-worktree", StringComparison.Ordinal) ? "--skip-worktree" : "--assume-unchanged",
					".gitignore");
				break;
			case "a staged edit, and the worktree's copy put back":
				// The worktree's .gitignore is HEAD's again, and the index holds another: it isn't committed.
				await CommitFileAsync(git, root, ".gitignore", "notes.txt\n");
				await WriteAsync(root, ".gitignore", "notes.txt\nother.txt\n");
				await GitAsync(git, root, "add", ".gitignore");
				await WriteAsync(root, ".gitignore", "notes.txt\n");
				break;
			case "new and staged, never committed":
				await WriteAsync(root, ".gitignore", "notes.txt\n");
				await GitAsync(git, root, "add", ".gitignore");
				break;
			case "committed, marked assume-unchanged, then edited to name the file":
				await CommitFileAsync(git, root, ".gitignore", "bin/\n");
				await GitAsync(git, root, "update-index", "--assume-unchanged", ".gitignore");
				await WriteAsync(root, ".gitignore", "bin/\nnotes.txt\n");
				break;
			case "committed naming the file, marked assume-unchanged and not changed":
				await CommitFileAsync(git, root, ".gitignore", "notes.txt\n");
				await GitAsync(git, root, "update-index", "--assume-unchanged", ".gitignore");
				break;
			case "committed, marked skip-worktree, then edited to name the file":
				await CommitFileAsync(git, root, ".gitignore", "bin/\n");
				await GitAsync(git, root, "update-index", "--skip-worktree", ".gitignore");
				await WriteAsync(root, ".gitignore", "bin/\nnotes.txt\n");
				break;
			case "committed naming the file, marked skip-worktree and then deleted from disk":
				// git reads the rules of such a file from the index, which still holds HEAD's copy.
				await CommitFileAsync(git, root, ".gitignore", "notes.txt\n");
				await GitAsync(git, root, "update-index", "--skip-worktree", ".gitignore");
				File.Delete(Path.Combine(root, ".gitignore"));
				File.Exists(Path.Combine(root, ".gitignore")).Should().BeFalse();
				await WriteAsync(root, "notes.txt", "notes\n");
				(await PlainStatusAsync(git, root)).Should().BeEmpty("the index's rules still hide the file");
				break;
			case "committed, marked skip-worktree and deleted, naming a file that starts with a colon":
				// Only the index holds the rules, so the file is asked of the .gitignore files alone, where a leading
				// colon would be read as pathspec magic and the answer would be about "x.log".
				await CommitFileAsync(git, root, ".gitignore", "*.log\n");
				await GitAsync(git, root, "update-index", "--skip-worktree", ".gitignore");
				File.Delete(Path.Combine(root, ".gitignore"));
				file = ":x.log";
				break;
			case "committed in a folder whose name starts with a dash, marked and not changed":
				await WriteAsync(root, "-q/.gitignore", "notes.txt\n");
				await GitAsync(git, root, "add", "--", "-q/.gitignore");
				await GitAsync(git, root, "commit", "-m", "a folder whose name starts with a dash");
				await GitAsync(git, root, "update-index", "--assume-unchanged", "--", "-q/.gitignore");
				file = "-q/notes.txt";
				break;
			case "committed naming the file, checked out with CRLF and then marked":
				// The worktree's bytes aren't the blob's, and git would store the blob's: the file isn't edited.
				// The setting is the person's own: one in the repository's config refuses the status.
				await CommitFileAsync(git, root, ".gitignore", "notes.txt\n");
				await GitAsync(git, root, "config", "--global", "core.autocrlf", "true");
				File.Delete(Path.Combine(root, ".gitignore"));
				await GitAsync(git, root, "checkout-index", "-u", "--", ".gitignore");
				(await File.ReadAllTextAsync(Path.Combine(root, ".gitignore"), TestContext.Current.CancellationToken))
					.Should().Be("notes.txt\r\n");
				(await GitAsync(git, root, "cat-file", "-p", "HEAD:.gitignore")).Should().Be("notes.txt\n");
				await GitAsync(git, root, "update-index", "--assume-unchanged", ".gitignore");
				break;
			case "committed, then renamed into a folder with a space":
				// The index holds it under a name HEAD doesn't, so it isn't committed. git quotes only the new name.
				await CommitFileAsync(git, root, "dir/.gitignore", "notes.txt\n");
				await CommitFileAsync(git, root, "my dir/kept.txt", "kept\n");
				await GitAsync(git, root, "mv", "dir/.gitignore", "my dir/.gitignore");
				file = "my dir/notes.txt";
				break;
			case "untracked in a folder whose name isn't ASCII":
				await CommitFileAsync(git, root, "café/kept.txt", "kept\n");
				await WriteAsync(root, "café/.gitignore", "notes.txt\n");
				file = "café/notes.txt";
				break;
			case "untracked, with a pattern that reads as a committed file's rule":
				// check-ignore answers "x/.gitignore:1:/.gitignore:7:notes*", which also reads as line 7 of the
				// committed file "x/.gitignore:1:/.gitignore".
				await CommitFileAsync(git, root, "x/.gitignore:1:/.gitignore", "none\n");
				await WriteAsync(root, "x/.gitignore", "/.gitignore:7:notes*\n");
				file = "x/.gitignore:7:notes.txt";
				break;
			default:
				await CommitFileAsync(git, root, ".gitignore", "sub/.gitignore\n");
				await CommitFileAsync(git, root, "sub/kept.txt", "kept\n");
				await WriteAsync(root, "sub/.gitignore", "notes.txt\n");
				file = "sub/notes.txt";
				break;
		}

		await WriteAsync(root, file, "notes\n");
		(await PlainStatusAsync(git, root)).Should().NotContain("notes.txt", "the .gitignore hides the file from git")
			.And.NotContain("x.log", "the .gitignore hides the file from git");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		string[] reported = status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		if (lines.StartsWith("every line starts with ", StringComparison.Ordinal))
		{
			reported.Should().NotBeEmpty().And.OnlyContain(line => line.StartsWith("?? new/", StringComparison.Ordinal));
		}
		else if (lines.StartsWith("contains ", StringComparison.Ordinal))
		{
			reported.Should().Contain("?? sub/notes.txt");
		}
		else
		{
			reported.Should().BeEquivalentTo(lines.Split('|'));
		}
	}

	// git has to compare an edited .gitignore to see that it's edited, and a filter can make it look committed. The
	// status compares it with every filter off, as listed where it runs, and starts no diff, so neither an external
	// diff nor a text conversion the config names can run for it.
	[Theory]
	[InlineData("a clean filter in the repository's config")]
	[InlineData("a clean filter only a conditional include for the worktree's own git dir names")]
	[InlineData("a clean filter in the repository's config, on a .gitignore marked assume-unchanged")]
	[InlineData("diff.external in the repository's config")]
	[InlineData("a diff driver's textconv in the repository's config")]
	[InlineData("a clean filter in a populated submodule's own config")]
	[InlineData("a clean filter in a populated submodule's own config, on a .gitignore marked assume-unchanged")]
	public async Task StatusAsync_ProgramOnAnEditedGitignore_ReportsItWithoutRunningTheProgram(string program)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(program);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");

		// The edit below keeps the file's length: an older git calls a file modified by its size alone when the index
		// holds another one, and then never runs the filter that the control has to see run.
		await CommitFileAsync(git, root, ".gitignore", "bin/\nnotes.tmp\n");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(git, root, "worktree", "add", worktree, "-b", "feature/7-x");
		bool filter = program.StartsWith("a clean filter", StringComparison.Ordinal);
		bool marked = program.EndsWith("marked assume-unchanged", StringComparison.Ordinal);
		string committed = _planted.Program("planted", "cat > /dev/null\nprintf 'bin/\\nnotes.tmp\\n'");
		if (program.Contains("submodule", StringComparison.Ordinal))
		{
			// The filter is in the submodule's own config, which no lookup in the worktree around it lists.
			string lib = await NewRepositoryAsync(git, Path.Combine(worktree, "lib"), "inner.txt");
			await Planted.AttributeAsync(git, lib, ".gitignore filter=planted", committed: true);
			string libHead = await CommitFileAsync(git, lib, ".gitignore", "bin/\nnotes.tmp\n");
			await GitAsync(git, worktree, "update-index", "--add", "--cacheinfo", $"160000,{libHead},lib");
			await GitAsync(git, worktree, "commit", "-m", "lib");
			await GitAsync(git, lib, "config", "filter.planted.clean", committed);
			if (marked)
			{
				await GitAsync(git, lib, "update-index", "--assume-unchanged", ".gitignore");
			}

			await WriteAsync(lib, ".gitignore", "bin/\nnotes.txt\n");
			Planted.Touch(Path.Combine(lib, ".gitignore"));
			await WriteAsync(lib, "notes.txt", "notes\n");
			(await PlainStatusAsync(git, lib)).Should().BeEmpty();
			if (marked)
			{
				(await GitAsync(git, lib, "hash-object", "--", ".gitignore")).Trim().Should()
					.Be((await GitAsync(git, lib, "rev-parse", "HEAD:.gitignore")).Trim(), "the filter prints HEAD's contents");
			}

			_planted.Ran("planted").Should().BeTrue("plain git runs the filter in the submodule");
			(await git.RunAsync(
				["-C", worktree, "config", "--get", "filter.planted.clean"], TestContext.Current.CancellationToken))
				.ExitCode.Should().Be(1, "the worktree's config names no such filter");
			_planted.Forget("planted");

			// Act
			CommandResult inLib = await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken);

			// Assert
			inLib.Should().Be(new CommandResult(0, " M lib\n", string.Empty));
			_planted.Ran("planted").Should().BeFalse("a status runs no program a submodule's config names");
			return;
		}

		switch (program)
		{
			case "a clean filter in the repository's config":
			case "a clean filter in the repository's config, on a .gitignore marked assume-unchanged":
				await GitAsync(git, root, "config", "filter.planted.clean", committed);
				await Planted.AttributeAsync(git, worktree, ".gitignore filter=planted", committed: true);
				break;
			case "a clean filter only a conditional include for the worktree's own git dir names":
				string included = Path.Combine(_outside.Path, "included.gitconfig");
				await GitAsync(git, root, "config", "--file", included, "filter.planted.clean", committed);
				await GitAsync(git, root, "config", "includeIf.gitdir:**/worktrees/**.path", included);
				await Planted.AttributeAsync(git, worktree, ".gitignore filter=planted", committed: true);

				// The condition holds for the linked worktree's git dir and not for the main checkout's.
				string[] lookup = ["config", "--get", "filter.planted.clean"];
				(await git.RunAsync(["-C", root, .. lookup], TestContext.Current.CancellationToken)).ExitCode.Should().Be(1);
				(await GitAsync(git, worktree, lookup)).Trim().Should().Be(committed);
				break;
			case "diff.external in the repository's config":
				await GitAsync(git, root, "config", "diff.external", _planted.Program("planted", "exit 0"));
				break;
			default:
				await GitAsync(git, root, "config", "diff.planted.textconv", _planted.Program("planted", "printf 'same\\n'"));
				await Planted.AttributeAsync(git, worktree, ".gitignore diff=planted", committed: true);
				break;
		}

		if (marked)
		{
			await GitAsync(git, worktree, "update-index", "--assume-unchanged", ".gitignore");
		}

		await WriteAsync(worktree, ".gitignore", "bin/\nnotes.txt\n");
		Planted.Touch(Path.Combine(worktree, ".gitignore"));
		await WriteAsync(worktree, "notes.txt", "notes\n");
		if (marked)
		{
			// A plain status compares no marked file, so the command that does compare one shows the filter runs.
			(await PlainStatusAsync(git, worktree)).Should().BeEmpty();
			(await GitAsync(git, worktree, "hash-object", "--", ".gitignore")).Trim().Should()
				.Be(
					(await GitAsync(git, worktree, "rev-parse", "HEAD:.gitignore")).Trim(),
					"the filter prints HEAD's contents");
		}
		else if (filter)
		{
			// The filter prints the committed contents, so a plain status runs it and lists neither file.
			(await PlainStatusAsync(git, worktree)).Should().BeEmpty();
		}
		else
		{
			await GitAsync(git, worktree, "diff", "--", ".gitignore");
		}

		_planted.Ran("planted").Should().BeTrue("plain git runs the program for the edited .gitignore");
		_planted.Forget("planted");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should()
			.BeEquivalentTo(" M .gitignore", "?? notes.txt");
		_planted.Ran("planted").Should().BeFalse("a status runs no program the config names");
	}

	// A lookup that failed found nothing out, which isn't the same as finding nothing: whichever command of a status
	// fails, the status fails with it.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task StatusAsync_AnyOfItsCommandsFails_FailsWithGitsError(bool insideACheckout)
	{
		// Arrange
		CommandResult planted = new(128, string.Empty, "fatal: planted\n");
		PersonsGit real = OwnGit();
		if (insideACheckout)
		{
			await EachCallOfARepositoryInsideACheckoutFailsAsync(real, planted);
			return;
		}

		string root = await WorktreeThatNeedsEveryLookupAsync(real);
		RecordingGit unbroken = new(real);
		CommandResult whole = await WorktreeGit.StatusAsync(unbroken, root, TestContext.Current.CancellationToken);
		whole.ExitCode.Should().Be(0, whole.Error);
		whole.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().BeEquivalentTo(s_everyLookupReports);
		string[] commands = ["config", "rev-parse", "ls-files", "status", "hash-object", "check-ignore"];
		commands.Should().OnlyContain(command => unbroken.Of(command).Count > 0, "the worktree needs every lookup");
		unbroken.Of("config").Should().HaveCount(
			6,
			"the filters, core.worktree, the conversions and the filters again before git status, before the marked "
				+ ".gitignore is hashed and before a file is compared as git would store it are looked up");
		List<int> lookups = [.. Enumerable.Range(0, unbroken.Calls.Count)
			.Where(place => unbroken.Calls[place].Line.EndsWith(FiltersLookup, StringComparison.Ordinal))];
		lookups.Should().Equal(
			[
				0,
				unbroken.Calls.FindIndex(call => call.Line.Contains("|status|", StringComparison.Ordinal)) - 1,
				unbroken.Calls.FindIndex(call => call.Line.Contains("|hash-object|", StringComparison.Ordinal)) - 1,
				unbroken.Calls.FindLastIndex(call => call.Line.Contains("|hash-object|", StringComparison.Ordinal)) - 1,
			],
			"the filters are listed first, right before git status and right before each hash-object that converts");
		unbroken.Calls[^1].Line.Should().EndWith(
			"|hash-object|--|crlf.txt", "the file whose bytes aren't the blob's is compared as git would store it, last");
		unbroken.Of("ls-files").Should().HaveCount(
			5,
			"the index, the marks, the ignored files and what the .gitignore files alone ignore are each listed, and "
				+ "edited/ and sub/, which that last listing gives with what they hold, are listed against no index");

		for (int place = 0; place < unbroken.Calls.Count; place++)
		{
			int made = 0;
			int fails = place;
			RecordingGit git = new(real) { Answer = _ => made++ == fails ? planted : null };

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(planted, $"call {place} failed: {unbroken.Calls[place].Line}");
		}
	}

	// The second worktree: its own .git is a folder inside another checkout, so git is asked first whether that folder
	// is a repository, and an ignored folder in it holds a tracked file, which is decided by a listing of its own.
	private async Task EachCallOfARepositoryInsideACheckoutFailsAsync(PersonsGit real, CommandResult planted)
	{
		string root = await RepositoryInsideACheckoutAsync(real);
		RecordingGit unbroken = new(real);
		CommandResult whole = await WorktreeGit.StatusAsync(unbroken, root, TestContext.Current.CancellationToken);
		whole.Should().Be(new CommandResult(0, string.Empty, string.Empty));
		unbroken.Calls[0].Line.Should().Be(
			$"-C|{root}|{Options}--git-dir=.git|rev-parse|--git-dir", "the .git folder is asked about first of all");
		unbroken.Of("--exclude-per-directory=.gitignore").Should().NotBeEmpty("the .gitignore files alone are asked");

		for (int place = 0; place < unbroken.Calls.Count; place++)
		{
			int made = 0;
			int fails = place;
			RecordingGit git = new(real) { Answer = _ => made++ == fails ? planted : null };

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			CommandResult expected = place == 0
				? new CommandResult(128, string.Empty, $"{root} holds no .git of its own, so its changes can't be read.\n")
				: planted;
			status.Should().Be(expected, $"call {place} failed: {unbroken.Calls[place].Line}");
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task StatusAsync_WorktreeThatNeedsEveryLookup_RunsEachCommandWithTheProtections(bool insideACheckout)
	{
		// Arrange
		PersonsGit real = OwnGit();
		string root = insideACheckout
			? await RepositoryInsideACheckoutAsync(real)
			: await WorktreeThatNeedsEveryLookupAsync(real);
		RecordingGit git = new(real);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		git.Calls.Should().NotBeEmpty().And.AllSatisfy(call =>
		{
			call.Line.Should().StartWith($"-C|{root}|{Options}");
			call.Variables.Should().NotBeNull(call.Line);
			call.Variables!.Split('|').Should().Contain(Variables.Split('|'), call.Line);
		});

		// Each command that reads the index or the worktree sets all seven, at the values that hide nothing here.
		List<(string Line, string? Variables)> readers =
			[.. git.Of("status"), .. git.Of("ls-files"), .. git.Of("check-ignore"), .. git.Of("hash-object")];
		git.Of("status").Should().ContainSingle();
		git.Of("--exclude-per-directory=.gitignore").Should().NotBeEmpty().And.AllSatisfy(
			call => call.Variables!.Split('|').Should()
				.Contain("GIT_LITERAL_PATHSPECS=1", "each path is a name there, never a pattern"));
		git.Of("check-ignore").Should().ContainSingle().Which.Line.Should().Contain("|--no-index|");
		if (insideACheckout)
		{
			git.Calls[0].Line.Should().EndWith("|--git-dir=.git|rev-parse|--git-dir", "the .git folder is asked about");
			git.Of("--exclude-per-directory=.gitignore").Count.Should().BeGreaterThan(
				1, "the folder that holds a tracked file is decided by a listing of its own");
		}
		else
		{
			git.Of("ls-files").Should().HaveCount(
				5, "a file only info/exclude names is asked of the .gitignore files alone, and two folders against no index");
			git.Of("--exclude-per-directory=.gitignore").Should().HaveCount(2);

			// The marked .gitignore, then every unmarked plain file git's status didn't list, as it is, and then the
			// one whose bytes aren't the blob's, as git would store it.
			git.Of("hash-object").Select(call => call.Line[$"-C|{root}|{Options}".Length..]).Should().Equal(
				"hash-object|--|marked/.gitignore",
				"hash-object|--no-filters|--|.gitattributes|.gitignore|crlf.txt|edited/kept.txt|one.txt|sub/kept.txt",
				"hash-object|--|crlf.txt");
		}

		// The listings against an index that holds nothing name it in their variables, and no file is at that name.
		const string Index = "GIT_INDEX_FILE=";
		List<string> noIndex = [.. git.Of("--exclude-per-directory=.gitignore")
			.SelectMany(call => call.Variables!.Split('|'))
			.Where(variable => variable.StartsWith(Index, StringComparison.Ordinal))
			.Select(variable => variable[Index.Length..])];
		noIndex.Should().NotBeEmpty("a folder listed with what it holds is asked about once more")
			.And.OnlyContain(index => !Path.Exists(index), "the listing reads and writes no index")
			.And.OnlyContain(
				index => Path.GetDirectoryName(index) == GateFolder.Cache(),
				"the index is named directly in the person's cache folder, never in the temporary one");

		bool windows = OperatingSystem.IsWindows();
		foreach ((string line, string? variables) in readers)
		{
			Dictionary<string, string> settings = SettingsOf(variables);
			settings.Should().Contain("core.excludesFile", string.Empty, line)
				.And.Contain("core.fileMode", windows ? "false" : "true", line)
				.And.Contain("core.trustctime", "true", line)
				.And.Contain("core.checkStat", "default", line)
				.And.Contain("core.untrackedCache", "false", line)
				.And.Contain("core.ignoreCase", windows || OperatingSystem.IsMacOS() ? "true" : "false", line)
				.And.Contain("core.symlinks", windows ? "false" : "true", line);
		}
	}

	// git itself adds no such entry, but an index is a file a job's commands can write: a path with such a part leads
	// out of the submodule's own place, back to the worktree or above it.
	[Theory]
	[InlineData("")]
	[InlineData(".")]
	[InlineData("..")]
	[InlineData("../other")]
	[InlineData("./lib")]
	[InlineData("lib/.")]
	[InlineData("lib/../lib")]
	[InlineData("lib//inner")]
	[InlineData("lib/")]
	[InlineData("/lib")]
	[InlineData("lib;../other")]
	[InlineData(".;..")]
	[InlineData("..", true)]
	public async Task StatusAsync_SubmodulePathWithAnEmptyOrDotPart_IsRefusedOnce(string listed, bool inLib = false)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(listed);
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		string root = Path.Combine(_folder.Path, "repo");
		string lib = Path.Combine(root, "lib");
		Directory.CreateDirectory(Path.Combine(root, ".git"));
		Directory.CreateDirectory(Path.Combine(lib, ".git"));
		string asked = inLib ? lib : root;
		string crafted = string.Concat(listed.Split(';').Select(path => $"160000 {Id} 0\t{path}\0"));
		int made = 0;
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => ++made > 50 ? throw new InvalidOperationException("The status goes round for ever.")
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("--stage") && args[1] == asked ? new CommandResult(0, crafted, string.Empty)
				: args.Contains("--stage") && args[1] == root ? new CommandResult(0, $"160000 {Id} 0\tlib\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty,
			$"{asked} has a submodule whose path has an empty, \".\" or \"..\" part, so its changes can't be read.\n"));
		git.Calls.Should().NotBeEmpty();
		if (inLib)
		{
			git.Of("status").Should().NotContain(call => call.Line.StartsWith($"-C|{lib}|", StringComparison.Ordinal));
		}
		else
		{
			git.Of("status").Should().BeEmpty();
			git.Calls.Should().OnlyContain(call => call.Line.StartsWith($"-C|{root}|", StringComparison.Ordinal));
		}
	}

	[Theory]
	[InlineData("..lib")]
	[InlineData("lib..")]
	[InlineData("...")]
	[InlineData(".lib/inner")]
	public async Task StatusAsync_SubmodulePathThatOnlyLooksLikeADotPart_AsksTheSubmodule(string path)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(path);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows drops the dots a folder's name ends in.");
		string root = Path.Combine(_folder.Path, "repo");
		string place = Path.Combine([root, .. path.Split('/')]);
		Directory.CreateDirectory(Path.Combine(root, ".git"));
		Directory.CreateDirectory(Path.Combine(place, ".git"));
		int made = 0;
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => ++made > 50 ? throw new InvalidOperationException("The status goes round for ever.")
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("--stage") && args[1] == root
					? new CommandResult(0, $"160000 3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6 0\t{path}\0", string.Empty)
				: args.Contains("status") && args[1] == place ? new CommandResult(0, " M one.txt\n", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, $" M {path}\n", string.Empty));
	}

	// The sandbox puts empty files, links to /dev/null and empty folders at protected names in a worktree while a
	// command runs there. A status reports them as git does, each once.
	[Theory]
	[InlineData("two files and a folder with a file", "?? .bashrc\n?? .claude/\n?? .gitconfig\n")]
	[InlineData("only an empty folder", "")]
	public async Task StatusAsync_OnlyTheSandboxsPlaceholders_AnswersAsBefore(string placeholders, string expected)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "A placeholder is a link to /dev/null.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		if (placeholders == "only an empty folder")
		{
			Directory.CreateDirectory(Path.Combine(root, ".vscode"));
		}
		else
		{
			await WriteAsync(root, ".bashrc", string.Empty);
			File.CreateSymbolicLink(Path.Combine(root, ".gitconfig"), "/dev/null");
			await WriteAsync(root, ".claude/settings.json", string.Empty);
		}

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be(expected);
	}

	// The ignored files are judged by a command that takes them as arguments, and the operating system takes only so
	// many: they go in batches, and each batch is judged.
	[Fact]
	public async Task StatusAsync_MoreIgnoredFilesThanOneCommandTakes_JudgesEveryFile()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes no path this long.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string deep = string.Join('/', "abcd".Select(letter => new string(letter, 200)));
		await CommitFileAsync(git, root, ".gitignore", "*.log\n");

		// A committed file beside them, so git lists each file and never the folder as one path.
		await CommitFileAsync(git, root, $"{deep}/kept.txt", "kept\n");
		await ExcludeAsync(git, root, "*.log");
		await ExcludeAsync(git, root, "zz-last.txt");
		List<string> logs = [.. Enumerable.Range(0, 10_000).Select(number => $"{deep}/{number:D5}.log")];
		foreach (string log in logs)
		{
			await File.WriteAllBytesAsync(Path.Combine(root, log), [], TestContext.Current.CancellationToken);
		}

		await WriteAsync(root, "zz-last.txt", "notes\n");
		logs.Sum(log => log.Length).Should().BeGreaterThanOrEqualTo(8_000_000);
		string.CompareOrdinal(logs[^1], "zz-last.txt").Should().BeNegative("the file sorts after every log");
		(await PlainStatusAsync(git, root)).Should().BeEmpty();

		// One command can't take them all: the runner answers 127 for a program that couldn't be started.
		CommandResult atOnce = await git.RunAsync(
			["-C", root, "check-ignore", .. logs], TestContext.Current.CancellationToken);
		atOnce.ExitCode.Should().Be(127, atOnce.Error);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be("?? zz-last.txt\n");
	}

	// The runner reads git's output as UTF-8, so such a name can't be handed back to git as it was: what git would
	// answer about the name it gets instead says nothing about the file. Only a folder above it with a UTF-8 path
	// that a committed .gitignore ignores can vouch for it, and none does here.
	[Theory]
	[InlineData("at the root, where info/exclude names it", "li\uFFFDb")]
	[InlineData("in bin/, which only info/exclude names", "bin/li\uFFFDb")]
	[InlineData("in bin/, which only an untracked root .gitignore names", "bin/li\uFFFDb")]
	[InlineData("in sub/, where the committed root .gitignore names the file itself", "sub/li\uFFFDb")]
	[InlineData(
		"in src/bin/, which only an untracked src/.gitignore names, with info/exclude naming src/", "src/bin/li\uFFFDb")]
	[InlineData(
		"in src/, where the committed root .gitignore names the file itself, with info/exclude naming src/",
		"src/li\uFFFDb")]
	[InlineData("in src/bin/ beside a tracked file, which only an untracked src/.gitignore names", "src/bin/li\uFFFDb")]
	[InlineData(
		"in src/ beside a tracked file, where the committed root .gitignore names every file in it", "src/li\uFFFDb")]
	[InlineData(
		"in sub/, which info/exclude names, and in bin/, which the committed root .gitignore ignores", "sub/li\uFFFDb")]
	public async Task StatusAsync_HiddenFileWithANameThatIsNotUtf8_IsNotClean(string place, string path)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(place);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The file is made by a shell.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string folder = string.Empty;
		switch (place)
		{
			case "at the root, where info/exclude names it":
				await ExcludeAsync(git, root, "li*");
				break;
			case "in bin/, which only info/exclude names":
				folder = "bin";
				await ExcludeAsync(git, root, "bin/");
				break;
			case "in bin/, which only an untracked root .gitignore names":
				folder = "bin";
				await WriteAsync(root, ".gitignore", "bin/\n");
				break;
			case "in src/bin/, which only an untracked src/.gitignore names, with info/exclude naming src/":
				// The first answer for src/bin/ is info/exclude's, and the .gitignore files alone ignore it by a rule no
				// commit holds.
				folder = "src/bin";
				await ExcludeAsync(git, root, "src/");
				await WriteAsync(root, "src/.gitignore", "bin/\n");
				break;
			case "in src/, where the committed root .gitignore names the file itself, with info/exclude naming src/":
				// The .gitignore files alone ignore the file, and so list it for its folder, which no rule ignores.
				folder = "src";
				await ExcludeAsync(git, root, "src/");
				await CommitFileAsync(git, root, ".gitignore", "li*\n");
				break;
			case "in src/bin/ beside a tracked file, which only an untracked src/.gitignore names":
				// git lists what src/bin/ holds, since the index names a file there. However the folder is decided
				// then, the rule that ignores it is in a .gitignore no commit holds.
				folder = "src/bin";
				await CommitFileAsync(git, root, "src/bin/kept.txt", "kept\n");
				await ExcludeAsync(git, root, "src/");
				await WriteAsync(root, "src/.gitignore", "bin/\n");
				break;
			case "in src/ beside a tracked file, where the committed root .gitignore names every file in it":
				// Every file in src/ is ignored, the tracked one's name included, and the folder itself never is.
				folder = "src";
				await CommitFileAsync(git, root, ".gitignore", "li*\n");
				await WriteAsync(root, "src/li-kept.txt", "kept\n");
				await GitAsync(git, root, "add", "--force", "src/li-kept.txt");
				await GitAsync(git, root, "commit", "-m", "src/li-kept.txt");
				await ExcludeAsync(git, root, "src/");
				break;
			case "in sub/, which info/exclude names, and in bin/, which the committed root .gitignore ignores":
				// git lists the file in bin/ first, and the committed rule on that folder vouches for it alone.
				folder = "sub";
				await CommitFileAsync(git, root, "sub/kept.txt", "kept\n");
				await CommitFileAsync(git, root, ".gitignore", "bin/\n");
				await ExcludeAsync(git, root, "sub/li*");
				await NotUtf8Async(root, "bin", "printf 'out\\n' > \"$0/$1/$(printf 'li\\377b')\"");
				break;
			default:
				// The rule is a commit's, but it's on the file's own name, which can't be asked about.
				folder = "sub";
				await CommitFileAsync(git, root, "sub/kept.txt", "kept\n");
				await CommitFileAsync(git, root, ".gitignore", "li*\n");
				break;
		}

		try
		{
			await NotUtf8Async(root, folder, "printf 'notes\\n' > \"$0/$1/$(printf 'li\\377b')\"");
			Directory.EnumerateFiles(Path.Combine(root, folder)).Should().Contain(
				file => Path.GetFileName(file).StartsWith("li", StringComparison.Ordinal)
					&& !Path.GetFileName(file).EndsWith(".txt", StringComparison.Ordinal),
				"the file is there");
			(await PlainStatusAsync(git, root)).Should().NotContain("li").And.NotContain("bin", "the rule hides the file")
				.And.NotContain("src", "the rule hides the file");

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(new CommandResult(
				128, string.Empty,
				$"{root} has an untracked file whose path isn't UTF-8 ({path}), so its changes can't be read.\n"));
		}
		finally
		{
			await RemoveNotUtf8Async(root);
		}
	}

	// ab.log is what the name "a[b].log" names when it's read as a pattern.
	[Theory]
	[MemberData(nameof(AwkwardFileNames.All), MemberType = typeof(AwkwardFileNames))]
	public async Task StatusAsync_HiddenFileWithAnAwkwardName_ReportsOrRefusesItByName(string name)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "ab.log");
		await ExcludeAsync(git, root, "*.log");
		try
		{
			await AwkwardFileNames.WriteAsync(root, name, "notes\n");
			(await PlainStatusAsync(git, root)).Should().BeEmpty("info/exclude hides the file from a plain status");

			RecordingGit recorded = new(git);

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(recorded, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(AwkwardFileNames.IsUtf8(name)
				? new CommandResult(0, $"?? {name}\n", string.Empty)
				: new CommandResult(
					128, string.Empty,
					$"{root} has an untracked file whose path isn't UTF-8 (li\uFFFDb.log), so its changes can't be read."
						+ "\n"));

			// A file git finds no rule for is reported too, so the status alone doesn't show that git was asked about the
			// file itself. The same question, asked again, names the rule that hides it.
			recorded.Of("check-ignore").Should().HaveCount(AwkwardFileNames.IsUtf8(name) ? 1 : 0);
			foreach ((string line, _) in recorded.Of("check-ignore"))
			{
				(await git.RunAsync(line.Split('|'), TestContext.Current.CancellationToken))
					.Output.Should().Contain(":*.log\t", "info/exclude's rule hides the file");
			}
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(root);
		}
	}

	// A line break or a terminal escape in a name would forge a line of the refusal. In the rows for the asked worktree's
	// own path it lies in a folder with such a name, and in the others only the name in it is odd.
	[Theory]
	[InlineData(
		"a file at the root",
		"/repo has an untracked file whose path isn't UTF-8 (li\uFFFDb  [31mPASS.log), so its changes can't be read.")]
	[InlineData(
		"a file beside a tracked one",
		"/repo has an untracked file whose path isn't UTF-8 (sub/li\uFFFDb  [31mPASS.log), so its changes can't be read.")]
	[InlineData(
		"a submodule that is no repository",
		"/repo/lib  [31mPASS is no repository of its own, so its changes can't be read.")]
	[InlineData(
		"a file in a submodule",
		"/repo/lib  [31mPASS has an untracked file whose path isn't UTF-8 (li\uFFFDb  [31mPASS.log), so its changes can't "
			+ "be read.")]
	[InlineData(
		"asked: no .git of its own",
		"/odd  [31mfolder/repo/inner holds no .git of its own, so its changes can't be read.")]
	[InlineData(
		"asked: core.worktree",
		"/odd  [31mfolder/repo's top-level folder is another one (core.worktree), so its changes can't be read.")]
	[InlineData(
		"asked: a submodule's path with a .. part",
		"/odd  [31mfolder/repo has a submodule whose path has an empty, \".\" or \"..\" part, so its changes can't be "
			+ "read.")]
	[InlineData(
		"asked: a submodule's path that isn't UTF-8",
		"/odd  [31mfolder/repo has a submodule whose path isn't UTF-8, so its changes can't be read.")]
	[InlineData(
		"asked: a submodule's path with a backslash",
		"/odd  [31mfolder/repo has a submodule whose path has a part with a backslash or a colon, so its changes can't be "
			+ "read.")]
	[InlineData(
		"asked: a filter's name",
		"/odd  [31mfolder/repo's git config names a filter whose name isn't UTF-8, so it can't be turned off.")]
	[InlineData(
		"asked: too few answers of check-ignore",
		"/odd  [31mfolder/repo's ignore rules weren't answered for every file, so its changes can't be read.")]
	[InlineData(
		"a submodule's folder that holds a file and no .git",
		"/repo/lib  [31mPASS is no repository of its own, so its changes can't be read.")]
	[InlineData(
		"asked: a tracked file whose path isn't UTF-8",
		"/odd  [31mfolder/repo has a tracked file whose path isn't UTF-8 (li\uFFFDb  [31mPASS.log), so its changes can't "
			+ "be read.")]
	[InlineData(
		"asked: a conversion in the config",
		"/odd  [31mfolder/repo sets a git conversion outside a committed .gitattributes (core.autocrlf), so its changes "
			+ "can't be read.")]
	[InlineData(
		"asked: a git that never answers",
		"git didn't answer in time in <tmp>/odd  [31mfolder/repo, so its changes can't be read.")]
	[InlineData(
		"asked: a blank cache folder",
		"The person's cache folder is missing (no home folder), so <tmp>/odd  [31mfolder/repo's changes can't be read.")]
	[InlineData(
		"asked: a tracked path that can't be looked at",
		"/odd  [31mfolder/repo has a tracked path that can't be looked at (li  [31m<300 x>), so its changes can't be "
			+ "read.")]
	[InlineData(
		"asked: a blank place of info/attributes",
		"git rev-parse printed no path for <tmp>/odd  [31mfolder/repo's info/attributes, so its changes can't be read.")]
	[InlineData(
		"asked: a folder whose path isn't UTF-8",
		"/odd  [31mfolder/repo has a folder whose path isn't UTF-8 (li\uFFFDb  [31mPASS), so its changes can't be read.")]
	public async Task StatusAsync_RefusalNamingAPathWithHiddenCharacters_ShowsThemAsSpaces(string row, string shown)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(shown);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name with a line break.");
		const string OddFile = "li\uFFFDb\n\u001b[31mPASS.log";
		const string Submodule = "lib\n\u001b[31mPASS";
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		ProcessCommandRunner real = new("git");
		string above = row.StartsWith("asked: ", StringComparison.Ordinal)
			? AwkwardFileNames.MakeHiddenFolder(_folder.Path)
			: _folder.Path;
		string root = await NewRepositoryAsync(real, Path.Combine(above, "repo"), "one.txt");
		string asked = root;
		bool windows = false;
		TimeSpan? limit = null;
		string cache = GateFolder.Cache();
		Func<IReadOnlyList<string>, CommandResult?> answer = _ => null;
		Func<IReadOnlyList<string>, bool> waits = _ => false;
		try
		{
			switch (row)
			{
				case "a submodule's folder that holds a file and no .git":
					await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{Id},{Submodule}");
					await WriteAsync(Path.Combine(root, Submodule), "new.cs", "new\n");
					break;
				case "asked: a tracked file whose path isn't UTF-8":
					await AwkwardFileNames.WriteAsync(root, OddFile, "committed\n");
					(await new ProcessCommandRunner("sh").RunAsync(
						["-c", "git -C \"$0\" add -A && git -C \"$0\" commit -q -m odd", root],
						TestContext.Current.CancellationToken)).ExitCode.Should().Be(0);
					break;
				case "asked: a conversion in the config":
					await GitAsync(real, root, "config", "core.autocrlf", "input");
					break;
				case "asked: a git that never answers":
					limit = TimeSpan.FromMilliseconds(200);
					waits = args => args.Contains("status");
					break;
				case "asked: a blank cache folder":
					cache = " ";
					break;
				case "asked: a tracked path that can't be looked at":
					// One part of the name is longer than a file system takes, so the look at it shows nothing.
					answer = args => args.Contains("--stage")
						? new CommandResult(0, $"100644 {Id} 0\tli\n\u001b[31m{new string('x', 300)}\0", string.Empty)
						: null;
					break;
				case "asked: a blank place of info/attributes":
					answer = args => args.Contains("info/attributes") && !args.Contains("--path-format=absolute")
						? new CommandResult(0, "\n", string.Empty)
						: null;
					break;
				case "asked: a folder whose path isn't UTF-8":
					Assert.SkipUnless(
						await AwkwardFileNames.TryWriteAsync(_outside.Path, "li\uFFFDb", "probe\n"),
						"This file system refuses a name that isn't UTF-8.");
					await NotUtf8Async(
						root, string.Empty,
						"d=\"$0/li$(printf '\\377')b$(printf '\\n\\033')[31mPASS/.git\"; "
							+ "mkdir -p \"$d\" && echo new > \"$d/new.cs\"");
					break;
				case "a file at the root":
					await ExcludeAsync(real, root, "li*");
					await AwkwardFileNames.WriteAsync(root, OddFile, "notes\n");
					break;
				case "a file beside a tracked one":
					await CommitFileAsync(real, root, "sub/kept.txt", "kept\n");
					await ExcludeAsync(real, root, "sub/li*");
					await AwkwardFileNames.WriteAsync(Path.Combine(root, "sub"), OddFile, "notes\n");
					break;
				case "a submodule that is no repository":
					await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{Id},{Submodule}");
					Directory.CreateDirectory(Path.Combine(root, Submodule, ".git"));
					break;
				case "a file in a submodule":
					string lib = await NewRepositoryAsync(real, Path.Combine(root, Submodule), "one.txt");
					string head = (await GitAsync(real, lib, "rev-parse", "HEAD")).Trim();
					await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},{Submodule}");
					await ExcludeAsync(real, lib, "li*");
					await AwkwardFileNames.WriteAsync(lib, OddFile, "notes\n");
					break;
				case "asked: no .git of its own":
					asked = Directory.CreateDirectory(Path.Combine(root, "inner")).FullName;
					break;
				case "asked: core.worktree":
					string copy = Directory.CreateDirectory(Path.Combine(_outside.Path, "copy")).FullName;
					await GitAsync(real, root, "config", "core.worktree", copy);
					break;
				case "asked: a submodule's path with a .. part":
					answer = args => args.Contains("--stage")
						? new CommandResult(0, $"160000 {Id} 0\tlib/../..\0", string.Empty)
						: null;
					break;
				case "asked: a submodule's path that isn't UTF-8":
					await IndexEntryNotUtf8Async(root, "160000", Id);
					break;
				case "asked: a submodule's path with a backslash":
					windows = true;
					await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{Id},lib\\inner");
					break;
				case "asked: a filter's name":
					await _planted.FilterNotUtf8Async(real, root, "one.txt", committed: true);
					break;
				default:
					await ExcludeAsync(real, root, "hidden.txt");
					await WriteAsync(root, "hidden.txt", "notes\n");
					answer = args => args.Contains("check-ignore")
						? new CommandResult(0, string.Empty, string.Empty)
						: null;
					break;
			}

			RecordingGit git = new(real) { Always = Utf8Locale, Answer = answer, Waits = waits };

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(
				git, asked, windows, limit, TimeProvider.System, cache, TestContext.Current.CancellationToken);

			// Assert
			// A refusal starts with the path it names, but the two whose path is where <tmp> stands.
			// The long name is written out here, whole, where a row's text has "<300 x>".
			string error = shown.Contains("<tmp>", StringComparison.Ordinal)
				? shown.Replace("<tmp>", _folder.Path, StringComparison.Ordinal)
				: _folder.Path + shown;
			error = error.Replace("<300 x>", new string('x', 300), StringComparison.Ordinal);
			status.Should().Be(new CommandResult(128, string.Empty, error + "\n"));
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(root);
			await RemoveNotUtf8Async(root);
			await AwkwardFileNames.RemoveNotUtf8Async(_outside.Path);
		}
	}

	// Build output can hold such names. Inside a folder a committed .gitignore ignores, the file is ignored whatever
	// its name: the nearest folder above it whose own path is UTF-8 is asked about in its place.
	[Theory]
	[InlineData("in bin/", "")]
	[InlineData("in bin/deep/", "")]
	[InlineData("in a folder of bin/ whose own name isn't UTF-8", "")]
	[InlineData("in sub/out/, beside a committed sub/kept.txt", "")]
	[InlineData("in bin/, with a file info/exclude names at the root", "?? notes.txt\n")]
	[InlineData("in bin/, beside a committed bin/kept.txt", "")]
	[InlineData("in src/bin/, with info/exclude naming src/", "")]
	[InlineData("in src/bin/deep/, with info/exclude naming src/", "")]
	[InlineData("in src/bin/, beside a tracked src/bin/kept.txt, with info/exclude naming src/", "")]
	[InlineData("in src/bin/, beside a tracked src/bin/kept.txt and a .gitignore, with info/exclude naming src/", "")]
	[InlineData("in src/bin/deep/, beside a tracked src/bin/deep/kept.txt, with info/exclude naming src/", "")]
	[InlineData("in src/bin/, above a tracked src/bin/pkg/kept.txt, with info/exclude naming src/", "")]
	public async Task StatusAsync_NameThatIsNotUtf8InAFolderACommittedGitignoreIgnores_StaysIgnored(
		string place, string expected)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(place);
		ArgumentNullException.ThrowIfNull(expected);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The file is made by a shell.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt", "sub/kept.txt");
		await CommitFileAsync(git, root, ".gitignore", "bin/\nsub/out/\n");
		const string File = "printf 'notes\\n' > \"$0/$1/$(printf 'li\\377b')\"";
		int files = 1;

		// The tracked file an ignored folder below src/ holds, added by force. git then lists what that folder holds
		// and never the folder alone, though the committed rule ignores it all the same.
		string? tracked = place switch
		{
			_ when !place.EndsWith("with info/exclude naming src/", StringComparison.Ordinal) => null,
			_ when place.Contains("src/bin/deep/kept.txt", StringComparison.Ordinal) => "src/bin/deep/kept.txt",
			_ when place.Contains("src/bin/pkg/kept.txt", StringComparison.Ordinal) => "src/bin/pkg/kept.txt",
			_ when place.Contains("src/bin/kept.txt", StringComparison.Ordinal) => "src/bin/kept.txt",
			_ => null,
		};
		if (tracked is not null)
		{
			await WriteAsync(root, tracked, "kept\n");
			await GitAsync(git, root, "add", "--force", tracked);
			await GitAsync(git, root, "commit", "-m", tracked);
			files++;
		}

		if (place.EndsWith("bin/kept.txt", StringComparison.Ordinal))
		{
			// The folder that stands in for the file holds a tracked file, so with the index asked it gets no rule.
			await WriteAsync(root, "bin/kept.txt", "kept\n");
			await GitAsync(git, root, "add", "--force", "bin/kept.txt");
			await GitAsync(git, root, "commit", "-m", "bin/kept.txt");
			files++;
		}

		try
		{
			switch (place)
			{
				case "in src/bin/, beside a tracked src/bin/kept.txt, with info/exclude naming src/":
				case "in src/bin/, above a tracked src/bin/pkg/kept.txt, with info/exclude naming src/":
					await ExcludeAsync(git, root, "src/");
					await NotUtf8Async(root, "src/bin", File);
					break;
				case "in src/bin/, beside a tracked src/bin/kept.txt and a .gitignore, with info/exclude naming src/":
					// git reads no .gitignore inside a folder it ignores, so this one stops no committed rule.
					await ExcludeAsync(git, root, "src/");
					await WriteAsync(root, "src/bin/.gitignore", "*\n");
					files++;
					await NotUtf8Async(root, "src/bin", File);
					break;
				case "in src/bin/deep/, beside a tracked src/bin/deep/kept.txt, with info/exclude naming src/":
					// The folder that stands in for the file lies below the ignored one, and both hold the tracked file.
					await ExcludeAsync(git, root, "src/");
					await NotUtf8Async(root, "src/bin/deep", File);
					break;
				case "in bin/deep/":
					await NotUtf8Async(root, "bin/deep", File);
					break;
				case "in a folder of bin/ whose own name isn't UTF-8":
					await NotUtf8Async(
						root,
						"bin",
						"mkdir \"$0/$1/$(printf 'd\\377')\" && printf 'out\\n' > \"$0/$1/$(printf 'd\\377')/out.txt\"");
					break;
				case "in sub/out/, beside a committed sub/kept.txt":
					await NotUtf8Async(root, "sub/out", File);
					break;
				case "in src/bin/, with info/exclude naming src/":
					// git stops at src/, so the first answer for src/bin/ is info/exclude's and not the committed rule's.
					await ExcludeAsync(git, root, "src/");
					await NotUtf8Async(root, "src/bin", File);
					break;
				case "in src/bin/deep/, with info/exclude naming src/":
					await ExcludeAsync(git, root, "src/");
					await NotUtf8Async(root, "src/bin/deep", File);
					break;
				default:
					await NotUtf8Async(root, "bin", File);
					break;
			}

			if (expected.Length > 0)
			{
				await ExcludeAsync(git, root, "notes.txt");
				await WriteAsync(root, "notes.txt", "notes\n");
			}

			// .NET can't name such a file, so a shell counts the files in the ignored folders.
			CommandResult there = await new ProcessCommandRunner("sh").RunAsync(
				["-c", "find \"$0/bin\" \"$0/sub/out\" \"$0/src\" -type f 2>/dev/null | grep -c .", root],
				TestContext.Current.CancellationToken);
			there.Output.Trim().Should().Be(files.ToString(CultureInfo.InvariantCulture), "the file is there");
			(await PlainStatusAsync(git, root)).Should().BeEmpty();

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(new CommandResult(0, expected, string.Empty));
		}
		finally
		{
			await RemoveNotUtf8Async(root);
		}
	}

	// check-ignore answers one line for each file it's asked about. An answer with fewer says nothing of the others,
	// which is no reason to take them as hidden.
	[Theory]
	[InlineData(".gitignore:1:*.log\t./a.log\n", 0)]
	[InlineData("", 0)]
	[InlineData("", 1)]
	public async Task StatusAsync_CheckIgnoreAnswersForFewerFiles_Fails(string answer, int exitCode)
	{
		// Arrange
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		string root = Path.Combine(_folder.Path, "repo");
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("check-ignore") ? new CommandResult(exitCode, answer, string.Empty)
				: args.Contains("--stage") ? new CommandResult(0, $"100644 {Id} 0\t.gitignore\0", string.Empty)
				: args.Contains("--others") ? new CommandResult(0, "a.log\0b.log\0", string.Empty)
				: args.Contains("-v") ? new CommandResult(0, "H .gitignore\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, $"{root}'s ignore rules weren't answered for every file, so its changes can't be read.\n"));
		git.Of("check-ignore").Should().ContainSingle("the answer that came short is the scripted one");
	}

	// More paths than one command takes are asked about in batches. A batch that fails found nothing out about its
	// paths, whichever batch it is.
	[Theory]
	[InlineData("check-ignore")]
	[InlineData("--exclude-per-directory=.gitignore")]
	public async Task StatusAsync_OnlyALaterBatchFails_FailsWithGitsError(string command)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(command);
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		CommandResult planted = new(128, string.Empty, "fatal: planted\n");
		string root = Path.Combine(_folder.Path, "repo");
		await WriteAsync(root, ".gitignore", "*.log\n");
		string names = string.Concat(Enumerable.Range(0, 10_000).Select(
			number => number.ToString("D5", CultureInfo.InvariantCulture) + new string('a', 791) + ".log\0"));
		names.Length.Should().Be(10_000 * 801, "each name is 800 characters");

		// With the committed rule's answer the files stay hidden at once. With info/exclude's, each is asked of the
		// .gitignore files alone, which name it too.
		string source = command == "check-ignore" ? ".gitignore" : ".git/info/exclude";
		int asked = 0;
		int given = 0;
		List<int> exitCodes = [];
		CommandResult Batch(IReadOnlyList<string> args, CommandResult answer)
		{
			if (!args.Contains(command))
			{
				return answer;
			}

			asked++;
			CommandResult result = asked == 2 ? planted : answer;
			given += asked == 2 ? 1 : 0;
			exitCodes.Add(result.ExitCode);
			return result;
		}

		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("check-ignore")
					? Batch(args, new CommandResult(
						0,
						string.Concat(args.SkipWhile(arg => arg != "--").Skip(1).Select(path => $"{source}:1:*.log\t{path}\n")),
						string.Empty))
				: args.Contains("--exclude-per-directory=.gitignore")
					? Batch(args, new CommandResult(
						0, string.Concat(args.SkipWhile(arg => arg != "--").Skip(1).Select(path => path + "\0")), string.Empty))
				: args.Contains("--stage") ? new CommandResult(0, $"100644 {Id} 0\t.gitignore\0", string.Empty)
				: args.Contains("--others") ? new CommandResult(0, names, string.Empty)
				: args.Contains("-v") ? new CommandResult(0, "H .gitignore\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(planted);
		given.Should().Be(1, "the planted failure was given once");
		exitCodes.Should().Equal([0, 128], "the first batch succeeded, and nothing was asked after the one that failed");
	}

	// hash-object answers one id for each marked .gitignore it's given. A file it gave no id for wasn't compared, so
	// it counts as changed and its rules hide nothing, while the ones it did answer for are judged by their ids.
	[Theory]
	[InlineData("only the first file's id", "?? sub/b.log| M .gitignore| M sub/.gitignore")]
	[InlineData("no line", "?? a.log|?? sub/b.log| M .gitignore| M sub/.gitignore")]
	public async Task StatusAsync_HashObjectAnswersForFewerFiles_ReportsWhatTheOthersHide(string answer, string lines)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(lines);
		const string Root = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		const string Sub = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
		string root = Path.Combine(_folder.Path, "repo");

		// Both are on disk, since only a marked .gitignore that is there is hashed.
		await WriteAsync(root, ".gitignore", "*.log\n");
		await WriteAsync(root, "sub/.gitignore", "*.log\n");
		string ids = answer == "no line" ? string.Empty : Root + "\n";
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("hash-object") ? new CommandResult(0, ids, string.Empty)
				: args.Contains("check-ignore")
					? new CommandResult(0, ".gitignore:1:*.log\t./a.log\nsub/.gitignore:1:*.log\t./sub/b.log\n", string.Empty)
				: args.Contains("--stage")
					? new CommandResult(0, $"100644 {Root} 0\t.gitignore\0" + $"100644 {Sub} 0\tsub/.gitignore\0", string.Empty)
				: args.Contains("--others") ? new CommandResult(0, "a.log\0sub/b.log\0", string.Empty)
				: args.Contains("-v") ? new CommandResult(0, "h .gitignore\0h sub/.gitignore\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().BeEquivalentTo(lines.Split('|'));
		git.Of("hash-object").Should().ContainSingle("the answer that came short is the scripted one");
	}

	// core.worktree makes git answer for another folder than the one it runs in, and a job's commands can write it:
	// with a clean copy of the committed files there, git calls the worktree clean whatever it holds.
	[Theory]
	[InlineData("in the repository's own config")]
	[InlineData("in a linked worktree's config.worktree")]
	[InlineData("in the config of a populated submodule")]
	public async Task StatusAsync_CoreWorktreeNamingAnotherFolder_IsRefused(string where)
	{
		// Arrange
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string copy = Path.Combine(_outside.Path, "copy");
		await WriteAsync(copy, "one.txt", "one.txt\n");

		// The folder that holds the edit and whose config names the copy, and the one the status is asked for.
		string folder = root;
		string asked = root;
		string error = "'s top-level folder is another one (core.worktree), so its changes can't be read.\n";
		switch (where)
		{
			case "in the repository's own config":
				await GitAsync(real, root, "config", "core.worktree", copy);
				break;
			case "in a linked worktree's config.worktree":
				folder = asked = Path.Combine(_folder.Path, "linked");
				await GitAsync(real, root, "worktree", "add", folder, "-b", "feature/7-x");
				await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
				await GitAsync(real, folder, "config", "--worktree", "core.worktree", copy);
				break;
			default:
				folder = await NewRepositoryAsync(real, Path.Combine(root, "lib"), "one.txt");
				string head = (await GitAsync(real, folder, "rev-parse", "HEAD")).Trim();
				await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
				await GitAsync(real, root, "commit", "-m", "lib");
				await GitAsync(real, folder, "config", "core.worktree", copy);
				error = " is no repository of its own, so its changes can't be read.\n";
				break;
		}

		await WriteAsync(folder, "one.txt", "edited\n");
		(await PlainStatusAsync(real, folder)).Should().BeEmpty("git answers for the clean copy");
		(await PlainStatusAsync(real, asked)).Should().BeEmpty();
		RecordingGit git = new(real);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, asked, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(128, string.Empty, folder + error));
		git.Calls.Should().NotBeEmpty();
		git.Of("status").Should().BeEmpty();
	}

	// The setting alone is no reason to refuse: git is asked where the top is, and here it's the folder itself.
	[Theory]
	[InlineData("the folder's full path")]
	[InlineData("a path relative to the git dir")]
	public async Task StatusAsync_CoreWorktreeNamingItsOwnFolder_AnswersAsBefore(string named)
	{
		// Arrange
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		await GitAsync(git, root, "config", "core.worktree", named == "the folder's full path" ? root : "..");
		await WriteAsync(root, "one.txt", "edited\n");
		(await PlainStatusAsync(git, root)).Should().Be(" M one.txt\n");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, " M one.txt\n", string.Empty));
	}

	// Other settings a job's commands can write make git compare less, or look less closely, so that a change doesn't
	// show. The status sets each to the value that hides nothing, after whatever the config holds.
	[Theory]
	[InlineData("core.fileMode", "false", "true", " M one.txt\n")]
	[InlineData("core.trustctime", "false", "true", " M one.txt\n")]
	[InlineData("core.checkStat", "minimal", "default", " M one.txt\n")]
	[InlineData("core.untrackedCache", "true", "false", "?? notes.txt\n")]
	[InlineData("core.ignoreCase", "true", "false", "?? ONE.txt\n")]
	[InlineData(
		"core.ignoreCase, with a folder a committed .gitignore names in lower case", "true", "false", "?? BIN/\n")]
	[InlineData("core.symlinks", "false", "true", " T link\n")]
	public async Task StatusAsync_SettingThatHidesAChange_ReportsTheChange(
		string row, string hides, string safe, string expected)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no modes and no links, and its names ignore case.");
		string setting = row.Split(',')[0];
		Assert.SkipWhen(setting == "core.ignoreCase" && OperatingSystem.IsMacOS(), "macOS's names ignore case.");
		DateTime old = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"));
		string one = Path.Combine(root, "one.txt");

		// one.txt gets an old last-write time before it's committed, so the index never holds a time git mistrusts for
		// being as new as the index itself.
		await WriteAsync(root, "one.txt", "one.txt\n");
		File.SetLastWriteTimeUtc(one, old);
		await GitAsync(real, root, "add", "one.txt");
		await GitAsync(real, root, "commit", "-m", "one.txt");
		await GitAsync(real, root, "config", setting, hides);
		string[] seen = ["-c", "core.trustctime=true", "-c", "core.checkStat=default", "--no-optional-locks", "status"];
		switch (row)
		{
			case "core.fileMode":
				if (!OperatingSystem.IsWindows())
				{
					File.SetUnixFileMode(one, File.GetUnixFileMode(one) | UnixFileMode.UserExecute);
				}

				break;
			case "core.trustctime":
			case "core.checkStat":
				// Other text of the same length, with the last-write time put back: only the change time tells. git
				// compares times by the second, so the edit is repeated until its second is no longer the commit's.
				string listed = string.Empty;
				for (int tries = 0; tries < 200 && listed.Length == 0; tries++)
				{
					await WriteAsync(root, "one.txt", "ONE.TXT\n");
					File.SetLastWriteTimeUtc(one, old);
					listed = await GitAsync(real, root, [.. seen, "--porcelain"]);
					if (listed.Length == 0)
					{
						await Task.Delay(50, TestContext.Current.CancellationToken);
					}
				}

				listed.Should().Be(" M one.txt\n", "git sees the edit once it trusts the change time and checks it");
				break;
			case "core.untrackedCache":
				// The cache is trusted while the folder's last-write time and size are the ones it holds. An empty
				// folder with a name as long as the file's keeps the size where the file system counts the names.
				await GitAsync(real, root, "config", "core.trustctime", "false");
				await GitAsync(real, root, "config", "core.checkStat", "minimal");
				Directory.CreateDirectory(Path.Combine(root, "notes.dir"));
				Directory.SetLastWriteTimeUtc(root, old);
				await GitAsync(real, root, "status", "--porcelain");
				await GitAsync(real, root, "status", "--porcelain");
				Directory.Delete(Path.Combine(root, "notes.dir"));
				await WriteAsync(root, "notes.txt", "notes\n");
				Directory.SetLastWriteTimeUtc(root, old);
				break;
			case "core.ignoreCase":
				await WriteAsync(root, "ONE.txt", "another file\n");
				break;
			case "core.symlinks":
				// A plain file that holds the link's target is what a checkout writes where links are off.
				File.CreateSymbolicLink(Path.Combine(root, "link"), "one.txt");
				await GitAsync(real, root, "add", "link");
				await GitAsync(real, root, "commit", "-m", "link");
				File.Delete(Path.Combine(root, "link"));
				await File.WriteAllTextAsync(Path.Combine(root, "link"), "one.txt", TestContext.Current.CancellationToken);
				(await GitAsync(real, root, "-c", "core.symlinks=true", "--no-optional-locks", "status", "--porcelain"))
					.Should().Be(" T link\n", "with links on, git sees that the link became a file");
				break;
			default:
				await CommitFileAsync(real, root, ".gitignore", "bin/\n");
				await WriteAsync(root, "BIN/out.txt", "not build output\n");
				break;
		}

		(await PlainStatusAsync(real, root)).Should().BeEmpty("the setting hides the change from a plain status");
		RecordingGit git = new(real);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, expected, string.Empty));
		SettingsOf(git.Of("status").Should().ContainSingle().Which.Variables).Should().Contain(setting, safe);
	}

	// On Windows a backslash parts folders too and a colon names a drive, so such a path can lead out of the
	// submodule's own place. Elsewhere both are plain characters of a name.
	[Theory]
	[InlineData(@"..\other")]
	[InlineData(@".\.")]
	[InlineData(@"lib\..\..\other")]
	[InlineData(@"lib/a\b")]
	[InlineData("C:")]
	[InlineData("C:/other")]
	[InlineData("lib/a:b")]
	public async Task StatusAsync_SubmodulePathWithABackslashOrColon_IsRefusedOnlyOnWindows(string path)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(path);
		WorktreeGit.HoldsBackslashOrColon(path, windows: true).Should().BeTrue("Windows reads either as more than a name");
		WorktreeGit.HoldsBackslashOrColon(path, windows: false).Should().BeFalse("elsewhere both are plain characters");
		bool windows = OperatingSystem.IsWindows();
		string root = Path.Combine(_folder.Path, "repo");
		string place = Path.Combine([root, .. path.Split('/')]);
		Directory.CreateDirectory(Path.Combine(root, ".git"));
		if (!windows)
		{
			Directory.CreateDirectory(Path.Combine(place, ".git"));
		}

		int made = 0;
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => ++made > 50 ? throw new InvalidOperationException("The status goes round for ever.")
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("--stage") && args[1] == root
					? new CommandResult(0, $"160000 3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6 0\t{path}\0", string.Empty)
				: args.Contains("status") && args[1] != root ? new CommandResult(0, " M one.txt\n", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		CommandResult refusal = new(
			128, string.Empty,
			$"{root} has a submodule whose path has a part with a backslash or a colon, so its changes can't be read.\n");
		if (windows)
		{
			status.Should().Be(refusal);
			git.Of("status").Should().BeEmpty();
			git.Calls.Should().OnlyContain(call => call.Line.StartsWith($"-C|{root}|", StringComparison.Ordinal));
		}
		else
		{
			status.Should().Be(new CommandResult(0, $" M {path}\n", string.Empty));
		}

		// The same status asked as Windows, on any platform: it refuses before a submodule's place is looked at.
		made = 0;
		git.Calls.Clear();
		CommandResult asWindows = await WorktreeGit.StatusAsync(
			git, root, windows: true, TestContext.Current.CancellationToken);
		asWindows.Should().Be(refusal);
		git.Of("status").Should().BeEmpty();
		git.Calls.Should().NotBeEmpty().And.OnlyContain(
			call => call.Line.StartsWith($"-C|{root}|", StringComparison.Ordinal));

		// And a submodule is asked as that platform too: such a path in the index of a populated "lib" is refused.
		string lib = Path.Combine(root, "lib");
		Directory.CreateDirectory(Path.Combine(lib, ".git"));
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		int inner = 0;
		RecordingGit outer = new(new ProcessCommandRunner("git"))
		{
			Answer = args => ++inner > 50 ? throw new InvalidOperationException("The status goes round for ever.")
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("--stage") && args[1] == root ? new CommandResult(0, $"160000 {Id} 0\tlib\0", string.Empty)
				: args.Contains("--stage") && args[1] == lib ? new CommandResult(0, $"160000 {Id} 0\t{path}\0", string.Empty)
				: Unscripted(args),
		};
		CommandResult inLib = await WorktreeGit.StatusAsync(
			outer, root, windows: true, TestContext.Current.CancellationToken);
		inLib.Should().Be(new CommandResult(
			128, string.Empty,
			$"{lib} has a submodule whose path has a part with a backslash or a colon, so its changes can't be read.\n"));
		outer.Of("status").Should().NotContain(call => call.Line.StartsWith($"-C|{lib}|", StringComparison.Ordinal));
	}

	// The shared overrides differ by platform: Windows keeps neither modes nor links, and its names ignore case. The
	// status asked as Windows carries Windows's values on every command that reads the index or the worktree, on any
	// platform, and asked as another one it carries that one's.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task StatusAsync_AskedAsWindowsOrNot_SetsThatPlatformsSharedOverrides(bool windows)
	{
		// Arrange
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		string root = Path.Combine(_folder.Path, "repo");
		await WriteAsync(root, ".gitignore", "*.log\n");
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("hash-object") ? new CommandResult(0, Id + "\n", string.Empty)
				: args.Contains("check-ignore") ? new CommandResult(0, ".gitignore:1:*.log\t./a.log\n", string.Empty)
				: args.Contains("--stage") ? new CommandResult(0, $"100644 {Id} 0\t.gitignore\0", string.Empty)
				: args.Contains("--others") ? new CommandResult(0, "a.log\0", string.Empty)
				: args.Contains("-v") ? new CommandResult(0, "h .gitignore\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, windows, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, " M .gitignore\n", string.Empty));
		List<(string Line, string? Variables)> readers =
			[.. git.Of("status"), .. git.Of("ls-files"), .. git.Of("check-ignore"), .. git.Of("hash-object")];
		readers.Should().HaveCount(6, "the status, three listings, check-ignore and hash-object each ran once");
		foreach ((string line, string? variables) in readers)
		{
			SettingsOf(variables).Should().Contain("core.excludesFile", string.Empty, line)
				.And.Contain("core.fileMode", windows ? "false" : "true", line)
				.And.Contain("core.trustctime", "true", line)
				.And.Contain("core.checkStat", "default", line)
				.And.Contain("core.untrackedCache", "false", line)
				.And.Contain("core.ignoreCase", windows || OperatingSystem.IsMacOS() ? "true" : "false", line)
				.And.Contain("core.symlinks", windows ? "false" : "true", line);
		}
	}

	// A process a job's commands left running can name a filter while a status runs. hash-object is the one command
	// of a status that would run a clean filter, so the filters are listed once more right before it, where the
	// status runs, and hash-object carries the overrides of that listing.
	[Theory]
	[InlineData("the repository's config")]
	[InlineData("the worktree's own config.worktree")]
	[InlineData("a file only a conditional include for the worktree's own git dir names")]
	public async Task StatusAsync_FilterWrittenBeforeAMarkedGitignoreIsHashed_ReportsItWithoutRunningTheFilter(
		string where)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		await CommitFileAsync(real, root, ".gitignore", "bin/\nnotes.tmp\n");

		// The attribute is committed, as a status refuses one outside a commit, and names a filter no config has yet.
		await Planted.CommitAttributeAsync(real, root, ".gitignore filter=planted");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
		await GitAsync(real, worktree, "update-index", "--assume-unchanged", ".gitignore");
		await WriteAsync(worktree, ".gitignore", "bin/\nnotes.txt\n");
		await WriteAsync(worktree, "notes.txt", "notes\n");
		string head = (await GitAsync(real, worktree, "rev-parse", "HEAD:.gitignore")).Trim();
		string committed = _planted.Program("planted", "cat > /dev/null\nprintf 'bin/\\nnotes.tmp\\n'");
		async Task PlantAsync()
		{
			switch (where)
			{
				case "the repository's config":
					await GitAsync(real, root, "config", "filter.planted.clean", committed);
					break;
				case "the worktree's own config.worktree":
					await GitAsync(real, worktree, "config", "--worktree", "filter.planted.clean", committed);
					break;
				default:
					string included = Path.Combine(_outside.Path, "included.gitconfig");
					await GitAsync(real, root, "config", "--file", included, "filter.planted.clean", committed);
					await GitAsync(real, root, "config", "includeIf.gitdir:**/worktrees/**.path", included);
					break;
			}

			// The control: with the filter named, a plain hash-object runs it and answers HEAD's id.
			(await GitAsync(real, worktree, "hash-object", "--", ".gitignore")).Trim().Should()
				.Be(head, "the filter prints HEAD's contents");
			_planted.Ran("planted").Should().BeTrue("plain git runs the filter for the marked .gitignore");
			_planted.Forget("planted");
		}

		// Right before the listing of ignored files, the last command before the filters are listed again.
		int writes = 0;
		List<(int Statuses, int Hashes)> madeBefore = [];
		RecordingGit? recording = null;
		RecordingGit git = recording = new(real)
		{
			Before = async args =>
			{
				if (args[1] == worktree && args.Contains("--exclude-standard") && writes++ == 0)
				{
					madeBefore.Add((recording!.Of("status").Count, recording.Of("hash-object").Count));
					await PlantAsync();
				}
			},
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		writes.Should().Be(1, "the filter was written once, during the status");
		madeBefore.Should().Equal([(1, 0)], "git status had answered and hash-object hadn't been asked");
		status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should()
			.BeEquivalentTo(" M .gitignore", "?? notes.txt");
		_planted.Ran("planted").Should().BeFalse("the filter written during the status is turned off for hash-object");

		// The marked .gitignore is hashed first, as git would store it, and the unmarked files after it, as they are.
		List<(string Line, string? Variables)> hashes = git.Of("hash-object");
		hashes.Select(call => call.Line[(call.Line.IndexOf("|hash-object|", StringComparison.Ordinal) + 1)..]).Should()
			.Equal("hash-object|--|.gitignore", "hash-object|--no-filters|--|.gitattributes|one.txt");
		SettingsOf(hashes[0].Variables).Should()
			.Contain("filter.planted.clean", string.Empty)
			.And.Contain("filter.planted.smudge", string.Empty)
			.And.Contain("filter.planted.process", string.Empty)
			.And.Contain("filter.planted.required", "false");
	}

	// git run in a folder with no .git of its own answers for the repository around it, where a job's worktree is an
	// ignored folder: a job's commands that delete the worktree's .git would make it look clean. The disk is looked at
	// before git is asked anything.
	[Theory]
	[InlineData("deleted")]
	[InlineData("replaced by an empty folder")]
	[InlineData("replaced by a link to a file that isn't there")]
	[InlineData("replaced by a folder that holds a config and no HEAD")]
	[InlineData("deleted, where the checkout around it is a linked worktree")]
	[InlineData("replaced by a named pipe")]
	[InlineData("replaced by a Unix socket")]
	[InlineData("replaced by a link to a named pipe outside the checkout")]
	[InlineData("replaced by a link to /dev/null")]
	[InlineData("replaced by an empty plain file")]
	[InlineData("deleted, where the checkout's own .git is a link to its git dir outside it")]
	public async Task StatusAsync_FolderWithNoGitOfItsOwn_IsRefused(string own)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(own);
		Assert.SkipWhen(
			(own.Contains("a link", StringComparison.Ordinal) || own.Contains("pipe", StringComparison.Ordinal)
				|| own.Contains("socket", StringComparison.Ordinal)) && OperatingSystem.IsWindows(),
			"Making a link needs a privilege there, and it has no named pipe or socket in a folder.");
		using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		await CommitFileAsync(real, root, ".gitignore", ".worktrees/\n");
		string checkout = root;
		if (own.EndsWith("a linked worktree", StringComparison.Ordinal))
		{
			// Outside its main checkout, so no .git that is a folder lies anywhere above the folder asked about.
			checkout = Path.Combine(_outside.Path, "around");
			await GitAsync(real, root, "worktree", "add", checkout, "-b", "feature/6-around");
			File.Exists(Path.Combine(checkout, ".git")).Should().BeTrue("the .git above is a file");
		}
		else
		{
			Directory.Exists(Path.Combine(checkout, ".git")).Should().BeTrue("the .git above is a folder");
		}

		// Two folders below the checkout, as a job's worktree is.
		string worktree = Path.Combine(checkout, ".worktrees", "42");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/42-x");
		await WriteAsync(worktree, "one.txt", "edited\n");
		(await PlainStatusAsync(real, worktree)).Should().Be(" M one.txt\n", "its own .git still answers for it");
		string git = Path.Combine(worktree, ".git");
		File.Delete(git);
		switch (own)
		{
			case "replaced by an empty folder":
				Directory.CreateDirectory(git);
				break;
			case "replaced by a link to a file that isn't there":
				File.CreateSymbolicLink(git, Path.Combine(_outside.Path, "missing"));
				break;
			case "replaced by a folder that holds a config and no HEAD":
				await WriteAsync(git, "config", "[core]\n\tbare = false\n");
				break;
			case "replaced by a named pipe":
				await NamedPipeAsync(git);
				break;
			case "replaced by a Unix socket":
				// A socket's path has a short limit, so it's bound in the test's own folder and moved into place.
				string bound = Path.Combine(_outside.Path, "s");
				try
				{
					socket.Bind(new UnixDomainSocketEndPoint(bound));
				}
				catch (SocketException refused)
				{
					Assert.Skip($"The operating system binds no Unix socket at {bound}: {refused.Message}");
				}

				File.Move(bound, git);
				break;
			case "replaced by a link to a named pipe outside the checkout":
				await NamedPipeAsync(Path.Combine(_outside.Path, "pipe"));
				File.CreateSymbolicLink(git, Path.Combine(_outside.Path, "pipe"));
				break;
			case "replaced by a link to /dev/null":
				File.CreateSymbolicLink(git, "/dev/null");
				break;
			case "replaced by an empty plain file":
				await File.WriteAllBytesAsync(git, [], TestContext.Current.CancellationToken);
				break;
			case "deleted, where the checkout's own .git is a link to its git dir outside it":
				string moved = Path.Combine(_outside.Path, "moved-git");
				Directory.Move(Path.Combine(checkout, ".git"), moved);
				Directory.CreateSymbolicLink(Path.Combine(checkout, ".git"), moved);
				new FileInfo(Path.Combine(checkout, ".git")).LinkTarget.Should().Be(moved, "the .git above is a link");
				File.Exists(Path.Combine(moved, "HEAD")).Should().BeTrue("the folder it leads to holds the HEAD");
				break;
			default:
				break;
		}

		// git goes past a .git that is missing, an empty folder, a dangling link or a folder without a HEAD, to the
		// checkout around it. For one that is no plain file, or an empty one, this git fails by itself.
		bool gitFails = own.Contains("pipe", StringComparison.Ordinal) || own.Contains("socket", StringComparison.Ordinal)
			|| own.Contains("/dev/null", StringComparison.Ordinal)
			|| own.Contains("empty plain file", StringComparison.Ordinal);
		CommandResult plain = await Task
			.Run(() => real.RunAsync(
				["-C", worktree, "--no-optional-locks", "status", "--porcelain"], TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
		if (gitFails)
		{
			plain.ExitCode.Should().NotBe(0, "git fails by itself for such a .git");
			plain.Output.Should().BeEmpty();
			plain.Error.Should().NotBeEmpty().And.NotContain("holds no .git of its own");
		}
		else
		{
			plain.Should().Be(
				new CommandResult(0, string.Empty, string.Empty), "the checkout around it answers, and ignores the folder");
		}

		RecordingGit recording = new(real);

		// Act
		// On another thread and under a limit, so code that opens a pipe at .git fails the test and doesn't hang it.
		CommandResult status = await Task
			.Run(() => WorktreeGit.StatusAsync(recording, worktree, TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, $"{worktree} holds no .git of its own, so its changes can't be read.\n"));
		recording.Calls.Should().BeEmpty("the disk is looked at before git is asked anything");
		(await WorktreeGit.StatusAsync(real, checkout, TestContext.Current.CancellationToken)).Should().Be(
			new CommandResult(0, string.Empty, string.Empty), "a checkout with a .git of its own is asked as before");
	}

	// A folder named .git that holds a HEAD looks like a repository on disk, and git still goes past it to the
	// checkout around it when it is none. So git is asked about that folder itself, by name, before anything else.
	[Theory]
	[InlineData("only a HEAD")]
	[InlineData("a HEAD and an empty objects folder, and no refs")]
	[InlineData("empty objects and refs folders, and a HEAD that names nothing")]
	[InlineData("a link to a folder outside the checkout that holds only a HEAD")]
	[InlineData("only a HEAD, where the checkout's config has core.worktree naming the worktree")]
	public async Task StatusAsync_OwnGitFolderThatIsNoRepository_IsRefused(string own)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(own);
		Assert.SkipWhen(
			own.StartsWith("a link", StringComparison.Ordinal) && OperatingSystem.IsWindows(),
			"Making a link needs a privilege there.");
		PersonsGit real = OwnGit();
		(string checkout, string worktree) = await CheckoutWithAnEditedWorktreeAsync(real);
		string git = Path.Combine(worktree, ".git");
		File.Delete(git);
		const string Head = "ref: refs/heads/main\n";
		bool top = false;
		switch (own)
		{
			case "a HEAD and an empty objects folder, and no refs":
				await WriteAsync(git, "HEAD", Head);
				Directory.CreateDirectory(Path.Combine(git, "objects"));
				break;
			case "empty objects and refs folders, and a HEAD that names nothing":
				await WriteAsync(git, "HEAD", "none\n");
				Directory.CreateDirectory(Path.Combine(git, "objects"));
				Directory.CreateDirectory(Path.Combine(git, "refs"));
				break;
			case "a link to a folder outside the checkout that holds only a HEAD":
				await WriteAsync(Path.Combine(_outside.Path, "fake-git"), "HEAD", Head);
				Directory.CreateSymbolicLink(git, Path.Combine(_outside.Path, "fake-git"));
				break;
			case "only a HEAD, where the checkout's config has core.worktree naming the worktree":
				// git then takes the worktree for the top of the checkout's repository, so asking for the top alone
				// would take that repository for the worktree's own.
				await WriteAsync(git, "HEAD", Head);
				await GitAsync(real, checkout, "config", "core.worktree", worktree);
				top = true;
				break;
			default:
				await WriteAsync(git, "HEAD", Head);
				break;
		}

		if (top)
		{
			(await GitAsync(real, worktree, "rev-parse", "--show-cdup")).Trim().Should()
				.BeEmpty("git calls the worktree the top of the repository it found");
		}
		else
		{
			(await PlainStatusAsync(real, worktree)).Should()
				.BeEmpty("the checkout around it answers, and ignores the folder");
		}

		RecordingGit recording = new(real);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(recording, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, $"{worktree} holds no .git of its own, so its changes can't be read.\n"));
		recording.Calls.Should().ContainSingle("no lookup of the filters and no status ran").Which.Line.Should().Be(
			$"-C|{worktree}|{Options}--git-dir=.git|rev-parse|--git-dir");
	}

	// A repository of its own inside another checkout, as a nested clone is, still answers for itself.
	[Theory]
	[InlineData("a folder")]
	[InlineData("a link to its real git dir outside the checkout")]
	public async Task StatusAsync_OwnGitFolderInsideAnotherCheckout_AnswersForThatRepository(string own)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(own);
		Assert.SkipWhen(
			own.StartsWith("a link", StringComparison.Ordinal) && OperatingSystem.IsWindows(),
			"Making a link needs a privilege there.");
		PersonsGit real = OwnGit();
		string checkout = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		await CommitFileAsync(real, checkout, ".gitignore", ".worktrees/\n");
		string worktree = await NewRepositoryAsync(real, Path.Combine(checkout, ".worktrees", "42"), "one.txt");
		await WriteAsync(worktree, "one.txt", "edited\n");
		string git = Path.Combine(worktree, ".git");
		if (own.StartsWith("a link", StringComparison.Ordinal))
		{
			string moved = Path.Combine(_outside.Path, "own-git");
			Directory.Move(git, moved);
			Directory.CreateSymbolicLink(git, moved);
			new FileInfo(git).LinkTarget.Should().Be(moved, "its .git is a link");
		}
		else
		{
			Directory.Exists(git).Should().BeTrue("its .git is a folder");
		}

		(await PlainStatusAsync(real, worktree)).Should().Be(" M one.txt\n");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(real, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, " M one.txt\n", string.Empty));
	}

	// The look at the disk refuses only what git would answer for another repository. A link to a linked worktree's
	// own .git file is that worktree's, and a folder below a .git that is no repository's has none to be mistaken for.
	[Theory]
	[InlineData("the worktree's own .git file moved outside the checkout and replaced by a link to it")]
	[InlineData("a folder with no .git, below a folder that holds an empty .git folder")]
	[InlineData("a folder with no .git, below a folder whose .git is a link to a file that isn't there")]
	public async Task StatusAsync_LinkedGitFileOrNoRepositoryAbove_AsksGitAsBefore(string place)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(place);
		Assert.SkipWhen(
			place.Contains("a link", StringComparison.Ordinal) && OperatingSystem.IsWindows(),
			"Making a link needs a privilege there.");
		PersonsGit real = OwnGit();
		RecordingGit recording = new(real);
		if (place.StartsWith("the worktree's own .git file", StringComparison.Ordinal))
		{
			(_, string worktree) = await CheckoutWithAnEditedWorktreeAsync(real);
			string git = Path.Combine(worktree, ".git");
			string moved = Path.Combine(_outside.Path, "git-file");
			File.Move(git, moved);
			File.CreateSymbolicLink(git, moved);
			(await PlainStatusAsync(real, worktree)).Should().Be(" M one.txt\n", "git follows the link");

			// Act
			CommandResult linked = await WorktreeGit.StatusAsync(recording, worktree, TestContext.Current.CancellationToken);

			// Assert
			linked.Should().Be(new CommandResult(0, " M one.txt\n", string.Empty));
			recording.Calls.Should().NotBeEmpty().And.NotContain(
				call => call.Line.Contains("--git-dir=.git", StringComparison.Ordinal), "the .git is no folder");
			return;
		}

		string top = Path.Combine(_folder.Path, "top");
		string folder = Path.Combine(top, "a", "b");
		await WriteAsync(folder, "notes.txt", "notes\n");
		if (place.EndsWith("an empty .git folder", StringComparison.Ordinal))
		{
			Directory.CreateDirectory(Path.Combine(top, ".git"));
		}
		else
		{
			File.CreateSymbolicLink(Path.Combine(top, ".git"), Path.Combine(_outside.Path, "missing"));
		}

		CommandResult plain = await real.RunAsync(
			["-C", folder, "status", "--porcelain"], TestContext.Current.CancellationToken);
		plain.ExitCode.Should().Be(128, "no repository is above the folder");
		plain.Output.Should().BeEmpty();
		plain.Error.Should().NotBeEmpty().And.NotContain("holds no .git of its own");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(recording, folder, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(plain, "git is asked, and its own answer is given");
		recording.Calls.Should().NotBeEmpty("git was asked");
	}

	// A process a job's commands left running can name a filter after a status first listed them. git status runs a
	// clean filter for a file it has to compare, so the filters are listed once more right before it, where that
	// status runs, a populated submodule's own included, and git status carries the overrides of that listing.
	[Theory]
	[InlineData("the repository's config, before the worktree's index is listed")]
	[InlineData("the worktree's own config.worktree, before the worktree's index is listed")]
	[InlineData("a file only a conditional include for the worktree's own git dir names, before the index is listed")]
	[InlineData("the worktree's own config.worktree, before a clean submodule's place is asked for its top")]
	[InlineData("a populated submodule's own config, before the submodule's index is listed")]
	public async Task StatusAsync_FilterWrittenBeforeItsGitStatus_ReportsTheFileWithoutRunningTheFilter(string where)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(where);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");

		// The attribute is committed, as a status refuses one outside a commit, and names a filter no config has yet.
		await Planted.CommitAttributeAsync(real, root, "one.txt filter=planted");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
		bool inLib = where.StartsWith("a populated submodule's own config", StringComparison.Ordinal);
		string lib = Path.Combine(worktree, "lib");
		if (where.Contains("submodule", StringComparison.Ordinal))
		{
			await NewRepositoryAsync(real, lib, "inner.txt");
			await Planted.CommitAttributeAsync(real, lib, "inner.txt filter=planted");
			string libHead = (await GitAsync(real, lib, "rev-parse", "HEAD")).Trim();
			await GitAsync(real, worktree, "update-index", "--add", "--cacheinfo", $"160000,{libHead},lib");
			await GitAsync(real, worktree, "commit", "-m", "lib");
		}

		// The folder the filter is for, and its file: edited to other text of the same length, with another last-write
		// time, so git has to compare its contents and an older git doesn't call it modified by its size alone.
		string folder = inLib ? lib : worktree;
		string file = inLib ? "inner.txt" : "one.txt";
		await WriteAsync(folder, file, file.ToUpperInvariant() + "\n");
		Planted.Touch(Path.Combine(folder, file));
		(await PlainStatusAsync(real, folder)).Should().Be($" M {file}\n", "the edit shows while no filter is named");
		string committed = _planted.Program("planted", $"cat > /dev/null\nprintf '{file}\\n'");
		async Task PlantAsync()
		{
			switch (where)
			{
				case "the repository's config, before the worktree's index is listed":
					await GitAsync(real, root, "config", "filter.planted.clean", committed);
					break;
				case "a file only a conditional include for the worktree's own git dir names, before the index is listed":
					string included = Path.Combine(_outside.Path, "included.gitconfig");
					await GitAsync(real, root, "config", "--file", included, "filter.planted.clean", committed);
					await GitAsync(real, root, "config", "includeIf.gitdir:**/worktrees/**.path", included);
					break;
				case "a populated submodule's own config, before the submodule's index is listed":
					await GitAsync(real, lib, "config", "filter.planted.clean", committed);
					break;
				default:
					await GitAsync(real, worktree, "config", "--worktree", "filter.planted.clean", committed);
					break;
			}

			// The control: with the filter named, a plain status runs it and calls the edited file unchanged.
			(await PlainStatusAsync(real, folder)).Should().BeEmpty("the filter prints the committed contents");
			_planted.Ran("planted").Should().BeTrue("plain git runs the filter for the edited file");
			_planted.Forget("planted");
		}

		// The command the filter is written right before: each comes after the first listing of the filters in the
		// folder the filter is for, and before that folder's own git status.
		string asked = where.Contains("submodule", StringComparison.Ordinal) ? lib : worktree;
		string command = where.EndsWith("asked for its top", StringComparison.Ordinal) ? "--show-cdup" : "--stage";
		bool In(string line, string argument)
		{
			return line.StartsWith($"-C|{folder}|", StringComparison.Ordinal) && line.Split('|').Contains(argument);
		}

		int writes = 0;
		List<(int Listings, int Statuses)> madeBefore = [];
		RecordingGit? recording = null;
		RecordingGit git = recording = new(real)
		{
			Before = async args =>
			{
				if (args[1] == asked && args.Contains(command) && writes++ == 0)
				{
					madeBefore.Add((
						recording!.Calls.Count(call => In(call.Line, FilterNames)),
						recording.Calls.Count(call => In(call.Line, "status"))));
					await PlantAsync();
				}
			},
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(0, inLib ? " M lib\n" : " M one.txt\n", string.Empty));
		writes.Should().Be(1, "the filter was written once, during the status");
		madeBefore.Should().Equal([(1, 0)], "the folder's filters had been listed once and its git status not asked");
		_planted.Ran("planted").Should().BeFalse("the filter written during the status is turned off for git status");
		SettingsOf(git.Calls.Where(call => In(call.Line, "status")).Should().ContainSingle().Which.Variables).Should()
			.Contain("filter.planted.clean", string.Empty)
			.And.Contain("filter.planted.smudge", string.Empty)
			.And.Contain("filter.planted.process", string.Empty)
			.And.Contain("filter.planted.required", "false");
	}

	// hash-object opens what it's given: a named pipe or a link to an endless device in a marked .gitignore's place
	// would make it wait or read for ever. Only a plain file is hashed, and anything else that is there counts as
	// changed, so its rules hide nothing. git is scripted, so nothing here opens the file.
	[Theory]
	[InlineData("a named pipe")]
	[InlineData("a link to /dev/zero")]
	[InlineData("a link to a plain file")]
	[InlineData("a dangling link")]
	[InlineData("a folder")]
	[InlineData("a named pipe, at the only marked one")]
	public async Task StatusAsync_MarkedGitignoreThatIsNoPlainFile_CountsAsChangedAndIsNotHashed(string there)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(there);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "A shell makes the pipe, and a link needs a privilege there.");
		const string Root = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		const string Sub = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
		string root = Path.Combine(_folder.Path, "repo");
		await WriteAsync(root, "sub/.gitignore", "*.log\n");
		string gitignore = Path.Combine(root, ".gitignore");
		switch (there)
		{
			case "a link to /dev/zero":
				File.CreateSymbolicLink(gitignore, "/dev/zero");
				break;
			case "a link to a plain file":
				await WriteAsync(_outside.Path, "plain.gitignore", "*.log\n");
				File.CreateSymbolicLink(gitignore, Path.Combine(_outside.Path, "plain.gitignore"));
				break;
			case "a dangling link":
				File.CreateSymbolicLink(gitignore, Path.Combine(_outside.Path, "missing"));
				break;
			case "a folder":
				Directory.CreateDirectory(gitignore);
				break;
			default:
				CommandResult pipe = await new ProcessCommandRunner("mkfifo")
					.RunAsync([gitignore], TestContext.Current.CancellationToken);
				pipe.ExitCode.Should().Be(0, pipe.Error);
				break;
		}

		// hash-object answers one id for each path it's given, in their order, each the one the index holds.
		bool both = !there.EndsWith("the only marked one", StringComparison.Ordinal);
		string marks = both ? "h .gitignore\0h sub/.gitignore\0" : "h .gitignore\0H sub/.gitignore\0";
		string hashed = Sub;
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("hash-object")
					? new CommandResult(
						0,
						string.Concat(args.SkipWhile(arg => arg != "--").Skip(1)
							.Select(path => (path == ".gitignore" ? Root : hashed) + "\n")),
						string.Empty)
				: args.Contains("check-ignore")
					? new CommandResult(0, ".gitignore:1:*.log\t./a.log\nsub/.gitignore:1:*.log\t./sub/b.log\n", string.Empty)
				: args.Contains("--stage")
					? new CommandResult(0, $"100644 {Root} 0\t.gitignore\0" + $"100644 {Sub} 0\tsub/.gitignore\0", string.Empty)
				: args.Contains("--exclude-standard") ? new CommandResult(0, "a.log\0sub/b.log\0", string.Empty)
				: args.Contains("-v") ? new CommandResult(0, marks, string.Empty)
				: Unscripted(args),
		};

		// Act
		// On another thread and under a limit, so code that opens the pipe itself fails the test and doesn't hang it.
		CommandResult status = await Task
			.Run(() => WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		string[] lines = both ? [" M .gitignore", " M sub/.gitignore", "?? a.log"] : [" M .gitignore", "?? a.log"];
		status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().BeEquivalentTo(lines);
		if (both)
		{
			git.Of("hash-object").Should().ContainSingle().Which.Line.Should().EndWith(
				"|hash-object|--|sub/.gitignore", "only the plain file is hashed");

			// The one id that comes back is the plain file's: with another than the index's, that file is the edited one.
			hashed = Root;
			CommandResult edited = await Task
				.Run(() => WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken))
				.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
			edited.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().BeEquivalentTo(
				[.. lines, "?? sub/b.log"], "the id answers for sub/.gitignore, the one path that was hashed");
		}
		else
		{
			// The unmarked plain file is compared with the index now; the pipe never is.
			git.Of("hash-object").Should().ContainSingle().Which.Line.Should().EndWith(
				"|hash-object|--no-filters|--|sub/.gitignore", "the path that is no plain file is never hashed");
		}
	}

	// A clean filter that prints HEAD's copy of the file it's given, whatever the file holds.
	private const string HeadsContents = "cat > /dev/null\ngit cat-file -p \"HEAD:$1\"";

	// git add stores what a clean filter prints, with the size and times of the file as it is on disk. With a filter
	// that prints the commit's contents, the index then holds the commit's blob beside the edited file's size and
	// times, and git compares the file with nothing: the edit shows in no git status. The status compares the contents
	// itself, with every filter off.
	[Theory]
	[InlineData("a filter a committed .gitattributes names", " M one.txt")]
	[InlineData("the attribute in info/attributes, removed again with the config's filter", " M one.txt")]
	[InlineData("the same in a populated submodule", " M lib")]
	[InlineData("two edited files with an unedited one between them", " M one.txt| M two.txt")]
	[InlineData("a file whose name has a space at its start", " M  x.txt")]
	[InlineData("a file whose name starts with a dash", " M -q.txt")]
	[InlineData("a file git already lists as staged", "M  one.txt")]
	[InlineData("an edited executable file", " M run.sh")]
	[InlineData("a filter written again after git status ran", " M one.txt")]
	[InlineData("a file emptied through the filter", " M one.txt")]
	[InlineData("a file emptied through the filter, with git status scripted to answer nothing", " M one.txt")]
	[InlineData("more tracked files than one command takes, the last one edited", "the last file")]
	[InlineData("the comparison's answer cut short by its last id", " M two.txt")]
	public async Task StatusAsync_EditAddedThroughAFilterThatPrintsHeadsContents_ReportsTheFileOnce(
		string row, string lines)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(lines);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The filter is a shell script, and Windows keeps no mode.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt", "three.txt", "two.txt");
		string edited = root;
		bool listedByGit = false;
		bool rewritten = false;
		string program = string.Empty;
		switch (row)
		{
			case "the attribute in info/attributes, removed again with the config's filter":
				await AddThroughAFilterAsync(real, root, false, "edited\n", HeadsContents, "one.txt");
				break;
			case "the same in a populated submodule":
				edited = await NewRepositoryAsync(real, Path.Combine(root, "lib"), "one.txt");
				string head = (await GitAsync(real, edited, "rev-parse", "HEAD")).Trim();
				await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
				await GitAsync(real, root, "commit", "-m", "lib");
				await AddThroughAFilterAsync(real, edited, false, "edited\n", HeadsContents, "one.txt");
				break;
			case "two edited files with an unedited one between them":
				await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, "one.txt", "two.txt");
				(await GitAsync(real, root, "ls-files")).Should().Be(".gitattributes\none.txt\nthree.txt\ntwo.txt\n");
				break;
			case "a file whose name has a space at its start":
				await CommitFileAsync(real, root, " x.txt", "x\n");
				await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, " x.txt");
				break;
			case "a file whose name starts with a dash":
				await WriteAsync(root, "-q.txt", "q\n");
				await GitAsync(real, root, "add", "--", "-q.txt");
				await GitAsync(real, root, "commit", "-m", "a name that starts with a dash");
				await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, "-q.txt");
				break;
			case "a file git already lists as staged":
				// The filter prints other contents than the commit's for this file, so the index holds a staged change
				// that git lists, and the edit, which only the worktree holds, shows nowhere.
				await AddThroughAFilterAsync(
					real, root, true, "edited\n",
					"cat > /dev/null\nif [ \"$1\" = one.txt ]; then printf 'staged\\n'; else git cat-file -p \"HEAD:$1\"; fi",
					"one.txt");
				(await GitAsync(real, root, "cat-file", "-p", ":one.txt")).Should().Be("staged\n");
				listedByGit = true;
				break;
			case "an edited executable file":
				await WriteAsync(root, "run.sh", "run\n");
				SetMode(
					Path.Combine(root, "run.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
				await GitAsync(real, root, "add", "run.sh");
				await GitAsync(real, root, "commit", "-m", "run.sh");
				(await GitAsync(real, root, "ls-files", "--stage", "run.sh")).Should().StartWith("100755 ");
				await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, "run.sh");
				break;
			case "a filter written again after git status ran":
				// The committed .gitattributes still names the filter, so a comparison made with the overrides of an
				// earlier listing would run it, and it would print the commit's contents.
				program = await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, "one.txt");
				await GitAsync(real, root, "config", "--unset", "filter.planted.clean");
				rewritten = true;
				break;
			case "a file emptied through the filter":
			case "a file emptied through the filter, with git status scripted to answer nothing":
				await AddThroughAFilterAsync(real, root, true, string.Empty, HeadsContents, "one.txt");
				new FileInfo(Path.Combine(root, "one.txt")).Length.Should().Be(0);
				break;
			case "more tracked files than one command takes, the last one edited":
				string[] many = [.. Enumerable.Range(0, 500)
					.Select(place => $"z/{new string('n', 200)}{place:D3}.txt")];
				many.Sum(Encoding.UTF8.GetByteCount).Should().Be(104_500, "one batch holds 100,000 bytes of paths");
				foreach (string file in many)
				{
					await WriteAsync(root, file, "kept\n");
				}

				await GitAsync(real, root, "add", "z");
				await GitAsync(real, root, "commit", "-m", "many files");
				await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, many[^1]);
				(await GitAsync(real, root, "ls-files")).Should()
					.EndWith(many[^1] + "\n", "it is the last in the index's order");
				lines = " M " + many[^1];
				break;
			case "the comparison's answer cut short by its last id":
				break;
			default:
				await AddThroughAFilterAsync(real, root, true, "edited\n", HeadsContents, "one.txt");
				break;
		}

		(await PlainStatusAsync(real, root)).Should().Be(listedByGit ? "M  one.txt\n" : string.Empty);
		_planted.Forget("planted");
		bool statusRan = false;
		bool scripted = row.EndsWith("scripted to answer nothing", StringComparison.Ordinal);
		bool cut = row.StartsWith("the comparison's answer cut short", StringComparison.Ordinal);
		RecordingGit git = new(real)
		{
			Before = async args =>
			{
				if (rewritten && statusRan)
				{
					rewritten = false;
					await GitAsync(real, root, "config", "filter.planted.clean", program);
				}

				statusRan |= args.Contains("status");
			},
			Answer = args => scripted && args.Contains("status") ? new CommandResult(0, string.Empty, string.Empty) : null,
			After = (args, result) => cut && args.Contains("hash-object") ? WithoutItsLastLine(result) : result,
		};
		string[] indexes =
		[
			await Planted.PathInGitAsync(real, root, "index"), await Planted.PathInGitAsync(real, edited, "index"),
		];
		byte[][] before = [.. indexes.Select(File.ReadAllBytes)];

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be(string.Concat(lines.Split('|').Select(line => line + "\n")));
		_planted.Ran("planted").Should().BeFalse("the contents are compared with every filter off");
		rewritten.Should().BeFalse("the filter was written again in time, where the row writes one");
		indexes.Select(File.ReadAllBytes).Should().BeEquivalentTo(
			before, options => options.WithStrictOrdering(), "a status leaves the index's bytes as they were");
	}

	// An answer cut short by its last line, as a hash-object that gave no id for the last path it was asked.
	private static CommandResult WithoutItsLastLine(CommandResult result)
	{
		int end = result.Output.TrimEnd('\n').LastIndexOf('\n', StringComparison.Ordinal) + 1;
		return result with { Output = result.Output[..end] };
	}

	// Edits each file and adds it through a clean filter on *.txt and *.sh, with a last-write time older than the
	// index's own, so git has no reason to compare it again. The attribute is in a committed .gitattributes, or in
	// info/attributes, which is then removed again with the config's filter, so nothing is left for a status to
	// refuse. It answers the filter's command.
	private async Task<string> AddThroughAFilterAsync(
		ICommandRunner git, string folder, bool committed, string content, string prints, params string[] files)
	{
		string attributes = await Planted.PathInGitAsync(git, folder, "info/attributes");
		if (committed)
		{
			await Planted.CommitAttributeAsync(git, folder, "*.txt filter=planted\n*.sh filter=planted");
		}
		else
		{
			await Planted.AttributeAsync(git, folder, "*.txt filter=planted");
		}

		string program = _planted.Program("planted", prints) + " %f";
		await GitAsync(git, folder, "config", "filter.planted.clean", program);
		foreach (string file in files)
		{
			await WriteAsync(folder, file, content);
			Planted.Touch(Path.Combine([folder, .. file.Split('/')]));
			await GitAsync(git, folder, "add", "--", file);
		}

		_planted.Ran("planted").Should().BeTrue("git add runs the filter");
		if (!committed)
		{
			File.Delete(attributes);
			await GitAsync(git, folder, "config", "--unset", "filter.planted.clean");
		}

		return program;
	}

	// What git would store is what counts: a file a committed .gitattributes or the person's own config converts holds
	// the commit's contents in other bytes, and one committed before a conversion was set holds them as they are.
	// Neither is a change, and nothing the person set themselves is refused.
	[Theory]
	[InlineData("one.txt text eol=crlf in a committed .gitattributes, checked out with CRLF")]
	[InlineData("* text=auto, with a file committed holding CRLF before the attribute")]
	[InlineData("core.autocrlf=true in the person's own config")]
	[InlineData("core.eol=crlf in the person's own config")]
	[InlineData("core.attributesFile in the person's own config")]
	[InlineData("core.autocrlf=true inherited through GIT_CONFIG_COUNT")]
	[InlineData("a touched file with no conversion")]
	[InlineData("a tracked link")]
	[InlineData("a committed empty file")]
	[InlineData("a committed empty file in a SHA-256 repository")]
	[InlineData("an absent info/attributes")]
	[InlineData("an empty info/attributes its user may write")]
	public async Task StatusAsync_CommittedOrPersonsConversion_ReportsOnlyTheRealEdit(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		Assert.SkipWhen(row == "a tracked link" && OperatingSystem.IsWindows(), "A link needs a privilege there.");
		PersonsGit real = OwnGit();
		ICommandRunner git = real;
		string root = Directory.CreateDirectory(Path.Combine(_folder.Path, "repo")).FullName;
		if (row.EndsWith("SHA-256 repository", StringComparison.Ordinal))
		{
			// Made with that format first: the init of the helper below then keeps it.
			CommandResult made = await real.RunAsync(
				["-C", root, "init", "--object-format=sha256", "--initial-branch=main"],
				TestContext.Current.CancellationToken);
			Assert.SkipWhen(made.ExitCode != 0, "This git makes no SHA-256 repository: " + made.Error);
		}

		await NewRepositoryAsync(real, root, "one.txt", "two.txt");
		string one = Path.Combine(root, "one.txt");
		string attributes = await Planted.PathInGitAsync(real, root, "info/attributes");
		bool crlf = false;
		switch (row)
		{
			case "one.txt text eol=crlf in a committed .gitattributes, checked out with CRLF":
				await Planted.CommitAttributeAsync(real, root, "one.txt text eol=crlf");
				crlf = true;
				break;
			case "* text=auto, with a file committed holding CRLF before the attribute":
				await CommitFileAsync(real, root, "crlf.txt", "a\r\nb\r\n");
				await Planted.CommitAttributeAsync(real, root, "* text=auto");
				Planted.Touch(Path.Combine(root, "crlf.txt"));
				break;
			case "core.autocrlf=true in the person's own config":
				await GitAsync(real, root, "config", "--global", "core.autocrlf", "true");
				crlf = true;
				break;
			case "core.eol=crlf in the person's own config":
				await GitAsync(real, root, "config", "--global", "core.eol", "crlf");
				Planted.Touch(one);
				break;
			case "core.attributesFile in the person's own config":
				string own = Path.Combine(_outside.Path, "attributes");
				await File.WriteAllTextAsync(own, "one.txt text eol=crlf\n", TestContext.Current.CancellationToken);
				await GitAsync(real, root, "config", "--global", "core.attributesFile", own);
				crlf = true;
				break;
			case "core.autocrlf=true inherited through GIT_CONFIG_COUNT":
				git = new WithASetting(real, "core.autocrlf", "true");
				crlf = true;
				break;
			case "a touched file with no conversion":
				Planted.Touch(one);
				break;
			case "a tracked link":
				File.CreateSymbolicLink(Path.Combine(root, "link"), "one.txt");
				await GitAsync(real, root, "add", "link");
				await GitAsync(real, root, "commit", "-m", "link");
				(await GitAsync(real, root, "ls-files", "--stage", "link")).Should().StartWith("120000 ");
				break;
			case "a committed empty file":
				await CommitFileAsync(real, root, ".gitkeep", string.Empty);
				Planted.Touch(Path.Combine(root, ".gitkeep"));
				break;
			case "a committed empty file in a SHA-256 repository":
				await CommitFileAsync(real, root, ".gitkeep", string.Empty);
				(await GitAsync(real, root, "ls-files", "--stage", ".gitkeep")).Should().Be(
					"100644 473a0f4c3be8a93681a267e3b1e9a7dcda1185436fe141f7749120a303721813 0\t.gitkeep\n");
				Planted.Touch(Path.Combine(root, ".gitkeep"));
				break;
			case "an absent info/attributes":
				File.Exists(attributes).Should().BeFalse();
				break;
			default:
				await File.WriteAllTextAsync(attributes, string.Empty, TestContext.Current.CancellationToken);
				break;
		}

		if (crlf)
		{
			// git writes the file with CRLF and still calls it unchanged, since it compares what it would store.
			File.Delete(one);
			await GitAsync(git, root, "checkout-index", "-u", "--", "one.txt");
			(await File.ReadAllTextAsync(one, TestContext.Current.CancellationToken)).Should().Be("one.txt\r\n");
			Planted.Touch(one);
		}

		// Act
		CommandResult clean = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);
		await WriteAsync(root, "two.txt", "edited\n");
		CommandResult edited = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		clean.Should().Be(new CommandResult(0, string.Empty, string.Empty));
		edited.Should().Be(new CommandResult(0, " M two.txt\n", string.Empty));
	}

	// A tracked file whose name isn't UTF-8 can't be handed to the comparison by name, so nothing vouches for it once
	// git's own status says nothing about it.
	[Fact]
	public async Task StatusAsync_TrackedFileWithANameThatIsNotUtf8_IsRefusedByName()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no such name, and the filter is a shell script.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		const string Add = "git -C \"$0\" add -A && git -C \"$0\" commit -q -m \"$1\"";
		ProcessCommandRunner shell = new("sh");
		try
		{
			await AwkwardFileNames.WriteAsync(root, "li\uFFFDb.txt", "committed\n");
			await Planted.CommitAttributeAsync(real, root, "*.txt filter=planted");
			(await shell.RunAsync(["-c", Add, root, "a name that isn't UTF-8"], TestContext.Current.CancellationToken))
				.ExitCode.Should().Be(0);

			// The edit is added through the filter of the test above, with a last-write time older than the index's.
			await GitAsync(
				real, root, "config", "filter.planted.clean", _planted.Program("planted", HeadsContents) + " %f");
			const string Edit = "f=\"$0/li$(printf '\\377')b.txt\"; printf 'edited\\n' > \"$f\" && "
				+ "touch -t 200101010000 \"$f\" && git -C \"$0\" add -A";
			(await shell.RunAsync(["-c", Edit, root], TestContext.Current.CancellationToken)).ExitCode.Should().Be(0);
			_planted.Ran("planted").Should().BeTrue("git add runs the filter");
			(await PlainStatusAsync(real, root)).Should().BeEmpty();
			_planted.Forget("planted");
			RecordingGit git = new(real) { Always = Utf8Locale };

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(new CommandResult(
				128,
				string.Empty,
				$"{root} has a tracked file whose path isn't UTF-8 (li\uFFFDb.txt), so its changes can't be read.\n"));
			_planted.Ran("planted").Should().BeFalse();
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(root);
		}
	}

	// hash-object opens what it's given, so a named pipe or a link to an endless device in a tracked file's place
	// would make the comparison wait or read for ever. Only a plain file is hashed, and anything else that is there
	// counts as changed. git is scripted, since a real git status lists such a path by itself.
	[Theory]
	[InlineData("a named pipe")]
	[InlineData("a link to /dev/zero")]
	[InlineData("a link to a plain file with the same contents")]
	[InlineData("a dangling link")]
	[InlineData("a folder")]
	public async Task StatusAsync_TrackedPathThatIsNoPlainFile_CountsAsChangedAndIsNotHashed(string there)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(there);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "A shell makes the pipe, and a link needs a privilege there.");
		const string Odd = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		const string Plain = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
		const string Gone = "1f7a7a472abf3dd9643fd615f6da379c4acb3e3a";
		string root = Path.Combine(_folder.Path, "repo");
		await WriteAsync(root, "plain.txt", "plain\n");
		string odd = Path.Combine(root, "odd.txt");
		switch (there)
		{
			case "a link to /dev/zero":
				File.CreateSymbolicLink(odd, "/dev/zero");
				break;
			case "a link to a plain file with the same contents":
				await WriteAsync(_outside.Path, "odd.txt", "odd\n");
				File.CreateSymbolicLink(odd, Path.Combine(_outside.Path, "odd.txt"));
				break;
			case "a dangling link":
				File.CreateSymbolicLink(odd, Path.Combine(_outside.Path, "missing"));
				break;
			case "a folder":
				Directory.CreateDirectory(odd);
				break;
			default:
				await NamedPipeAsync(odd);
				break;
		}

		// hash-object answers one id for each path it's given, in their order, each the one the index holds.
		string hashed = Plain;
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("hash-object")
					? new CommandResult(
						0,
						string.Concat(args.SkipWhile(arg => arg != "--").Skip(1)
							.Select(path => (path == "odd.txt" ? Odd : hashed) + "\n")),
						string.Empty)
				: args.Contains("--stage")
					? new CommandResult(
						0,
						$"100644 {Gone} 0\tgone.txt\0100644 {Odd} 0\todd.txt\0100644 {Plain} 0\tplain.txt\0",
						string.Empty)
				: args.Contains("-v") ? new CommandResult(0, "H gone.txt\0H odd.txt\0H plain.txt\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		// On another thread and under a limit, so code that opens the pipe itself fails the test and doesn't hang it.
		CommandResult status = await Task
			.Run(() => WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
		hashed = Odd;
		CommandResult edited = await Task
			.Run(() => WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(
			new CommandResult(0, " M odd.txt\n", string.Empty), "gone.txt isn't on disk, and git's status speaks for it");
		git.Of("hash-object").Should().NotBeEmpty().And.OnlyContain(
			call => call.Line.EndsWith("|--|plain.txt", StringComparison.Ordinal), "only the plain file is hashed");

		// The ids that come back are the plain file's: with another than the index's, that file is the edited one.
		edited.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().BeEquivalentTo(
			[" M odd.txt", " M plain.txt"], "each id answers for plain.txt, the one path that was hashed");
	}

	// git lists nothing inside a submodule's place, so files in one that holds no .git show in no git status. Such a
	// folder is unpopulated only while it holds no file and no link, at any depth.
	[Theory]
	[InlineData("lib/new.cs", true)]
	[InlineData("lib/a/b/new.cs", true)]
	[InlineData("only lib/.hidden.cs", true)]
	[InlineData("only lib/.hidden/new.cs", true)]
	[InlineData("a dangling link in lib", true)]
	[InlineData("a link in lib to an empty folder", true)]
	[InlineData("an empty lib", false)]
	[InlineData("lib with only an empty folder in it", false)]
	[InlineData("no lib at all, which git lists as deleted", false)]
	[InlineData("a nested submodule's folder inside a populated lib", true)]
	[InlineData("a lib that can't be listed", true)]
	public async Task StatusAsync_SubmodulesFolderWithNoGit_IsRefusedOnlyWhenItHoldsAFile(string row, bool refused)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		bool link = row.Contains("link in lib", StringComparison.Ordinal);
		bool locked = row == "a lib that can't be listed";
		Assert.SkipWhen(link && OperatingSystem.IsWindows(), "A link needs a privilege there.");
		Assert.SkipWhen(locked && OperatingSystem.IsWindows(), "Windows keeps no such mode.");
		Assert.SkipWhen(locked && Environment.IsPrivilegedProcess, "Root lists a folder without the permission too.");
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string lib = Path.Combine(root, "lib");
		string named = lib;
		if (row == "a nested submodule's folder inside a populated lib")
		{
			await NewRepositoryAsync(real, lib, "inner.txt");
			await GitAsync(real, lib, "update-index", "--add", "--cacheinfo", $"160000,{Id},inner");
			await GitAsync(real, lib, "commit", "-m", "inner");
			string head = (await GitAsync(real, lib, "rev-parse", "HEAD")).Trim();
			await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
			await WriteAsync(lib, "inner/new.cs", "new\n");
			named = Path.Combine(lib, "inner");
		}
		else
		{
			await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{Id},lib");
		}

		await GitAsync(real, root, "commit", "-m", "lib");
		switch (row)
		{
			case "lib/new.cs":
			case "a lib that can't be listed":
				await WriteAsync(root, "lib/new.cs", "new\n");
				break;
			case "lib/a/b/new.cs":
				await WriteAsync(root, "lib/a/b/new.cs", "new\n");
				break;
			case "only lib/.hidden.cs":
				await WriteAsync(root, "lib/.hidden.cs", "new\n");
				break;
			case "only lib/.hidden/new.cs":
				await WriteAsync(root, "lib/.hidden/new.cs", "new\n");
				break;
			case "a dangling link in lib":
				Directory.CreateDirectory(lib);
				File.CreateSymbolicLink(Path.Combine(lib, "link"), Path.Combine(_outside.Path, "missing"));
				break;
			case "a link in lib to an empty folder":
				// A link counts as it is: entered, it would hold nothing, and the place would pass as unpopulated.
				Directory.CreateDirectory(lib);
				Directory.CreateSymbolicLink(
					Path.Combine(lib, "link"), Directory.CreateDirectory(Path.Combine(_outside.Path, "empty")).FullName);
				break;
			case "an empty lib":
				Directory.CreateDirectory(lib);
				break;
			case "lib with only an empty folder in it":
				Directory.CreateDirectory(Path.Combine(lib, "empty"));
				break;
			default:
				break;
		}

		// git lists nothing inside a submodule's place: only a place that isn't there at all is its own line.
		string gits = row.StartsWith("no lib at all", StringComparison.Ordinal) ? " D lib\n" : string.Empty;
		(await PlainStatusAsync(real, root)).Should().Be(gits);
		RecordingGit git = new(real);
		if (locked)
		{
			SetMode(lib, UnixFileMode.None);
		}

		try
		{
			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(refused
				? new CommandResult(
					128, string.Empty, $"{named} is no repository of its own, so its changes can't be read.\n")
				: new CommandResult(0, gits, string.Empty));
			if (refused)
			{
				// The folder that holds the refused place runs no git status. One above it has run its own by then,
				// since a submodule is asked after the status of the folder it's in.
				string holder = $"-C|{Path.GetDirectoryName(named)}|";
				git.Calls.Should().Contain(call => call.Line.StartsWith(holder, StringComparison.Ordinal)).And.NotContain(
					call => call.Line.StartsWith(holder, StringComparison.Ordinal)
						&& call.Line.EndsWith("|" + Status, StringComparison.Ordinal));
			}
		}
		finally
		{
			if (locked)
			{
				SetMode(lib, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	// git lists nothing inside a folder named .git, whatever it is, and nothing at all for a folder that only holds
	// one. So files in a .git that is no repository's, and the folder around it, are reported by a look at the disk,
	// judged by the ignore rules as any other hidden file is.
	[Theory]
	[InlineData("notes/.git/new.cs", "?? notes/")]
	[InlineData("notes/.git/new.cs with a HEAD beside it", "?? notes/")]
	[InlineData("a/notes/.git/new.cs", "?? a/")]
	[InlineData(".tools/notes/.git/new.cs", "?? .tools/")]
	[InlineData("only notes/.git/.hidden.cs", "?? notes/")]
	[InlineData("notes/a/.git/new.cs and notes/b/.git/new.cs", "?? notes/")]
	[InlineData("src/.git/new.cs where src/ holds a tracked file", "?? src/.git/")]
	[InlineData("notes/new.cs beside notes/.git/new.cs, which git lists already", "?? notes/")]
	[InlineData("notes/new.cs beside an empty .git folder", "?? notes/")]
	[InlineData("notes/new.cs beside a .git file that names no folder", "?? notes/")]
	[InlineData("notes/new.cs beside an empty .git file", "?? notes/")]
	[InlineData("notes/new.cs beside a dangling .git link", "?? notes/")]
	[InlineData("notes/new.cs beside a named pipe at notes/.git", "?? notes/")]
	[InlineData("notes/.git/new.cs with info/exclude naming notes/", "?? notes/")]
	[InlineData("notes/.git/new.cs with an untracked root .gitignore naming notes/", "?? .gitignore|?? notes/")]
	[InlineData("notes/.git/new.cs with a committed .gitignore naming notes/", "")]
	[InlineData("an empty notes/.git", "")]
	[InlineData("a clean populated submodule", "")]
	[InlineData("lib/notes/.git/new.cs in a populated submodule", " M lib")]
	[InlineData("src/.git/new.cs beside a tracked link src/out to a folder outside", "?? src/.git/")]
	[InlineData("asked as Windows: src/.GIT/new.cs where src/ holds a tracked file", "?? src/.GIT/")]
	[InlineData("asked as Windows: notes/.GiT/new.cs", "?? notes/")]
	[InlineData("asked as Windows: lib/notes/.GIT/new.cs in a populated submodule", " M lib")]
	[InlineData("asked as Windows: notes/.GIT/new.cs with a committed .gitignore naming notes/", "")]
	[InlineData("asked as Windows: a committed, unchanged .github/kept.txt", "")]
	[InlineData("asked as Windows: a committed, unchanged docs/.github/kept.txt", "")]
	[InlineData("asked as not Windows: src/.GIT/new.cs where src/ holds a tracked file", "?? src/.GIT/")]
	public async Task StatusAsync_FilesByAGitThatIsNoRepository_ReportsTheFolderOnce(string row, string lines)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(lines);
		bool linkOrPipe = row.Contains("link", StringComparison.Ordinal) || row.Contains("pipe", StringComparison.Ordinal);
		Assert.SkipWhen(linkOrPipe && OperatingSystem.IsWindows(), "A shell makes the pipe, and a link needs a privilege.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string notesGit = Path.Combine(root, "notes", ".git");
		switch (row)
		{
			case "notes/.git/new.cs":
				await WriteAsync(root, "notes/.git/new.cs", "new\n");
				break;
			case "notes/.git/new.cs with a HEAD beside it":
				await WriteAsync(root, "notes/.git/new.cs", "new\n");
				await WriteAsync(root, "notes/.git/HEAD", "ref: refs/heads/main\n");
				break;
			case "a/notes/.git/new.cs":
				await WriteAsync(root, "a/notes/.git/new.cs", "new\n");
				break;
			case ".tools/notes/.git/new.cs":
				await WriteAsync(root, ".tools/notes/.git/new.cs", "new\n");
				break;
			case "only notes/.git/.hidden.cs":
				await WriteAsync(root, "notes/.git/.hidden.cs", "new\n");
				break;
			case "asked as Windows: src/.GIT/new.cs where src/ holds a tracked file":
			case "asked as not Windows: src/.GIT/new.cs where src/ holds a tracked file":
				await CommitFileAsync(git, root, "src/kept.txt", "kept\n");
				await WriteAsync(root, "src/.GIT/new.cs", "new\n");
				break;
			case "asked as Windows: notes/.GiT/new.cs":
				await WriteAsync(root, "notes/.GiT/new.cs", "new\n");
				break;
			case "asked as Windows: notes/.GIT/new.cs with a committed .gitignore naming notes/":
				await CommitFileAsync(git, root, ".gitignore", "notes/\n");
				await WriteAsync(root, "notes/.GIT/new.cs", "new\n");
				break;
			case "asked as Windows: a committed, unchanged .github/kept.txt":
				await CommitFileAsync(git, root, ".github/kept.txt", "kept\n");
				break;
			case "asked as Windows: a committed, unchanged docs/.github/kept.txt":
				// Below the top level, where a name that only starts with .git isn't the worktree's own either.
				await CommitFileAsync(git, root, "docs/.github/kept.txt", "kept\n");
				break;
			case "notes/a/.git/new.cs and notes/b/.git/new.cs":
				await WriteAsync(root, "notes/a/.git/new.cs", "new\n");
				await WriteAsync(root, "notes/b/.git/new.cs", "new\n");
				break;
			case "src/.git/new.cs where src/ holds a tracked file":
				await CommitFileAsync(git, root, "src/kept.txt", "kept\n");
				await WriteAsync(root, "src/.git/new.cs", "new\n");
				break;
			case "notes/new.cs beside notes/.git/new.cs, which git lists already":
				await WriteAsync(root, "notes/new.cs", "new\n");
				await WriteAsync(root, "notes/.git/new.cs", "new\n");
				break;
			case "notes/new.cs beside an empty .git folder":
				await WriteAsync(root, "notes/new.cs", "new\n");
				Directory.CreateDirectory(notesGit);
				break;
			case "notes/new.cs beside a .git file that names no folder":
				await WriteAsync(root, "notes/new.cs", "new\n");
				await WriteAsync(root, "notes/.git", "gitdir: nowhere\n");
				break;
			case "notes/new.cs beside an empty .git file":
				await WriteAsync(root, "notes/new.cs", "new\n");
				await WriteAsync(root, "notes/.git", string.Empty);
				break;
			case "notes/new.cs beside a dangling .git link":
				await WriteAsync(root, "notes/new.cs", "new\n");
				File.CreateSymbolicLink(notesGit, Path.Combine(_outside.Path, "missing"));
				break;
			case "notes/new.cs beside a named pipe at notes/.git":
				await WriteAsync(root, "notes/new.cs", "new\n");
				await NamedPipeAsync(notesGit);
				break;
			case "notes/.git/new.cs with info/exclude naming notes/":
				await WriteAsync(root, "notes/.git/new.cs", "new\n");
				await ExcludeAsync(git, root, "notes/");
				break;
			case "notes/.git/new.cs with an untracked root .gitignore naming notes/":
				await WriteAsync(root, "notes/.git/new.cs", "new\n");
				await WriteAsync(root, ".gitignore", "notes/\n");
				break;
			case "notes/.git/new.cs with a committed .gitignore naming notes/":
				await CommitFileAsync(git, root, ".gitignore", "notes/\n");
				await WriteAsync(root, "notes/.git/new.cs", "new\n");
				break;
			case "an empty notes/.git":
				Directory.CreateDirectory(notesGit);
				break;
			case "a clean populated submodule":
			case "lib/notes/.git/new.cs in a populated submodule":
			case "asked as Windows: lib/notes/.GIT/new.cs in a populated submodule":
				string lib = await NewRepositoryAsync(git, Path.Combine(root, "lib"), "inner.txt");
				string head = (await GitAsync(git, lib, "rev-parse", "HEAD")).Trim();
				await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
				await GitAsync(git, root, "commit", "-m", "lib");
				if (row.StartsWith("lib/notes", StringComparison.Ordinal))
				{
					await WriteAsync(lib, "notes/.git/new.cs", "new\n");
				}
				else if (row.StartsWith("asked as", StringComparison.Ordinal))
				{
					await WriteAsync(lib, "notes/.GIT/new.cs", "new\n");
				}

				break;
			default:
				// The link is tracked and unchanged, and what it leads to is no part of the worktree.
				string target = Directory.CreateDirectory(Path.Combine(_outside.Path, "target")).FullName;
				await WriteAsync(target, "new.cs", "new\n");
				await WriteAsync(target, ".git/new.cs", "new\n");
				Directory.CreateDirectory(Path.Combine(root, "src"));
				File.CreateSymbolicLink(Path.Combine(root, "src", "out"), target);
				await GitAsync(git, root, "add", "src/out");
				await GitAsync(git, root, "commit", "-m", "a link");
				await WriteAsync(root, "src/.git/new.cs", "new\n");
				break;
		}

		// Act
		// On another thread and under a limit, so code that opens the pipe itself fails the test and doesn't hang it.
		// The rows on letter case hand the platform in, so each runs on any machine.
		CancellationToken token = TestContext.Current.CancellationToken;
		Func<Task<CommandResult>> ask = row.StartsWith("asked as Windows", StringComparison.Ordinal)
			? () => WorktreeGit.StatusAsync(git, root, windows: true, token)
			: row.StartsWith("asked as not Windows", StringComparison.Ordinal)
				? () => WorktreeGit.StatusAsync(git, root, windows: false, token)
				: () => WorktreeGit.StatusAsync(git, root, token);
		CommandResult status = await Task.Run(ask).WaitAsync(TimeSpan.FromSeconds(30), token);

		// Assert
		string expected = string.Concat(
			lines.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(line => line + "\n"));
		status.Should().Be(new CommandResult(0, expected, string.Empty));
	}

	// A conversion makes git compare other bytes than the file holds, and the Workshop's own comparison would follow
	// it. One a commit holds is the repository's own; one in a file a job's commands can write, outside any commit, is
	// refused, whatever it says.
	[Theory]
	[InlineData("info/attributes in the repository", "info/attributes")]
	[InlineData("core.attributesFile in the repository", "core.attributesFile")]
	[InlineData("core.autocrlf in the repository", "core.autocrlf")]
	[InlineData("core.eol in the repository", "core.eol")]
	[InlineData("core.autocrlf in the worktree's config.worktree", "core.autocrlf")]
	[InlineData("core.eol in a file .git/config includes", "core.eol")]
	[InlineData("core.autocrlf in a file only a conditional include for the worktree's git dir names", "core.autocrlf")]
	[InlineData("core.AutoCRLF written in that case", "core.autocrlf")]
	[InlineData("core.autocrlf=false", "core.autocrlf")]
	[InlineData("an info/attributes that holds only a comment line", "info/attributes")]
	[InlineData("core.autocrlf in a populated submodule", "core.autocrlf")]
	[InlineData("info/attributes in a populated submodule's git dir", "info/attributes")]
	[InlineData("all four at once", "info/attributes")]
	[InlineData("core.eol, then core.autocrlf, then core.attributesFile, in that order", "core.attributesFile")]
	[InlineData("core.eol and then core.autocrlf, in that order", "core.autocrlf")]
	[InlineData("a named pipe at info/attributes", "info/attributes")]
	[InlineData("a dangling link at info/attributes", "info/attributes")]
	[InlineData("a link to an empty plain file at info/attributes", "info/attributes")]
	[InlineData("a folder at info/attributes", "info/attributes")]
	[InlineData("an empty info/attributes of mode 444", "info/attributes")]
	[InlineData("an info folder that can't be searched", "info/attributes")]
	[InlineData("core.attributesFile with an empty value", "core.attributesFile")]
	[InlineData("core.eol with an empty value", "core.eol")]
	[InlineData("core.autocrlf in the repository and also inherited through GIT_CONFIG_COUNT", "core.autocrlf")]
	[InlineData("core.eolx alone", "")]
	public async Task StatusAsync_ConversionSetOutsideACommittedGitattributes_IsRefusedNamingIt(
		string row, string setting)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(setting);
		bool linkOrPipe = row.Contains("link", StringComparison.Ordinal) || row.Contains("pipe", StringComparison.Ordinal);
		bool unsearchable = row == "an info folder that can't be searched";
		bool readOnly = unsearchable || row.EndsWith("mode 444", StringComparison.Ordinal);
		Assert.SkipWhen(linkOrPipe && OperatingSystem.IsWindows(), "A shell makes the pipe, and a link needs a privilege.");
		Assert.SkipWhen(readOnly && OperatingSystem.IsWindows(), "Windows keeps no such mode.");
		Assert.SkipWhen(readOnly && Environment.IsPrivilegedProcess, "Root writes a file without the permission too.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		string config = Path.Combine(root, ".git", "config");
		string included = Path.Combine(_outside.Path, "included.gitconfig");
		string attributes = await Planted.PathInGitAsync(real, worktree, "info/attributes");
		attributes.Should().Be(Path.Combine(root, ".git", "info", "attributes"), "a linked worktree reads the common one");
		string named = worktree;
		ICommandRunner inherited = real;
		switch (row)
		{
			case "info/attributes in the repository":
				await Planted.AttributeAsync(real, worktree, "one.txt text");
				break;
			case "core.attributesFile in the repository":
				await GitAsync(real, root, "config", "core.attributesFile", Path.Combine(_outside.Path, "attributes"));
				break;
			case "core.autocrlf in the repository":
				await GitAsync(real, root, "config", "core.autocrlf", "true");
				break;
			case "core.eol in the repository":
				await GitAsync(real, root, "config", "core.eol", "crlf");
				break;
			case "core.autocrlf in the worktree's config.worktree":
				await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
				await GitAsync(real, worktree, "config", "--worktree", "core.autocrlf", "true");
				(await real.RunAsync(["-C", root, "config", "--get", "core.autocrlf"], TestContext.Current.CancellationToken))
					.ExitCode.Should().Be(1, "only the worktree's own file sets it");
				break;
			case "core.eol in a file .git/config includes":
				await GitAsync(real, root, "config", "--file", included, "core.eol", "crlf");
				await GitAsync(real, root, "config", "include.path", included);
				break;
			case "core.autocrlf in a file only a conditional include for the worktree's git dir names":
				await GitAsync(real, root, "config", "--file", included, "core.autocrlf", "true");
				await GitAsync(real, root, "config", "includeIf.gitdir:**/worktrees/**.path", included);
				(await real.RunAsync(["-C", root, "config", "--get", "core.autocrlf"], TestContext.Current.CancellationToken))
					.ExitCode.Should().Be(1, "the condition holds only for the linked worktree's git dir");
				break;
			case "core.AutoCRLF written in that case":
				await File.AppendAllTextAsync(config, "[Core]\n\tAutoCRLF = true\n", TestContext.Current.CancellationToken);
				break;
			case "core.autocrlf=false":
				await GitAsync(real, root, "config", "core.autocrlf", "false");
				break;
			case "an info/attributes that holds only a comment line":
				await Planted.AttributeAsync(real, worktree, "# nothing is set here");
				break;
			case "core.autocrlf in a populated submodule":
			case "info/attributes in a populated submodule's git dir":
				named = await NewRepositoryAsync(real, Path.Combine(worktree, "lib"), "inner.txt");
				string head = (await GitAsync(real, named, "rev-parse", "HEAD")).Trim();
				await GitAsync(real, worktree, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
				await GitAsync(real, worktree, "commit", "-m", "lib");
				if (setting == "core.autocrlf")
				{
					await GitAsync(real, named, "config", "core.autocrlf", "true");
				}
				else
				{
					await Planted.AttributeAsync(real, named, "inner.txt text");
					File.Exists(Path.Combine(named, ".git", "info", "attributes")).Should().BeTrue();
				}

				File.Exists(attributes).Should().BeFalse("the repository around the submodule sets nothing");
				break;
			case "all four at once":
				await GitAsync(real, root, "config", "core.eol", "crlf");
				await GitAsync(real, root, "config", "core.autocrlf", "true");
				await GitAsync(real, root, "config", "core.attributesFile", Path.Combine(_outside.Path, "attributes"));
				await Planted.AttributeAsync(real, worktree, "one.txt text");
				break;
			case "core.eol, then core.autocrlf, then core.attributesFile, in that order":
				await File.AppendAllTextAsync(
					config,
					"[core]\n\teol = crlf\n\tautocrlf = true\n\tattributesFile = /nowhere/attributes\n",
					TestContext.Current.CancellationToken);
				break;
			case "core.eol and then core.autocrlf, in that order":
				await File.AppendAllTextAsync(
					config, "[core]\n\teol = crlf\n\tautocrlf = true\n", TestContext.Current.CancellationToken);
				break;
			case "a named pipe at info/attributes":
				await NamedPipeAsync(attributes);
				break;
			case "a dangling link at info/attributes":
				File.CreateSymbolicLink(attributes, Path.Combine(_outside.Path, "missing"));
				break;
			case "a link to an empty plain file at info/attributes":
				await WriteAsync(_outside.Path, "empty", string.Empty);
				File.CreateSymbolicLink(attributes, Path.Combine(_outside.Path, "empty"));
				break;
			case "a folder at info/attributes":
				Directory.CreateDirectory(attributes);
				break;
			case "an empty info/attributes of mode 444":
				await File.WriteAllTextAsync(attributes, string.Empty, TestContext.Current.CancellationToken);
				SetMode(attributes, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
				break;
			case "an info folder that can't be searched":
				// Nothing is at info/attributes. The folder it would be in loses its search permission below, once git
				// has said where the file is: real git fails that lookup itself for such a folder.
				File.Exists(attributes).Should().BeFalse();
				break;
			case "core.attributesFile with an empty value":
				await GitAsync(real, root, "config", "core.attributesFile", string.Empty);
				break;
			case "core.eol with an empty value":
				await GitAsync(real, root, "config", "core.eol", string.Empty);
				break;
			case "core.autocrlf in the repository and also inherited through GIT_CONFIG_COUNT":
				// The inherited one comes last and wins, in the scope "command", which a job's commands can't write.
				await GitAsync(real, root, "config", "core.autocrlf", "true");
				inherited = new WithASetting(real, "core.autocrlf", "true");
				break;
			default:
				await GitAsync(real, root, "config", "core.eolx", "crlf");
				break;
		}

		RecordingGit git = new(inherited)
		{
			// Right before the lookup of the settings, the command between the place's lookups and the look at the disk.
			Before = args =>
			{
				if (unsearchable && args.Contains("--show-scope"))
				{
					SetMode(Path.GetDirectoryName(attributes)!, UnixFileMode.UserRead | UnixFileMode.UserWrite);
				}

				return Task.CompletedTask;
			},
		};

		// Act
		// On another thread and under a limit, so code that reads the pipe fails the test and doesn't hang it.
		CommandResult status;
		try
		{
			status = await Task
				.Run(() => WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken))
				.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
		}
		finally
		{
			if (unsearchable)
			{
				SetMode(
					Path.GetDirectoryName(attributes)!,
					UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}

		// Assert
		if (setting.Length == 0)
		{
			status.Should().Be(new CommandResult(0, string.Empty, string.Empty));
			return;
		}

		status.Should().Be(new CommandResult(
			128,
			string.Empty,
			$"{named} sets a git conversion outside a committed .gitattributes ({setting}), so its changes can't be "
			+ "read.\n"));
		git.Calls.Should().NotContain(
			call => call.Line.StartsWith($"-C|{named}|", StringComparison.Ordinal)
				&& call.Line.EndsWith("|" + Status, StringComparison.Ordinal),
			"the folder is refused before its git status runs");
		if (unsearchable)
		{
			git.Calls.Should().Contain(
				call => call.Line.EndsWith("|--git-path|info/attributes", StringComparison.Ordinal),
				"git answered where the file is before the folder was closed");
		}
	}

	// Real git reads a named pipe in the place of a .gitignore or of a HEAD and never comes back. Each command of a
	// status has a time limit, and one that runs out stops the command and is the status's answer.
	[Theory]
	[InlineData("the root .gitignore")]
	[InlineData("sub/.gitignore")]
	[InlineData(".gitignore in a populated submodule")]
	[InlineData("HEAD in the worktree's own .git folder")]
	[InlineData("HEAD in a linked worktree's git dir")]
	[InlineData("HEAD in a .git folder inside another checkout")]
	public async Task StatusAsync_GitWaitsOnANamedPipe_FailsWithinTheTimeLimit(string pipe)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(pipe);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "A shell makes the pipe.");
		PersonsGit real = OwnGit();
		string root = pipe.EndsWith("inside another checkout", StringComparison.Ordinal)
			? await RepositoryInsideACheckoutAsync(real)
			: await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string asked = root;
		string named = root;
		string refusal = "git didn't answer in time in {0}, so its changes can't be read.\n";
		switch (pipe)
		{
			case "the root .gitignore":
				await NamedPipeAsync(Path.Combine(root, ".gitignore"));
				break;
			case "sub/.gitignore":
				await CommitFileAsync(real, root, "sub/kept.txt", "kept\n");
				await NamedPipeAsync(Path.Combine(root, "sub", ".gitignore"));
				break;
			case ".gitignore in a populated submodule":
				named = await NewRepositoryAsync(real, Path.Combine(root, "lib"), "inner.txt");
				string head = (await GitAsync(real, named, "rev-parse", "HEAD")).Trim();
				await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
				await GitAsync(real, root, "commit", "-m", "lib");
				await NamedPipeAsync(Path.Combine(named, ".gitignore"));
				break;
			case "HEAD in a linked worktree's git dir":
				asked = named = Path.Combine(_folder.Path, "linked");
				await GitAsync(real, root, "worktree", "add", asked, "-b", "feature/7-x");
				string head7 = (await GitAsync(real, asked, "rev-parse", "--absolute-git-dir")).Trim();
				File.Delete(Path.Combine(head7, "HEAD"));
				await NamedPipeAsync(Path.Combine(head7, "HEAD"));
				break;
			default:
				File.Delete(Path.Combine(root, ".git", "HEAD"));
				await NamedPipeAsync(Path.Combine(root, ".git", "HEAD"));
				if (pipe.EndsWith("inside another checkout", StringComparison.Ordinal))
				{
					refusal = "{0} holds no .git of its own, so its changes can't be read.\n";
				}

				break;
		}

		RecordingGit git = new(real);

		// Act
		// On another thread and under a guard, so a status with no limit of its own fails the test and doesn't hang it.
		CommandResult status = await Task
			.Run(() => WorktreeGit.StatusAsync(
				git, asked, OperatingSystem.IsWindows(), TimeSpan.FromSeconds(3), TimeProvider.System, GateFolder.Cache(),
				TestContext.Current.CancellationToken))
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(
			128, string.Empty, string.Format(CultureInfo.InvariantCulture, refusal, named)));
		git.Tokens[^1].IsCancellationRequested.Should().BeTrue("the command that waited was stopped");
		git.Tokens.Count(token => token.IsCancellationRequested).Should().Be(1, "no command came after it");
		git.Running.Should().Be(0, "the runner's own call has ended, so git is left waiting on nothing");
	}

	// The limit a status gets when none is handed in, for each of its commands on its own.
	[Theory]
	[InlineData("every command of a status")]
	[InlineData("a timer fired while a command waits")]
	[InlineData("the public overload of StatusAsync")]
	[InlineData("the public overload of RemoveUnchangedAsync")]
	public async Task StatusAsync_NoLimitHandedIn_GivesEachCommandTwoMinutes(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		const string Worktree = "/repo/.worktrees/42";
		RecordingGit scripted = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args.Contains("status") ? new CommandResult(0, " M one.txt\n", string.Empty)
				: Unscripted(args),
		};
		if (row == "the public overload of StatusAsync")
		{
			// Act
			CommandResult asked = await WorktreeGit.StatusAsync(scripted, Worktree, CancellationToken.None);

			// Assert
			asked.Should().Be(new CommandResult(0, " M one.txt\n", string.Empty));
			scripted.Tokens.Should().HaveCountGreaterThan(3).And.OnlyContain(token => token.CanBeCanceled);

			// The public overload only adds the platform and the system's clock to the overload below, which hands in no
			// limit: asked with a clock that records, each command's timer is due at the usual limit.
			RecordingTime clock = new(() => scripted.Calls.Count);
			int before = scripted.Calls.Count;
			CommandResult timed = await WorktreeGit.StatusAsync(
				scripted, Worktree, OperatingSystem.IsWindows(), clock, CancellationToken.None);
			timed.Should().Be(asked);
			clock.Made.Should().HaveCount(before, "the same commands run, each with a timer of its own")
				.And.OnlyContain(timer => timer.Due == TimeSpan.FromMinutes(2));
			return;
		}

		if (row == "the public overload of RemoveUnchangedAsync")
		{
			// Act
			CommandResult removed = await WorktreeGit
				.RemoveUnchangedAsync(scripted, "/repo", Worktree, CancellationToken.None);

			// Assert
			removed.Should().Be(new CommandResult(128, string.Empty, "its worktree has uncommitted changes\n"));
			scripted.Tokens.Should().HaveCountGreaterThan(3).And.OnlyContain(token => token.CanBeCanceled);

			// As above: the removal's own status, asked through the overload the public one hands the platform and the
			// system's clock to.
			RecordingTime clock = new(() => scripted.Calls.Count);
			int before = scripted.Calls.Count;
			CommandResult timed = await WorktreeGit.RemoveUnchangedAsync(
				scripted, "/repo", Worktree, OperatingSystem.IsWindows(), clock, CancellationToken.None);
			timed.Should().Be(removed);
			clock.Made.Should().HaveCount(before, "the same commands run, each with a timer of its own")
				.And.OnlyContain(timer => timer.Due == TimeSpan.FromMinutes(2));
			return;
		}

		if (row == "a timer fired while a command waits")
		{
			RecordingTime fired = null!;
			RecordingGit waiting = new(new ProcessCommandRunner("git"))
			{
				Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
					: Unscripted(args),
				Before = args =>
				{
					if (args.Contains("status"))
					{
						fired.FireLatest();
					}

					return Task.CompletedTask;
				},
				Waits = args => args.Contains("status"),
			};
			fired = new RecordingTime(() => waiting.Calls.Count);

			// Act
			CommandResult late = await WorktreeGit.StatusAsync(
				waiting, Worktree, false, null, fired, GateFolder.Cache(), TestContext.Current.CancellationToken);

			// Assert
			late.Should().Be(new CommandResult(
				128, string.Empty, $"git didn't answer in time in {Worktree}, so its changes can't be read.\n"));
			waiting.Calls[^1].Line.Should().EndWith("|" + Status, "nothing ran after the command that ran out of time");
			return;
		}

		// A real worktree inside a checkout, whose own .git is a folder, that needs every command a status has: a
		// populated submodule, a marked .gitignore to compare, a file info/exclude hides, a tracked file in an ignored
		// folder and a plain tracked file.
		PersonsGit real = OwnGit();
		string root = await RepositoryInsideACheckoutAsync(real);
		await CommitFileAsync(real, root, "marked/.gitignore", "hidden.txt\n");
		await GitAsync(real, root, "update-index", "--skip-worktree", "marked/.gitignore");
		await WriteAsync(root, "marked/hidden.txt", "notes\n");
		string lib = await NewRepositoryAsync(real, Path.Combine(root, "lib"), "inner.txt");
		string head = (await GitAsync(real, lib, "rev-parse", "HEAD")).Trim();
		await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
		await GitAsync(real, root, "commit", "-m", "lib");
		RecordingGit git = new(real);
		RecordingTime time = new(() => git.Calls.Count);

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(
			git, root, OperatingSystem.IsWindows(), null, time, GateFolder.Cache(), TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		string[] lines = [.. git.Calls.Select(call => call.Line)];
		string inRoot = $"-C|{root}|";
		string inLib = $"-C|{lib}|";
		lines[0].Should().Be($"{inRoot}{Options}--git-dir=.git|rev-parse|--git-dir", "the folder's own git dir");
		foreach (string folder in (string[])[inRoot, inLib])
		{
			foreach (string command in (string[])
				[
					FiltersLookup, "config|--get-all|core.worktree", ConversionsLookup,
					"rev-parse|--path-format=absolute|--git-path|info/attributes", SubmodulesLookup, Status, "ls-files|-v|-z",
					"ls-files|--others|--ignored|--exclude-standard|-z",
				])
			{
				lines.Should().Contain(
					line => line.StartsWith(folder, StringComparison.Ordinal)
						&& line.EndsWith("|" + command, StringComparison.Ordinal),
					$"{command} runs in {folder}");
			}
		}

		lines.Should().Contain($"{inLib}{Options}rev-parse|--show-cdup", "the look at the populated submodule");
		git.Of("check-ignore").Should().NotBeEmpty();
		git.Of("--exclude-per-directory=.gitignore").Should()
			.Contain(call => call.Variables!.Contains("GIT_INDEX_FILE=", StringComparison.Ordinal), "against no index")
			.And.Contain(call => !call.Variables!.Contains("GIT_INDEX_FILE=", StringComparison.Ordinal), "against the index");
		git.Of("hash-object").Should()
			.Contain(call => call.Line.EndsWith("|--|marked/.gitignore", StringComparison.Ordinal), "the marked .gitignore")
			.And.Contain(call => call.Line.Split('|').Contains("one.txt"), "the comparison of the tracked files");
		time.Made.Select(timer => timer.Due).Should().OnlyContain(due => due == TimeSpan.FromMinutes(2));
		time.Made.Select(timer => timer.CallsBefore).Should().Equal(
			Enumerable.Range(0, git.Calls.Count), "each command has a timer of its own, made right before it");
		git.Tokens.Should().HaveCount(git.Calls.Count).And.OnlyHaveUniqueItems("each command runs under its own limit")
			.And.NotContain(TestContext.Current.CancellationToken, "none runs on the caller's token alone");
	}

	// A cancel of the caller's own is no time-out: it ends the status with the exception, as it does everywhere.
	[Theory]
	[InlineData("the first command")]
	[InlineData("git status")]
	public async Task StatusAsync_CallerCancels_ThrowsAndAnswersNothing(string waits)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(waits);
		using CancellationTokenSource caller =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		bool Waits(IReadOnlyList<string> args)
		{
			return waits == "the first command" || args.Contains("status");
		}

		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: Unscripted(args),
			Before = args => Waits(args) ? caller.CancelAsync() : Task.CompletedTask,
			Waits = Waits,
		};

		// Act
		// Under a limit far below the status's own, so a command the cancel doesn't reach fails the test: the time
		// limit would end it two minutes later, with the same exception.
		Func<Task> act = () => WorktreeGit.StatusAsync(git, "/repo/.worktrees/42", caller.Token)
			.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

		// Assert
		await act.Should().ThrowAsync<OperationCanceledException>();
		git.Calls.Should().HaveCount(waits == "the first command" ? 1 : git.Calls.Count).And.NotBeEmpty();
		git.Of("status").Should().HaveCount(waits == "the first command" ? 0 : 1);
		git.Calls[^1].Line.Should().EndWith(waits == "the first command" ? "|" + FiltersLookup : "|" + Status);
	}

	// git exits 0 when it can't open a folder, and only warns: what the folder holds is then in no listing. The
	// warning's text is git's own, read in the C locale.
	[Theory]
	[InlineData("an untracked folder of mode 000 that holds a file")]
	[InlineData("a folder of mode 000 a committed .gitignore ignores")]
	[InlineData("an untracked folder of mode 000 in a populated submodule")]
	[InlineData("an untracked folder of mode 000, with git status's warning withheld")]
	[InlineData("an untracked folder of mode 000, with the listing's warning withheld")]
	[InlineData("an untracked folder of mode 000, with both warnings withheld")]
	[InlineData("an unrelated warning scripted for git status")]
	[InlineData("an unrelated warning scripted for the listing")]
	[InlineData("the folder's warning scripted after an unrelated one")]
	public async Task StatusAsync_GitCouldNotOpenAFolder_FailsWithItsWarning(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		const string Warning = "warning: could not open directory 'locked/': Permission denied\n";
		const string Unrelated = "warning: unable to access 'elsewhere/.gitignore': Input/output error\n";
		bool onDisk = row.Contains("mode 000", StringComparison.Ordinal);
		Assert.SkipWhen(onDisk && OperatingSystem.IsWindows(), "Windows keeps no such mode.");
		Assert.SkipWhen(onDisk && Environment.IsPrivilegedProcess, "Root opens a folder without the permission too.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string holds = root;
		if (row.EndsWith("a committed .gitignore ignores", StringComparison.Ordinal))
		{
			await CommitFileAsync(real, root, ".gitignore", "locked/\n");
		}
		else if (row.EndsWith("in a populated submodule", StringComparison.Ordinal))
		{
			holds = await NewRepositoryAsync(real, Path.Combine(root, "lib"), "inner.txt");
			string head = (await GitAsync(real, holds, "rev-parse", "HEAD")).Trim();
			await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
			await GitAsync(real, root, "commit", "-m", "lib");
		}

		static bool IsStatus(IReadOnlyList<string> args)
		{
			return args.Contains("status");
		}

		static bool IsListing(IReadOnlyList<string> args)
		{
			return args.Contains("--exclude-standard");
		}

		RecordingGit git = new(real)
		{
			After = (args, result) => row switch
			{
				"an untracked folder of mode 000, with git status's warning withheld" when IsStatus(args)
					=> result with { Error = string.Empty },
				"an untracked folder of mode 000, with the listing's warning withheld" when IsListing(args)
					=> result with { Error = string.Empty },
				"an untracked folder of mode 000, with both warnings withheld" when IsStatus(args) || IsListing(args)
					=> result with { Error = string.Empty },
				"an unrelated warning scripted for git status" when IsStatus(args) => result with { Error = Unrelated },
				"an unrelated warning scripted for the listing" when IsListing(args) => result with { Error = Unrelated },
				"the folder's warning scripted after an unrelated one" when IsStatus(args)
					=> result with { Error = Unrelated + Warning },
				_ => result,
			},
		};
		string locked = Path.Combine(holds, "locked");
		if (onDisk)
		{
			await WriteAsync(holds, "locked/new.cs", "new\n");
			SetMode(locked, UnixFileMode.None);
		}

		try
		{
			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(row switch
			{
				// As it was: git status's own error text is handed on with its answer, and the listing's never was.
				"an unrelated warning scripted for git status" => new CommandResult(0, string.Empty, Unrelated),
				"an unrelated warning scripted for the listing" => new CommandResult(0, string.Empty, string.Empty),
				"the folder's warning scripted after an unrelated one"
					=> new CommandResult(128, string.Empty, Unrelated + Warning),

				// With no warning to refuse it, the status goes on to its look at the disk, which passes the folder
				// over. git lists nothing for a folder it can't open, so the answer is a clean one.
				"an untracked folder of mode 000, with both warnings withheld"
					=> new CommandResult(0, string.Empty, string.Empty),
				_ => new CommandResult(128, string.Empty, Warning),
			});
			List<(string Line, string? Variables)> warners =
				[.. git.Calls.Where(call => IsStatus(call.Line.Split('|')) || IsListing(call.Line.Split('|')))];
			warners.Should().HaveCountGreaterThanOrEqualTo(status.ExitCode == 0 ? 2 : 1).And.OnlyContain(
				call => call.Variables!.Split('|', StringSplitOptions.None).Contains("LC_ALL=C"),
				"the warning is read in git's own words, whatever the person's language");
		}
		finally
		{
			if (onDisk)
			{
				SetMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	// A sandboxed command can write the system's temporary folder, so the index that must not exist isn't named there:
	// a file planted at a name there would be read as the index.
	[Fact]
	public async Task StatusAsync_FolderListedAgainstNoIndex_NamesAnIndexInTheCacheFolder()
	{
		// Arrange
		PersonsGit real = OwnGit();
		string root = await RepositoryInsideACheckoutAsync(real);
		string cache = Directory.CreateDirectory(Path.Combine(_outside.Path, "cache")).FullName;
		string missing = Path.Combine(_outside.Path, "no-cache");
		RecordingGit first = new(real);
		RecordingGit second = new(real);
		RecordingGit absent = new(real);
		RecordingGit publicly = new(real);

		// A linked worktree whose status needs that listing too, for the removal's own status.
		string checkout = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "checkout"), "one.txt");
		await CommitFileAsync(real, checkout, ".gitignore", "bin/\n");
		await WriteAsync(checkout, "src/bin/kept.txt", "kept\n");
		await GitAsync(real, checkout, "add", "--force", "src/bin/kept.txt");
		await GitAsync(real, checkout, "commit", "-m", "src/bin/kept.txt");
		string linked = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, checkout, "worktree", "add", linked, "-b", "feature/12-x");
		await ExcludeAsync(real, linked, "src/");
		await WriteAsync(linked, "src/bin/out.dll", "built\n");
		RecordingGit removal = new(real);

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(removal, checkout, linked, TestContext.Current.CancellationToken);
		CommandResult[] statuses =
		[
			await StatusWithCacheAsync(first, root, cache),
			await StatusWithCacheAsync(second, root, cache),
			await StatusWithCacheAsync(absent, root, missing),
			await WorktreeGit.StatusAsync(publicly, root, TestContext.Current.CancellationToken),
		];

		// Assert
		statuses.Should().OnlyContain(status => status == new CommandResult(0, string.Empty, string.Empty));
		NoIndexOf(first).Should().NotBeEmpty().And.OnlyContain(index => Path.GetDirectoryName(index) == cache);
		NoIndexOf(second).Should().NotBeEmpty().And.NotIntersectWith(NoIndexOf(first), "each status has a new name");
		Directory.EnumerateFileSystemEntries(cache).Should().BeEmpty("the status makes neither a file nor a folder there");
		NoIndexOf(absent).Should().NotBeEmpty().And.OnlyContain(index => Path.GetDirectoryName(index) == missing);
		Directory.Exists(missing).Should().BeFalse("a cache folder that isn't there isn't made");
		string persons = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
		NoIndexOf(publicly).Should().NotBeEmpty().And.OnlyContain(index => Path.GetDirectoryName(index) == persons);
		NoIndexOf(first).Concat(NoIndexOf(publicly)).Should().OnlyContain(index => !Path.Exists(index));
		removed.ExitCode.Should().Be(0, removed.Error);
		NoIndexOf(removal).Should().NotBeEmpty("the removal's own status lists the folder against no index")
			.And.OnlyContain(index => Path.GetDirectoryName(index) == persons)
			.And.OnlyContain(index => !Path.Exists(index));
	}

	// With no home folder there is no cache folder, and a name without one would be a file in the current directory.
	[Theory]
	[InlineData("")]
	[InlineData("   ")]
	public async Task StatusAsync_CacheFolderIsBlank_FailsBeforeAnyGitCommand(string cache)
	{
		// Arrange
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: new CommandResult(0, string.Empty, string.Empty),
		};

		// Act
		CommandResult status = await StatusWithCacheAsync(git, "/repo/.worktrees/42", cache);

		// Assert
		status.Should().Be(new CommandResult(
			128,
			string.Empty,
			"The person's cache folder is missing (no home folder), so /repo/.worktrees/42's changes can't be read.\n"));
		git.Calls.Should().BeEmpty();
	}

	// git lists nothing for an entry named .git that is no folder, and nothing for a folder that holds only one: a
	// plain file, a link or a named pipe there is in none of git's listings, so the look at the disk reports it, by
	// what it is in its folder and never by what it holds or leads to.
	[Theory]
	[InlineData("notes/.git as a plain file with contents", "?? notes/")]
	[InlineData("notes/.git as an empty file", "?? notes/")]
	[InlineData("notes/.git as a dangling link", "?? notes/")]
	[InlineData("notes/.git as a link to a plain file", "?? notes/")]
	[InlineData("notes/.git as a link to an empty folder", "?? notes/")]
	[InlineData("notes/.git as a named pipe", "?? notes/")]
	[InlineData("a/notes/.git as a plain file", "?? a/")]
	[InlineData(".tools/notes/.git as a plain file", "?? .tools/")]
	[InlineData("notes/a/.git and notes/b/.git as plain files", "?? notes/")]
	[InlineData("src/.git as a plain file where src/ holds a tracked file", "?? src/.git")]
	[InlineData("src/.git as a dangling link where src/ holds a tracked file", "?? src/.git")]
	[InlineData("src/.git as a named pipe where src/ holds a tracked file", "?? src/.git")]
	[InlineData("src/.git as a plain file where the committed root .gitignore holds /src/.git", "")]
	[InlineData("notes/.git as a plain file with info/exclude naming notes/", "?? notes/")]
	[InlineData("notes/.git as a plain file with a committed .gitignore naming notes/", "")]
	[InlineData("lib/notes/.git as a plain file in a populated submodule", " M lib")]
	[InlineData("a whole linked worktree of the repository at notes", "?? notes/")]
	[InlineData("a clean linked worktree the status is asked for", "")]
	[InlineData("a clean populated submodule whose own .git is a file", "")]
	[InlineData("asked as Windows: src/.GIT as a plain file where src/ holds a tracked file", "?? src/.GIT")]
	public async Task StatusAsync_GitBelowTheTopThatIsNoFolder_ReportsItOnce(string row, string lines)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(lines);
		bool linkOrPipe = row.Contains("link to", StringComparison.Ordinal)
			|| row.Contains("dangling", StringComparison.Ordinal) || row.Contains("pipe", StringComparison.Ordinal);
		Assert.SkipWhen(linkOrPipe && OperatingSystem.IsWindows(), "A shell makes the pipe, and a link needs a privilege.");
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string asked = root;

		// Makes the entry in a folder of the worktree, which is made first.
		async Task EntryAsync(string worktree, string path, string kind)
		{
			string entry = Path.Combine([worktree, .. path.Split('/')]);
			Directory.CreateDirectory(Path.GetDirectoryName(entry)!);
			switch (kind)
			{
				case "a plain file":
					await File.WriteAllTextAsync(entry, "gitdir: nowhere\n", TestContext.Current.CancellationToken);
					break;
				case "an empty file":
					await File.WriteAllTextAsync(entry, string.Empty, TestContext.Current.CancellationToken);
					break;
				case "a dangling link":
					File.CreateSymbolicLink(entry, Path.Combine(_outside.Path, "missing"));
					break;
				case "a link to a plain file":
					await WriteAsync(_outside.Path, "plain.txt", "plain\n");
					File.CreateSymbolicLink(entry, Path.Combine(_outside.Path, "plain.txt"));
					break;
				case "a link to an empty folder":
					File.CreateSymbolicLink(entry, Directory.CreateDirectory(Path.Combine(_outside.Path, "empty")).FullName);
					break;
				default:
					await NamedPipeAsync(entry);
					break;
			}
		}

		switch (row)
		{
			case "notes/.git as a plain file with contents":
				await EntryAsync(root, "notes/.git", "a plain file");
				break;
			case "notes/.git as an empty file":
			case "notes/.git as a dangling link":
			case "notes/.git as a link to a plain file":
			case "notes/.git as a link to an empty folder":
			case "notes/.git as a named pipe":
				await EntryAsync(root, "notes/.git", row["notes/.git as ".Length..]);
				break;
			case "a/notes/.git as a plain file":
				await EntryAsync(root, "a/notes/.git", "a plain file");
				break;
			case ".tools/notes/.git as a plain file":
				await EntryAsync(root, ".tools/notes/.git", "a plain file");
				break;
			case "notes/a/.git and notes/b/.git as plain files":
				await EntryAsync(root, "notes/a/.git", "a plain file");
				await EntryAsync(root, "notes/b/.git", "a plain file");
				break;
			case "src/.git as a plain file where src/ holds a tracked file":
			case "src/.git as a dangling link where src/ holds a tracked file":
			case "src/.git as a named pipe where src/ holds a tracked file":
				await CommitFileAsync(git, root, "src/kept.txt", "kept\n");
				await EntryAsync(
					root, "src/.git", row["src/.git as ".Length..^" where src/ holds a tracked file".Length]);
				break;
			case "src/.git as a plain file where the committed root .gitignore holds /src/.git":
				await CommitFileAsync(git, root, "src/kept.txt", "kept\n");
				await CommitFileAsync(git, root, ".gitignore", "/src/.git\n");
				await EntryAsync(root, "src/.git", "a plain file");
				break;
			case "notes/.git as a plain file with info/exclude naming notes/":
				await EntryAsync(root, "notes/.git", "a plain file");
				await ExcludeAsync(git, root, "notes/");
				break;
			case "notes/.git as a plain file with a committed .gitignore naming notes/":
				await CommitFileAsync(git, root, ".gitignore", "notes/\n");
				await EntryAsync(root, "notes/.git", "a plain file");
				break;
			case "lib/notes/.git as a plain file in a populated submodule":
				string lib = await NewRepositoryAsync(git, Path.Combine(root, "lib"), "inner.txt");
				string head = (await GitAsync(git, lib, "rev-parse", "HEAD")).Trim();
				await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
				await GitAsync(git, root, "commit", "-m", "lib");
				await EntryAsync(lib, "notes/.git", "a plain file");
				break;
			case "a whole linked worktree of the repository at notes":
				await GitAsync(git, root, "worktree", "add", Path.Combine(root, "notes"), "-b", "feature/20-x");
				File.Exists(Path.Combine(root, "notes", ".git")).Should().BeTrue("a linked worktree's .git is a file");
				break;
			case "a clean linked worktree the status is asked for":
				asked = Path.Combine(_folder.Path, "linked");
				await GitAsync(git, root, "worktree", "add", asked, "-b", "feature/20-x");
				File.Exists(Path.Combine(asked, ".git")).Should().BeTrue("a linked worktree's .git is a file");
				break;
			case "a clean populated submodule whose own .git is a file":
				string place = Directory.CreateDirectory(Path.Combine(root, "lib")).FullName;
				Directory.CreateDirectory(Path.Combine(root, ".git", "modules"));
				await GitAsync(
					git, place, "init", "--initial-branch=main", "--separate-git-dir",
					Path.Combine(root, ".git", "modules", "lib"));
				await NewRepositoryAsync(git, place, "inner.txt");
				File.Exists(Path.Combine(place, ".git")).Should().BeTrue("its own .git is a file that names its git dir");
				string commit = (await GitAsync(git, place, "rev-parse", "HEAD")).Trim();
				await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{commit},lib");
				await GitAsync(git, root, "commit", "-m", "lib");
				break;
			default:
				await CommitFileAsync(git, root, "src/kept.txt", "kept\n");
				await EntryAsync(root, "src/.GIT", "a plain file");
				break;
		}

		// Act
		// On another thread and under a limit, so code that opens the pipe itself fails the test and doesn't hang it.
		// The row on letter case hands the platform in, so it runs on any machine.
		CancellationToken token = TestContext.Current.CancellationToken;
		Func<Task<CommandResult>> ask = row.StartsWith("asked as Windows", StringComparison.Ordinal)
			? () => WorktreeGit.StatusAsync(git, asked, windows: true, token)
			: () => WorktreeGit.StatusAsync(git, asked, token);
		CommandResult status = await Task.Run(ask).WaitAsync(TimeSpan.FromSeconds(30), token);

		// Assert
		status.Should().Be(new CommandResult(0, lines.Length == 0 ? string.Empty : lines + "\n", string.Empty));
	}

	// A look at a tracked path can fail without showing the path is gone, as below a folder that can't be searched:
	// git's own status then lists nothing for it and exits 0, so nothing says whether it changed. Only a path shown
	// to be missing is git's status's to list.
	[Theory]
	[InlineData("sub/one.txt edited")]
	[InlineData("sub/one.txt unedited")]
	[InlineData("a tracked link sub/out that now leads elsewhere")]
	[InlineData("a populated submodule at sub/lib with an edit in it")]
	[InlineData("sub/one.txt edited in a populated submodule lib")]
	[InlineData("sub/one.txt with an assume-unchanged mark")]
	[InlineData("sub/one.txt staged with an edit")]
	[InlineData("a scripted entry whose name part has 300 characters")]
	[InlineData("a scripted entry with nothing in its place")]
	[InlineData("a scripted entry whose folder is missing")]
	[InlineData("git's own Permission denied on a status that exits 0")]
	public async Task StatusAsync_TrackedPathThatCannotBeLookedAt_FailsUnlessItIsMissing(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		const string Id = "3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6";
		const string Denied = "one.txt: Permission denied\n";
		bool scripted = row.Contains("scripted", StringComparison.Ordinal)
			|| row.StartsWith("git's", StringComparison.Ordinal);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no such mode, and takes a longer name.");
		Assert.SkipWhen(!scripted && Environment.IsPrivilegedProcess, "Root looks into a folder without the permission.");
		PersonsGit real = OwnGit();
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string one = (await GitAsync(real, root, "rev-parse", "HEAD:one.txt")).Trim();

		// The folder whose index holds the path, the path, and the answer of a row that is no refusal.
		string holds = root;
		string path = "sub/one.txt";
		CommandResult? kept = null;
		bool plainIsEmpty = true;
		string? listed = null;
		bool noStatus = false;
		string error = string.Empty;
		switch (row)
		{
			case "sub/one.txt edited":
				await CommitFileAsync(real, root, "sub/one.txt", "one\n");
				await WriteAsync(root, "sub/one.txt", "edited\n");
				break;
			case "sub/one.txt unedited":
				await CommitFileAsync(real, root, "sub/one.txt", "one\n");
				break;
			case "a tracked link sub/out that now leads elsewhere":
				path = "sub/out";
				string link = Path.Combine(root, "sub", "out");
				Directory.CreateDirectory(Path.Combine(root, "sub"));
				File.CreateSymbolicLink(link, "one.txt");
				await GitAsync(real, root, "add", "sub/out");
				await GitAsync(real, root, "commit", "-m", "a link");
				File.Delete(link);
				File.CreateSymbolicLink(link, "elsewhere");
				break;
			case "a populated submodule at sub/lib with an edit in it":
				path = "sub/lib";
				string inner = await NewRepositoryAsync(real, Path.Combine(root, "sub", "lib"), "inner.txt");
				string head = (await GitAsync(real, inner, "rev-parse", "HEAD")).Trim();
				await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{head},sub/lib");
				await GitAsync(real, root, "commit", "-m", "lib");
				await WriteAsync(inner, "inner.txt", "edited\n");
				break;
			case "sub/one.txt edited in a populated submodule lib":
				holds = await NewRepositoryAsync(real, Path.Combine(root, "lib"), "inner.txt");
				await CommitFileAsync(real, holds, "sub/one.txt", "one\n");
				string commit = (await GitAsync(real, holds, "rev-parse", "HEAD")).Trim();
				await GitAsync(real, root, "update-index", "--add", "--cacheinfo", $"160000,{commit},lib");
				await GitAsync(real, root, "commit", "-m", "lib");
				await WriteAsync(holds, "sub/one.txt", "edited\n");
				break;
			case "sub/one.txt with an assume-unchanged mark":
				await CommitFileAsync(real, root, "sub/one.txt", "one\n");
				await GitAsync(real, root, "update-index", "--assume-unchanged", "sub/one.txt");
				kept = new CommandResult(0, " M sub/one.txt\n", string.Empty);
				plainIsEmpty = false;
				break;
			case "sub/one.txt staged with an edit":
				await CommitFileAsync(real, root, "sub/one.txt", "one\n");
				await WriteAsync(root, "sub/one.txt", "edited\n");
				await GitAsync(real, root, "add", "sub/one.txt");
				kept = new CommandResult(0, "M  sub/one.txt\n", string.Empty);
				plainIsEmpty = false;
				break;
			case "a scripted entry whose name part has 300 characters":
				// No file system takes a name that long, so the look fails and shows nothing about the path.
				path = new string('x', 300);
				listed = $"100644 {one} 0\tone.txt\0100644 {Id} 0\t{path}\0";
				break;
			case "a scripted entry with nothing in its place":
				listed = $"100644 {Id} 0\tgone.txt\0100644 {one} 0\tone.txt\0";
				noStatus = true;
				kept = new CommandResult(0, string.Empty, string.Empty);
				break;
			case "a scripted entry whose folder is missing":
				listed = $"100644 {Id} 0\tgone/one.txt\0100644 {one} 0\tone.txt\0";
				noStatus = true;
				kept = new CommandResult(0, string.Empty, string.Empty);
				break;
			default:
				// Every tracked file is whole and can be looked at: the text alone is no reason to refuse.
				error = Denied;
				kept = new CommandResult(0, string.Empty, Denied);
				break;
		}

		RecordingGit git = new(real)
		{
			Answer = args => listed is not null && args.Contains("--stage") ? new CommandResult(0, listed, string.Empty)
				: noStatus && args.Contains("status") ? new CommandResult(0, string.Empty, string.Empty)
				: null,
			After = (args, result) => error.Length > 0 && args.Contains("status") ? result with { Error = error } : result,
		};
		string locked = Path.Combine(holds, "sub");
		try
		{
			if (!scripted)
			{
				// The folder can be listed and not searched, so nothing in it can be looked at.
				SetMode(locked, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
				if (plainIsEmpty)
				{
					(await PlainStatusAsync(real, root)).Should().BeEmpty("plain git lists nothing for the path, and exits 0");
				}
			}

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			// A row on real git that keeps its line may carry git's own warning for the folder, which fails nothing.
			CommandResult judged = kept is not null && !scripted ? status with { Error = string.Empty } : status;
			judged.Should().Be(kept ?? new CommandResult(
				128,
				string.Empty,
				$"{holds} has a tracked path that can't be looked at ({path}), so its changes can't be read.\n"));
			if (kept is null)
			{
				git.Of("hash-object").Should().BeEmpty("no file is hashed once a path can't be looked at");
			}
		}
		finally
		{
			if (!scripted)
			{
				SetMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	// Real git always answers a path for the place of info/attributes. A blank answer names no file that could be
	// looked at, so it says nothing about whether one is there.
	[Theory]
	[InlineData("the full path", "")]
	[InlineData("the full path", "\n")]
	[InlineData("the full path", "  \n")]
	[InlineData("the path as written", "")]
	[InlineData("the path as written", "\n")]
	[InlineData("the path as written", "  \n")]
	[InlineData("the full path, in a populated submodule alone", "\n")]
	[InlineData("the path as written, in a populated submodule alone", "\n")]
	[InlineData("neither", "")]
	public async Task StatusAsync_PlaceOfInfoAttributesIsBlank_FailsBeforeItsGitStatus(string lookup, string answer)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(lookup);
		bool inLib = lookup.EndsWith("in a populated submodule alone", StringComparison.Ordinal);
		bool full = lookup.StartsWith("the full path", StringComparison.Ordinal);
		string root = Path.Combine(_folder.Path, "repo");
		string lib = Path.Combine(root, "lib");
		if (inLib)
		{
			Directory.CreateDirectory(Path.Combine(lib, ".git"));
		}

		// The other lookup, and both in the folder that isn't the row's, answer a path where no file is.
		bool Blank(IReadOnlyList<string> args)
		{
			return lookup != "neither" && args.Contains("info/attributes")
				&& args.Contains("--path-format=absolute") == full && args[1] == (inLib ? lib : root);
		}

		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => Blank(args) ? new CommandResult(0, answer, string.Empty)
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: inLib && args[1] == root && args.Contains("--stage")
					? new CommandResult(0, "160000 3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6 0\tlib\0", string.Empty)
				: Unscripted(args),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		if (lookup == "neither")
		{
			status.Should().Be(new CommandResult(0, string.Empty, string.Empty));
			git.Of("status").Should().ContainSingle();
			return;
		}

		string named = inLib ? lib : root;
		status.Should().Be(new CommandResult(
			128,
			string.Empty,
			$"git rev-parse printed no path for {named}'s info/attributes, so its changes can't be read.\n"));
		git.Calls.Should().Contain(call => call.Line.StartsWith($"-C|{named}|", StringComparison.Ordinal))
			.And.NotContain(
				call => call.Line.StartsWith($"-C|{named}|", StringComparison.Ordinal)
					&& call.Line.EndsWith("|" + Status, StringComparison.Ordinal),
				"the folder is refused before its git status runs");
		if (!inLib)
		{
			git.Of("status").Should().BeEmpty();
		}
	}

	// A folder whose name isn't UTF-8 can't be looked into for a .git, and git lists nothing for one that holds only
	// that, or nothing at all. So nothing vouches for it unless git's own status lists it or a committed rule ignores
	// a folder above it.
	[Theory]
	[InlineData("li<FF>b/.git/new.cs", "li\uFFFDb", "")]
	[InlineData("li<FF>b/.git as a plain file", "li\uFFFDb", "")]
	[InlineData("src/li<FF>b/.git/new.cs where src/ holds a tracked file", "src/li\uFFFDb", "")]
	[InlineData("li<FF>b/.git/new.cs in a populated submodule lib", "li\uFFFDb", "")]
	[InlineData("notes/li<FF>b/.git/new.cs with info/exclude naming notes/", "notes/li\uFFFDb", "")]
	[InlineData("li<FF>b/.git/new.cs with a committed .gitignore holding li*", "li\uFFFDb", "")]
	[InlineData("an empty li<FF>b", "li\uFFFDb", "")]
	[InlineData("li<FF>b/new.cs beside li<FF>b/.git/new.cs, which git lists", "", "?? \"li\\377b/\"\n")]
	[InlineData("notes/new.cs beside notes/li<FF>b/.git/new.cs, where git lists the folder above", "", "?? notes/\n")]
	[InlineData("bin/li<FF>b/.git/new.cs with a committed .gitignore naming bin/", "", "")]
	[InlineData("li<FF>b/one.txt committed and unedited beside li<FF>b/.git/new.cs", "li\uFFFDb/one.txt", "")]
	public async Task StatusAsync_FolderWithANameThatIsNotUtf8_IsRefusedUnlessListedOrIgnored(
		string row, string refused, string lines)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		ArgumentNullException.ThrowIfNull(refused);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The folder is made by a shell.");
		const string Folder = "d=\"$0/$1/li$(printf '\\377')b\"; ";
		const string WithGit = Folder + "mkdir -p \"$d/.git\" && echo new > \"$d/.git/new.cs\"";
		PersonsGit git = OwnGit();
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		string named = root;
		string what = "folder";
		try
		{
			Assert.SkipUnless(
				await AwkwardFileNames.TryWriteAsync(_outside.Path, "li\uFFFDb", "probe\n"),
				"This file system refuses a name that isn't UTF-8.");
			switch (row)
			{
				case "li<FF>b/.git/new.cs":
					await NotUtf8Async(root, string.Empty, WithGit);
					break;
				case "li<FF>b/.git as a plain file":
					await NotUtf8Async(root, string.Empty, Folder + "mkdir -p \"$d\" && echo nowhere > \"$d/.git\"");
					break;
				case "src/li<FF>b/.git/new.cs where src/ holds a tracked file":
					await CommitFileAsync(git, root, "src/kept.txt", "kept\n");
					await NotUtf8Async(root, "src", WithGit);
					break;
				case "li<FF>b/.git/new.cs in a populated submodule lib":
					named = await NewRepositoryAsync(git, Path.Combine(root, "lib"), "inner.txt");
					string head = (await GitAsync(git, named, "rev-parse", "HEAD")).Trim();
					await GitAsync(git, root, "update-index", "--add", "--cacheinfo", $"160000,{head},lib");
					await GitAsync(git, root, "commit", "-m", "lib");
					await NotUtf8Async(named, string.Empty, WithGit);
					break;
				case "notes/li<FF>b/.git/new.cs with info/exclude naming notes/":
					await ExcludeAsync(git, root, "notes/");
					await NotUtf8Async(root, "notes", WithGit);
					break;
				case "li<FF>b/.git/new.cs with a committed .gitignore holding li*":
					// The rule is a commit's, but it's on the folder's own name, which can't be asked about.
					await CommitFileAsync(git, root, ".gitignore", "li*\n");
					await NotUtf8Async(root, string.Empty, WithGit);
					break;
				case "an empty li<FF>b":
					await NotUtf8Async(root, string.Empty, Folder + "mkdir -p \"$d\"");
					break;
				case "li<FF>b/new.cs beside li<FF>b/.git/new.cs, which git lists":
					await NotUtf8Async(root, string.Empty, WithGit + " && echo new > \"$d/new.cs\"");
					break;
				case "notes/new.cs beside notes/li<FF>b/.git/new.cs, where git lists the folder above":
					await WriteAsync(root, "notes/new.cs", "new\n");
					await NotUtf8Async(root, "notes", WithGit);
					break;
				case "bin/li<FF>b/.git/new.cs with a committed .gitignore naming bin/":
					await CommitFileAsync(git, root, ".gitignore", "bin/\n");
					await NotUtf8Async(root, "bin", WithGit);
					break;
				default:
					// The tracked file's refusal comes first: it is the one the Gate's message has named so far.
					what = "tracked file";
					await NotUtf8Async(
						root, string.Empty,
						WithGit + " && echo one > \"$d/one.txt\" && git -C \"$0\" add -A && git -C \"$0\" commit -q -m odd");
					(await PlainStatusAsync(git, root)).Should().BeEmpty("the file is committed and unedited");
					break;
			}

			// Act
			CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

			// Assert
			status.Should().Be(refused.Length == 0
				? new CommandResult(0, lines, string.Empty)
				: new CommandResult(
					128,
					string.Empty,
					$"{named} has a {what} whose path isn't UTF-8 ({refused}), so its changes can't be read.\n"));
		}
		finally
		{
			await RemoveNotUtf8Async(root);
			await AwkwardFileNames.RemoveNotUtf8Async(_outside.Path);
		}
	}

	// What a scripted git answers a command its test has no answer for: for the place of info/attributes a path where
	// no file is, since a blank one is a refusal of its own, and nothing for any other command.
	private static CommandResult Unscripted(IReadOnlyList<string> args)
	{
		return new CommandResult(
			0, args.Contains("info/attributes") ? "/no-such-folder/info/attributes\n" : string.Empty, string.Empty);
	}

	// A status with the usual limit and clock, whose index that must not exist is named in this folder.
	private static Task<CommandResult> StatusWithCacheAsync(ICommandRunner git, string worktree, string cache)
	{
		return WorktreeGit.StatusAsync(
			git, worktree, OperatingSystem.IsWindows(), null, TimeProvider.System, cache,
			TestContext.Current.CancellationToken);
	}

	// The names the listings against an index that holds nothing gave that index.
	private static List<string> NoIndexOf(RecordingGit git)
	{
		const string Index = "GIT_INDEX_FILE=";
		return [.. git.Of("--exclude-per-directory=.gitignore")
			.SelectMany(call => call.Variables!.Split('|'))
			.Where(variable => variable.StartsWith(Index, StringComparison.Ordinal))
			.Select(variable => variable[Index.Length..])];
	}

	// A clock that keeps each timer it's asked for, with its due time and how many git commands had run by then, and
	// fires one only when a test says so.
	private sealed class RecordingTime(Func<int> calls) : TimeProvider
	{
		private readonly List<Timer> _timers = [];

		public List<(TimeSpan Due, int CallsBefore)> Made { get; } = [];

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			Made.Add((dueTime, calls()));
			Timer timer = new(callback, state);
			_timers.Add(timer);
			return timer;
		}

		public void FireLatest()
		{
			_timers[^1].Fire();
		}

		private sealed class Timer(TimerCallback callback, object? state) : ITimer
		{
			private bool _disposed;

			public void Fire()
			{
				if (!_disposed)
				{
					callback(state);
				}
			}

			public bool Change(TimeSpan dueTime, TimeSpan period)
			{
				return !_disposed;
			}

			public void Dispose()
			{
				_disposed = true;
			}

			public ValueTask DisposeAsync()
			{
				_disposed = true;
				return ValueTask.CompletedTask;
			}
		}
	}

	// A git that runs every command with one more setting of the kind a script inherits through GIT_CONFIG_COUNT,
	// placed after the command's own, which git reads in the scope "command".
	private sealed class WithASetting(ICommandRunner git, string key, string value) : ICommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return RunAsync(args, new Dictionary<string, string>(StringComparer.Ordinal), cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal);
			int count = both.TryGetValue("GIT_CONFIG_COUNT", out string? written)
				? int.Parse(written, CultureInfo.InvariantCulture)
				: 0;
			both["GIT_CONFIG_KEY_" + count.ToString(CultureInfo.InvariantCulture)] = key;
			both["GIT_CONFIG_VALUE_" + count.ToString(CultureInfo.InvariantCulture)] = value;
			both["GIT_CONFIG_COUNT"] = (count + 1).ToString(CultureInfo.InvariantCulture);
			return git.RunAsync(args, both, cancellationToken);
		}
	}

	// Gives a file or folder a mode, where the platform keeps one.
	private static void SetMode(string path, UnixFileMode mode)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path, mode);
		}
	}

	// Makes a named pipe, which a read that opens it waits on for ever.
	private static async Task NamedPipeAsync(string path)
	{
		CommandResult pipe = await new ProcessCommandRunner("mkfifo")
			.RunAsync([path], TestContext.Current.CancellationToken);
		pipe.ExitCode.Should().Be(0, pipe.Error);
	}

	// Runs a shell script that makes a file or a folder whose name isn't UTF-8 in a folder of the worktree, which is
	// made first. .NET can't pass such a byte as an argument, so the script's own printf makes the name: "$0" is the
	// worktree and "$1" the folder in it.
	private static async Task NotUtf8Async(string root, string folder, string script)
	{
		Directory.CreateDirectory(Path.Combine([root, .. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)]));
		CommandResult made = await new ProcessCommandRunner("sh")
			.RunAsync(["-c", script, root, folder.Length == 0 ? "." : folder], TestContext.Current.CancellationToken);
		made.ExitCode.Should().Be(0, made.Error);
	}

	// .NET can't name such a file either, so a shell removes each place a test makes one in before the folder is
	// deleted.
	private static async Task RemoveNotUtf8Async(string root)
	{
		await new ProcessCommandRunner("sh").RunAsync(
			[
				"-c",
				"rm -rf \"$0\"/li*b \"$0\"/bin \"$0\"/sub/li*b \"$0\"/sub/out \"$0\"/src; "
					+ "LC_ALL=C find \"$0\" -depth -name \"*$(printf '\\377')*\" -exec rm -rf {} +",
				root,
			],
			CancellationToken.None);
	}

	// A repository of its own, whose .git is a folder, in a folder the checkout around it ignores by a committed
	// .gitignore. In it info/exclude names src/, the committed rule ignores src/bin/, and that folder holds a tracked
	// file, an untracked .gitignore of its own and build output: its plain status is empty.
	private async Task<string> RepositoryInsideACheckoutAsync(ICommandRunner git)
	{
		string around = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "around"), "one.txt");
		await CommitFileAsync(git, around, ".gitignore", ".worktrees/\n");
		string root = await NewRepositoryAsync(git, Path.Combine(around, ".worktrees", "42"), "one.txt");
		Directory.Exists(Path.Combine(root, ".git")).Should().BeTrue("its own .git is a folder");
		await CommitFileAsync(git, root, ".gitignore", "bin/\n");
		await WriteAsync(root, "src/bin/kept.txt", "kept\n");
		await GitAsync(git, root, "add", "--force", "src/bin/kept.txt");
		await GitAsync(git, root, "commit", "-m", "src/bin/kept.txt");
		await ExcludeAsync(git, root, "src/");
		await WriteAsync(root, "src/bin/.gitignore", "*\n");
		await WriteAsync(root, "src/bin/out.dll", "built\n");
		(await PlainStatusAsync(git, root)).Should().BeEmpty();
		return root;
	}

	// The clean checkout whose committed .gitignore names .worktrees/, and its linked worktree two folders below it,
	// as a job's is, with an edited one.txt.
	private async Task<(string Checkout, string Worktree)> CheckoutWithAnEditedWorktreeAsync(ICommandRunner git)
	{
		string checkout = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		await CommitFileAsync(git, checkout, ".gitignore", ".worktrees/\n");
		string worktree = Path.Combine(checkout, ".worktrees", "42");
		await GitAsync(git, checkout, "worktree", "add", worktree, "-b", "feature/42-x");
		await WriteAsync(worktree, "one.txt", "edited\n");
		(await PlainStatusAsync(git, worktree)).Should().Be(" M one.txt\n", "its own .git still answers for it");
		return (checkout, worktree);
	}

	// What a status reports for the worktree below.
	private static readonly string[] s_everyLookupReports =
	[
		" M edited/.gitignore", "?? edited/notes.txt", "?? sub/.gitignore", "?? sub/notes.txt", "?? only.txt",
		" M two.txt", " M marked/.gitignore",
	];

	// A real repository whose status needs every lookup: a committed .gitignore and the file it hides, which stays
	// hidden; an edited and an untracked .gitignore, each with a file it hides; a file only info/exclude hides; a
	// marked file; a marked .gitignore, whose contents have to be compared; a file a committed .gitattributes
	// converts, which is compared as git would store it; and a core.worktree that names the folder itself, so the
	// top-level folder is asked for. It has no submodule.
	private static async Task<string> WorktreeThatNeedsEveryLookupAsync(ICommandRunner git, string folder)
	{
		string root = await NewRepositoryAsync(git, folder, "one.txt", "two.txt", "edited/kept.txt", "sub/kept.txt");
		await CommitFileAsync(git, root, ".gitignore", "bin/\n");
		await CommitFileAsync(git, root, "edited/.gitignore", "none\n");
		await CommitFileAsync(git, root, "marked/.gitignore", "hidden.txt\n");

		// Checked out with CRLF, as the committed attribute says: its bytes aren't the blob's and it isn't edited.
		await Planted.CommitAttributeAsync(git, root, "crlf.txt text eol=crlf");
		await CommitFileAsync(git, root, "crlf.txt", "line\n");
		File.Delete(Path.Combine(root, "crlf.txt"));
		await GitAsync(git, root, "checkout-index", "-u", "--", "crlf.txt");
		await WriteAsync(root, "bin/out.dll", "built\n");
		await WriteAsync(root, "edited/.gitignore", "notes.txt\n");
		await WriteAsync(root, "edited/notes.txt", "notes\n");
		await WriteAsync(root, "sub/.gitignore", "notes.txt\n");
		await WriteAsync(root, "sub/notes.txt", "notes\n");
		await ExcludeAsync(git, root, "only.txt");
		await WriteAsync(root, "only.txt", "notes\n");
		await GitAsync(git, root, "update-index", "--assume-unchanged", "two.txt");
		await GitAsync(git, root, "update-index", "--skip-worktree", "marked/.gitignore");
		await WriteAsync(root, "marked/hidden.txt", "notes\n");
		await GitAsync(git, root, "config", "core.worktree", root);
		return root;
	}

	private Task<string> WorktreeThatNeedsEveryLookupAsync(ICommandRunner git)
	{
		return WorktreeThatNeedsEveryLookupAsync(git, Path.Combine(_folder.Path, "repo"));
	}

	// A git whose person's own config and default ignore file are the test's own, so nothing of the machine's person
	// hides a file or shows one. What the machine's system config names still counts.
	private PersonsGit OwnGit()
	{
		return new PersonsGit(
			new ProcessCommandRunner("git"), Path.Combine(_outside.Path, "gitconfig"), Path.Combine(_outside.Path, "xdg"));
	}

	// What plain git answers for a worktree's status, with the settings the worktree and the person have.
	private static Task<string> PlainStatusAsync(ICommandRunner git, string folder)
	{
		return GitAsync(git, folder, "--no-optional-locks", "status", "--porcelain");
	}

	// Writes a file in a worktree, with the folders above it.
	internal static async Task WriteAsync(string folder, string file, string content)
	{
		string path = Path.Combine([folder, .. file.Split('/')]);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
	}

	// Adds a line to the repository's own ignore file, info/exclude, which no commit holds.
	internal static async Task ExcludeAsync(ICommandRunner git, string folder, string line)
	{
		string file = (await GitAsync(git, folder, "rev-parse", "--path-format=absolute", "--git-path", "info/exclude"))
			.Trim();
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		await File.AppendAllTextAsync(file, line + "\n", TestContext.Current.CancellationToken);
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

	// The removal asks the status once more, right before git removes the worktree. A status that failed found
	// nothing out, so nothing is removed.
	[Theory]
	[InlineData("status")]
	[InlineData("--stage")]
	[InlineData("-v")]
	[InlineData("--others")]
	public async Task RemoveUnchangedAsync_ItsStatusFails_FailsWithGitsErrorAndRemovesNothing(string command)
	{
		// Arrange
		CommandResult planted = new(128, string.Empty, "fatal: planted\n");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		RecordingGit git = new(real)
		{
			Answer = args => args[1] == worktree && args.Contains(command) ? planted : null,
		};

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

		// Assert
		removed.Should().Be(planted);
		Directory.Exists(worktree).Should().BeTrue();
		git.Of(command).Should().ContainSingle(call => call.Line.StartsWith($"-C|{worktree}|", StringComparison.Ordinal));
		git.Calls.Should().NotContain(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
	}

	// A process a job's commands left running can name a filter or a hook while the removal's own status runs. They
	// are listed after that status, right before git is asked, so one written during it is off for the removal too.
	[Theory]
	[InlineData("a clean filter in the repository's config")]
	[InlineData("a clean filter in the worktree's own config.worktree")]
	[InlineData("a clean filter only a conditional include for the worktree's own git dir names")]
	[InlineData("a hook the worktree's own config.worktree names")]
	[InlineData("a hook only the checkout's own config.worktree names")]
	public async Task RemoveUnchangedAsync_FilterOrHookWrittenDuringItsStatus_IsTurnedOffForTheRemoval(string written)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(written);
		bool filter = written.StartsWith("a clean filter", StringComparison.Ordinal);
		Assert.SkipWhen(filter && OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");

		// The attribute is committed, as a status refuses one outside a commit, and names a filter no config has yet.
		await Planted.CommitAttributeAsync(real, root, "one.txt filter=planted");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
		async Task PlantAsync()
		{
			string program = _planted.Program("planted", "cat");
			switch (written)
			{
				case "a clean filter in the repository's config":
					await GitAsync(real, root, "config", "filter.planted.clean", program);
					break;
				case "a clean filter in the worktree's own config.worktree":
					await GitAsync(real, worktree, "config", "--worktree", "filter.planted.clean", program);
					break;
				case "a clean filter only a conditional include for the worktree's own git dir names":
					string included = Path.Combine(_outside.Path, "included.gitconfig");
					await GitAsync(real, root, "config", "--file", included, "filter.planted.clean", program);
					await GitAsync(real, root, "config", "includeIf.gitdir:**/worktrees/**.path", included);
					break;
				default:
					string named = written.Contains("checkout", StringComparison.Ordinal) ? root : worktree;
					await GitAsync(real, named, "config", "--worktree", "hook.planted.command", "true");
					await GitAsync(real, named, "config", "--worktree", "hook.planted.event", "post-rewrite");
					break;
			}

			if (filter)
			{
				// The control: git has to compare the touched file, and a plain status runs the filter to do so.
				Planted.Touch(Path.Combine(worktree, "one.txt"));
				await _planted.ControlAsync(real, worktree, ["planted"], ["one.txt"]);
			}
		}

		// Right before the comparison of the tracked files as they are, which runs no filter and is the last command
		// of the removal's status in the worktree: the touched file's bytes are the commit's, so nothing follows it.
		int writes = 0;
		List<int> statusesBefore = [];
		RecordingGit? recording = null;
		RecordingGit git = recording = new(real)
		{
			Before = async args =>
			{
				if (args[1] == worktree && args.Contains("--no-filters") && writes++ == 0)
				{
					statusesBefore.Add(recording!.Of("status").Count);
					await PlantAsync();
				}
			},
		};

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

		// Assert
		removed.ExitCode.Should().Be(0, removed.Error);
		writes.Should().Be(1, "it was written once, during the removal's status");
		statusesBefore.Should().Equal([1], "the status's own git status had already answered");
		Directory.Exists(worktree).Should().BeFalse();
		Dictionary<string, string> settings = SettingsOf(
			git.Calls.Where(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal))
				.Should().ContainSingle().Which.Variables);
		if (filter)
		{
			_planted.Ran("planted").Should().BeFalse("the filter written during the status is off for git's own check");
			settings.Should().Contain("filter.planted.clean", string.Empty)
				.And.Contain("filter.planted.smudge", string.Empty)
				.And.Contain("filter.planted.process", string.Empty)
				.And.Contain("filter.planted.required", "false");
		}
		else
		{
			// git runs no hook for a removal today, so only the settings show that it's off.
			settings.Should().Contain("hook.planted.enabled", "false");
		}
	}

	// A lookup that failed found nothing out: one made after the removal's status stops the removal as one made
	// before it would.
	[Theory]
	[InlineData("the filters in the worktree")]
	[InlineData("the hooks in the checkout")]
	[InlineData("the hooks in the worktree")]
	public async Task RemoveUnchangedAsync_ALookupAfterItsStatusFails_FailsWithGitsErrorAndRemovesNothing(string lookup)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(lookup);
		CommandResult planted = new(128, string.Empty, "fatal: planted\n");
		ProcessCommandRunner real = new("git");
		string root = await NewRepositoryAsync(real, Path.Combine(_folder.Path, "repo"), "one.txt");
		string worktree = Path.Combine(_folder.Path, "linked");
		await GitAsync(real, root, "worktree", "add", worktree, "-b", "feature/7-x");
		string asked = lookup.EndsWith("checkout", StringComparison.Ordinal) ? root : worktree;
		string pattern = lookup.StartsWith("the filters", StringComparison.Ordinal) ? FilterNames : HookNames;

		// Every lookup before the status's last command, the comparison of the tracked files as they are, answers as
		// real git does.
		bool listed = false;
		int failed = 0;
		RecordingGit git = new(real)
		{
			Answer = args =>
			{
				listed |= args[1] == worktree && args.Contains("--no-filters");
				if (!listed || args[1] != asked || !args.Contains(pattern))
				{
					return null;
				}

				failed++;
				return planted;
			},
		};

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

		// Assert
		removed.Should().Be(planted);
		failed.Should().Be(1, "that lookup was made after the status, once");
		Directory.Exists(worktree).Should().BeTrue();
		git.Calls.Should().NotContain(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal));
	}

	// The removal's own check gets the shared overrides of the platform it's asked for, and so does its status: asked
	// as Windows it carries Windows's values on any platform.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task RemoveUnchangedAsync_AskedAsWindowsOrNot_SetsThatPlatformsSharedOverrides(bool windows)
	{
		// Arrange
		string root = Path.Combine(_folder.Path, "repo");
		string worktree = Path.Combine(_folder.Path, "linked");
		static RecordingGit Scripted()
		{
			return new RecordingGit(new ProcessCommandRunner("git"))
			{
				Answer = args => args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
					: Unscripted(args),
			};
		}

		static (string Line, string? Variables) RemovalOf(RecordingGit git)
		{
			return git.Calls.Where(call => call.Line.Contains("|worktree|remove|", StringComparison.Ordinal))
				.Should().ContainSingle().Subject;
		}

		static void HoldsShared((string Line, string? Variables) call, bool asWindows)
		{
			SettingsOf(call.Variables).Should().Contain("core.excludesFile", string.Empty, call.Line)
				.And.Contain("core.fileMode", asWindows ? "false" : "true", call.Line)
				.And.Contain("core.trustctime", "true", call.Line)
				.And.Contain("core.checkStat", "default", call.Line)
				.And.Contain("core.untrackedCache", "false", call.Line)
				.And.Contain("core.ignoreCase", asWindows || OperatingSystem.IsMacOS() ? "true" : "false", call.Line)
				.And.Contain("core.symlinks", asWindows ? "false" : "true", call.Line);
		}

		RecordingGit git = Scripted();

		// Act
		CommandResult removed = await WorktreeGit
			.RemoveUnchangedAsync(git, root, worktree, windows, TestContext.Current.CancellationToken);

		// Assert
		removed.ExitCode.Should().Be(0, removed.Error);
		(string Line, string? Variables) removal = RemovalOf(git);
		HoldsShared(git.Of("status").Should().ContainSingle().Subject, windows);
		HoldsShared(removal, windows);
		SettingsOf(removal.Variables).Should().Contain("status.showUntrackedFiles", "normal");

		// Asked without the platform, the removal carries the values of the one the test runs on.
		RecordingGit own = Scripted();
		(await WorktreeGit.RemoveUnchangedAsync(own, root, worktree, TestContext.Current.CancellationToken))
			.ExitCode.Should().Be(0);
		HoldsShared(RemovalOf(own), OperatingSystem.IsWindows());
		SettingsOf(RemovalOf(own).Variables).Should().Contain("status.showUntrackedFiles", "normal");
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

	[Theory]
	[InlineData("a conditional include")]
	[InlineData("an include in config.worktree")]
	[InlineData("a hook's name")]
	public async Task AddAsync_RefusedCheckoutInAFolderWithHiddenCharacters_ShowsThemAsSpaces(string why)
	{
		// Arrange
		PersonsGit real = OwnGit();
		string folder = AwkwardFileNames.MakeHiddenFolder(_folder.Path);
		string root = await NewRepositoryAsync(real, Path.Combine(folder, "repo"), "one.txt");
		string commit = (await GitAsync(real, root, "rev-parse", "HEAD")).Trim();
		string shown = $"{_folder.Path}/odd  [31mfolder/repo";
		string expected;
		switch (why)
		{
			case "a conditional include":
				await GitAsync(real, root, "config", "includeIf.onbranch:never.path", "../x.inc");
				expected = ConditionalInclude(shown);
				break;
			case "an include in config.worktree":
				await GitAsync(real, root, "config", "extensions.worktreeConfig", "true");
				await GitAsync(real, root, "config", "--worktree", "include.path", "../x.inc");
				expected = IncludeInConfigWorktree(shown);
				break;
			default:
				await Planted.HookNotUtf8Async(real, root, "config");
				expected = $"{shown}'s git config names a hook whose name isn't UTF-8, so it can't be turned off.\n";
				break;
		}

		string worktree = Path.Combine(_folder.Path, "added");
		RecordingGit git = new(real) { Always = Utf8Locale };

		// Act
		CommandResult added = await WorktreeGit.AddAsync(
			git, root, worktree, commit, TestContext.Current.CancellationToken);

		// Assert
		added.Should().Be(new CommandResult(128, string.Empty, expected));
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
		private int _running;

		public List<(string Line, string? Variables)> Calls { get; } = [];

		// The token each call got, in the order of the calls.
		public List<CancellationToken> Tokens { get; } = [];

		// How many calls real git hasn't answered yet.
		public int Running => _running;

		// Answers a call in real git's place, when it gives a result.
		public Func<IReadOnlyList<string>, CommandResult?> Answer { get; init; } = _ => null;

		// Runs just before a call is passed on, as a process a job's commands left running could.
		public Func<IReadOnlyList<string>, Task> Before { get; init; } = _ => Task.CompletedTask;

		// Whether a call never answers, as a git that waits on a named pipe: it ends only when its token is cancelled.
		public Func<IReadOnlyList<string>, bool> Waits { get; init; } = _ => false;

		// Changes an answer on its way back, real git's or a scripted one.
		public Func<IReadOnlyList<string>, CommandResult, CommandResult> After { get; init; } = (_, result) => result;

		// Variables real git gets on every call that takes any, beside the call's own, which are the ones recorded.
		public IReadOnlyDictionary<string, string> Always { get; init; } =
			new Dictionary<string, string>(StringComparer.Ordinal);

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return RunAsync(
				args, null,
				() => Always.Count == 0 ? git.RunAsync(args, cancellationToken) : git.RunAsync(args, Always, cancellationToken),
				cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal);
			foreach ((string name, string value) in Always)
			{
				both[name] = value;
			}

			return RunAsync(args, Written(environment), () => git.RunAsync(args, both, cancellationToken), cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			return RunAsync(
				args, null, () => ((IInputCommandRunner)git).RunAsync(args, input, cancellationToken), cancellationToken);
		}

		private async Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, string? variables, Func<Task<CommandResult>> real,
			CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), variables));
			Tokens.Add(cancellationToken);
			await Before(args);
			if (Waits(args))
			{
				await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
			}

			if (Answer(args) is { } answered)
			{
				return After(args, answered);
			}

			Interlocked.Increment(ref _running);
			try
			{
				return After(args, await real());
			}
			finally
			{
				Interlocked.Decrement(ref _running);
			}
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
		// A filter with an empty name gets a marker of another name. The attribute goes into the repository's own
		// attributes file, which a status refuses, or into a committed .gitattributes, whose commit runs no filter,
		// since the config names none yet.
		public async Task FilterAsync(
			ICommandRunner git, string folder, string file, string kind = "clean", string filter = "planted",
			bool worktreeConfig = false, string? marker = null, bool committed = false)
		{
			await AttributeAsync(git, folder, $"{file} filter={filter}", committed);
			await FilterProgramAsync(git, folder, file, kind, filter, worktreeConfig, marker);
		}

		// Names a filter's program in the folder's config, as a job's commands can, for a file whose attribute a
		// commit already holds, and touches the file.
		public async Task FilterProgramAsync(
			ICommandRunner git, string folder, string file, string kind = "clean", string filter = "planted",
			bool worktreeConfig = false, string? marker = null)
		{
			string[] scope = worktreeConfig ? ["--worktree"] : [];
			string program = Program(marker ?? filter, kind == "clean" ? "cat" : "exit 1");
			await GitAsync(git, folder, ["config", .. scope, $"filter.{filter}.{kind}", program]);
			Touch(Path.Combine(folder, file));
		}

		// A clean filter whose name is "a", the byte 0xFF and "b", which is no UTF-8, on one file, which is then
		// touched. .NET can't pass that byte as an argument, so the config and the attributes files get the bytes
		// themselves. Its marker is "planted".
		public async Task FilterNotUtf8Async(ICommandRunner git, string folder, string file, bool committed = false)
		{
			string program = Program("planted", "cat");
			if (committed)
			{
				// Committed before the config names the filter, so the commit itself runs none.
				await AppendAsync(Path.Combine(folder, ".gitattributes"), $"{file} filter=a", "b\n");
				await CommitAttributeAsync(git, folder, string.Empty);
				await AppendAsync(
					await PathInGitAsync(git, folder, "config"), "[filter \"a", $"b\"]\n\tclean = {program}\n");
				Touch(Path.Combine(folder, file));
				return;
			}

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
			await AttributeAsync(git, folder, $"{pattern} diff=planted");
			await GitAsync(git, folder, "config", "diff.planted.textconv", Program("textconv", "cat \"$1\""));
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

		// Adds a line to the repository's own attributes file, which no commit holds, or to a committed .gitattributes.
		public static async Task AttributeAsync(ICommandRunner git, string folder, string line, bool committed = false)
		{
			if (committed)
			{
				await CommitAttributeAsync(git, folder, line);
				return;
			}

			string file = await PathInGitAsync(git, folder, "info/attributes");
			await File.AppendAllTextAsync(file, line + "\n", TestContext.Current.CancellationToken);
		}

		// Adds lines to the .gitattributes at the folder's root, when there are any to add, and commits it, so the
		// attribute is the repository's own.
		public static async Task CommitAttributeAsync(ICommandRunner git, string folder, string lines)
		{
			await File.AppendAllTextAsync(
				Path.Combine(folder, ".gitattributes"), lines.Length == 0 ? lines : lines + "\n",
				TestContext.Current.CancellationToken);
			await GitAsync(git, folder, "add", ".gitattributes");
			await GitAsync(git, folder, "commit", "-m", "attributes");
		}

		// Where git keeps a file of the repository a folder is in, with the folder it's in made.
		internal static async Task<string> PathInGitAsync(ICommandRunner git, string folder, string name)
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

	// A git whose person's own config is the given file, on every call, and whose default ignore file is in the given
	// folder, when there is one.
	private sealed class PersonsGit(ICommandRunner git, string config, string? xdg = null) : ICommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return git.RunAsync(args, Own(new Dictionary<string, string>(StringComparer.Ordinal)), cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal);
			return git.RunAsync(args, Own(both), cancellationToken);
		}

		private Dictionary<string, string> Own(Dictionary<string, string> variables)
		{
			variables["GIT_CONFIG_GLOBAL"] = config;
			if (xdg is not null)
			{
				variables["XDG_CONFIG_HOME"] = xdg;
			}

			return variables;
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
		ProcessCommandRunner real = new("git");
		WorktreeGitTests.RecordingGit git = new(real);
		(string root, string worktree) = await LinkedWorktreeAsync(real);
		string file = Path.Combine(worktree, "one.txt");
		string notes = Path.Combine(worktree, "notes.txt");
		string ignores = Path.Combine(_outside.Path, "ignores");
		await File.WriteAllTextAsync(ignores, "notes.txt\n", TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(notes, "notes\n", TestContext.Current.CancellationToken);
		await WorktreeGitTests.Planted.AttributeAsync(git, worktree, "one.txt filter=planted", committed: true);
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
			if (command == "remove")
			{
				// Neither the removal's status nor git's own check follows the inherited core.excludesFile, so the
				// notes would keep the worktree.
				File.Delete(notes);
			}

			git.Calls.Clear();

			// Act
			CommandResult result = command == "status"
				? await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken)
				: await WorktreeGit.RemoveUnchangedAsync(git, root, worktree, TestContext.Current.CancellationToken);

			// Assert
			result.ExitCode.Should().Be(0, result.Error);
			if (command == "status")
			{
				result.Output.Should().Be("?? notes.txt\n", "an inherited core.excludesFile hides nothing from the status");
			}
			else
			{
				Directory.Exists(worktree).Should().BeFalse();
			}

			_planted.Ran("planted").Should().BeFalse("the filter the environment names is turned off too");

			// The inherited settings keep their places, 0 and 1: the command sets none there, and its own after them.
			string[] set = [.. git.Of(command).Should().ContainSingle().Which.Variables!.Split('|')
				.Select(variable => variable.Split('=', 2)[0])];
			set.Should().NotContain(["GIT_CONFIG_KEY_0", "GIT_CONFIG_VALUE_0", "GIT_CONFIG_KEY_1", "GIT_CONFIG_VALUE_1"])
				.And.Contain("GIT_CONFIG_KEY_2");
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
		await _planted.FilterAsync(git, worktree, "one.txt", committed: true);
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
