// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IWorktreeBranch.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   Reads the branch a job's worktree is on, behind an interface so tests never run git.
/// </summary>
public interface IWorktreeBranch
{
	/// <summary>
	///   Reads the branch <paramref name="worktree" /> has checked out.
	/// </summary>
	/// <param name="worktree">The worktree's folder.</param>
	/// <param name="cancellationToken">Stops git.</param>
	/// <returns>The branch's short name, or <c>Job.NoBranch</c> when it's on none or git can't say.</returns>
	Task<Outcome<string>> ReadAsync(string worktree, CancellationToken cancellationToken);
}
