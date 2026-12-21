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
	///   Reads three parts, joined in one id: the <c>git patch-id --verbatim</c> of
	///   <c>git diff &lt;main&gt;...&lt;head&gt; -- &lt;files&gt;</c> in a worktree with 3 lines of context (<c>-U3</c>),
	///   the one of the same diff with 10 (<c>-U10</c>), and a hash of each file's mode and path at the head, without
	///   its object id. A patch-id ignores line numbers but hashes the context lines, so the wide one ties each hunk to
	///   the 10 lines on each side of it. The three-dot diff starts where the branch leaves <c>main</c>, so a merge of
	///   <c>main</c> keeps the id unless it changes the job's hunks or a line within 10 lines of them, since the person
	///   read the job's changes there.
	/// </summary>
	/// <param name="worktree">The job's worktree.</param>
	/// <param name="main">
	///   The <c>main</c> commit to diff against, which the caller has verified with GitHub: never the name
	///   <c>origin/main</c>, which a branch's own tests can move.
	/// </param>
	/// <param name="head">The commit to read, such as the go-ahead's head or <c>HEAD</c>.</param>
	/// <param name="files">The protected files, as exact paths.</param>
	/// <param name="cancellationToken">Stops the read.</param>
	/// <returns>
	///   The id, empty when the files have no changes (or none are named), or <c>Gate.GitFailed</c> with git's error.
	/// </returns>
	Task<Outcome<string>> ReadAsync(
		string worktree, string main, string head, IReadOnlyList<string> files, CancellationToken cancellationToken);
}
