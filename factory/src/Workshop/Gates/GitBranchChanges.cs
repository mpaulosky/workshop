// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitBranchChanges.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Microsoft.Win32.SafeHandles;

using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Reads a worktree's branch through <c>git</c>.
/// </summary>
/// <param name="git">Runs <c>git</c>.</param>
public sealed class GitBranchChanges(ICommandRunner git) : IBranchChanges
{
	// Lists a submodule whatever diff.ignoreSubmodules and submodule.<name>.ignore say, which the config sets, and the
	// second one a committed .gitmodules too: an ignored one under a protected path would pass the gate unnamed.
	private const string EverySubmodule = "--ignore-submodules=none";

	// What the read of the added lines runs with: every read's variables, and an empty GIT_DIFF_OPTS, since an
	// inherited one that asks for context lines overrides -U0.
	private static readonly Dictionary<string, string> s_noContext =
		new(WorktreeGit.Variables, StringComparer.Ordinal) { ["GIT_DIFF_OPTS"] = string.Empty };

	/// <inheritdoc />
	public async Task<Outcome<BranchChanges>> ReadAsync(
		string worktree, string main, CancellationToken cancellationToken)
	{
		// The read runs outside the sandbox on a worktree whose git config a job's commands can write, so every command
		// goes through WorktreeGit, which runs no program that config names. Its status turns every filter off and asks
		// each submodule itself.
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		if (status.ExitCode != 0)
		{
			return Failed(status);
		}

		CommandResult head = await ObjectsAsync(worktree, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
		if (head.ExitCode != 0)
		{
			return Failed(head);
		}

		// HEAD is resolved this once: every later read names the commit it answered, so a HEAD that moves afterwards,
		// which a process a job's commands left running can do, changes none of them.
		string judged = head.Output.Trim();
		Outcome<BranchChanges>? grafts = await RefuseGraftsAsync(worktree, cancellationToken).ConfigureAwait(false);
		if (grafts is not null)
		{
			return grafts;
		}

		// Every read of objects ignores replace refs, the commit-graph, the shallow file and the grafts file: a job's
		// commands can write them, and the gate judges the commits as they are, and reads build files from the merge
		// base's own tree. Four kinds of state there give a commit other parents, which moves the merge base and so
		// drops changed files from the three-dot diff.
		// The three-dot diff compares with where the branch left main, so a main that moved on adds nothing to it. No
		// diff runs an external diff or a text conversion, which the config names.
		CommandResult diff = await ObjectsAsync(
			worktree,
			[
				"diff", "-z", "--name-status", "--no-renames", "--no-ext-diff", "--no-textconv", EverySubmodule,
				$"{main}...{judged}",
			],
			cancellationToken).ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return Failed(diff);
		}

		// No context lines, so every line after a hunk's header is one it removes or adds. A submodule is shown by its
		// commits, whatever diff.submodule says, so no diff is started in one.
		// --text prints a file's lines though an attribute turns its diff off, which a committed .gitattributes can do,
		// and the two prefixes are the ones GitDiff expects, whatever diff.dstPrefix and diff.noprefix say.
		// --inter-hunk-context=0 keeps nearby hunks apart, whatever diff.interHunkContext says, since a joined hunk holds
		// the unchanged lines between them, which GitDiff doesn't expect.
		// It runs with WorktreeGit's options, as every read does, and with one variable more.
		CommandResult lines = await git.RunAsync(
			[
				"-C", worktree, .. WorktreeGit.Options, "diff", "-U0", "--no-color", "--no-ext-diff", "--no-textconv",
				"--submodule=short", "--no-renames", "--text", "--src-prefix=a/", "--dst-prefix=b/",
				"--inter-hunk-context=0", $"{main}...{judged}", "--", "*.cs", "*.razor",
			],
			s_noContext, cancellationToken).ConfigureAwait(false);
		if (lines.ExitCode != 0)
		{
			return Failed(lines);
		}

		CommandResult mergeBase = await ObjectsAsync(
			worktree, ["merge-base", main, judged], cancellationToken).ConfigureAwait(false);
		if (mergeBase.ExitCode != 0)
		{
			return Failed(mergeBase);
		}

		CommandResult commits = await ObjectsAsync(
			worktree, ["rev-list", "--reverse", "--no-merges", $"{main}..{judged}"], cancellationToken)
			.ConfigureAwait(false);
		if (commits.ExitCode != 0)
		{
			return Failed(commits);
		}

		List<BranchCommit> branchCommits = [];
		foreach (string commit in commits.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			CommandResult files = await ObjectsAsync(
				worktree,
				["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "--no-textconv", EverySubmodule, commit],
				cancellationToken)
				.ConfigureAwait(false);
			if (files.ExitCode != 0)
			{
				return Failed(files);
			}

			branchCommits.Add(new BranchCommit(commit, files.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)));
		}

		return Outcome<BranchChanges>.Ok(new BranchChanges(
			judged,
			mergeBase.Output.Trim(),
			status.Output.Length == 0,
			GitDiff.ParseNameStatus(diff.Output),
			branchCommits,
			GitDiff.ParseAddedLines(lines.Output)));
	}

