// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorktreeGit.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Microsoft.Win32.SafeHandles;

using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Runs <c>git</c> on a job's worktree, or on the checkout it belongs to, so that it runs no program their git
///   config names. The scripts read a worktree outside the sandbox, and sandboxed commands can write the config it
///   uses: a file monitor, a filter, a text conversion, a hook an index refresh runs, a promisor remote's program,
///   and the same in a submodule's own config.
/// </summary>
internal static class WorktreeGit
{
	// What every command starts with, after -C and its folder. git reads each object as it is stored and each
	// commit's parents from the commit itself: no replace ref, commit-graph file or shallow file (an empty name is no
	// file), and no hint on opening a grafts file, which would come before an error. It fetches no object the
	// repository lacks, which would run a promisor remote's program, or fails in a git too old to know the option. It
	// refreshes no index, so it runs no post-index-change hook, and asks no file monitor. core.hooksPath isn't set
	// here: this class's commands that change a checkout (AddAsync, RemoveUnchangedAsync, ChangeAsync) set it
	// themselves, and so does the Gate's push, on its own fresh repository.
	private static readonly string[] s_options =
	[
		"--no-replace-objects", "--no-lazy-fetch", "--no-optional-locks", "-c", "core.commitGraph=false", "-c",
		"advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false", "--shallow-file", string.Empty,
	];

	// What a read runs with: git reads its grafts from a file that holds none, and a command git starts by itself
	// fetches no missing object either.
	private static readonly Dictionary<string, string> s_variables = new(StringComparer.Ordinal)
	{
		["GIT_GRAFT_FILE"] = "/dev/null",
		["GIT_NO_LAZY_FETCH"] = "1",
	};

	// Lists every setting of every filter. The pattern asks nothing of a name's bytes: one that went on to the
	// setting's name would miss a filter whose name isn't UTF-8 in a UTF-8 locale, and answer that there is none.
	private const string FilterSettings = @"^filter\.";

	// The section the filters are in, and their settings that name a program or make a missing one an error.
	private const string FilterSection = "filter.";
	private static readonly string[] s_filterSettings = ["clean", "smudge", "process", "required"];

	// What turns a filter off: its commands set to nothing, and a missing one no error.
	private static readonly (string Setting, string Value)[] s_filterOff =
	[
		("clean", string.Empty), ("smudge", string.Empty), ("process", string.Empty), ("required", "false"),
	];

	// Lists every setting of every hook the config names by itself (hook.<name>.command and hook.<name>.event), which
	// git runs whatever core.hooksPath says, and the section they are in. Setting hook.<name>.enabled to false turns
	// one off.
	private const string HookSettings = @"^hook\.";

	// The pattern that lists every include, plain ("include.path") and conditional ("includeif.<condition>.path"),
	// whatever its condition: git lower-cases a section's name and leaves the condition as written.
	private const string IncludeSettings = @"^include(if)?\.";
	private const string ConditionalSection = "includeif.";
	private const string WorktreeScope = "worktree";
	private const string HookSection = "hook.";

	// No hooks folder: no hook file runs, whoever's config names a folder of them.
	private static readonly string[] s_noHooks = ["-c", "core.hooksPath=/dev/null"];

	// The variables git reads settings from, which a script can inherit from its person: the count, then a key and a
	// value for each place from 0.
	private const string SettingsCount = "GIT_CONFIG_COUNT";
	private const string SettingsKey = "GIT_CONFIG_KEY_";
	private const string SettingsValue = "GIT_CONFIG_VALUE_";

	// The mode git lists a submodule with.
	private const string SubmoduleMode = "160000";

	// What a byte that isn't UTF-8 is read as. A name that holds it can't be handed back to git as it was.
	private const char NotUtf8 = '\uFFFD';

	// The exit code of a refusal of the helper's own, which is git's for a fatal error.
	private const int Refused = 128;

	// The status git is asked for: no status of its own in a submodule, and untracked files listed whatever the
	// config's status.showUntrackedFiles says.
	private static readonly string[] s_status =
	[
		"status", "--porcelain", "--ignore-submodules=dirty", "--untracked-files=normal",
	];

	// The shared overrides: the settings a job's commands could write to make git compare less or look less closely,
	// each at the value that hides nothing on this platform. Every command of a status that reads the index or the
	// worktree carries them after the filter overrides, and so does git worktree remove, for its own check. With
	// core.excludesFile set to nothing git reads no ignore file of the person's, the default one included. A file
	// system that keeps no modes or no links gets "false" for those two, where "true" would call every file changed,
	// and one whose names ignore case gets core.ignoreCase as it is. Whether the platform is Windows is handed in, so
	// Windows's values are tested on any platform.
	private static (string Key, string Value)[] Shared(bool windows)
	{
		return
		[
			("core.excludesFile", string.Empty),
			("core.fileMode", windows ? "false" : "true"),
			("core.trustctime", "true"),
			("core.checkStat", "default"),
			("core.untrackedCache", "false"),
			("core.ignoreCase", windows || OperatingSystem.IsMacOS() ? "true" : "false"),
			("core.symlinks", windows ? "false" : "true"),
		];
	}

	// What git worktree remove's own check gets beside the shared overrides: untracked files count, whatever the
	// config's status.showUntrackedFiles says.
	private static readonly (string Key, string Value)[] s_untrackedCount = [("status.showUntrackedFiles", "normal")];

	// The setting that moves a repository's top-level folder away from the folder its .git is in.
	private const string TopSetting = "core.worktree";

	// The last parts of the path of the one ignore file besides a .gitignore that git reads with no ignore file of the
	// person's: the repository's own, which no commit holds.
	private const string InfoExclude = "info/exclude";

	// The file whose rules a commit can hold, by its name in any folder.
	private const string Gitignore = ".gitignore";

	// The listing of what the .gitignore files alone ignore among the paths it's given, with neither info/exclude nor
	// an ignore file of the person's read, and the variable that has git take each path as a name and never as a
	// pattern or as pathspec magic. A folder a rule ignores is listed as one path that ends in a slash, and git never
	// looks inside it (--directory); one that only holds ignored files is listed with what it holds.
	private static readonly string[] s_ignoredByGitignores =
	[
		"ls-files", "--others", "--ignored", "--exclude-per-directory=" + Gitignore, "--directory", "-z", "--",
	];

	// The name of a repository's own folder or file in its top-level folder, and of the file every git dir holds.
	private const string OwnGit = ".git";
	private const string Head = "HEAD";

	private const string LiteralPaths = "GIT_LITERAL_PATHSPECS";

	// The variable that names the index a command reads. Naming a file that isn't there gives an index that holds
	// nothing, and a listing writes none.
	private const string IndexFile = "GIT_INDEX_FILE";

	// Asks git whether the folder's own .git is a repository: with the git dir named, git looks for none above.
	private static readonly string[] s_ownGitDir = ["--git-dir=" + OwnGit, "rev-parse", "--git-dir"];

	// How many bytes of paths one check-ignore gets as arguments: under what an operating system takes for one command.
	private static readonly int s_batchBytes = OperatingSystem.IsWindows() ? 20_000 : 100_000;

	// How long each git command of a status may take, when no limit is handed in. Real git waits for ever on a named
	// pipe in the place of a file it reads, such as a .gitignore or a HEAD.
	private static readonly TimeSpan s_limit = TimeSpan.FromMinutes(2);

	// Lists the settings that convert a file's contents, by their whole names, which git lower-cases, and how a
	// refusal spells each, in the order it names them. The file of attributes no commit holds comes before them.
	private const string ConversionSettings = @"^core\.(attributesfile|autocrlf|eol)$";
	private const string InfoAttributes = "info/attributes";
	private static readonly string[] s_conversions = ["core.attributesFile", "core.autocrlf", "core.eol"];

	// The ids of a blob that holds nothing, as SHA-1 and as SHA-256.
	private static readonly string[] s_emptyBlobs =
	[
		"e69de29bb2d1d6434b8b29ae775ad8c2e48c5391",
		"473a0f4c3be8a93681a267e3b1e9a7dcda1185436fe141f7749120a303721813",
	];

	// The modes of a plain file in the index, executable or not.
	private static readonly string[] s_plainModes = ["100644", "100755"];

	// How git's warning for a folder it couldn't list starts, in the language LC_ALL=C gives. git then exits 0 and
	// leaves out what the folder holds.
	private const string Language = "LC_ALL";
	private const string CouldNotOpen = "warning: could not open directory ";

	// Lists every entry of a folder: the hidden ones too, which a name that starts with a dot is, and no entry is
	// left out without a word.
	private static readonly EnumerationOptions s_everyEntry =
		new() { AttributesToSkip = FileAttributes.None, IgnoreInaccessible = false };

	/// <summary>The options every command on a worktree starts with, after <c>-C</c> and its folder.</summary>
	public static IReadOnlyList<string> Options => s_options;

	/// <summary>The variables a read runs with.</summary>
	public static IReadOnlyDictionary<string, string> Variables => s_variables;

	/// <summary>Runs a command in a folder with the options and the variables.</summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="folder">The worktree, or the checkout.</param>
	/// <param name="command">The command and its arguments.</param>
	/// <param name="cancellationToken">Cancels the command.</param>
	/// <returns>git's answer.</returns>
	public static Task<CommandResult> ReadAsync(
		ICommandRunner git, string folder, IReadOnlyList<string> command, CancellationToken cancellationToken)
	{
		return git.RunAsync(In(folder, command), s_variables, cancellationToken);
	}

	/// <summary>
	///   Runs a command in a folder with the options and no variables: the lookup of the grafts file, which with
	///   <c>GIT_GRAFT_FILE</c> would answer the variable's path and not the repository's file.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="folder">The worktree.</param>
	/// <param name="command">The command and its arguments.</param>
	/// <param name="cancellationToken">Cancels the command.</param>
	/// <returns>git's answer.</returns>
	public static Task<CommandResult> LookUpAsync(
		ICommandRunner git, string folder, IReadOnlyList<string> command, CancellationToken cancellationToken)
	{
		return git.RunAsync(In(folder, command), cancellationToken);
	}

