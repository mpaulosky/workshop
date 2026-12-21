// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitBranchChanges.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Reads a worktree's branch through <c>git</c>.
/// </summary>
/// <param name="git">Runs <c>git</c>.</param>
public sealed class GitBranchChanges(ICommandRunner git) : IBranchChanges
{
	// What every read of objects starts with, so git reads each commit's parents from the commit itself. A job's
	// commands can write the worktree's .git, and three kinds of state there give a commit other parents, which moves
	// the merge base and so drops changed files from the three-dot diff: a replace ref (--no-replace-objects), a
	// commit-graph file, which git otherwise trusts for the parents of every commit it walks to (core.commitGraph), and
	// a shallow file, which cuts a commit's parents off (an empty name is no file).
	private static readonly string[] AsStored =
		["--no-replace-objects", "-c", "core.commitGraph=false", "--shallow-file", string.Empty];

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

		Outcome<BranchChanges>? grafts = await RefuseGraftsAsync(worktree, cancellationToken).ConfigureAwait(false);
		if (grafts is not null)
		{
			return grafts;
		}

		// Every read of objects ignores replace refs, the commit-graph and the shallow file: a job's commands can write
		// them, and the gate judges the commits as they are, and reads build files from the merge base's own tree.
		// The three-dot diff compares with where the branch left main, so a main that moved on adds nothing to it.
		CommandResult diff = await GitAsync(
			worktree,
			[.. AsStored, "diff", "-z", "--name-status", "--no-renames", $"{main}...HEAD"],
			cancellationToken).ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return Failed(diff);
		}

		// No context lines, so every line after a hunk's header is one it removes or adds.
		CommandResult lines = await GitAsync(
			worktree,
			[
				.. AsStored, "diff", "-U0", "--no-color", "--no-ext-diff", "--no-renames", $"{main}...HEAD", "--", "*.cs",
				"*.razor",
			],
			cancellationToken).ConfigureAwait(false);
		if (lines.ExitCode != 0)
		{
			return Failed(lines);
		}

		CommandResult mergeBase = await GitAsync(
			worktree, [.. AsStored, "merge-base", main, "HEAD"], cancellationToken).ConfigureAwait(false);
		if (mergeBase.ExitCode != 0)
		{
			return Failed(mergeBase);
		}

		CommandResult commits = await GitAsync(
			worktree, [.. AsStored, "rev-list", "--reverse", "--no-merges", $"{main}..HEAD"], cancellationToken)
			.ConfigureAwait(false);
		if (commits.ExitCode != 0)
		{
			return Failed(commits);
		}

		List<BranchCommit> branchCommits = [];
		foreach (string commit in commits.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			CommandResult files = await GitAsync(
				worktree, [.. AsStored, "diff-tree", "--no-commit-id", "--name-only", "-r", "-z", commit], cancellationToken)
				.ConfigureAwait(false);
			if (files.ExitCode != 0)
			{
				return Failed(files);
			}

			branchCommits.Add(new BranchCommit(commit, files.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)));
		}

		return Outcome<BranchChanges>.Ok(new BranchChanges(
			head.Output.Trim(),
			mergeBase.Output.Trim(),
			status.Output.Length == 0,
			GitDiff.ParseNameStatus(diff.Output),
			branchCommits,
			GitDiff.ParseAddedLines(lines.Output)));
	}

	// A grafts file gives commits other parents too, and git has no option that leaves it unread. So git is asked
	// which file it would read, as a full path, since a relative one is relative to the worktree and not to this
	// process's folder (in a linked worktree it's the common folder's), and one that holds anything fails the read.
	// Answers null when there's nothing to refuse.
	private async Task<Outcome<BranchChanges>?> RefuseGraftsAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult path = await GitAsync(
			worktree, ["rev-parse", "--path-format=absolute", "--git-path", "info/grafts"], cancellationToken)
			.ConfigureAwait(false);
		if (path.ExitCode != 0)
		{
			return Failed(path);
		}

		// No path isn't "no grafts file": the file can't be looked at, so nothing is known about it.
		string file = path.Output.Trim();
		if (file.Length == 0)
		{
			return Outcome<BranchChanges>.Fail("Git.Failed", "git rev-parse printed no path for the grafts file.");
		}

		return new FileInfo(file) is { Exists: true, Length: > 0 }
			? Outcome<BranchChanges>.Fail(
				"Git.Failed", $"{file} gives commits other parents than their own, so the diff can't be trusted.")
			: null;
	}

	private static Outcome<BranchChanges> Failed(CommandResult result)
	{
		return Outcome<BranchChanges>.Fail("Git.Failed", result.Error.Trim());
	}

	private Task<CommandResult> GitAsync(string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. args], cancellationToken);
	}
}
