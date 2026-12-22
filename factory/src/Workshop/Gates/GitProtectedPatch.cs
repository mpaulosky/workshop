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
///   a name the worktree resolves. Sandboxed commands can write the worktree's <c>.git</c>, and git rehashes only the
///   commits a command names, so nothing is read there: each read fetches <c>main</c> and the head into a new bare
///   repository in a temporary folder of its own, with <c>transfer.fsckObjects=true</c> and
///   <c>fetch.fsckObjects=true</c>, so every object is checked against its id on the way in, reads the diffs and the
///   modes from that, and removes it as well as it can. A fetch that fails fails the read. The commits and their
///   parents are read as git stores them: no replace ref, commit-graph or shallow file is asked, and a <c>.git</c>
///   that holds grafts, before the reads or after them, is refused. Sandboxed commands can write the temporary folder
///   too, so the read looks at its bare repository twice and fails when it isn't as <c>git init</c> made it. Before the
///   fetch it refuses an alternates file, a grafts file, a config <c>init</c> wouldn't write and any object, which
///   the fetch would otherwise never ask for or check. After the last of git's reads it refuses an alternates file, a
///   grafts file and a config whose bytes changed since the first look. The looks still miss an object planted between
///   the first one and the fetch, a file planted and removed between the two, and any file they don't name, such as a
///   hook or a ref.
/// </summary>
/// <param name="git">Runs <c>git</c>, handing <c>patch-id</c> the diff on its input.</param>
/// <param name="scratchFolder">
///   Where each read makes its temporary folder; the system's temporary folder (<c>TMPDIR</c>) when left out.
/// </param>
public sealed class GitProtectedPatch(IInputCommandRunner git, string? scratchFolder = null) : IProtectedPatch
{
	// The lines of context on each side of a hunk: git's default, and the wide one that ties a hunk to its place.
	private const int NarrowContext = 3;
	private const int WideContext = 10;

	// Sandboxed commands can write the worktree's .git, so every command that reads git's objects starts with these,
	// the fetch from the worktree included: the main commit it's given, the merge base and the head's tree are read as
	// the objects they are. No replace ref stands another object in for one, the parents come from the commits and not
	// from a commit-graph file, and no shallow file (an empty name is no file) cuts them off.
	private static readonly string[] AsStored =
		["--no-replace-objects", "-c", "core.commitGraph=false", "--shallow-file", string.Empty];

	// The names git init writes under each section of a new repository's config, on any system and with any object or
	// ref format. None names a path or a command.
	private static readonly string[] CoreNames =
	[
		"repositoryformatversion", "filemode", "bare", "symlinks", "ignorecase", "precomposeunicode", "logallrefupdates",
	];

	private static readonly string[] ExtensionNames = ["objectformat", "refstorage"];

	// The checked repository's names for the main commit and the head the read was given.
	private const string CheckedMain = "refs/checked/main";
	private const string CheckedHead = "refs/checked/head";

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