	/// <summary>
	///   Runs a command that reads its input in a folder, with the options and no variables: no runner takes both
	///   input and variables.
	/// </summary>
	/// <param name="git">Runs <c>git</c> with input.</param>
	/// <param name="folder">The worktree.</param>
	/// <param name="command">The command and its arguments.</param>
	/// <param name="input">What the command reads.</param>
	/// <param name="cancellationToken">Cancels the command.</param>
	/// <returns>git's answer.</returns>
	public static Task<CommandResult> ReadAsync(
		IInputCommandRunner git, string folder, IReadOnlyList<string> command, string input,
		CancellationToken cancellationToken)
	{
		return git.RunAsync(In(folder, command), input, cancellationToken);
	}

	/// <summary>
	///   The worktree's <c>git status --porcelain</c>, with every filter off, so a file git has to compare is compared
	///   as it is, and with each populated submodule asked the same way and not by git: one with changes is a line
	///   <c> M &lt;path&gt;</c>. It also reports what a job's commands can hide from git's own status. Untracked files
	///   are listed whatever <c>status.showUntrackedFiles</c> says, and the person's ignore file doesn't count. An
	///   untracked file an ignore rule names stays hidden only when the rule that decides is in a committed
	///   <c>.gitignore</c>, one neither the index nor the worktree differs from: any other is a line
	///   <c>?? &lt;path&gt;</c>, or one for the topmost folder above it that holds no tracked file. A file with an
	///   assume-unchanged or skip-worktree mark, which git compares with nothing, is a line <c> M &lt;path&gt;</c>,
	///   unless git's status lists it already. Every command that reads the index or the worktree carries the shared
	///   overrides, so a setting that makes git compare less (<c>core.fileMode</c>, <c>core.trustctime</c>,
	///   <c>core.checkStat</c>, <c>core.untrackedCache</c>, <c>core.ignoreCase</c>, <c>core.symlinks</c>) hides nothing
	///   either. A command that fails is the answer, without the status of anything read
	///   before it: a lookup or the status in the worktree, or any command in a submodule, which runs after the
	///   worktree's own. So is a refusal of the helper's own, with exit code 128: for a filter's name or a submodule's
	///   path that isn't UTF-8, a worktree whose top-level folder is another one (<c>core.worktree</c>), a submodule's
	///   path with an empty, "." or ".." part or, on Windows, a part with a backslash or a colon, and a submodule
	///   whose <c>.git</c> is no repository, each before any status runs, and for an ignored file whose path isn't
	///   UTF-8 unless a folder above it with a UTF-8 path is ignored by a committed rule. A file that
	///   <c>info/exclude</c> decides, as when it names a folder above it, stays hidden when the <c>.gitignore</c> files
	///   alone ignore it too and every one in the folders above it, down to the first folder they ignore, is
	///   committed. A repository inside the worktree that no committed rule ignores is a line
	///   <c>?? &lt;path&gt;/</c>. A folder that holds no <c>.git</c> of its own, inside another repository's checkout,
	///   is refused before git is asked anything, since git would answer for that checkout. The filters are listed
	///   first, once more right before <c>git status</c>, and a third time right before <c>hash-object</c> when one
	///   runs, each in the folder the status runs in.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="worktree">The worktree.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>The status, empty for a clean worktree, or the command that failed, or the refusal.</returns>
	public static Task<CommandResult> StatusAsync(
		ICommandRunner git, string worktree, CancellationToken cancellationToken)
	{
		return StatusAsync(git, worktree, OperatingSystem.IsWindows(), cancellationToken);
	}

	/// <summary>
	///   The status as <see cref="StatusAsync(ICommandRunner, string, CancellationToken)" /> gives it, for a platform
	///   that is handed in: Windows refuses a submodule's path with a backslash or a colon and gets its own values of
	///   the shared overrides. The tests ask it as either platform; everything else asks the one above.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="worktree">The worktree.</param>
	/// <param name="windows">Whether the platform is Windows.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>The status, empty for a clean worktree, or the command that failed, or the refusal.</returns>
	internal static Task<CommandResult> StatusAsync(
		ICommandRunner git, string worktree, bool windows, CancellationToken cancellationToken)
	{
		return StatusAsync(git, worktree, windows, TimeProvider.System, cancellationToken);
	}

	/// <summary>
	///   The status as <see cref="StatusAsync(ICommandRunner, string, bool, CancellationToken)" /> gives it, with the
	///   clock that times each command handed in. It hands in no limit, so each command gets the usual one, and it is
	///   the one way from the public overloads to a status: the tests read the usual limit's value here.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="worktree">The worktree.</param>
	/// <param name="windows">Whether the platform is Windows.</param>
	/// <param name="time">The clock the limit is timed with.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>The status, empty for a clean worktree, or the command that failed, or the refusal.</returns>
	internal static Task<CommandResult> StatusAsync(
		ICommandRunner git, string worktree, bool windows, TimeProvider time, CancellationToken cancellationToken)
	{
		return StatusAsync(git, worktree, windows, null, time, GateFolder.Cache(), cancellationToken);
	}

	/// <summary>
	///   The status as <see cref="StatusAsync(ICommandRunner, string, bool, CancellationToken)" /> gives it, with the
	///   time limit of each command, the clock that times it and the person's cache folder handed in.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="worktree">The worktree.</param>
	/// <param name="windows">Whether the platform is Windows.</param>
	/// <param name="limit">How long each command may take, or null for the usual limit.</param>
	/// <param name="time">The clock the limit is timed with.</param>
	/// <param name="cacheFolder">The person's cache folder.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>The status, empty for a clean worktree, or the command that failed, or the refusal.</returns>
	internal static async Task<CommandResult> StatusAsync(
		ICommandRunner git, string worktree, bool windows, TimeSpan? limit, TimeProvider time, string cacheFolder,
		CancellationToken cancellationToken)
	{
		// The index that must not exist is named there, where sandboxed commands can't write: with no such folder
		// nothing is asked, since a name in the temporary folder could be made a real index.
		if (string.IsNullOrWhiteSpace(cacheFolder))
		{
			return Refusal(
				$"The person's cache folder is missing (no home folder), so {Shown(worktree)}'s changes can't be read.");
		}

		TimedGit timed = new(git, limit ?? s_limit, time, cancellationToken);
		string noIndex = Path.Combine(cacheFolder, $"workshop-no-index-{Guid.NewGuid():N}");

		// git run in a folder with no .git of its own answers for the repository around it, where a job's worktree is
		// an ignored folder. Only the folder a status is asked for is looked at, and only on disk: a submodule's place
		// has its own look, and with no repository above git is asked as before.
		if (!Directory.Exists(worktree))
		{
			return await WithinAsync(timed, worktree, windows, noIndex, cancellationToken).ConfigureAwait(false);
		}

		OwnGitKind own = OwnGitOf(worktree);
		if (own == OwnGitKind.File || !InsideARepository(worktree))
		{
			return await WithinAsync(timed, worktree, windows, noIndex, cancellationToken).ConfigureAwait(false);
		}

		// A folder with a HEAD only looks like a repository: git goes past one it doesn't take for a repository, as
		// it does past none at all. So git is asked about that folder by name, before anything else, and any answer
		// but success is the refusal, git's own error and an answer that didn't come in time included.
		if (own == OwnGitKind.Folder
			&& (await ReadAsync(timed, worktree, s_ownGitDir, cancellationToken).ConfigureAwait(false)).ExitCode == 0)
		{
			return await WithinAsync(timed, worktree, windows, noIndex, cancellationToken).ConfigureAwait(false);
		}

		return Refusal($"{Shown(worktree)} holds no {OwnGit} of its own, so its changes can't be read.");
	}

	// The status of the folder and its submodules, or the refusal for the command that didn't answer in time, whatever
	// the status made of that command's answer.
	private static async Task<CommandResult> WithinAsync(
		TimedGit git, string worktree, bool windows, string noIndex, CancellationToken cancellationToken)
	{
		CommandResult status =
			await StatusOfAsync(git, worktree, windows, noIndex, cancellationToken).ConfigureAwait(false);
		return git.Late ?? status;
	}

	// What a folder's .git is on disk: a file, as a linked worktree and a submodule have, a folder, or none.
	private enum OwnGitKind
	{
		None,
		File,
		Folder,
	}

	// What a folder's .git is: a plain file that isn't empty, a folder that holds a HEAD, or none. A dangling link, an
	// empty folder, a folder with other files and no HEAD, an empty file, a named pipe, a socket and a device are
	// none: git goes past some to the folders above and fails by itself for the others, and neither is a repository's.
	// A link counts by what it leads to in the end. The entry is never opened, since a pipe would never answer: the
	// runtime gives a pipe, a socket and a device no length, so a file that is there and isn't empty is a plain one.
	private static OwnGitKind OwnGitOf(string folder)
	{
		FileInfo own = new(Path.Combine(folder, OwnGit));
		string head = Path.Combine(own.FullName, Head);
		if (Path.Exists(head) || new FileInfo(head).LinkTarget is not null)
		{
			return OwnGitKind.Folder;
		}

		try
		{
			FileSystemInfo? entry = own.LinkTarget is null ? own : own.ResolveLinkTarget(returnFinalTarget: true);
			return entry is FileInfo { Exists: true, LinkTarget: null, Length: > 0 } ? OwnGitKind.File : OwnGitKind.None;
		}
		catch (IOException)
		{
			return OwnGitKind.None;
		}
	}

	// Whether any folder above this one holds a repository's .git, so that git run in it would answer for that one.
	private static bool InsideARepository(string folder)
	{
		for (DirectoryInfo? above = new DirectoryInfo(Path.GetFullPath(folder)).Parent; above is not null;
			above = above.Parent)
		{
			if (OwnGitOf(above.FullName) != OwnGitKind.None)
			{
				return true;
			}
		}

		return false;
	}

