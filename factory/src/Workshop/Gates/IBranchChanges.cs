// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IBranchChanges.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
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
	/// <param name="main">
	///   The <c>main</c> to compare the branch with: <c>origin/main</c>, or the commit the Gate checked GitHub's
	///   <c>main</c> is, so a ref moved after that check changes nothing.
	/// </param>
	/// <param name="cancellationToken">Stops the read.</param>
	/// <returns>The branch's changes, or <c>Git.Failed</c> with git's error when a git command fails.</returns>
	Task<Outcome<BranchChanges>> ReadAsync(string worktree, string main, CancellationToken cancellationToken);
}
