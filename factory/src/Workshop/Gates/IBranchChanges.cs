// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IBranchChanges.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   Reads what a worktree's branch changed, the one place the Gate and shoot ask git about it.
/// </summary>
public interface IBranchChanges
{
	/// <summary>
	///   Reads <paramref name="worktree" />'s branch once.
	/// </summary>
	/// <param name="worktree">The worktree to read.</param>
	/// <param name="cancellationToken">Stops the read.</param>
	/// <returns>The branch's changes, or <c>Git.Failed</c> with git's error when a git command fails.</returns>
	Task<Outcome<BranchChanges>> ReadAsync(string worktree, CancellationToken cancellationToken);
}
