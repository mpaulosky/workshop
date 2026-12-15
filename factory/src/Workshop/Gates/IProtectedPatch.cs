// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IProtectedPatch.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   Reads a branch's changes to its protected files as one id, which a person's go-ahead records and the Gate and
///   <c>job.cs go-ahead</c> compare: equal ids mean the protected changes are the ones the person saw.
/// </summary>
public interface IProtectedPatch
{
	/// <summary>
	///   Reads the <c>git patch-id --verbatim</c> of <c>git diff origin/main...&lt;head&gt; -- &lt;files&gt;</c> in a
	///   worktree, joined with a hash of the files' blobs at the head, since a patch-id ignores where a change lands. The
	///   three-dot diff starts where the branch leaves <c>main</c>, so a clean merge of <c>main</c> that leaves those
	///   files alone keeps the id, while one that changes them doesn't, since the person didn't see that change.
	/// </summary>
	/// <param name="worktree">The job's worktree.</param>
	/// <param name="head">The commit to read, such as the go-ahead's head or <c>HEAD</c>.</param>
	/// <param name="files">The protected files, as exact paths.</param>
	/// <param name="cancellationToken">Stops the read.</param>
	/// <returns>
	///   The id, empty when the files have no changes (or none are named), or <c>Gate.GitFailed</c> with git's error.
	/// </returns>
	Task<Outcome<string>> ReadAsync(
		string worktree, string head, IReadOnlyList<string> files, CancellationToken cancellationToken);
}