	// The status of a folder that holds a .git of its own or lies in no repository, and of each populated submodule.
	private static async Task<CommandResult> StatusOfAsync(
		ICommandRunner git, string worktree, bool windows, string noIndex, CancellationToken cancellationToken)
	{
		(CommandResult? unread, Dictionary<string, string> filtersOff) =
			await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (unread is not null)
		{
			return unread;
		}

		CommandResult? elsewhere = await TopElsewhereAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (elsewhere is not null)
		{
			return elsewhere;
		}

		CommandResult? converted = await ConversionAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (converted is not null)
		{
			return converted;
		}

		// The shared overrides go after the filter overrides, for every command that reads the index or the worktree.
		Dictionary<string, string> rules = new(filtersOff, StringComparer.Ordinal);
		Override(rules, Shared(windows));
		CommandResult index = await git
			.RunAsync(In(worktree, ["ls-files", "--stage", "-z"]), rules, cancellationToken).ConfigureAwait(false);
		if (index.ExitCode != 0)
		{
			return index;
		}

		// A path that isn't UTF-8 names no folder that could be looked at: the submodule would count as unpopulated.
		List<string> submodules = [.. SubmodulesIn(index.Output)];
		if (submodules.Exists(path => path.Contains(NotUtf8, StringComparison.Ordinal)))
		{
			return Refusal($"{Shown(worktree)} has a submodule whose path isn't UTF-8, so its changes can't be read.");
		}

		// git adds no such entry, but a job's commands can write the index: such a path leads out of the submodule's
		// own place, to the worktree itself or above it.
		if (submodules.Exists(path => path.Split('/').Any(part => part is "" or "." or "..")))
		{
			return Refusal(
				$"{Shown(worktree)} has a submodule whose path has an empty, \".\" or \"..\" part, so its changes "
				+ "can't be read.");
		}

		// Windows parts folders at a backslash too and reads a colon as a drive's, so such a path leads out as well.
		if (submodules.Exists(path => HoldsBackslashOrColon(path, windows)))
		{
			return Refusal(
				$"{Shown(worktree)} has a submodule whose path has a part with a backslash or a colon, so its "
				+ "changes can't be read.");
		}

		List<(string Path, string Folder)> populated = [];
		foreach (string path in submodules)
		{
			(string? folder, CommandResult? refused) =
				await PopulatedAsync(git, worktree, path, cancellationToken).ConfigureAwait(false);
			if (refused is not null)
			{
				return refused;
			}

			if (folder is not null)
			{
				populated.Add((path, folder));
			}
		}

		// git status runs a clean filter for a file it has to compare, so the filters are listed once more right
		// before it, with no command between the two: a filter a process still running named since the first listing
		// is off too, for git status and for the commands after it. A listing that fails is the answer.
		(unread, filtersOff) = await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (unread is not null)
		{
			return unread;
		}

		rules = new Dictionary<string, string>(filtersOff, StringComparer.Ordinal);
		Override(rules, Shared(windows));

		// git starts a status of its own in a submodule to see whether it's dirty, with the submodule's config: it's
		// told not to, and still reports one that is on another commit. The untracked-files mode is stated, so the
		// config's doesn't count.
		CommandResult status = Warned(await git
			.RunAsync(In(worktree, s_status), InPlainLanguage(rules), cancellationToken).ConfigureAwait(false));
		if (status.ExitCode != 0)
		{
			return status;
		}

		// The submodules are asked before the worktree's own hidden files are looked for, and listed after them.
		List<string> changed = [];
		foreach ((string path, string folder) in populated)
		{
			CommandResult inner =
				await StatusOfAsync(git, folder, windows, noIndex, cancellationToken).ConfigureAwait(false);
			if (inner.ExitCode != 0)
			{
				return inner;
			}

			if (inner.Output.Length > 0)
			{
				changed.Add(path);
			}
		}

		Tracked tracked = new(index.Output);
		HashSet<string> reported = PathsIn(status.Output);
		(CommandResult? failed, List<string> hidden, HashSet<string> marked) = await HiddenAsync(
			git, worktree, windows, tracked, reported, rules, noIndex, cancellationToken).ConfigureAwait(false);
		if (failed is not null)
		{
			return failed;
		}

		(failed, List<string> edited) = await EditedAsync(
			git, worktree, windows, tracked, reported, marked, rules, cancellationToken).ConfigureAwait(false);
		if (failed is not null)
		{
			return failed;
		}

		// A submodule whose entry has a mark has its one line already: the mark's, or git's own where git lists it.
		IEnumerable<string> lines = hidden.Concat(edited.Select(path => $" M {path}"))
			.Concat(changed.Where(path => !marked.Contains(path)).Select(path => $" M {path}"));
		return status with { Output = status.Output + string.Concat(lines.Select(line => line + "\n")) };
	}

