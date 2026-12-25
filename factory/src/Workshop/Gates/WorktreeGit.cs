// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorktreeGit.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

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
	// here: only the commands that change something (AddAsync, RemoveUnchangedAsync, ChangeAsync) turn the hooks off.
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
	///   <c> M &lt;path&gt;</c>. A command that fails is the answer, without the status of anything read before it: a
	///   lookup or the status in the worktree, or any command in a submodule, which runs after the worktree's own
	///   status. So is a refusal of the helper's own, with exit code 128, for a filter's name or a submodule's path
	///   that isn't UTF-8 and for a submodule whose <c>.git</c> is no repository, each before any status runs.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="worktree">The worktree.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>The status, empty for a clean worktree, or the command that failed, or the refusal.</returns>
	public static async Task<CommandResult> StatusAsync(
		ICommandRunner git, string worktree, CancellationToken cancellationToken)
	{
		(CommandResult? unread, Dictionary<string, string> filtersOff) =
			await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (unread is not null)
		{
			return unread;
		}

		CommandResult index = await ReadAsync(git, worktree, ["ls-files", "--stage", "-z"], cancellationToken)
			.ConfigureAwait(false);
		if (index.ExitCode != 0)
		{
			return index;
		}

		// A path that isn't UTF-8 names no folder that could be looked at: the submodule would count as unpopulated.
		List<string> submodules = [.. SubmodulesIn(index.Output)];
		if (submodules.Exists(path => path.Contains(NotUtf8, StringComparison.Ordinal)))
		{
			return Refusal($"{worktree} has a submodule whose path isn't UTF-8, so its changes can't be read.");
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

		// git starts a status of its own in a submodule to see whether it's dirty, with the submodule's config: it's
		// told not to, and still reports one that is on another commit.
		CommandResult status = await git
			.RunAsync(In(worktree, ["status", "--porcelain", "--ignore-submodules=dirty"]), filtersOff, cancellationToken)
			.ConfigureAwait(false);
		if (status.ExitCode != 0)
		{
			return status;
		}

		string output = status.Output;
		foreach ((string path, string folder) in populated)
		{
			CommandResult inner = await StatusAsync(git, folder, cancellationToken).ConfigureAwait(false);
			if (inner.ExitCode != 0)
			{
				return inner;
			}

			if (inner.Output.Length > 0)
			{
				output += $" M {path}\n";
			}
		}

		return status with { Output = output };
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
	///   Removes a worktree as <c>git worktree remove</c> does without <c>--force</c>, which has git check it for
	///   changes first: that check runs with every filter off too, as listed in the worktree itself, and the removal
	///   with no hook, whether the checkout's config names it or the worktree's own. A lookup that fails, or a
	///   filter's or a hook's name that isn't UTF-8, is the answer, and then nothing was removed.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="worktree">The worktree to remove.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	public static async Task<CommandResult> RemoveUnchangedAsync(
		ICommandRunner git, string checkout, string worktree, CancellationToken cancellationToken)
	{
		(CommandResult? unread, Dictionary<string, string> off) =
			await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		unread ??= await HooksOffAsync(git, checkout, off, cancellationToken).ConfigureAwait(false);

		// The worktree's own config.worktree can name hooks the checkout's lookup doesn't list.
		unread ??= await HooksOffAsync(git, worktree, off, cancellationToken).ConfigureAwait(false);
		return unread ?? await git
			.RunAsync(In(checkout, [.. s_noHooks, "worktree", "remove", worktree]), off, cancellationToken)
			.ConfigureAwait(false);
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
				Refusal($"{worktree}'s git config names a filter whose name isn't UTF-8, so it can't be turned off."),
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
				$"{checkout}'s git config holds a conditional include, which can name a program only the new worktree's "
				+ "git would run, so nothing was added. Remove the include, then try again.");
		}

		// Any other name the pattern lists is a plain include's.
		return includes.Exists(include => include.Scope == WorktreeScope)
			? Refusal(
				$"{checkout}'s config.worktree holds an include, which can name a program only the new worktree's "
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
			return Refusal($"{folder}'s git config names a hook whose name isn't UTF-8, so it can't be turned off.");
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

		string own = Path.Combine(folder, ".git");
		if (!Directory.Exists(folder) || !(Path.Exists(own) || new FileInfo(own).LinkTarget is not null))
		{
			return (null, null);
		}

		CommandResult top = await ReadAsync(git, folder, ["rev-parse", "--show-cdup"], cancellationToken)
			.ConfigureAwait(false);
		return top.ExitCode == 0 && string.IsNullOrWhiteSpace(top.Output)
			? (folder, null)
			: (null, Refusal($"{folder} is no repository of its own, so its changes can't be read."));
	}

	// A refusal of the helper's own, as a command that failed.
	private static CommandResult Refusal(string why)
	{
		return new CommandResult(Refused, string.Empty, why + "\n");
	}
}
