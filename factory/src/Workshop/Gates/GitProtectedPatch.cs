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
///   Reads a branch's protected changes through <c>git diff</c> and <c>git patch-id</c>, twice: with git's usual 3
///   lines of context, and with 10. A patch-id ignores line numbers but hashes the context lines, so the wide one ties
///   each hunk to the 10 lines on each side of it, and the same lines added at another place change it. The files'
///   modes and paths at the head are joined to the two, and not their contents, so a merge of <c>main</c> that changes
///   only lines further from the job's hunks keeps the id. The diff is against the <c>main</c> commit it's given, never
///   a name the worktree resolves, and the commits and their parents are read as git stores them: no replace ref,
///   commit-graph or shallow file is asked, and a <c>.git</c> that holds grafts is refused.
/// </summary>
/// <param name="git">Runs <c>git</c>, handing <c>patch-id</c> the diff on its input.</param>
public sealed class GitProtectedPatch(IInputCommandRunner git) : IProtectedPatch
{
	// The lines of context on each side of a hunk: git's default, and the wide one that ties a hunk to its place.
	private const int NarrowContext = 3;
	private const int WideContext = 10;

	// Sandboxed commands can write the worktree's .git, so every command that reads git's objects starts with these:
	// the main commit it's given, the merge base and the head's tree are read as the objects they are. No replace ref
	// stands another object in for one, the parents come from the commits and not from a commit-graph file, and no
	// shallow file (an empty name is no file) cuts them off.
	private static readonly string[] AsStored =
		["--no-replace-objects", "-c", "core.commitGraph=false", "--shallow-file", string.Empty];

	/// <inheritdoc />
	public async Task<Outcome<string>> ReadAsync(
		string worktree, string main, string head, IReadOnlyList<string> files, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(files);
		// With no file after --, git would diff the whole branch.
		if (files.Count == 0)
		{
			return Outcome<string>.Ok(string.Empty);
		}

		Outcome<string> grafts = await RefuseGraftsAsync(worktree, cancellationToken).ConfigureAwait(false);
		if (grafts.ErrorCode is not null)
		{
			return grafts;
		}

		Outcome<string> narrow =
			await PatchIdAsync(worktree, main, head, files, NarrowContext, cancellationToken).ConfigureAwait(false);
		if (narrow.Value is not { Length: > 0 })
		{
			return narrow;
		}

		Outcome<string> wide =
			await PatchIdAsync(worktree, main, head, files, WideContext, cancellationToken).ConfigureAwait(false);
		if (wide.Value is null)
		{
			return wide;
		}

		// Each file's mode and path at the head, without its object id: the mode says whether a script runs, and the
		// file's other lines aren't the job's, so a merge of main that changes them keeps this.
		CommandResult tree = await git.RunAsync(
			[.. AsStored, "--literal-pathspecs", "-C", worktree, "ls-tree", "-r", "--full-tree", head, "--", .. files],
			cancellationToken).ConfigureAwait(false);
		if (tree.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", tree.Error.Trim());
		}

		// ls-tree prints "<mode> <type> <object>\t<path>" for each entry.
		IEnumerable<string> entries = tree.Output
			.Split('\n', StringSplitOptions.RemoveEmptyEntries)
			.Select(entry => entry.Split('\t', 2))
			.Select(entry => $"{entry[0].Split(' ')[0]} {entry[^1]}");
		string modes = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', entries))));
		return Outcome<string>.Ok($"{narrow.Value}-{wide.Value}-{modes}");
	}

	// A grafts file gives commits other parents, as a replace ref does, but git has no option that leaves it unread
	// (only GIT_GRAFT_FILE, which this can't set). So the file git would read is asked for, and one that holds anything
	// fails the read.
	private async Task<Outcome<string>> RefuseGraftsAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult path = await git.RunAsync(
			["-C", worktree, "rev-parse", "--path-format=absolute", "--git-path", "info/grafts"],
			cancellationToken).ConfigureAwait(false);
		if (path.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", path.Error.Trim());
		}

		string file = path.Output.Trim();
		if (file.Length == 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", "git rev-parse printed no path for the grafts file.");
		}

		return new FileInfo(file) is { Exists: true, Length: > 0 }
			? Outcome<string>.Fail(
				"Gate.GitFailed", $"{file} gives commits other parents than their own, so the diff can't be trusted.")
			: Outcome<string>.Ok(string.Empty);
	}

	// The patch-id of the files' diff with that many lines of context, empty when they have no changes.
	private async Task<Outcome<string>> PatchIdAsync(
		string worktree, string main, string head, IReadOnlyList<string> files, int context,
		CancellationToken cancellationToken)
	{
		// No external diff or text conversion, and every file read as text, so the id is git's own diff of the lines,
		// whatever the worktree configures or its attributes call binary, and literal pathspecs, so an entry is a file's
		// name and never a pattern such as :(exclude).
		CommandResult diff = await git.RunAsync(
			[.. AsStored, "--literal-pathspecs", "-C", worktree, "diff", $"-U{context}", "--no-color", "--no-ext-diff",
				"--no-textconv", "--text", "--full-index", $"{main}...{head}", "--", .. files],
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
		return words.Length == 0
			? Outcome<string>.Fail("Gate.GitFailed", "git patch-id printed no id for the protected files' diff.")
			: Outcome<string>.Ok(words[0]);
	}
}
