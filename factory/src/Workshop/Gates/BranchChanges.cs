// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BranchChanges.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   What a worktree's branch changed since it left <c>origin/main</c>, read once so the rules judging it take plain data.
/// </summary>
/// <param name="Head">The branch's head commit.</param>
/// <param name="MergeBase">Where the branch leaves <c>origin/main</c>.</param>
/// <param name="Clean">Whether the worktree has no uncommitted or untracked files.</param>
/// <param name="Changed">Each file the branch changed since <see cref="MergeBase" />, with its status, renames as a delete and an add.</param>
/// <param name="Commits">The branch's own commits, merges left out, oldest first.</param>
/// <param name="Added">The lines the branch adds to its C# and Razor files, file by file in git's order.</param>
public sealed record BranchChanges(
	string Head,
	string MergeBase,
	bool Clean,
	IReadOnlyList<ChangedFile> Changed,
	IReadOnlyList<BranchCommit> Commits,
	IReadOnlyList<AddedLine> Added);
