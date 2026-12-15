// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitProtectedPatch.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Security.Cryptography;
using System.Text;

using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Reads a branch's protected changes through <c>git diff</c> and <c>git patch-id</c>, pinned to the files' blobs at
///   the head, since patch-id ignores line numbers and the same lines added at another place would keep it.
/// </summary>
/// <param name="git">Runs <c>git</c>, handing <c>patch-id</c> the diff on its input.</param>
public sealed class GitProtectedPatch(IInputCommandRunner git) : IProtectedPatch
{
	/// <inheritdoc />
	public async Task<Outcome<string>> ReadAsync(
		string worktree, string head, IReadOnlyList<string> files, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(files);
		// With no file after --, git would diff the whole branch.
		if (files.Count == 0)
		{
			return Outcome<string>.Ok(string.Empty);
		}

		// No external diff or text conversion, so the id is git's own diff of the bytes, whatever the worktree configures,
		// and literal pathspecs, so an entry is a file's name and never a pattern such as :(exclude).
		CommandResult diff = await git.RunAsync(
			["--literal-pathspecs", "-C", worktree, "diff", "--no-color", "--no-ext-diff", "--no-textconv", "--full-index",
				$"origin/main...{head}", "--", .. files],
			cancellationToken).ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", diff.Error.Trim());
		}

		if (diff.Output.Length == 0)
		{
			return Outcome<string>.Ok(string.Empty);
		}

		// --verbatim (stable too) keeps whitespace, which patch-id otherwise drops, so a change of indentation or a space
		// in a command after the go-ahead changes the id.
		CommandResult id = await git
			.RunAsync(["-C", worktree, "patch-id", "--verbatim"], diff.Output, cancellationToken)
			.ConfigureAwait(false);
		if (id.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", id.Error.Trim());
		}

		// patch-id prints "<id> <commit>"; a diff on its own gives a zero commit, so only the id is kept.
		string[] words = id.Output.Split(' ', '\n', StringSplitOptions.RemoveEmptyEntries);
		if (words.Length == 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", "git patch-id printed no id for the protected files' diff.");
		}

		// Each file's mode and blob at the head: a clean merge of main that leaves them alone keeps these too.
		CommandResult blobs = await git.RunAsync(
			["--literal-pathspecs", "-C", worktree, "ls-tree", "-r", "--full-tree", head, "--", .. files],
			cancellationToken).ConfigureAwait(false);
		if (blobs.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", blobs.Error.Trim());
		}

		string pinned = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(blobs.Output)));
		return Outcome<string>.Ok($"{words[0]}-{pinned}");
	}
}