	// A grafts file gives commits other parents too. Git never reads the worktree's own on the reads of objects,
	// which run with WorktreeGit's variables, so this refusal is a second safeguard: it tells of a file a job's
	// commands left there, and holds if the variable ever stops reaching git. Git is asked which file it would read,
	// as a full path, since a relative one is relative to the worktree and not to this process's folder (in a linked
	// worktree it's the common folder's), and anything there but an empty plain file fails the read. That full path
	// is what a symbolic link leads to, so git is asked for the path as written too, which names the link itself.
	// Both lookups run without the variable: with it, git answers the path the variable names and not the
	// repository's file. Answers null when there's nothing to refuse.
	private async Task<Outcome<BranchChanges>?> RefuseGraftsAsync(string worktree, CancellationToken cancellationToken)
	{
		string[] paths = new string[2];
		string[][] lookups = [["--path-format=absolute"], []];
		for (int lookup = 0; lookup < lookups.Length; lookup++)
		{
			CommandResult path = await LookUpGraftsAsync(
				worktree, ["rev-parse", .. lookups[lookup], "--git-path", "info/grafts"], cancellationToken)
				.ConfigureAwait(false);
			if (path.ExitCode != 0)
			{
				return Failed(path);
			}

			// No path isn't "no grafts file": the file can't be looked at, so nothing is known about it.
			paths[lookup] = path.Output.Trim();
			if (paths[lookup].Length == 0)
			{
				return Outcome<BranchChanges>.Fail("Git.Failed", "git rev-parse printed no path for the grafts file.");
			}
		}

		// The path as written is relative to the worktree, which may itself be relative to this process's folder.
		string file = paths[0];
		string written = Path.GetFullPath(paths[1], Path.GetFullPath(worktree));
		if (new FileInfo(written).LinkTarget is not null)
		{
			return NotPlain(written);
		}

		return HoldsGrafts(file) switch
		{
			null => null,
			true => Outcome<BranchChanges>.Fail(
				"Git.Failed",
				$"{WorktreeGit.Shown(file)} gives commits other parents than their own, so the diff can't be trusted."),
			false => NotPlain(file),
		};
	}

	private static Outcome<BranchChanges> NotPlain(string file)
	{
		return Outcome<BranchChanges>.Fail(
			"Git.Failed", $"{WorktreeGit.Shown(file)} isn't a plain file, so what git reads from it can't be checked.");
	}

	// Whether the grafts file holds anything: null when nothing is there or it's an empty plain file, and false when
	// it's something whose length says nothing about what git would read from it. A pipe has no length and still
	// hands git a graft, and so does a /proc/<pid>/cmdline file, so a length alone proves nothing.
	private static bool? HoldsGrafts(string file)
	{
		if (!File.Exists(file) && !Directory.Exists(file))
		{
			return null;
		}

		try
		{
			// Opened for reading and writing, though nothing is written: opening a pipe only to read it waits for a
			// writer. The handle then says what was opened, whatever the path names by now.
			using SafeFileHandle handle = File.OpenHandle(file, FileMode.Open, FileAccess.ReadWrite);
			if (handle.Type != FileHandleType.RegularFile)
			{
				return false;
			}

			return RandomAccess.GetLength(handle) > 0 ? true : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// A folder, or a file this user may not write: it can't be looked at, so it's refused.
			return false;
		}
	}

	private static Outcome<BranchChanges> Failed(CommandResult result)
	{
		return Outcome<BranchChanges>.Fail("Git.Failed", result.Error.Trim());
	}

	// A read of the worktree, with WorktreeGit's options and variables: git opens no grafts file of the worktree's,
	// fetches no missing object and runs no program its config names.
	private Task<CommandResult> ObjectsAsync(
		string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return WorktreeGit.ReadAsync(git, worktree, args, cancellationToken);
	}

	// A lookup of the grafts file: the same options, and no variables.
	private Task<CommandResult> LookUpGraftsAsync(
		string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return WorktreeGit.LookUpAsync(git, worktree, args, cancellationToken);
	}
}