		string folder = CreateCheckedFolder();
		try
		{
			Outcome<string> id =
				await ReadCheckedAsync(folder, worktree, main, head, files, cancellationToken).ConfigureAwait(false);
			if (id.ErrorCode is not null)
			{
				return id;
			}

			// Looked for again after the last of git's reads, as one written while they ran could have shaped them.
			Outcome<string> written = await RefuseGraftsAsync(worktree, cancellationToken).ConfigureAwait(false);
			return written.ErrorCode is null ? id : written;
		}
		finally
		{
			// Removed when the read fails or is stopped too; a killed process leaves its temporary folder.
			RemoveCheckedFolder(folder);
		}
	}

	// A new folder only this user can open, in the system's temporary folder (TMPDIR) or the one the tests give, as
	// the baseline's is. It isn't agent-proof: a sandboxed command can write TMPDIR too. So the repository made in it is
	// looked at twice (WrittenBeforeTheFetch, WrittenAfterTheReads), which refuses an alternates file, a grafts file
	// and a changed config at both looks, and any object at the first. That narrows what such a command can do without
	// closing it: an object planted between the first look and the fetch, a file planted and removed between the
	// looks, and a file the looks don't name (a hook, a ref, a commondir) aren't caught.
	private string CreateCheckedFolder()
	{
		string folder = Path.Combine(
			scratchFolder ?? Path.GetTempPath(), "workshop-protected-patch-" + Guid.NewGuid().ToString("N"));
		if (OperatingSystem.IsWindows())
		{
			Directory.CreateDirectory(folder);
		}
		else
		{
			Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}

		return folder;
	}

	// As well as it can: a file another process holds or a folder made read-only stays behind, as a killed process's
	// folder does, and never replaces what the read answered or the exception that stopped it.
	private static void RemoveCheckedFolder(string folder)
	{
		try
		{
			DirectoryInfo checkedFolder = new(folder);
			if (!checkedFolder.Exists)
			{
				return;
			}

			// git stores its objects read-only, which stops a delete on Windows.
			foreach (FileInfo file in checkedFolder.EnumerateFiles("*", SearchOption.AllDirectories))
			{
				file.Attributes = FileAttributes.Normal;
			}

			checkedFolder.Delete(recursive: true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	// The id, read from a bare repository made in the folder, which is looked at before the fetch and again after the
	// last of git's reads, whichever of them that is: the read stops after its first diff when the files have no
	// changes.
	private async Task<Outcome<string>> ReadCheckedAsync(
		string folder, string worktree, string main, string head, IReadOnlyList<string> files,
		CancellationToken cancellationToken)
	{
		CommandResult made =
			await git.RunAsync(["init", "--bare", "--quiet", folder], cancellationToken).ConfigureAwait(false);
		if (made.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", made.Error.Trim());
		}

		string? written = WrittenBeforeTheFetch(folder, out byte[] config);
		if (written is not null)
		{
			return NotAsInitMadeIt(written);
		}

		Outcome<string> id =
			await ReadFetchedAsync(folder, worktree, main, head, files, cancellationToken).ConfigureAwait(false);
		if (id.ErrorCode is not null)
		{
			return id;
		}

		written = WrittenAfterTheReads(folder, config);
		return written is null ? id : NotAsInitMadeIt(written);
	}

	private static Outcome<string> NotAsInitMadeIt(string path)
	{
		return Outcome<string>.Fail(
			"Gate.GitFailed", $"{path} isn't as git init made it, so the diff can't be trusted.");
	}

	// The first look, after init and before the fetch: the path of what something else wrote to the checked
	// repository, or none, with the config's bytes for the second look. An alternates file sends git to objects no
	// fetch checked, a grafts file gives commits other parents, a config can name other files for git to read, and an
	// object already there is one the fetch never asks the worktree for. In that order, so a planted alternates file
	// is named as itself and not as an object.
	private static string? WrittenBeforeTheFetch(string folder, out byte[] config)
	{
		config = [];
		string? planted = AlternatesOrGrafts(folder);
		if (planted is not null)
		{
			return planted;
		}

		string file = Path.Combine(folder, "config");
		if (ReadConfig(file) is not { } bytes || !IsInitsConfig(bytes))
		{
			return file;
		}

		config = bytes;
		string objects = Path.Combine(folder, "objects");
		return HoldsAnObject(objects) ? objects : null;
	}

	// The second look, after the last of git's reads: the same two files, and a config that's no longer the bytes the
	// first look read. Not the objects, since the fetch put those there.
	private static string? WrittenAfterTheReads(string folder, byte[] config)
	{
		string file = Path.Combine(folder, "config");
		return AlternatesOrGrafts(folder)
			?? (ReadConfig(file) is { } bytes && bytes.AsSpan().SequenceEqual(config) ? null : file);
	}

	// Anything at either path counts, an empty file, a folder or a link that leads nowhere included: init makes none
	// of them, and whoever made one can fill it later.
	private static string? AlternatesOrGrafts(string folder)
	{
		string[] paths = [Path.Combine(folder, "objects", "info", "alternates"), Path.Combine(folder, "info", "grafts")];
		return paths.FirstOrDefault(IsThere);
	}

	private static bool IsThere(string path)
	{
		return File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
	}

	// The config's bytes, or none when there's no file to read.
	private static byte[]? ReadConfig(string file)
	{
		try
		{
			return File.ReadAllBytes(file);
		}
		catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// Whether a config is one init writes. A config could be planted before any copy of it is taken, so the first look
	// has nothing to compare it with: it takes only blank lines, the two section lines and "name = value" lines with
	// one of those names and a value of letters and digits. Each byte is read as one character, so nothing git would
	// read differently (a comment, a quote, a continued line, an include, a subsection) gets by as text.
	private static bool IsInitsConfig(byte[] config)
	{
		string[]? names = null;
		foreach (string line in Encoding.Latin1.GetString(config).Split('\n'))
		{
			string text = line.Trim(' ', '\t', '\r');
			if (text.Length == 0)
			{
				continue;
			}

			if (text is "[core]" or "[extensions]")
			{
				names = text == "[core]" ? CoreNames : ExtensionNames;
				continue;
			}

			string[] setting = text.Split('=');
			if (names is null
				|| setting.Length != 2
				|| !names.Contains(setting[0].TrimEnd(' ', '\t'), StringComparer.OrdinalIgnoreCase)
				|| setting[1].TrimStart(' ', '\t') is not { Length: > 0 } value
				|| !value.All(char.IsAsciiLetterOrDigit))
			{
				return false;
			}
		}

		return true;
	}

	// Whether the objects folder holds anything but the two empty folders init makes in it, so a loose object, a pack,
	// a commit-graph and a link all count, as does a link in the place of the folder or of one of the two.
	private static bool HoldsAnObject(string objects)
	{
		DirectoryInfo folder = new(objects);
		if (!folder.Exists || folder.LinkTarget is not null)
		{
			return IsThere(objects);
		}

		return folder.EnumerateFileSystemInfos().Any(entry =>
			entry is not DirectoryInfo { LinkTarget: null, Name: "info" or "pack" } made
			|| made.EnumerateFileSystemInfos().Any());
	}

	// The id, read from the checked repository: main and the head are fetched into it from the worktree's
	// repository, and the diffs and the ls-tree read only what arrived.
	private async Task<Outcome<string>> ReadFetchedAsync(
		string folder, string worktree, string main, string head, IReadOnlyList<string> files,
		CancellationToken cancellationToken)
	{
		// A fetch stores each object it receives under the id its bytes hash to, transfer.fsckObjects has it check
		// each one too, and it fails when a commit it was sent names an object that didn't arrive. So a loose object
		// rewritten under another's id, which a walk in the worktree would believe, never gets here: the fetch fails
		// instead. A worktree whose shallow file cuts the history gets its ref turned down, and the diff then fails.
		// The full path, since the fetch runs in the folder, and the whole history, since the merge base is in it.
		// git asks fetch.fsckObjects first and transfer.fsckObjects only when that's unset, so both are set here: the
		// command line wins over the person's and the system's config, where a fetch.fsckObjects=false would otherwise
		// turn the check off.
		CommandResult fetched = await git.RunAsync(
			[.. AsStored, "-C", folder, "-c", "transfer.fsckObjects=true", "-c", "fetch.fsckObjects=true", "fetch",
				"--no-tags", "--quiet", "--", Path.GetFullPath(worktree), $"{main}:{CheckedMain}",
				$"{head}:{CheckedHead}"],
			cancellationToken).ConfigureAwait(false);
		if (fetched.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", fetched.Error.Trim());
		}

		Outcome<string> narrow =
			await PatchIdAsync(folder, worktree, files, NarrowContext, cancellationToken).ConfigureAwait(false);
		if (narrow.Value is not { Length: > 0 })
		{
			return narrow;
		}

		Outcome<string> wide =
			await PatchIdAsync(folder, worktree, files, WideContext, cancellationToken).ConfigureAwait(false);
		if (wide.Value is null)
		{
			return wide;
		}

		// Each file's mode and path at the head, without its object id: the mode says whether a script runs, and the
		// file's other lines aren't the job's, so a merge of main that changes them keeps this.
		CommandResult tree = await git.RunAsync(
			[.. AsStored, "--literal-pathspecs", "-C", folder, "ls-tree", "-r", "--full-tree", CheckedHead, "--",
				.. files],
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

	// The patch-id of the files' diff in the checked repository with that many lines of context, empty when they have
	// no changes.
	private async Task<Outcome<string>> PatchIdAsync(
		string folder, string worktree, IReadOnlyList<string> files, int context, CancellationToken cancellationToken)
	{
		// No external diff or text conversion, and every file read as text, so the id is git's own diff of the lines,
		// whatever a repository configures or its attributes call binary, and literal pathspecs, so an entry is a file's
		// name and never a pattern such as :(exclude).
		CommandResult diff = await git.RunAsync(
			[.. AsStored, "--literal-pathspecs", "-C", folder, "diff", $"-U{context}", "--no-color", "--no-ext-diff",
				"--no-textconv", "--text", "--full-index", $"{CheckedMain}...{CheckedHead}", "--", .. files],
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
		// in a command after the go-ahead changes the id. It reads only its input, so it still runs in the worktree.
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
