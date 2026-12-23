// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitWorktreeBranch.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Jobs;

/// <summary>
///   Reads a worktree's branch with <c>git symbolic-ref</c>, which names none on a detached head.
/// </summary>
/// <param name="git">Runs <c>git</c>.</param>
public sealed class GitWorktreeBranch(ICommandRunner git) : IWorktreeBranch
{
	/// <inheritdoc />
	public async Task<Outcome<string>> ReadAsync(string worktree, CancellationToken cancellationToken)
	{
		// The worktree's git config is a job's commands' to write, so the read goes through WorktreeGit.
		CommandResult read = await WorktreeGit
			.ReadAsync(git, worktree, ["symbolic-ref", "--short", "-q", "HEAD"], cancellationToken).ConfigureAwait(false);
		string branch = read.Output.Trim();
		if (read.ExitCode == 0 && branch.Length > 0)
		{
			return Outcome<string>.Ok(branch);
		}

		string error = read.Error.Trim();
		return Outcome<string>.Fail("Job.NoBranch", error.Length > 0 ? error : $"{worktree} is on no branch.");
	}
}
