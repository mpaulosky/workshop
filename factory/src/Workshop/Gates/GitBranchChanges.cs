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
	/// <inheritdoc />
	public async Task<Outcome<BranchChanges>> ReadAsync(string worktree, CancellationToken cancellationToken)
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

		// The three-dot diff compares with where the branch left main, so a main that moved on adds nothing to it.
		CommandResult diff = await GitAsync(
			worktree, ["diff", "-z", "--name-status", "--no-renames", "origin/main...HEAD"], cancellationToken)
			.ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return Failed(diff);
		}

		// No context lines, so every line after a hunk's header is one it removes or adds.
		CommandResult lines = await GitAsync(
			worktree,
			["diff", "-U0", "--no-color", "--no-ext-diff", "--no-renames", "origin/main...HEAD", "--", "*.cs", "*.razor"],
			cancellationToken).ConfigureAwait(false);
		if (lines.ExitCode != 0)
		{
			return Failed(lines);
		}

		// Replace refs ignored, as the gate reads build files from this commit's own tree.
		CommandResult mergeBase = await GitAsync(
			worktree, ["--no-replace-objects", "merge-base", "origin/main", "HEAD"], cancellationToken).ConfigureAwait(false);
		if (mergeBase.ExitCode != 0)
		{
			return Failed(mergeBase);
		}

		CommandResult commits = await GitAsync(
			worktree, ["rev-list", "--reverse", "--no-merges", "origin/main..HEAD"], cancellationToken).ConfigureAwait(false);
		if (commits.ExitCode != 0)
		{
			return Failed(commits);
		}

		List<BranchCommit> branchCommits = [];
		foreach (string commit in commits.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			CommandResult files = await GitAsync(
				worktree, ["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", commit], cancellationToken)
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

	private static Outcome<BranchChanges> Failed(CommandResult result)
	{
		return Outcome<BranchChanges>.Fail("Git.Failed", result.Error.Trim());
	}

	private Task<CommandResult> GitAsync(string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. args], cancellationToken);
	}
}