	/// <summary>
	///   Adds a worktree of the checkout at a commit, detached, so that the checkout it makes runs nothing the
	///   checkout's config names: every filter is off, <c>smudge</c> included, so each file is written as it's stored;
	///   no hook runs, from a hooks folder or named by the config itself; and a blob the checkout lacks isn't fetched
	///   from a promisor remote, so the add fails. A lookup that fails, or a filter's or a hook's name that isn't
	///   UTF-8, is the answer, and then nothing was added. Neither is anything added to a checkout whose own config
	///   holds a conditional include, or whose own <c>config.worktree</c> holds any include: what either brings in for
	///   the new worktree's git dir, no lookup in the checkout lists, so it couldn't be turned off. A condition can
	///   hold only there, and git copies <c>config.worktree</c> into that git dir, where a relative path leads to
	///   another file. A plain include in <c>.git/config</c> stops nothing: the checkout and the new worktree read
	///   that same file, so the lookups list what it brings in.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="worktree">The folder of the new worktree.</param>
	/// <param name="commit">The commit to check out.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	public static async Task<CommandResult> AddAsync(
		ICommandRunner git, string checkout, string worktree, string commit, CancellationToken cancellationToken)
	{
		if (await IncludeAsync(git, checkout, cancellationToken).ConfigureAwait(false) is { } refused)
		{
			return refused;
		}

		(CommandResult? unread, Dictionary<string, string> off) =
			await FiltersOffAsync(git, checkout, cancellationToken).ConfigureAwait(false);
		unread ??= await HooksOffAsync(git, checkout, off, cancellationToken).ConfigureAwait(false);
		return unread ?? await git
			.RunAsync(In(checkout, [.. s_noHooks, "worktree", "add", "--detach", worktree, commit]), off, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	///   Runs a command that changes the checkout, such as <c>branch -D</c>, with the options and the variables and
	///   with no hook: none from a hooks folder, and none the config names by itself. A lookup of those hooks that
	///   fails, or a hook's name that isn't UTF-8, is the answer, and then the command didn't run.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="command">The command and its arguments.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	public static async Task<CommandResult> ChangeAsync(
		ICommandRunner git, string checkout, IReadOnlyList<string> command, CancellationToken cancellationToken)
	{
		Dictionary<string, string> off = new(s_variables, StringComparer.Ordinal);
		CommandResult? unread = await HooksOffAsync(git, checkout, off, cancellationToken).ConfigureAwait(false);
		return unread ?? await git.RunAsync(In(checkout, [.. s_noHooks, .. command]), off, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	///   Drops git's records of the worktrees whose folder is gone (<c>git worktree prune</c>, with no hook), unless a
	///   worktree git lists, other than the first one, the main checkout, still has its folder on disk with no
	///   <c>.git</c> in it: git would drop that one's record too, and the branch it keeps would look free. A folder
	///   counts as still there unless it is shown to be gone: one whose name isn't UTF-8, or that can't be looked at,
	///   as below a folder that can't be searched, skips the prune too. The worktrees are listed afresh right before,
	///   and a listing that fails prunes nothing either.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>A task that ends once the prune ran or was skipped.</returns>
	public static async Task PruneAsync(ICommandRunner git, string checkout, CancellationToken cancellationToken)
	{
		// With -z each line of a record ends in NUL, so a folder's name that holds a line break stays whole.
		CommandResult listed =
			await ReadAsync(git, checkout, ["worktree", "list", "--porcelain", "-z"], cancellationToken)
				.ConfigureAwait(false);
		const string Folder = "worktree ";
		bool lostItsGit = listed.Output.Split('\0')
			.Where(line => line.StartsWith(Folder, StringComparison.Ordinal)).Skip(1)
			.Select(line => line[Folder.Length..])
			.Any(folder => !IsGone(folder) && !HasOwnGit(folder));
		if (listed.ExitCode == 0 && !lostItsGit)
		{
			await ChangeAsync(git, checkout, ["worktree", "prune"], cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>
	///   Removes a worktree as <c>git worktree remove</c> does without <c>--force</c>, which has git check it for
	///   changes first: that check runs with every filter off too, as listed in the worktree itself, and the removal
	///   with no hook, whether the checkout's config names it or the worktree's own. First the worktree's status is
	///   asked once more (<see cref="StatusAsync(ICommandRunner, string, CancellationToken)" />): one that fails is
	///   the answer, and one that reports anything answers exit code 128 with <c>its worktree has uncommitted
	///   changes</c>, each removing nothing. Only then, right before git is asked, are the filters and the hooks
	///   listed, so one a process still running named during that status is turned off too. A lookup that fails, or a
	///   filter's or a hook's name that isn't UTF-8, is the answer, and then nothing was removed. git's own check runs
	///   with the shared overrides and with untracked files counted, so a setting written after that status hides
	///   nothing from it either.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="worktree">The worktree to remove.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	public static Task<CommandResult> RemoveUnchangedAsync(
		ICommandRunner git, string checkout, string worktree, CancellationToken cancellationToken)
	{
		return RemoveUnchangedAsync(git, checkout, worktree, OperatingSystem.IsWindows(), cancellationToken);
	}

	/// <summary>
	///   The removal as <see cref="RemoveUnchangedAsync(ICommandRunner, string, string, CancellationToken)" /> makes
	///   it, for a platform that is handed in, which its own status and the shared overrides of
	///   <c>git worktree remove</c> take their values from. The tests ask it as either platform; everything else asks
	///   the one above.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="worktree">The worktree to remove.</param>
	/// <param name="windows">Whether the platform is Windows.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	internal static Task<CommandResult> RemoveUnchangedAsync(
		ICommandRunner git, string checkout, string worktree, bool windows, CancellationToken cancellationToken)
	{
		return RemoveUnchangedAsync(git, checkout, worktree, windows, TimeProvider.System, cancellationToken);
	}

	/// <summary>
	///   The removal as <see cref="RemoveUnchangedAsync(ICommandRunner, string, string, bool, CancellationToken)" />
	///   makes it, with the clock that times each command of its own status handed in. It hands that status no limit,
	///   so each command gets the usual one, and it is the one way from the public overload to the removal: the tests
	///   read the usual limit's value here.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="worktree">The worktree to remove.</param>
	/// <param name="windows">Whether the platform is Windows.</param>
	/// <param name="time">The clock the status's limit is timed with.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	internal static async Task<CommandResult> RemoveUnchangedAsync(
		ICommandRunner git, string checkout, string worktree, bool windows, TimeProvider time,
		CancellationToken cancellationToken)
	{
		// Work a job's commands hid since the caller's status still shows here, as late as the Workshop can look.
		CommandResult status = await StatusAsync(git, worktree, windows, time, cancellationToken).ConfigureAwait(false);
		if (status.ExitCode != 0)
		{
			return status;
		}

		if (status.Output.Length > 0)
		{
			return Refusal("its worktree has uncommitted changes");
		}

		// Listed after that status, which takes a dozen commands, and right before the command they guard: a filter
		// or a hook written while the status ran is in these listings.
		(CommandResult? unread, Dictionary<string, string> off) =
			await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		unread ??= await HooksOffAsync(git, checkout, off, cancellationToken).ConfigureAwait(false);

		// The worktree's own config.worktree can name hooks the checkout's lookup doesn't list.
		unread ??= await HooksOffAsync(git, worktree, off, cancellationToken).ConfigureAwait(false);
		if (unread is not null)
		{
			return unread;
		}

		Override(off, Shared(windows).Concat(s_untrackedCount));
		return await git
			.RunAsync(In(checkout, [.. s_noHooks, "worktree", "remove", worktree]), off, cancellationToken)
			.ConfigureAwait(false);
	}

	/// <summary>
	///   Whether Windows reads a submodule's path as more than the names of its folders: a backslash parts folders
	///   there too, and a colon names a drive or a stream, so such a path can lead out of the submodule's own place.
	///   Elsewhere both are plain characters of a name.
	/// </summary>
	/// <param name="path">The submodule's path, as the index has it.</param>
	/// <param name="windows">Whether the paths are Windows's.</param>
	/// <returns>True for a path that holds a backslash or a colon, on Windows.</returns>
	internal static bool HoldsBackslashOrColon(string path, bool windows)
	{
		return windows && path.AsSpan().IndexOfAny('\\', ':') >= 0;
	}

	/// <summary>
	///   Text from outside the Workshop as a message shows it: a file's or folder's path, a model's name or a line of
	///   GitHub's tree, on one line and whole, however long it is. A person reads the message in a terminal and in the
	///   issue's comment, where a line break or a terminal escape in the text would pass for the Workshop's own words.
	///   Only a message gets this form: git, the disk, the rules and <c>gate.json</c>'s own fields keep the real text.
	/// </summary>
	/// <param name="path">The path, name or line, with U+FFFD in the place of each byte that isn't UTF-8.</param>
	/// <returns>The text with a space for each character <see cref="HiddenText.BreaksOrHides" /> names.</returns>
	internal static string Shown(string path)
	{
		return string.Concat(path.EnumerateRunes()
			.Select(rune => HiddenText.BreaksOrHides(rune) ? " " : rune.ToString()));
	}

	// -C and the folder, the options, then the command.
	private static string[] In(string folder, IReadOnlyList<string> command)
	{
		return ["-C", folder, .. s_options, .. command];
	}

	// The variables with every filter the worktree's config names turned off: its clean, smudge and process commands
	// set to nothing and required to false, which then beat the repository's, the worktree's and the person's own config.
	// They go in GIT_CONFIG_COUNT and its keys and values, since a filter's name can hold "=", which -c splits at,
	// after the settings the script inherited that way, which git goes on reading. The lookup runs in the worktree, so
	// its config.worktree counts; git exits 1 when the config names no filter.
	private static async Task<(CommandResult? Unread, Dictionary<string, string> FiltersOff)> FiltersOffAsync(
		ICommandRunner git, string worktree, CancellationToken cancellationToken)
	{
		Dictionary<string, string> variables = new(s_variables, StringComparer.Ordinal);
		CommandResult named = await ReadAsync(
				git, worktree, ["config", "-z", "--name-only", "--get-regexp", FilterSettings], cancellationToken)
			.ConfigureAwait(false);
		if (named.ExitCode == 1)
		{
			return (null, variables);
		}

		if (named.ExitCode != 0)
		{
			return (named, variables);
		}

		List<string> filters = [.. named.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
			.Select(FilterOf).OfType<string>().Distinct(StringComparer.Ordinal)];

		// An override names its filter by text, and the text of such a name is no longer the name git has.
		if (filters.Exists(filter => filter.Contains(NotUtf8, StringComparison.Ordinal)))
		{
			return (
				Refusal($"{Shown(worktree)}'s git config names a filter whose name isn't UTF-8, so it can't be turned off."),
				variables);
		}

		if (filters.Count == 0)
		{
			return (null, variables);
		}

		Override(
			variables,
			filters.SelectMany(filter => s_filterOff.Select(off => ($"{FilterSection}{filter}.{off.Setting}", off.Value))));
		return (null, variables);
	}

	// The refusal for a checkout whose own config holds an include that can bring in, for the new worktree's git dir,
	// what no lookup in the checkout lists; or the lookup that failed; or null. One lookup lists every include, plain
	// and conditional, with the scope of the file it's in, following the includes: "local" and "worktree" are the
	// checkout's own files, and whatever those include, which a job's commands can write; the person's own and the
	// system's aren't. A conditional one there is refused, since its condition can hold only in the new git dir. So
	// is a plain one of scope "worktree": git copies config.worktree into .git/worktrees/<id>, where a relative path
	// leads to another file than in the checkout, and a file that is missing or empty now can name a program by
	// then. A plain one of scope "local" is read from the same file by both, so the lookups list what it brings in.
	// git exits 1 when no config holds one.
	private static async Task<CommandResult?> IncludeAsync(
		ICommandRunner git, string checkout, CancellationToken cancellationToken)
	{
		CommandResult listed = await ReadAsync(
				git, checkout, ["config", "-z", "--show-scope", "--name-only", "--get-regexp", IncludeSettings],
				cancellationToken)
			.ConfigureAwait(false);
		if (listed.ExitCode == 1)
		{
			return null;
		}

		if (listed.ExitCode != 0)
		{
			return listed;
		}

		// Each is its scope, a NUL, its name and a NUL.
		string[] parts = listed.Output.Split('\0');
		List<(string Scope, string Name)> includes =
			[.. Enumerable.Range(0, parts.Length / 2).Select(place => (parts[2 * place], parts[(2 * place) + 1]))];
		if (includes.Exists(include => include.Scope is "local" or WorktreeScope
			&& include.Name.StartsWith(ConditionalSection, StringComparison.OrdinalIgnoreCase)))
		{
			return Refusal(
				$"{Shown(checkout)}'s git config holds a conditional include, which can name a program only the new worktree's "
				+ "git would run, so nothing was added. Remove the include, then try again.");
		}

		// Any other name the pattern lists is a plain include's.
		return includes.Exists(include => include.Scope == WorktreeScope)
			? Refusal(
				$"{Shown(checkout)}'s config.worktree holds an include, which can name a program only the new worktree's "
				+ "git would run, so nothing was added. Remove the include, then try again.")
			: null;
	}

	// Adds to the variables what turns off every hook the folder's config names by itself, which core.hooksPath
	// doesn't reach: hook.<name>.enabled set to false, after the settings already there. git exits 1 when the config
	// names none. Answers the lookup that failed, or the refusal for a name that isn't UTF-8, and null otherwise.
	private static async Task<CommandResult?> HooksOffAsync(
		ICommandRunner git, string folder, Dictionary<string, string> variables, CancellationToken cancellationToken)
	{
		CommandResult named = await ReadAsync(
				git, folder, ["config", "-z", "--name-only", "--get-regexp", HookSettings], cancellationToken)
			.ConfigureAwait(false);
		if (named.ExitCode == 1)
		{
			return null;
		}

		if (named.ExitCode != 0)
		{
			return named;
		}

		List<string> hooks = [.. named.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
			.Select(HookOf).OfType<string>().Distinct(StringComparer.Ordinal)];
		if (hooks.Exists(hook => hook.Contains(NotUtf8, StringComparison.Ordinal)))
		{
			return Refusal($"{Shown(folder)}'s git config names a hook whose name isn't UTF-8, so it can't be turned off.");
		}

		Override(variables, hooks.Select(hook => ($"{HookSection}{hook}.enabled", "false")));
		return null;
	}

	// Puts settings after the ones the variables already hold, or else after the ones the script inherited, which
	// keep their places. An unset or empty count is none, as git has it. git read the same count for the lookup
	// before and refuses any other it can't read, so only a count git takes gets this far.
	private static void Override(Dictionary<string, string> variables, IEnumerable<(string Key, string Value)> settings)
	{
		if (!variables.TryGetValue(SettingsCount, out string? count))
		{
			count = Environment.GetEnvironmentVariable(SettingsCount);
		}

		_ = int.TryParse(
			count, NumberStyles.AllowLeadingWhite | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
			out int place);
		int start = place;
		foreach ((string key, string value) in settings)
		{
			string at = place.ToString(CultureInfo.InvariantCulture);
			variables[SettingsKey + at] = key;
			variables[SettingsValue + at] = value;
			place++;
		}

		if (place > start)
		{
			variables[SettingsCount] = place.ToString(CultureInfo.InvariantCulture);
		}
	}

	// The name of the hook a listed setting belongs to, or null for one with no name part: "hook.<name>.command" has
	// the name between the section and the last dot.
	private static string? HookOf(string setting)
	{
		int last = setting.LastIndexOf('.', StringComparison.Ordinal);
		return setting.StartsWith(HookSection, StringComparison.Ordinal) && last >= HookSection.Length
			? setting[HookSection.Length..last]
			: null;
	}

	// The name of the filter a listed setting belongs to, or null for a setting that is none of the four, or of no
	// filter: "filter.<name>.clean" has the name between the section and the last dot, which may be empty
	// ("filter..clean"), and "filter.clean" has no name part at all.
	private static string? FilterOf(string setting)
	{
		int last = setting.LastIndexOf('.', StringComparison.Ordinal);
		return setting.StartsWith(FilterSection, StringComparison.Ordinal) && last >= FilterSection.Length
			&& s_filterSettings.Contains(setting[(last + 1)..], StringComparer.Ordinal)
				? setting[FilterSection.Length..last]
				: null;
	}

	// The refusal for a worktree whose top-level folder isn't the folder itself, or the lookup that failed, or null.
	// core.worktree, which a job's commands can write into the config or a config.worktree, makes git answer for the
	// folder it names: with a clean copy of the committed files there, every command would call this one clean. The
	// setting alone is no reason, since it may name the folder itself, so git is asked where the top is, and only
	// when the setting is there: exit 1, or an empty answer, is none.
	private static async Task<CommandResult?> TopElsewhereAsync(
		ICommandRunner git, string worktree, CancellationToken cancellationToken)
	{
		CommandResult set = await ReadAsync(git, worktree, ["config", "--get-all", TopSetting], cancellationToken)
			.ConfigureAwait(false);
		if (set.ExitCode == 1 || (set.ExitCode == 0 && set.Output.Length == 0))
		{
			return null;
		}

		if (set.ExitCode != 0)
		{
			return set;
		}

		CommandResult top = await ReadAsync(git, worktree, ["rev-parse", "--show-cdup"], cancellationToken)
			.ConfigureAwait(false);
		if (top.ExitCode != 0)
		{
			return top;
		}

		return string.IsNullOrWhiteSpace(top.Output)
			? null
			: Refusal($"{Shown(worktree)}'s top-level folder is another one ({TopSetting}), so its changes can't be read.");
	}

	// The paths the index lists as submodules, from "<mode> <id> <stage>\t<path>" entries that each end in NUL.
	private static IEnumerable<string> SubmodulesIn(string index)
	{
		foreach (string entry in index.Split('\0', StringSplitOptions.RemoveEmptyEntries))
		{
			int tab = entry.IndexOf('\t', StringComparison.Ordinal);
			if (tab > 0 && entry.StartsWith(SubmoduleMode + " ", StringComparison.Ordinal))
			{
				yield return entry[(tab + 1)..];
			}
		}
	}

	// The folder of a submodule whose place holds its checkout, or none for one that is never entered: a link there
	// or in any folder between the worktree and it, which leads out of the worktree and which git itself reports as a
	// change, and a place that isn't a folder or holds no .git, where git would answer for the repository around it.
	// A .git may be there and still be no repository, and git would answer for the one around it just the same, so
	// git is asked whether the folder is the top of a repository: any other answer, or none, is a refusal.
	private static async Task<(string? Folder, CommandResult? Refused)> PopulatedAsync(
		ICommandRunner git, string worktree, string path, CancellationToken cancellationToken)
	{
		string folder = worktree;
		foreach (string part in path.Split('/'))
		{
			folder = Path.Combine(folder, part);
			if (new DirectoryInfo(folder).LinkTarget is not null)
			{
				return (null, null);
			}
		}

		if (!Directory.Exists(folder))
		{
			return (null, null);
		}

		// git lists nothing inside a submodule's place, so with no .git there a file in it would show nowhere: only a
		// place that holds no file and no link, at any depth, is unpopulated.
		CommandResult refusal = Refusal($"{Shown(folder)} is no repository of its own, so its changes can't be read.");
		if (!HasOwnGit(folder))
		{
			return (null, HoldsAFile(folder) ? refusal : null);
		}

		CommandResult top = await ReadAsync(git, folder, ["rev-parse", "--show-cdup"], cancellationToken)
			.ConfigureAwait(false);
		return top.ExitCode == 0 && string.IsNullOrWhiteSpace(top.Output)
			? (folder, null)
			: (null, refusal);
	}

	// Whether a folder git listed is shown to be gone: nothing is in its place, or a folder above it is missing. A
	// name that isn't UTF-8 names no path that could be looked at, and a look that fails for any other reason, as
	// below a folder that can't be searched, says nothing either, so neither is gone.
	private static bool IsGone(string folder)
	{
		return !folder.Contains(NotUtf8, StringComparison.Ordinal) && IsThere(folder) == false;
	}

	// Whether anything is in a path's place, a link counting as it is: false only when it is shown to be gone, and
	// null when the look fails for any other reason, as below a folder that can't be searched or for a name longer
	// than a file system takes, which says nothing either way.
	private static bool? IsThere(string path)
	{
		try
		{
			_ = File.GetAttributes(path);
			return true;
		}
		catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
		{
			return false;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// Whether anything at all is in the place of a folder's own .git, a dangling link included.
	private static bool HasOwnGit(string folder)
	{
		string own = Path.Combine(folder, OwnGit);
		return Path.Exists(own) || new FileInfo(own).LinkTarget is not null;
	}

	// Whether a folder holds a file or a link, at any depth, hidden ones included. A link counts as it is and is never
	// entered, and a folder that can't be listed counts as holding one, since nothing says it doesn't.
	private static bool HoldsAFile(string folder)
	{
		try
		{
			return new DirectoryInfo(folder).EnumerateFileSystemInfos("*", s_everyEntry).Any(
				entry => entry is not DirectoryInfo || entry.LinkTarget is not null || HoldsAFile(entry.FullName));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return true;
		}
	}

	// What git lists nowhere below the worktree's top level, in order: each entry named .git, and each folder whose
	// name isn't UTF-8. git lists nothing in a folder named .git, whether or not it is a repository's, and nothing for
	// a plain file, a link or a named pipe of that name, or for a folder that holds only one. A folder named .git that
	// holds a file is its path with a slash at its end, and any other entry of that name its path alone: it is told
	// by what it is in its folder, never opened, since it can be a named pipe, and no link is followed. The name is
	// compared as git compares it under the status's core.ignoreCase, so ".GIT" counts where names ignore case. A
	// folder whose name isn't UTF-8 can't be looked into, so it is listed apart and never entered. The worktree's own
	// .git isn't an entry, and neither is anything in a submodule's place, which has its own look. A folder that
	// can't be listed is passed over, which git's own warning speaks for.
	private static (List<string> Entries, List<string> NotUtf8) UnlistedBelow(
		string worktree, bool windows, Tracked tracked)
	{
		StringComparison names = windows || OperatingSystem.IsMacOS()
			? StringComparison.OrdinalIgnoreCase
			: StringComparison.Ordinal;
		List<string> entries = [];
		List<string> notUtf8 = [];
		Stack<(string Folder, string Path)> open = new([(worktree, string.Empty)]);
		while (open.TryPop(out (string Folder, string Path) next))
		{
			List<FileSystemInfo> held;
			try
			{
				held = [.. new DirectoryInfo(next.Folder).EnumerateFileSystemInfos("*", s_everyEntry)];
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			foreach (FileSystemInfo entry in held)
			{
				string path = next.Path.Length == 0 ? entry.Name : $"{next.Path}/{entry.Name}";
				bool folder = entry is DirectoryInfo && entry.LinkTarget is null;
				if (entry.Name.Equals(OwnGit, names))
				{
					if (next.Path.Length > 0 && (!folder || HoldsAFile(entry.FullName)))
					{
						entries.Add(folder ? path + "/" : path);
					}
				}
				else if (folder && entry.Name.Contains(NotUtf8, StringComparison.Ordinal))
				{
					notUtf8.Add(path);
				}
				else if (folder && !tracked.IsSubmodule(path))
				{
					open.Push((entry.FullName, path));
				}
			}
		}

		entries.Sort(StringComparer.Ordinal);
		notUtf8.Sort(StringComparer.Ordinal);
		return (entries, notUtf8);
	}

	// The refusal for a folder whose own config or files set a conversion of contents outside a committed
	// .gitattributes, or the lookup that failed, or null. A job's commands can write each of them, and with one a
	// changed file can hash to what the index holds. The file of attributes is looked for where git reads it, which
	// for a linked worktree is the common git dir, and the settings count in the folder's own config, the scopes
	// "local" and "worktree" with what those files include, whatever their values: the person's own aren't a job's
	// to write. git exits 1 when no config holds one.
	private static async Task<CommandResult?> ConversionAsync(
		ICommandRunner git, string folder, CancellationToken cancellationToken)
	{
		// Asked for twice, as the grafts file is: the full path is the one to open, and the path as git wrote it
		// still names a link put in the file's place.
		CommandResult full = await ReadAsync(
				git, folder, ["rev-parse", "--path-format=absolute", "--git-path", InfoAttributes], cancellationToken)
			.ConfigureAwait(false);
		if (full.ExitCode != 0)
		{
			return full;
		}

		CommandResult written =
			await ReadAsync(git, folder, ["rev-parse", "--git-path", InfoAttributes], cancellationToken)
				.ConfigureAwait(false);
		if (written.ExitCode != 0)
		{
			return written;
		}

		// Real git always answers a path. A blank one names no file that could be looked at, so it says nothing about
		// whether one is there, and neither answer stands in for the other.
		if (string.IsNullOrWhiteSpace(full.Output) || string.IsNullOrWhiteSpace(written.Output))
		{
			return Refusal(
				$"git rev-parse printed no path for {Shown(folder)}'s info/attributes, so its changes can't be read.");
		}

		CommandResult set = await ReadAsync(
				git, folder, ["config", "-z", "--show-scope", "--name-only", "--get-regexp", ConversionSettings],
				cancellationToken)
			.ConfigureAwait(false);
		if (set.ExitCode is not (0 or 1))
		{
			return set;
		}

		// Each setting is its scope, a NUL, its name and a NUL.
		string[] parts = set.ExitCode == 0 ? set.Output.Split('\0') : [];
		HashSet<string> own = new(
			Enumerable.Range(0, parts.Length / 2).Where(place => parts[2 * place] is "local" or WorktreeScope)
				.Select(place => parts[(2 * place) + 1]),
			StringComparer.OrdinalIgnoreCase);
		string? setting = HoldsAttributes(folder, full.Output.TrimEnd('\r', '\n'), written.Output.TrimEnd('\r', '\n'))
			? InfoAttributes
			: Array.Find(s_conversions, own.Contains);
		return setting is null
			? null
			: Refusal(
				$"{Shown(folder)} sets a git conversion outside a committed .gitattributes ({setting}), so its changes "
				+ "can't be read.");
	}

	// Whether anything is in the place of the file of attributes but an empty plain file. It is never read: a link
	// counts whatever it leads to, and any other entry is opened for reading and writing, though nothing is written,
	// since opening a pipe only to read it waits for a writer. The handle then says what was opened. One that can't
	// be opened that way, a folder or a file this user may not write, can't be looked at, so it counts too. So does
	// one whose place can't be looked at, as in a folder that can't be searched: only a place shown to hold nothing
	// holds none.
	private static bool HoldsAttributes(string folder, string full, string written)
	{
		string asWritten = Path.GetFullPath(written, Path.GetFullPath(folder));
		try
		{
			if (new FileInfo(asWritten).LinkTarget is not null || new FileInfo(full).LinkTarget is not null)
			{
				return true;
			}

			if (IsThere(full) == false)
			{
				return false;
			}

			using SafeFileHandle handle = File.OpenHandle(full, FileMode.Open, FileAccess.ReadWrite);
			return handle.Type != FileHandleType.RegularFile || RandomAccess.GetLength(handle) > 0;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return true;
		}
	}

	// The variables with git's messages in the one language the warning is known in.
	private static Dictionary<string, string> InPlainLanguage(Dictionary<string, string> variables)
	{
		return new Dictionary<string, string>(variables, StringComparer.Ordinal) { [Language] = "C" };
	}

	// The answer, or for one that exits 0 and warns that a folder couldn't be opened, on any line, a failure with
	// that command's own error: what the folder holds is in none of its output.
	private static CommandResult Warned(CommandResult answer)
	{
		return answer.ExitCode == 0
			&& answer.Error.Split('\n').Any(line => line.StartsWith(CouldNotOpen, StringComparison.Ordinal))
				? new CommandResult(Refused, string.Empty, answer.Error)
				: answer;
	}

	// The tracked plain files whose contents aren't the index's, in the index's order, or the command that failed,
	// or the refusal. git's status compares a file only when its size or times differ from the ones the index holds,
	// which a job's commands can make equal, so every plain file git's status doesn't list and no mark covers is
	// hashed: first as it is, with no conversion, and then, only when that id isn't the index's, as git would store
	// it, with every filter off, since a committed .gitattributes can convert it. Either id being the index's is no
	// change, and an id git didn't answer is one. The filters are listed once more right before that second
	// hash-object, the one that would run a clean filter. A path that is on disk and is no plain file counts as
	// changed and is never opened or hashed, as for a marked .gitignore; an empty file is compared by the id of the
	// empty blob; and one that is shown to be gone is git's status's to list. Before any file is hashed, every path
	// the index holds that git's status doesn't list and no mark covers, a link and a submodule's place too, is
	// looked at: a look that fails without showing the path is gone, as below a folder that can't be searched, is a
	// refusal, since git's status lists nothing for such a path and still exits 0.
	private static async Task<(CommandResult? Failed, List<string> Edited)> EditedAsync(
		ICommandRunner git, string worktree, bool windows, Tracked tracked, HashSet<string> reported,
		HashSet<string> marked, Dictionary<string, string> rules, CancellationToken cancellationToken)
	{
		HashSet<string> edited = new(StringComparer.Ordinal);
		List<string> plain = [];
		List<(string Path, string Id)> compared =
			[.. tracked.PlainFiles.Where(file => !reported.Contains(file.Path) && !marked.Contains(file.Path))];
		if (TrackedNotUtf8(worktree, tracked, reported, marked) is { } unreadable)
		{
			return (unreadable, []);
		}

		// A name that isn't UTF-8 names no path that could be looked at: a plain file's was refused above, and a
		// submodule's before its place was asked.
		if (tracked.Paths.Find(path => !reported.Contains(path) && !marked.Contains(path)
			&& !path.Contains(NotUtf8, StringComparison.Ordinal)
			&& IsThere(Path.Combine([worktree, .. path.Split('/')])) is null) is { } unseen)
		{
			return (
				Refusal(
					$"{Shown(worktree)} has a tracked path that can't be looked at ({Shown(unseen)}), so its changes "
					+ "can't be read."),
				[]);
		}

		foreach ((string path, string id) in compared)
		{
			// The runtime gives a pipe, a socket and a device no length, so one of those is never hashed.
			FileInfo entry = new(Path.Combine([worktree, .. path.Split('/')]));
			if (entry.LinkTarget is not null || Directory.Exists(entry.FullName))
			{
				edited.Add(path);
			}
			else if (entry.Exists && entry.Length > 0)
			{
				plain.Add(path);
			}
			else if (entry.Exists && !s_emptyBlobs.Contains(id, StringComparer.Ordinal))
			{
				edited.Add(path);
			}
		}

		(CommandResult? failed, List<string> differing) = await DifferingAsync(
			git, worktree, tracked, plain, ["hash-object", "--no-filters", "--"], rules, cancellationToken)
			.ConfigureAwait(false);
		if (failed is null && differing.Count > 0)
		{
			(failed, Dictionary<string, string> off) =
				await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
			if (failed is null)
			{
				Override(off, Shared(windows));
				(failed, differing) = await DifferingAsync(
					git, worktree, tracked, differing, ["hash-object", "--"], off, cancellationToken).ConfigureAwait(false);
			}
		}

		edited.UnionWith(differing);
		return (failed, [.. compared.Select(file => file.Path).Where(edited.Contains)]);
	}

	// The refusal for the first tracked plain file whose path isn't UTF-8, that git's status doesn't list and no mark
	// covers, or null: it can't be handed to git as it was, and names no file that could be looked at.
	private static CommandResult? TrackedNotUtf8(
		string worktree, Tracked tracked, HashSet<string> reported, HashSet<string> marked)
	{
		string? path = tracked.PlainFiles.Select(file => file.Path).FirstOrDefault(
			path => path.Contains(NotUtf8, StringComparison.Ordinal) && !reported.Contains(path)
				&& !marked.Contains(path));
		return path is null
			? null
			: Refusal(
				$"{Shown(worktree)} has a tracked file whose path isn't UTF-8 ({Shown(path)}), so its changes "
				+ "can't be read.");
	}

	// Which of these files hash to another id than the index holds, or the command that failed. hash-object answers
	// one id for each path it's given, in their order, and a path it gave no id for wasn't compared, so it differs.
	private static async Task<(CommandResult? Failed, List<string> Differing)> DifferingAsync(
		ICommandRunner git, string worktree, Tracked tracked, List<string> paths, string[] command,
		Dictionary<string, string> variables, CancellationToken cancellationToken)
	{
		List<string> differing = [];
		foreach (List<string> batch in Batches(paths))
		{
			CommandResult hashed = await git
				.RunAsync(In(worktree, [.. command, .. batch]), variables, cancellationToken).ConfigureAwait(false);
			if (hashed.ExitCode != 0)
			{
				return (hashed, []);
			}

			string[] ids = hashed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
			differing.AddRange(
				batch.Where((path, place) => place >= ids.Length || !tracked.HoldsAs(path, ids[place].Trim())));
		}

		return (null, differing);
	}

	// A refusal of the helper's own, as a command that failed.
	private static CommandResult Refusal(string why)
	{
		return new CommandResult(Refused, string.Empty, why + "\n");
	}

	// What git's own status doesn't list and a job's commands could have hidden, as status lines without their line
	// ends, or the command that failed: first each untracked file an ignore rule names that no committed .gitignore
	// decides, as "?? <path>", then each file with an index mark, as " M <path>". None is a path git's status names.
	// The paths with a mark come with them, those git's status names included.
	private static async Task<(CommandResult? Failed, List<string> Lines, HashSet<string> Marked)> HiddenAsync(
		ICommandRunner git, string worktree, bool windows, Tracked tracked, HashSet<string> reported,
		Dictionary<string, string> rules, string noIndex, CancellationToken cancellationToken)
	{
		// git compares no file that has either mark with the worktree: "S" is skip-worktree, and a lower-case letter
		// assume-unchanged, with or without it.
		CommandResult listed = await git
			.RunAsync(In(worktree, ["ls-files", "-v", "-z"]), rules, cancellationToken).ConfigureAwait(false);
		if (listed.ExitCode != 0)
		{
			return (listed, [], []);
		}

		List<string> marked = [.. listed.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
			.Where(entry => entry.Length > 2 && entry[1] == ' ' && (entry[0] == 'S' || char.IsAsciiLetterLower(entry[0])))
			.Select(entry => entry[2..]).Distinct(StringComparer.Ordinal)];
		HashSet<string> marks = new(marked, StringComparer.Ordinal);

		// Every untracked file an ignore rule names, one by one, also inside a folder a rule names. A repository inside
		// the worktree is one path that ends in a slash, which git never looks inside.
		CommandResult others = Warned(await git
			.RunAsync(
				In(worktree, ["ls-files", "--others", "--ignored", "--exclude-standard", "-z"]), InPlainLanguage(rules),
				cancellationToken)
			.ConfigureAwait(false));
		if (others.ExitCode != 0)
		{
			return (others, [], marks);
		}

		// A path that isn't UTF-8 can't be handed back to git as it was, so what git answered about it would be about
		// another. The nearest folder above it whose own path is UTF-8 is asked about in its place: a file inside a
		// folder a committed rule ignores is ignored whatever its name. Those folders are kept apart, since a path
		// that ends in a slash can be a repository git listed too, each with the first file it stands in for, which a
		// refusal names.
		List<string> ignored = [];
		Dictionary<string, CommandResult> standIns = new(StringComparer.Ordinal);
		CommandResult Unreadable(string what, string path)
		{
			return Refusal(
				$"{Shown(worktree)} has {what} whose path isn't UTF-8 ({Shown(path)}), so its "
				+ "changes can't be read.");
		}

		// An entry named .git is in none of git's listings, so each is judged with the ignored files, a folder as a
		// folder and any other entry as a file: one no committed rule ignores is reported. A folder whose name isn't
		// UTF-8 can't be looked into for one, so it is a refusal by itself, whatever it holds, unless git's status
		// lists it, a folder above it or anything in it, or a committed rule ignores a folder above it. Those folders
		// come first, so the refusal names the folder and not a file git listed inside it. A tracked file in one is
		// refused as a tracked file, the refusal there has been so far.
		(List<string> entries, List<string> notUtf8) = UnlistedBelow(worktree, windows, tracked);
		IEnumerable<(string What, string Path)> unreadable = notUtf8
			.Where(folder => !reported.Any(listed => listed.StartsWith(folder + "/", StringComparison.Ordinal)
				|| (listed.EndsWith('/', StringComparison.Ordinal) && folder.StartsWith(listed, StringComparison.Ordinal))))
			.Select(folder => ("a folder", folder))
			.Concat(others.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Concat(entries)
				.Select(path => ("an untracked file", path)));
		foreach ((string what, string path) in unreadable)
		{
			int bad = path.IndexOf(NotUtf8, StringComparison.Ordinal);
			if (bad < 0)
			{
				ignored.Add(path);
				continue;
			}

			CommandResult refusal = TrackedNotUtf8(worktree, tracked, reported, marks) ?? Unreadable(what, path);
			int slash = path.LastIndexOf('/', bad, StringComparison.Ordinal);
			if (slash <= 0)
			{
				return (refusal, [], marks);
			}

			if (standIns.TryAdd(path[..(slash + 1)], refusal))
			{
				ignored.Add(path[..(slash + 1)]);
			}
		}

		List<string> lines = [];
		if (ignored.Count > 0)
		{
			(CommandResult? failed, HashSet<string> changed) = await ChangedThoughMarkedAsync(
				git, worktree, windows, tracked, [.. marked.Where(path => IsGitignore(path) && !reported.Contains(path))],
				cancellationToken).ConfigureAwait(false);
			if (failed is not null)
			{
				return (failed, [], marks);
			}

			bool Committed(string source)
			{
				return IsGitignore(source) && tracked.Holds(source) && !reported.Contains(source)
					&& !changed.Contains(source);
			}

			HashSet<string> folders = [];
			foreach (List<string> batch in Batches(ignored))
			{
				// "./" keeps a name that starts with ":" from being read as pathspec magic. -n answers for every path, in
				// the order asked, and git exits 1 when no rule names any of them. Every path asked about is untracked,
				// so the index isn't asked (--no-index): with it, a folder that holds a tracked file, or a name that
				// reads as a pattern for a tracked one, would get no rule.
				CommandResult judged = await git
					.RunAsync(
						In(worktree, [
							"check-ignore", "-v", "-n", "--no-index", "--", .. batch.Select(path => "./" + path.TrimEnd('/')),
						]),
						rules, cancellationToken)
					.ConfigureAwait(false);
				if (judged.ExitCode is not (0 or 1))
				{
					return (judged, [], marks);
				}

				string[] answers = judged.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
				if (answers.Length != batch.Count)
				{
					return (
						Refusal($"{Shown(worktree)}'s ignore rules weren't answered for every file, so its changes can't be read."),
						[], marks);
				}

				List<string> open = [.. batch.Where((_, place) => !ByCommittedRule(answers[place], Committed))];

				// The rule git named isn't a committed one, but another may ignore the file as well: git stops at the
				// first folder a rule names, so info/exclude naming a folder hides the committed rule on a file in it,
				// or on a folder that stands in for one.
				(CommandResult? unlisted, HashSet<string> vouched) = await ByCommittedGitignoresAsync(
					git, worktree, tracked, open, Committed, rules, noIndex, cancellationToken).ConfigureAwait(false);
				if (unlisted is not null)
				{
					return (unlisted, [], marks);
				}

				// A folder that stands in for a file whose name can't be read, and that no committed rule ignores:
				// nothing vouches for that file.
				if (open.Find(path => standIns.ContainsKey(path) && !vouched.Contains(path)) is { } standIn)
				{
					return (standIns[standIn], [], marks);
				}

				foreach (string hidden in open.Where(path => !vouched.Contains(path)))
				{
					// As git lists an untracked folder: the topmost one that holds no tracked file, once. A repository
					// inside the worktree is its own path, with the slash git ends it in.
					string path = tracked.TopmostUntracked(hidden);
					if (!reported.Contains(path) && folders.Add(path))
					{
						lines.Add($"?? {path}");
					}
				}
			}
		}

		lines.AddRange(marked.Where(path => !reported.Contains(path)).Select(path => $" M {path}"));
		return (null, lines, marks);
	}

	// Which of these untracked paths the committed .gitignore files ignore, or the command that failed. A path is
	// walked from the worktree down, one folder at a time: the .gitignore of the folder it has reached has to be a
	// committed one, and then the next folder, or at the end the path itself, is asked of the .gitignore files alone.
	// The first folder they ignore ends the walk and hides the path: git reads no .gitignore inside such a folder, so
	// one there, as a package brings its own, isn't looked for. A folder is ignored when it's listed with nothing
	// beneath it. One listed with what it holds either only holds ignored files or is ignored and holds a tracked
	// file, somewhere below it: the index names something in it, so git never lists it alone. Such a folder is asked
	// about once more, against an index that holds nothing, where an ignored folder is listed alone whatever it
	// holds. The first listing stays, since only the real index gives the rules of a .gitignore that is marked
	// skip-worktree and gone from disk. A path that ends in a slash, a repository inside the worktree or a folder that
	// stands in for a name that isn't UTF-8, is judged as a folder to its end. Each level asks only below folders
	// that aren't ignored, since git fails for a path under one.
	private static async Task<(CommandResult? Failed, HashSet<string> Vouched)> ByCommittedGitignoresAsync(
		ICommandRunner git, string worktree, Tracked tracked, List<string> paths, Func<string, bool> committed,
		Dictionary<string, string> rules, string noIndex, CancellationToken cancellationToken)
	{
		HashSet<string> vouched = new(StringComparer.Ordinal);
		Dictionary<string, string> literal = new(rules, StringComparer.Ordinal) { [LiteralPaths] = "1" };

		// A new name for each status, directly in the person's cache folder, where a job's commands can't write, so
		// no file is there to be read as an index.
		Dictionary<string, string> empty = new(literal, StringComparer.Ordinal) { [IndexFile] = noIndex };
		List<(string Path, string[] Parts)> walked = [.. paths.Select(path => (path, path.TrimEnd('/').Split('/')))];
		for (int depth = 1; walked.Count > 0; depth++)
		{
			walked = [.. walked.Where(
				path => CommittedIn(worktree, tracked, string.Join('/', path.Parts[..(depth - 1)]), committed))];
			List<string> asked = [.. walked.Select(path => string.Join('/', path.Parts[..depth]))
				.Distinct(StringComparer.Ordinal)];
			(CommandResult? failed, HashSet<string> listed, HashSet<string> holding) =
				await ListedByGitignoresAsync(git, worktree, asked, literal, cancellationToken).ConfigureAwait(false);
			if (failed is not null)
			{
				return (failed, []);
			}

			// The folders this level reached that git listed with what they hold, asked again without the index.
			List<string> held = [.. walked
				.Where(path => depth < path.Parts.Length || path.Path.EndsWith('/', StringComparison.Ordinal))
				.Select(path => string.Join('/', path.Parts[..depth]))
				.Where(reached => holding.Contains(reached + "/")).Distinct(StringComparer.Ordinal)];
			(CommandResult? unasked, HashSet<string> alone, HashSet<string> filled) =
				await ListedByGitignoresAsync(git, worktree, held, empty, cancellationToken).ConfigureAwait(false);
			if (unasked is not null)
			{
				return (unasked, []);
			}

			List<(string Path, string[] Parts)> below = [];
			foreach ((string path, string[] parts) in walked)
			{
				string reached = string.Join('/', parts[..depth]);
				bool last = depth == parts.Length;
				bool folder = !last || path.EndsWith('/', StringComparison.Ordinal);
				string slashed = reached + "/";
				bool ignored = !folder
					? listed.Contains(reached)
					: holding.Contains(slashed)
						? alone.Contains(slashed) && !filled.Contains(slashed)
						: listed.Contains(slashed);
				if (ignored)
				{
					vouched.Add(path);
				}
				else if (!last)
				{
					below.Add((path, parts));
				}
			}

			walked = below;
		}

		return (null, vouched);
	}

	// What the .gitignore files alone ignore at or below these paths, or the command that failed: each path git
	// listed, and each folder it listed something beneath. The variables say which index git reads.
	private static async Task<(CommandResult? Failed, HashSet<string> Listed, HashSet<string> Holding)>
		ListedByGitignoresAsync(
			ICommandRunner git, string worktree, List<string> asked, Dictionary<string, string> variables,
			CancellationToken cancellationToken)
	{
		HashSet<string> listed = new(StringComparer.Ordinal);
		HashSet<string> holding = new(StringComparer.Ordinal);
		foreach (List<string> batch in Batches(asked))
		{
			CommandResult answer = await git
				.RunAsync(In(worktree, [.. s_ignoredByGitignores, .. batch]), variables, cancellationToken)
				.ConfigureAwait(false);
			if (answer.ExitCode != 0)
			{
				return (answer, [], []);
			}

			foreach (string entry in answer.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
			{
				listed.Add(entry);
				for (int slash = entry.IndexOf('/', StringComparison.Ordinal); slash >= 0 && slash < entry.Length - 1;
					slash = entry.IndexOf('/', slash + 1, StringComparison.Ordinal))
				{
					holding.Add(entry[..(slash + 1)]);
				}
			}
		}

		return (null, listed, holding);
	}

	// Whether a folder's own .gitignore, the worktree's for an empty path, is a committed one or isn't there, so that
	// what it ignores is what the commit's rules ignore. One that is on disk and not tracked isn't, whatever it is
	// there, and neither is a tracked one the index or the worktree differs on.
	private static bool CommittedIn(string worktree, Tracked tracked, string folder, Func<string, bool> committed)
	{
		string gitignore = folder.Length == 0 ? Gitignore : $"{folder}/{Gitignore}";
		string onDisk = Path.Combine([worktree, .. gitignore.Split('/')]);
		return tracked.Holds(gitignore)
			? committed(gitignore)
			: !(Path.Exists(onDisk) || new FileInfo(onDisk).LinkTarget is not null);
	}

	// The marked .gitignore files whose contents aren't the index's, or the command that failed. git's status compares
	// no marked file, so it would call an edited one committed: each one that is a plain file is hashed as git would
	// store it, with every filter off, and compared with the id the index holds. hash-object opens what it's given,
	// and a named pipe or a link to an endless device there would never let it end: anything else that is in a marked
	// one's place, a link whatever it leads to, a folder or an empty file included, counts as changed and is never
	// opened. Only one with nothing at all in its place isn't on disk, and its rules are the index's. hash-object
	// would run a clean filter too, so the filters are listed once more right before it, where the status runs, and
	// it carries the overrides of that listing: a filter a process still running named since the listing before git
	// status is off too. A listing that fails is the answer.
	private static async Task<(CommandResult? Failed, HashSet<string> Changed)> ChangedThoughMarkedAsync(
		ICommandRunner git, string worktree, bool windows, Tracked tracked, List<string> marked,
		CancellationToken cancellationToken)
	{
		HashSet<string> changed = new(StringComparer.Ordinal);
		List<string> there = [];
		foreach (string path in marked)
		{
			FileInfo entry = new(Path.Combine([worktree, .. path.Split('/')]));
			if (entry is { Exists: true, LinkTarget: null, Length: > 0 })
			{
				there.Add(path);
			}
			else if (entry.LinkTarget is not null || Path.Exists(entry.FullName))
			{
				changed.Add(path);
			}
		}

		if (there.Count == 0)
		{
			return (null, changed);
		}

		(CommandResult? unread, Dictionary<string, string> rules) =
			await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (unread is not null)
		{
			return (unread, changed);
		}

		Override(rules, Shared(windows));
		CommandResult hashed = await git
			.RunAsync(In(worktree, ["hash-object", "--", .. there]), rules, cancellationToken).ConfigureAwait(false);
		if (hashed.ExitCode != 0)
		{
			return (hashed, changed);
		}

		string[] ids = hashed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
		for (int place = 0; place < there.Count; place++)
		{
			// An id git didn't answer is no match.
			if (place >= ids.Length || !tracked.HoldsAs(there[place], ids[place].Trim()))
			{
				changed.Add(there[place]);
			}
		}

		return (null, changed);
	}

	// Whether a rule in a committed .gitignore decides that a file is ignored, from check-ignore's answer for it:
	// "<source>:<line>:<pattern>", a tab and the path, with nothing before the tab but the colons when no rule names
	// it. git puts a source it won't print as it is in quotes, as it does a path, and then the source ends at its
	// closing quote. An unquoted source or a pattern can hold a colon too, so such an answer reads more than one way.
	// Only a reading whose source can be an ignore file counts, which the true one always is: every such reading has
	// to name a committed source and a pattern that ignores, and there has to be one.
	private static bool ByCommittedRule(string answer, Func<string, bool> committed)
	{
		int tab = answer.LastIndexOf('\t', StringComparison.Ordinal);
		string rule = tab < 0 ? answer : answer[..tab];
		if (rule.StartsWith('"', StringComparison.Ordinal))
		{
			(string source, int end) = Unquoted(rule);
			int colon = rule.IndexOf(':', end + 1, StringComparison.Ordinal);
			return end < rule.Length && rule[end] == ':' && colon > end + 1
				&& rule[(end + 1)..colon].All(char.IsAsciiDigit)
				&& !rule[(colon + 1)..].StartsWith('!', StringComparison.Ordinal) && committed(source);
		}

		bool any = false;
		for (int first = rule.IndexOf(':', StringComparison.Ordinal); first >= 0;
			first = rule.IndexOf(':', first + 1, StringComparison.Ordinal))
		{
			int second = rule.IndexOf(':', first + 1, StringComparison.Ordinal);
			if (first == 0 || second <= first + 1 || !rule[(first + 1)..second].All(char.IsAsciiDigit)
				|| !CanHoldRules(rule[..first]))
			{
				continue;
			}

			if (rule[(second + 1)..].StartsWith('!', StringComparison.Ordinal) || !committed(rule[..first]))
			{
				return false;
			}

			any = true;
		}

		return any;
	}

	// Whether git reads ignore rules from a file of this path: a .gitignore in any folder, or the repository's own
	// info/exclude, which check-ignore names by its path in the git dir.
	private static bool CanHoldRules(string source)
	{
		return IsGitignore(source) || source == InfoExclude || source.EndsWith("/" + InfoExclude, StringComparison.Ordinal);
	}

	private static bool IsGitignore(string path)
	{
		return path == Gitignore || path.EndsWith("/" + Gitignore, StringComparison.Ordinal);
	}

	// The paths in batches one command takes as arguments, in their order.
	private static IEnumerable<List<string>> Batches(List<string> paths)
	{
		List<string> batch = [];
		int bytes = 0;
		foreach (string path in paths)
		{
			int more = System.Text.Encoding.UTF8.GetByteCount(path) + 3;
			if (batch.Count > 0 && bytes + more > s_batchBytes)
			{
				yield return batch;
				batch = [];
				bytes = 0;
			}

			batch.Add(path);
			bytes += more;
		}

		if (batch.Count > 0)
		{
			yield return batch;
		}
	}

	// The paths the lines of a porcelain status name, each as git has it and not as it's printed: git puts a path with
	// a space or another special character in quotes, with C's escapes and a byte it won't print as three octal
	// digits. A rename names two, "old -> new", each in quotes or not by itself. A path that isn't in quotes holds no
	// space, so it ends at the first one, and an arrow inside a path is always inside quotes.
	private static HashSet<string> PathsIn(string status)
	{
		const string Arrow = " -> ";
		HashSet<string> paths = new(StringComparer.Ordinal);
		foreach (string line in status.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => line.Length > 3))
		{
			string rest = line[3..];
			while (rest.Length > 0)
			{
				int end;
				if (rest[0] == '"')
				{
					(string path, end) = Unquoted(rest);
					paths.Add(path);
				}
				else
				{
					int space = rest.IndexOf(' ', StringComparison.Ordinal);
					end = space < 0 ? rest.Length : space;
					paths.Add(rest[..end]);
				}

				rest = rest[end..];
				rest = rest.StartsWith(Arrow, StringComparison.Ordinal) ? rest[Arrow.Length..] : string.Empty;
			}
		}

		return paths;
	}

	/// <summary>
	///   Decodes a path git put in quotes: C's escapes, and three octal digits for each byte of a character's UTF-8.
	///   Any other backslash before a digit is dropped, and the digits stay as they are.
	/// </summary>
	/// <param name="quoted">The text from the path's opening quote on, which may go on after its closing one.</param>
	/// <returns>The path it stands for, and where the text after its closing quote starts.</returns>
	internal static (string Path, int End) Unquoted(string quoted)
	{
		List<byte> bytes = [];
		int place = 1;
		while (place < quoted.Length && quoted[place] != '"')
		{
			char next = quoted[place++];
			if (next != '\\' || place >= quoted.Length)
			{
				// A character outside the basic plane is two chars, which only together are UTF-8 bytes.
				bool pair = char.IsHighSurrogate(next) && place < quoted.Length && char.IsLowSurrogate(quoted[place]);
				int length = pair ? 2 : 1;
				bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(quoted.Substring(place - 1, length)));
				place += length - 1;
				continue;
			}

			char escaped = quoted[place++];
			if (place + 1 < quoted.Length
				&& quoted.AsSpan(place - 1, 3) is [>= '0' and <= '3', >= '0' and <= '7', >= '0' and <= '7'])
			{
				bytes.Add(Convert.ToByte(quoted.Substring(place - 1, 3), 8));
				place += 2;
				continue;
			}

			bytes.Add(escaped switch
			{
				'a' => (byte)'\a',
				'b' => (byte)'\b',
				'f' => (byte)'\f',
				'n' => (byte)'\n',
				'r' => (byte)'\r',
				't' => (byte)'\t',
				'v' => (byte)'\v',
				_ => (byte)escaped,
			});
		}

		return (System.Text.Encoding.UTF8.GetString([.. bytes]), Math.Min(place + 1, quoted.Length));
	}

	// What the index tracks, from "<mode> <id> <stage>\t<path>" entries that each end in NUL: the id of each path at
	// stage 0, where a path that isn't in a conflict is, and every folder above a tracked path.
	private sealed class Tracked
	{
		private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
		private readonly HashSet<string> _folders = new(StringComparer.Ordinal);
		private readonly HashSet<string> _submodules = new(StringComparer.Ordinal);

		// The plain files at stage 0, executable or not, each with its id, in the index's order.
		public List<(string Path, string Id)> PlainFiles { get; } = [];

		// Every path at stage 0, a link and a submodule too, in the index's order.
		public List<string> Paths { get; } = [];

		public Tracked(string index)
		{
			foreach (string entry in index.Split('\0', StringSplitOptions.RemoveEmptyEntries))
			{
				int tab = entry.IndexOf('\t', StringComparison.Ordinal);
				string[] parts = tab < 0 ? [] : entry[..tab].Split(' ');
				if (parts.Length != 3)
				{
					continue;
				}

				string path = entry[(tab + 1)..];
				if (parts[2] == "0")
				{
					_ids[path] = parts[1];
					Paths.Add(path);
					if (s_plainModes.Contains(parts[0], StringComparer.Ordinal))
					{
						PlainFiles.Add((path, parts[1]));
					}
				}

				if (parts[0] == SubmoduleMode)
				{
					_submodules.Add(path);
				}

				for (int slash = path.IndexOf('/', StringComparison.Ordinal); slash >= 0;
					slash = path.IndexOf('/', slash + 1, StringComparison.Ordinal))
				{
					_folders.Add(path[..slash]);
				}
			}
		}

		public bool Holds(string path)
		{
			return _ids.ContainsKey(path);
		}

		public bool IsSubmodule(string path)
		{
			return _submodules.Contains(path);
		}

		public bool HoldsAs(string path, string id)
		{
			return _ids.TryGetValue(path, out string? held) && held == id;
		}

		// The topmost folder above an untracked file that holds no tracked file, with the slash git ends a folder in,
		// or the file itself when every folder above it holds one.
		public string TopmostUntracked(string path)
		{
			for (int slash = path.IndexOf('/', StringComparison.Ordinal); slash >= 0;
				slash = path.IndexOf('/', slash + 1, StringComparison.Ordinal))
			{
				if (!_folders.Contains(path[..slash]))
				{
					return path[..(slash + 1)];
				}
			}

			return path;
		}
	}

	// Runs each git command of a status under a time limit of its own, timed from right before it starts: one that
	// doesn't answer in time is stopped, as the runner stops a cancelled one, and answered with a refusal that names
	// the folder it ran in. Nothing runs after it. When the caller cancels, the cancel is thrown on as it is.
	private sealed class TimedGit(ICommandRunner git, TimeSpan limit, TimeProvider time, CancellationToken caller)
		: ICommandRunner
	{
		// The refusal for the command that didn't answer in time, once there is one.
		public CommandResult? Late { get; private set; }

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return WithinAsync(args, token => git.RunAsync(args, token));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return WithinAsync(args, token => git.RunAsync(args, environment, token));
		}

		private async Task<CommandResult> WithinAsync(
			IReadOnlyList<string> args, Func<CancellationToken, Task<CommandResult>> run)
		{
			if (Late is not null)
			{
				return Late;
			}

			using CancellationTokenSource timer = new(limit, time);
			using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(caller, timer.Token);
			try
			{
				return await run(either.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (!caller.IsCancellationRequested && timer.IsCancellationRequested)
			{
				// Every command starts with -C and the folder it runs in.
				Late = Refusal($"git didn't answer in time in {Shown(args[1])}, so its changes can't be read.");
				return Late;
			}
		}
	}
}
