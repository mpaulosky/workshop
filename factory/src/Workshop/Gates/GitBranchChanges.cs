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
	// What every read of objects starts with, so git reads each commit's parents from the commit itself. A job's
	// commands can write the worktree's .git, and four kinds of state there give a commit other parents, which moves
	// the merge base and so drops changed files from the three-dot diff: a replace ref (--no-replace-objects), a
	// commit-graph file, which git otherwise trusts for the parents of every commit it walks to (core.commitGraph), a
	// shallow file, which cuts a commit's parents off (an empty name is no file), and a grafts file. That last one has
	// no option: NoGrafts names the one git reads instead, and git prints a hint on opening any grafts file, that one
	// included, which would come before its error (advice.graftFileDeprecated).
	private static readonly string[] AsStored =
	[
		"--no-replace-objects", "-c", "core.commitGraph=false", "-c", "advice.graftFileDeprecated=false",
		"--shallow-file", string.Empty,
	];

	// What every read of objects runs with: git reads its grafts from the file GIT_GRAFT_FILE names, which holds
	// none, so it never opens the worktree's info/grafts on those reads, whatever is written there and whenever.
	private static readonly Dictionary<string, string> NoGrafts =
		new(StringComparer.Ordinal) { ["GIT_GRAFT_FILE"] = "/dev/null" };

	/// <inheritdoc />
	public async Task<Outcome<BranchChanges>> ReadAsync(
		string worktree, string main, CancellationToken cancellationToken)
	{
		CommandResult status = await GitAsync(worktree, ["status", "--porcelain"], cancellationToken).ConfigureAwait(false);
		if (status.ExitCode != 0)
		{
			return Failed(status);
		}

		CommandResult head = await GitAsync(worktree, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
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
		// base's own tree.
		// The three-dot diff compares with where the branch left main, so a main that moved on adds nothing to it.
		CommandResult diff = await ObjectsAsync(
			worktree,
			[.. AsStored, "diff", "-z", "--name-status", "--no-renames", $"{main}...{judged}"],
			cancellationToken).ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return Failed(diff);
		}

		// No context lines, so every line after a hunk's header is one it removes or adds.
		CommandResult lines = await ObjectsAsync(
			worktree,
			[
				.. AsStored, "diff", "-U0", "--no-color", "--no-ext-diff", "--no-renames", $"{main}...{judged}", "--", "*.cs",
				"*.razor",
			],
			cancellationToken).ConfigureAwait(false);
		if (lines.ExitCode != 0)
		{
			return Failed(lines);
		}

		CommandResult mergeBase = await ObjectsAsync(
			worktree, [.. AsStored, "merge-base", main, judged], cancellationToken).ConfigureAwait(false);
		if (mergeBase.ExitCode != 0)
		{
			return Failed(mergeBase);
		}

		CommandResult commits = await ObjectsAsync(
			worktree, [.. AsStored, "rev-list", "--reverse", "--no-merges", $"{main}..{judged}"], cancellationToken)
			.ConfigureAwait(false);
		if (commits.ExitCode != 0)
		{
			return Failed(commits);
		}

		List<BranchCommit> branchCommits = [];
		foreach (string commit in commits.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			CommandResult files = await ObjectsAsync(
				worktree, [.. AsStored, "diff-tree", "--no-commit-id", "--name-only", "-r", "-z", commit], cancellationToken)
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

	// A grafts file gives commits other parents too. Git never reads the worktree's own on the reads of objects, which
	// run with NoGrafts, so this refusal is a second safeguard: it tells of a file a job's commands left there, and
	// holds if the variable ever stops reaching git. Git is asked which file it would read, as a full path, since a
	// relative one is relative to the worktree and not to this process's folder (in a linked worktree it's the common
	// folder's), and anything there but an empty plain file fails the read. That full path is what a symbolic link
	// leads to, so git is asked for the path as written too, which names the link itself. Both lookups run without
	// the variable: with it, git answers the path the variable names and not the repository's file. Answers null when
	// there's nothing to refuse.
	private async Task<Outcome<BranchChanges>?> RefuseGraftsAsync(string worktree, CancellationToken cancellationToken)
	{
		string[] paths = new string[2];
		string[][] lookups = [["--path-format=absolute"], []];
		for (int lookup = 0; lookup < lookups.Length; lookup++)
		{
			CommandResult path = await GitAsync(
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
				"Git.Failed", $"{file} gives commits other parents than their own, so the diff can't be trusted."),
			false => NotPlain(file),
		};
	}

	private static Outcome<BranchChanges> NotPlain(string file)
	{
		return Outcome<BranchChanges>.Fail(
			"Git.Failed", $"{file} isn't a plain file, so what git reads from it can't be checked.");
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

	// A read of objects, whose args start with AsStored: it runs with NoGrafts, so git opens no grafts file of the
	// worktree's.
	private Task<CommandResult> ObjectsAsync(
		string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. args], NoGrafts, cancellationToken);
	}

	private Task<CommandResult> GitAsync(string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. args], cancellationToken);
	}
}
