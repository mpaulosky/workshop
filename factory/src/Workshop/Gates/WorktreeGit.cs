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
	// refreshes no index, so it runs no post-index-change hook, and asks no file monitor. core.hooksPath isn't set:
	// the Gate reads that setting for its push, and an override would answer for the checkout.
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

	// The settings of a filter that name a program, or make a missing one an error.
	private const string FilterSettings = @"^filter\..*\.(clean|process|required)$";

	// The mode git lists a submodule with.
	private const string SubmoduleMode = "160000";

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
	///   <c> M &lt;path&gt;</c>. A command that fails, a submodule's included, is the answer, and then no status ran.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="worktree">The worktree.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>The status, empty for a clean worktree, or the command that failed.</returns>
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
		foreach (string path in SubmodulesIn(index.Output))
		{
			string folder = Path.Combine(worktree, path);
			if (!IsPopulated(folder))
			{
				continue;
			}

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
	///   Removes a worktree as <c>git worktree remove</c> does without <c>--force</c>, which has git check it for
	///   changes first: that check runs with every filter off too, as listed in the worktree itself. A lookup that
	///   fails is the answer, and then nothing was removed.
	/// </summary>
	/// <param name="git">Runs <c>git</c>.</param>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="worktree">The worktree to remove.</param>
	/// <param name="cancellationToken">Cancels the commands.</param>
	/// <returns>git's answer.</returns>
	public static async Task<CommandResult> RemoveUnchangedAsync(
		ICommandRunner git, string checkout, string worktree, CancellationToken cancellationToken)
	{
		(CommandResult? unread, Dictionary<string, string> filtersOff) =
			await FiltersOffAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		return unread ?? await git
			.RunAsync(In(checkout, ["worktree", "remove", worktree]), filtersOff, cancellationToken)
			.ConfigureAwait(false);
	}

	// -C and the folder, the options, then the command.
	private static string[] In(string folder, IReadOnlyList<string> command)
	{
		return ["-C", folder, .. s_options, .. command];
	}

	// The variables with every filter the worktree's config names turned off: its clean and process commands set to
	// nothing and required to false, which then beat the repository's, the worktree's and the person's own config.
	// They go in GIT_CONFIG_COUNT and its keys and values, since a filter's name can hold "=", which -c splits at.
	// The lookup runs in the worktree, so its config.worktree counts; git exits 1 when it names no filter.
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

		const string Section = "filter.";
		List<(string Key, string Value)> settings = [];
		foreach (string filter in named.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
			.Where(name => name.StartsWith(Section, StringComparison.Ordinal)
				&& name.LastIndexOf('.', StringComparison.Ordinal) > Section.Length)
			.Select(name => name[..name.LastIndexOf('.', StringComparison.Ordinal)])
			.Distinct(StringComparer.Ordinal))
		{
			settings.Add(($"{filter}.clean", string.Empty));
			settings.Add(($"{filter}.process", string.Empty));
			settings.Add(($"{filter}.required", "false"));
		}

		if (settings.Count == 0)
		{
			return (null, variables);
		}

		variables["GIT_CONFIG_COUNT"] = settings.Count.ToString(CultureInfo.InvariantCulture);
		for (int setting = 0; setting < settings.Count; setting++)
		{
			string place = setting.ToString(CultureInfo.InvariantCulture);
			variables["GIT_CONFIG_KEY_" + place] = settings[setting].Key;
			variables["GIT_CONFIG_VALUE_" + place] = settings[setting].Value;
		}

		return (null, variables);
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

	// Whether a submodule's place holds its checkout: a real folder with a .git of its own. git run in a folder
	// without one would answer for the repository around it, and a link in a submodule's place, which git itself
	// reports as a change, is never entered.
	private static bool IsPopulated(string folder)
	{
		DirectoryInfo place = new(folder);
		if (!place.Exists || place.LinkTarget is not null)
		{
			return false;
		}

		string own = Path.Combine(folder, ".git");
		return File.Exists(own) || Directory.Exists(own);
	}
}
