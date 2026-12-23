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
///   modes from that, and removes it as well as it can. A fetch that fails fails the read. Before the fetch,
///   <c>main</c> and the head are each resolved once, in the worktree, to a full commit id: the fetch asks for those
///   ids, and the diffs and the <c>ls-tree</c> name the commits by them, never by a ref or <c>FETCH_HEAD</c>. A name
///   that resolves to no commit fails the read. The commits and their
///   parents are read as git stores them: no replace ref, commit-graph or shallow file is asked, and the two commands
///   that resolve the names, the fetch, the diffs, the <c>ls-tree</c> and the check of the objects run with
///   <c>GIT_GRAFT_FILE=/dev/null</c>, so git reads its grafts from a file that holds none. A <c>.git</c> that holds
///   grafts, before the reads or after
///   them, is refused all the same, as a second safeguard. Sandboxed commands can write the temporary folder
///   too, so the read looks at its bare repository twice and fails when it holds anything git itself didn't make
///   there. Before the fetch it refuses anything at the alternates or grafts path, a config <c>init</c> wouldn't
///   write, any object, which the fetch would otherwise never ask for or check, and any other entry <c>init</c>
///   doesn't make. After the diffs and the <c>ls-tree</c> it refuses anything at those two paths, a config whose bytes
///   changed since the first look, and any other entry neither <c>init</c> nor the fetch makes. Both go by a list of
///   what's
///   allowed, never of what's bad, and a link or a folder they can't read never passes. The config is opened only
///   when it's a plain file of a config's length, so a FIFO or a link planted there is refused unread. Every command
///   on that repository names it with <c>--git-dir</c> and runs no hooks from it. Neither look reads an object's
///   contents, and a fetch checks only the objects it receives, so once the second look has passed <c>git fsck</c>
///   checks every object in that repository, loose or packed, against its id, and the read fails when it finds one
///   that isn't what its id names: an object replaced after the fetch, or one planted between the first look and the
///   fetch among all the others of both commits, which the fetch then never asks the worktree for. An object swapped
///   and put back before that check is still missed, as are a listed entry other than the config whose contents were
///   changed and anything else planted and removed between the looks. A ref rewritten after the fetch is such an
///   entry: the looks still don't see it, but it no longer changes what is read, since every read after the fetch
///   names the commits by the ids pinned before it. A grafts file planted and removed between the looks is still not
///   seen either, but it gives no commit other parents in the seven reads of git's objects.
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
	// the two that resolve main and the head in the worktree and the fetch from it included: the main commit it's
	// given, the merge base and the head's tree are read as the objects they are. No replace ref stands another object
	// in for one, the parents come from the commits and not from a commit-graph file, and no shallow file (an empty
	// name is no file) cuts them off. A grafts file has no such option: NoGrafts names the one git reads instead, and
	// git prints a hint on opening any grafts file, that one included, which would come before its error, so the hint
	// is turned off (advice.graftFileDeprecated).
	private static readonly string[] AsStored =
	[
		"--no-replace-objects", "-c", "core.commitGraph=false", "-c", "advice.graftFileDeprecated=false",
		"--shallow-file", string.Empty,
	];

	// What each of those commands runs with, the two that resolve the names, the fetch, the two diffs, the ls-tree and
	// the check of the objects: git reads its grafts from the file GIT_GRAFT_FILE names, which holds none, so it never
	// opens the worktree's or the checked repository's info/grafts on those reads, whatever is written there and
	// whenever. git doesn't hand
	// the variable to the upload-pack the fetch starts in the worktree, which still reads the worktree's own
	// info/grafts: that one only chooses the objects it sends, and the parents are read from the commits that arrive.
	private static readonly Dictionary<string, string> NoGrafts =
		new(StringComparer.Ordinal) { ["GIT_GRAFT_FILE"] = "/dev/null" };

	// The names git init writes under each section of a new repository's config, on any system and with any object or
	// ref format. None names a path or a command.
	private static readonly string[] CoreNames =
	[
		"repositoryformatversion", "filemode", "bare", "symlinks", "ignorecase", "precomposeunicode", "logallrefupdates",
	];

	private static readonly string[] ExtensionNames = ["objectformat", "refstorage"];

	// Only where the fetch puts the main commit and the head the read was given, so they're kept in the checked
	// repository: no read names a commit by them, since what a ref holds can be rewritten after the fetch.
	private const string CheckedMain = "refs/checked/main";
	private const string CheckedHead = "refs/checked/head";

	// The lengths of a loose object's file name: a SHA-1 or a SHA-256 id without the two digits that name its folder.
	private const int Sha1Name = 38;
	private const int Sha256Name = 62;

	// The lengths of a full id: a SHA-1 one and a SHA-256 one.
	private const int Sha1Id = 40;
	private const int Sha256Id = 64;

	// More bytes than any config init writes, which is a few lines. A longer one is refused unread.
	private const int LongestConfig = 4096;

	// The extensions of the files a fetch that keeps its pack leaves in objects/pack.
	private static readonly string[] PackExtensions = [".pack", ".idx", ".rev"];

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

		// Pinned once, before the fetch: a name such as HEAD can move while the read runs, and a ref of the checked
		// repository can be rewritten after the fetch, so from here on the commits are named only by these ids.
		Outcome<string> mainId = await ResolveAsync(worktree, main, cancellationToken).ConfigureAwait(false);
		if (mainId.Value is not { } mainCommit)
		{
			return mainId;
		}

		Outcome<string> headId = await ResolveAsync(worktree, head, cancellationToken).ConfigureAwait(false);
		if (headId.Value is not { } headCommit)
		{
			return headId;
		}

		string folder = CreateCheckedFolder();
		try
		{
			Outcome<string> id = await ReadCheckedAsync(folder, worktree, mainCommit, headCommit, files, cancellationToken)
				.ConfigureAwait(false);
			if (id.ErrorCode is not null)
			{
				return id;
			}

			// Looked for again after the last of git's reads, the check of the objects: one written while they ran changed
			// no parents in them, as they read their grafts from NoGrafts, but nothing that writes one there is trusted
			// with the rest.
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
	// the baseline's is, and as a full path, since the commands name it with --git-dir. It isn't agent-proof: a
	// sandboxed command can write TMPDIR too. So the repository made in it is looked at twice (WrittenBeforeTheFetch,
	// WrittenAfterTheReads): both refuse anything at the alternates or grafts path, a config that isn't init's or has
	// changed, and every entry that isn't on the look's list of what git makes, and the first any object. After the
	// second, every object is checked against its id (CheckObjectsAsync), so an object replaced after the fetch, or
	// planted between the first look and the fetch, with contents its id doesn't name is refused. That narrows what
	// such a command can do without closing it: an object swapped and put back before that check, a listed entry other
	// than the config whose contents were changed, and anything else planted and removed between the looks aren't
	// caught. A ref rewritten after the fetch is such an entry: the looks still don't see it, but it no longer changes
	// what is read, since every read after the fetch names the commits by the ids pinned before it. A grafts file
	// planted and removed between the looks is still not seen either, but it no longer changes what git reads: the
	// fetch, the diffs, the ls-tree and the check read their grafts from NoGrafts.
	private string CreateCheckedFolder()
	{
		string folder = Path.GetFullPath(Path.Combine(
			scratchFolder ?? Path.GetTempPath(), "workshop-protected-patch-" + Guid.NewGuid().ToString("N")));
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
			// A link put in the folder's own place is removed as a link, and nothing behind it is looked at: the
			// enumeration below skips the links under the folder it's given, not that folder itself.
			if (checkedFolder.LinkTarget is not null)
			{
				checkedFolder.Delete();
				return;
			}

			if (!checkedFolder.Exists)
			{
				return;
			}

			// git stores its objects read-only, which stops a delete on Windows. A link is left as it is, and a folder
			// that is one isn't entered: whatever it leads to isn't the read's to change, and the delete removes the
			// link itself.
			EnumerationOptions own = new()
			{
				RecurseSubdirectories = true,
				AttributesToSkip = FileAttributes.ReparsePoint,
				IgnoreInaccessible = false,
			};
			foreach (FileInfo file in checkedFolder.EnumerateFiles("*", own))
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
	// last of the diffs and the ls-tree, whichever of them that is: the read stops after its first diff when the files
	// have no changes. Then every object there is checked against its id, in that case too, so the empty id is never
	// answered from a repository whose objects aren't what their ids name.
	private async Task<Outcome<string>> ReadCheckedAsync(
		string folder, string worktree, string main, string head, IReadOnlyList<string> files,
		CancellationToken cancellationToken)
	{
		// An empty template, the files ref format and a repository shared with nobody, whatever the person's own
		// config says, so init makes only what the first look lists and writes only the config names it takes: for a
		// shared one it would add core.sharedrepository and a receive section.
		CommandResult made = await git.RunAsync(
			[.. OnChecked(folder), "-c", "init.defaultRefFormat=files", "-c", "core.sharedRepository=false", "init",
				"--bare", "--quiet", "--template=", folder],
			cancellationToken).ConfigureAwait(false);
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
		if (written is not null)
		{
			return NotAsInitMadeIt(written);
		}

		Outcome<string> objects = await CheckObjectsAsync(folder, cancellationToken).ConfigureAwait(false);
		return objects.ErrorCode is null ? id : objects;
	}

	// Has git check every object of the checked repository against its id, loose or in a pack (--full), which neither
	// look does and the fetch does only for the objects it receives: one replaced after the fetch, or waiting there
	// before it among all the others of both commits, so that the fetch asked the worktree for nothing, is what the
	// diffs read. It runs after the second look, so nothing that look refuses, a FIFO under objects say, is opened
	// here, and as the last of git's reads, so an object replaced during any of them is still found; one swapped and
	// put back before it isn't. fsck writes nothing to the repository and runs only git's own verify commands, and it
	// tells what it found by its exit code, not always on stderr: any code but 0 fails the read, and what it prints
	// with 0 (a HEAD that names no branch yet) doesn't. It also refuses what a fetch let in under the person's
	// fetch.fsck.<id>=ignore, since it reads fsck.<id> instead: the read then fails closed.
	private async Task<Outcome<string>> CheckObjectsAsync(string folder, CancellationToken cancellationToken)
	{
		CommandResult check = await git.RunAsync(
			[.. AsStored, .. OnChecked(folder), "-C", folder, "fsck", "--full", "--no-dangling", "--no-progress"],
			NoGrafts, cancellationToken).ConfigureAwait(false);
		if (check.ExitCode == 0)
		{
			return Outcome<string>.Ok(string.Empty);
		}

		// The message says only that fsck refused the repository, since the exit code doesn't tell why: an object that
		// isn't what its id names, a history the person's fetch.fsck.<id> let in, or a repository git couldn't read.
		// What git wrote, when it wrote anything, says which.
		string found = check.Error.Trim();
		return Outcome<string>.Fail(
			"Gate.GitFailed",
			$"git fsck refused {folder} with exit code {check.ExitCode}, so the diff can't be trusted."
				+ (found.Length == 0 ? string.Empty : " " + found));
	}

	// What every command on the checked repository carries. The repository is named outright, so git never looks for
	// one around the folder (a planted .git or commondir), its hooks folder is nothing, so a planted hook never runs,
	// and no reflog is written, which the looks don't list.
	private static string[] OnChecked(string folder)
	{
		return ["--git-dir=" + folder, "-c", "core.hooksPath=/dev/null", "-c", "core.logAllRefUpdates=false"];
	}

	private static Outcome<string> NotAsInitMadeIt(string path)
	{
		return Outcome<string>.Fail(
			"Gate.GitFailed", $"{path} isn't as git init made it, so the diff can't be trusted.");
	}

	// The first look, after init and before the fetch: the path of what something else wrote to the checked
	// repository, or none, with the config's bytes for the second look. An alternates file sends git to objects no
	// fetch checked, a grafts file gives commits other parents, a config can name other files for git to read, an
	// object already there is one the fetch never asks the worktree for, and any other entry init doesn't make (a
	// .git, a commondir, a hook, a ref) is one git might heed. In that order, so a planted alternates file is named as
	// itself and not as an object.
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
		// Whatever is wrong at or under the objects folder, the folder is named: at this look it should hold nothing.
		// One that's missing passes, as any listed entry but the config does: git fails by itself without it.
		DirectoryInfo objects = new(Path.Combine(folder, "objects"));
		return IsThere(objects.FullName) && NotGitsObjects(objects, fetched: false) is not null
			? objects.FullName
			: NotGits(folder, fetched: false);
	}

	// The second look, after the diffs and the ls-tree: the same two paths, a config that's no longer the bytes the
	// first look read, and any entry neither init nor the fetch makes. The objects the fetch put there pass by their
	// names alone: what they hold is CheckObjectsAsync's to judge, which runs once this look has passed.
	private static string? WrittenAfterTheReads(string folder, byte[] config)
	{
		string file = Path.Combine(folder, "config");
		return AlternatesOrGrafts(folder)
			?? (ReadConfig(file) is { } bytes && bytes.AsSpan().SequenceEqual(config) ? null : file)
			?? NotGits(folder, fetched: true);
	}

	// Anything at either path counts, an empty file, a folder or a link that leads nowhere included: init makes none
	// of them, and whoever made one can fill it later.
	private static string? AlternatesOrGrafts(string folder)
	{
		string[] paths = [Path.Combine(folder, "objects", "info", "alternates"), Path.Combine(folder, "info", "grafts")];
		return paths.FirstOrDefault(IsThere);
	}

	// Whether anything is at a path: a file, a link that leads nowhere, which File.Exists answers for too, or a
	// folder. Neither call throws, and a path in a folder that can't be read isn't known to be there: the walk of the
	// entries refuses that folder instead.
	private static bool IsThere(string path)
	{
		return File.Exists(path) || Directory.Exists(path);
	}

	// The path of the first entry of the checked repository that isn't on the look's list of what git makes there, or
	// none. init makes HEAD, the config, objects and refs, and the fetch adds FETCH_HEAD. A listed entry that's missing
	// passes: git fails by itself without what it needs.
	private static string? NotGits(string folder, bool fetched)
	{
		return FirstRefused(folder, entry => entry.Name switch
		{
			"HEAD" or "config" => Unless(IsFile(entry), entry),
			"FETCH_HEAD" when fetched => Unless(IsFile(entry), entry),
			"objects" => NotGitsObjects(entry, fetched),
			"refs" => InFolder(entry, refs => FirstRefused(refs, name => name.Name switch
			{
				"heads" or "tags" => InFolder(name, NotEmpty),
				"checked" when fetched => InFolder(name, mine => FirstRefused(
					mine, written => Unless(written.Name is "main" or "head" && IsFile(written), written))),
				_ => name.FullName,
			})),
			_ => entry.FullName,
		});
	}

	// The same under the objects folder. init makes info and pack there, both empty. A fetch adds loose objects,
	// each a file named with the rest of its id in a folder named with the id's first two digits, or, when it keeps
	// its pack, the pack's files in pack. So a commit-graph, a link in the place of one of the folders and any other
	// name are refused, as the folder itself is when it's a link.
	private static string? NotGitsObjects(FileSystemInfo objects, bool fetched)
	{
		return InFolder(objects, folder => FirstRefused(folder, entry => entry.Name switch
		{
			"info" => InFolder(entry, NotEmpty),
			"pack" when fetched => InFolder(entry, pack => FirstRefused(pack, file => Unless(IsPackFile(file), file))),
			"pack" => InFolder(entry, NotEmpty),
			_ when fetched && IsHex(entry.Name, 2) => InFolder(entry, loose => FirstRefused(
				loose, file => Unless(IsFile(file) && (IsHex(file.Name, Sha1Name) || IsHex(file.Name, Sha256Name)), file))),
			_ => entry.FullName,
		}));
	}

	// The path of the first of a folder's entries, by name, that the rule refuses, or none. A folder that can't be
	// read, or that vanishes while it is, could hold anything, so it's refused itself, never thrown for.
	internal static string? FirstRefused(string folder, Func<FileSystemInfo, string?> refused)
	{
		try
		{
			return new DirectoryInfo(folder).EnumerateFileSystemInfos()
				.OrderBy(entry => entry.Name, StringComparer.Ordinal)
				.Select(refused)
				.FirstOrDefault(path => path is not null);
		}
		catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
		{
			return folder;
		}
	}

	// The first entry of a folder that should hold none.
	private static string? NotEmpty(string folder)
	{
		return FirstRefused(folder, entry => entry.FullName);
	}

	// An entry that should be a real folder: itself when it isn't one, and otherwise what the rule refuses in it.
	private static string? InFolder(FileSystemInfo entry, Func<string, string?> refused)
	{
		return entry is DirectoryInfo { Exists: true, LinkTarget: null } ? refused(entry.FullName) : entry.FullName;
	}

	private static string? Unless(bool passes, FileSystemInfo entry)
	{
		return passes ? null : entry.FullName;
	}

	// A plain file, never a link to one, and never an empty one: git makes none of its files here empty, and a FIFO
	// or a socket, which nothing else here tells from a file, says its length is 0. A FIFO at HEAD would hold the
	// fetch, which opens it.
	private static bool IsFile(FileSystemInfo entry)
	{
		return entry is FileInfo { Exists: true, LinkTarget: null, Length: > 0 };
	}

	// pack-<hex digits> with one of a pack's extensions.
	private static bool IsPackFile(FileSystemInfo entry)
	{
		const string Prefix = "pack-";
		string name = Path.GetFileNameWithoutExtension(entry.Name);
		return IsFile(entry)
			&& PackExtensions.Contains(entry.Extension, StringComparer.Ordinal)
			&& name.Length > Prefix.Length
			&& name.StartsWith(Prefix, StringComparison.Ordinal)
			&& name[Prefix.Length..].All(char.IsAsciiHexDigit);
	}

	// Whether a name is that many hex digits.
	private static bool IsHex(string name, int length)
	{
		return name.Length == length && name.All(char.IsAsciiHexDigit);
	}

	// The config's bytes, or none when there's no config init could have written to read: no file, one that can't be
	// read, a link, an empty file or one longer than any init writes. It's judged before it's opened and never read
	// past that length, since whoever planted it chose what it is: opening a FIFO, which says its length is 0, waits
	// for a writer for ever, a link can lead to one or to a device that never ends, and a huge file would be read
	// whole. A swap timed between that judging and the open isn't caught, and neither is one between the removal's
	// look at a file and its change of the file's attributes: both are among what only a folder sandboxed commands
	// can't write would close.
	private static byte[]? ReadConfig(string file)
	{
		try
		{
			FileInfo config = new(file);
			if (config is not { Exists: true, LinkTarget: null, Length: > 0 and <= LongestConfig })
			{
				return null;
			}

			using FileStream stream = config.OpenRead();
			return ConfigIn(stream);
		}
		catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// A config's bytes as its file gives them, or none for a file that's empty or longer than any init writes. One
	// byte more than the longest is asked for, so a file that grew since its length was asked is still refused.
	internal static byte[]? ConfigIn(Stream stream)
	{
		byte[] bytes = new byte[LongestConfig + 1];
		int read = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
		return read is > 0 and <= LongestConfig ? bytes[..read] : null;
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

	// The full id of the commit a name, or an id, names in the worktree, read as the fetch reads the worktree's
	// objects: as stored and with no grafts. ^{commit} has git refuse a name that leads to no commit, a tree's id say,
	// and --verify one that names more or less than one object. Only an answer that is one full id is taken: an empty
	// one would make a refspec with no source, which deletes the ref, and a short one could name another object later.
	// The command runs outside the sandbox, and sandboxed commands can write the worktree's git config, which can name
	// the program a promisor remote's fetch runs. git fetches a missing object from such a remote by itself, so
	// --no-lazy-fetch turns that off: a commit the worktree lacks fails the read, and no such program runs.
	private async Task<Outcome<string>> ResolveAsync(string worktree, string name, CancellationToken cancellationToken)
	{
		CommandResult resolved = await git.RunAsync(
			[.. AsStored, "--no-lazy-fetch", "-C", worktree, "rev-parse", "--verify", $"{name}^{{commit}}"], NoGrafts,
			cancellationToken).ConfigureAwait(false);
		if (resolved.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", resolved.Error.Trim());
		}

		string id = resolved.Output.Trim();
		return IsHex(id, Sha1Id) || IsHex(id, Sha256Id)
			? Outcome<string>.Ok(id)
			: Outcome<string>.Fail("Gate.GitFailed", "git rev-parse printed no full commit id for a name it was given.");
	}

	// The id, read from the checked repository: the main commit and the head, each a full id by now, are fetched into
	// it from the worktree's repository, and the diffs and the ls-tree read only what arrived, by those ids.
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
		// turn the check off. No maintenance is started after it, which would write to the checked repository.
		CommandResult fetched = await git.RunAsync(
			[.. AsStored, .. OnChecked(folder), "-C", folder, "-c", "transfer.fsckObjects=true", "-c",
				"fetch.fsckObjects=true", "-c", "maintenance.auto=false", "fetch", "--no-tags", "--quiet", "--",
				Path.GetFullPath(worktree), $"{main}:{CheckedMain}", $"{head}:{CheckedHead}"],
			NoGrafts, cancellationToken).ConfigureAwait(false);
		if (fetched.ExitCode != 0)
		{
			return Outcome<string>.Fail("Gate.GitFailed", fetched.Error.Trim());
		}

		Outcome<string> narrow =
			await PatchIdAsync(folder, worktree, $"{main}...{head}", files, NarrowContext, cancellationToken)
				.ConfigureAwait(false);
		if (narrow.Value is not { Length: > 0 })
		{
			return narrow;
		}

		Outcome<string> wide =
			await PatchIdAsync(folder, worktree, $"{main}...{head}", files, WideContext, cancellationToken)
				.ConfigureAwait(false);
		if (wide.Value is null)
		{
			return wide;
		}

		// Each file's mode and path at the head, without its object id: the mode says whether a script runs, and the
		// file's other lines aren't the job's, so a merge of main that changes them keeps this.
		CommandResult tree = await git.RunAsync(
			[.. AsStored, .. OnChecked(folder), "--literal-pathspecs", "-C", folder, "ls-tree", "-r", "--full-tree",
				head, "--", .. files],
			NoGrafts, cancellationToken).ConfigureAwait(false);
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

	// A grafts file gives commits other parents, as a replace ref does, and git has no option that leaves it unread.
	// The seven reads of git's objects (the two that resolve the names, the fetch, the two diffs, the ls-tree and the
	// check of every object against its id) set GIT_GRAFT_FILE=/dev/null, so they read their grafts from a file that
	// holds none. This look is a second safeguard
	// beside that: the file git would read in the worktree is asked for, and one that holds anything fails the read.
	// The lookup runs without the variable, since with it git answers the variable's path and not the worktree's file.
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

	// The patch-id of the files' diff in the checked repository, between the two commits the range names by their ids,
	// with that many lines of context, empty when they have no changes.
	private async Task<Outcome<string>> PatchIdAsync(
		string folder, string worktree, string range, IReadOnlyList<string> files, int context,
		CancellationToken cancellationToken)
	{
		// No external diff or text conversion, and every file read as text, so the id is git's own diff of the lines,
		// whatever a repository configures or its attributes call binary, and literal pathspecs, so an entry is a file's
		// name and never a pattern such as :(exclude).
		CommandResult diff = await git.RunAsync(
			[.. AsStored, .. OnChecked(folder), "--literal-pathspecs", "-C", folder, "diff", $"-U{context}", "--no-color",
				"--no-ext-diff", "--no-textconv", "--text", "--full-index", range, "--", .. files],
			NoGrafts, cancellationToken).ConfigureAwait(false);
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
