// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestedTree.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Workshop.Gates;

/// <summary>
///   The files a passed <c>--merge</c> run of the Gate tested, as their git tree, and how many tests ran on them. The
///   last one is kept as one line of text, <c>&lt;tree&gt; &lt;count&gt;</c>, in <c>workshop-tested-tree</c> in the
///   person's cache folder (<see cref="GateFolder.Cache" />), which sandboxed commands can't write, so
///   <c>gate.cs --baseline</c> can take the count for a <c>main</c> with the same files.
/// </summary>
/// <param name="Tree">The tree's full id.</param>
/// <param name="Tests">The tests that ran on it.</param>
public sealed partial record TestedTree(string Tree, int Tests)
{
	private const string FileName = "workshop-tested-tree";

	/// <summary>
	///   Reads the record. Only a whole one in a plain file counts: anything else reads as none, and nothing is thrown.
	/// </summary>
	/// <param name="folder">The folder it's kept in; none, or a blank one, holds no record.</param>
	/// <returns>The record, or <see langword="null" />.</returns>
	public static TestedTree? Read(string? folder)
	{
		// A blank folder would name a file in the current directory, which is the checkout when gate.cs runs.
		if (string.IsNullOrWhiteSpace(folder))
		{
			return null;
		}

		try
		{
			// Judged before it's opened: a named pipe, which says its length is 0, would hold the read for ever.
			FileInfo file = new(Path.Combine(folder, FileName));
			if (file is not { Exists: true, LinkTarget: null, Length: > 0 })
			{
				return null;
			}

			Match record = Whole().Match(File.ReadAllText(file.FullName));
			return record.Success
				&& int.TryParse(record.Groups["tests"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int tests)
					? new TestedTree(record.Groups["tree"].Value, tests)
					: null;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>
	///   Replaces the record whole, making its folder when that's missing. One that can't be written leaves the earlier
	///   one, and nothing is thrown: the next baseline then counts.
	/// </summary>
	/// <param name="folder">The folder to keep it in; none, or a blank one, keeps nothing.</param>
	/// <param name="tested">The record.</param>
	public static void Write(string? folder, TestedTree tested)
	{
		ArgumentNullException.ThrowIfNull(tested);
		if (string.IsNullOrWhiteSpace(folder))
		{
			return;
		}

		// Two gates can write at once, so each fills a file of its own and moves it over the record.
		string path = Path.Combine(folder, FileName);
		string temporary = $"{path}.{Guid.NewGuid():N}";
		try
		{
			Directory.CreateDirectory(folder);
			File.WriteAllText(temporary, string.Create(CultureInfo.InvariantCulture, $"{tested.Tree} {tested.Tests}\n"));
			File.Move(temporary, path, overwrite: true);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			Discard(temporary);
		}
	}

	/// <summary>
	///   The id git gives the tree of these files, computed from the folder alone: a job's commands can write the .git a
	///   checkout is made from, so git is never asked. Everything in the folder counts, hidden or ignored, but the
	///   <c>.git</c> at its root and folders with no file in them, which git keeps none of. Bytes and modes count as they
	///   are on disk, so files git checks out changed, as with CRLF line endings, give another id than their commit's.
	/// </summary>
	/// <param name="folder">The folder, a fresh checkout's root.</param>
	/// <param name="idLength">The length of the repository's ids: 40 for SHA-1, 64 for SHA-256.</param>
	/// <returns>The full tree id, or <see langword="null" /> when some of the folder can't be read or named.</returns>
	public static string? IdOf(string folder, int idLength)
	{
		return IdOf(folder, idLength, OperatingSystem.IsWindows());
	}

	/// <summary>The id, told its platform.</summary>
	/// <param name="folder">The folder.</param>
	/// <param name="idLength">The length of the repository's ids.</param>
	/// <param name="windows">Whether files keep no execute permission, so none counts as executable.</param>
	/// <returns>The full tree id, or <see langword="null" />.</returns>
	internal static string? IdOf(string folder, int idLength, bool windows)
	{
		try
		{
			byte[] entries = EntriesOf(new DirectoryInfo(folder), idLength, windows, leftOut: ".git");
			return Convert.ToHexStringLower(ObjectId("tree", entries, idLength));
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>git's id for an object: the hash of its type, its size and its bytes.</summary>
	/// <param name="type">The object's type, <c>blob</c> or <c>tree</c>.</param>
	/// <param name="content">Its bytes.</param>
	/// <param name="idLength">The length of the repository's ids: 64 for SHA-256, any other for SHA-1.</param>
	/// <returns>The id's bytes.</returns>
	internal static byte[] ObjectId(string type, byte[] content, int idLength)
	{
		byte[] header = Encoding.ASCII.GetBytes(
			string.Create(CultureInfo.InvariantCulture, $"{type} {content.Length}\0"));
		byte[] whole = [.. header, .. content];
#pragma warning disable CA5350 // git names objects by SHA-1; this matches its id, it doesn't secure anything.
		return idLength == 64 ? SHA256.HashData(whole) : SHA1.HashData(whole);
#pragma warning restore CA5350
	}

	// A tree object's bytes for a folder: "<mode> <name>\0<id>" for each entry, in git's order, which compares the names'
	// UTF-8 bytes with a folder's name ending in a slash. Empty for a folder with no file in it.
	private static byte[] EntriesOf(DirectoryInfo folder, int idLength, bool windows, string? leftOut = null)
	{
		List<(byte[] Order, byte[] Entry)> entries = [];
		foreach (FileSystemInfo item in folder.EnumerateFileSystemInfos().Where(item => item.Name != leftOut))
		{
			string mode;
			byte[] id;
			if (item.LinkTarget is string target)
			{
				(mode, id) = ("120000", ObjectId("blob", Utf8Of(target, item), idLength));
			}
			else if (item is DirectoryInfo inner)
			{
				byte[] held = EntriesOf(inner, idLength, windows);
				if (held.Length == 0)
				{
					continue;
				}

				(mode, id) = ("40000", ObjectId("tree", held, idLength));
			}
			else
			{
				// A named pipe says its length is 0 and would hold a read for ever, so such an entry isn't opened.
				byte[] content = item is FileInfo { Length: > 0 } ? File.ReadAllBytes(item.FullName) : [];
				bool executable = !windows && item.UnixFileMode.HasFlag(UnixFileMode.UserExecute);
				(mode, id) = (executable ? "100755" : "100644", ObjectId("blob", content, idLength));
			}

			byte[] name = Utf8Of(item.Name, item);
			entries.Add((
				mode == "40000" ? [.. name, (byte)'/'] : name, [.. Encoding.ASCII.GetBytes(mode + " "), .. name, 0, .. id]));
		}

		entries.Sort((one, other) => one.Order.AsSpan().SequenceCompareTo(other.Order));
		return [.. entries.SelectMany(entry => entry.Entry)];
	}

	// The bytes of a name or a link's text. .NET gives U+FFFD for bytes that aren't UTF-8, so text that holds one can't
	// be told from another.
	private static byte[] Utf8Of(string text, FileSystemInfo item)
	{
		return text.Contains('\uFFFD', StringComparison.Ordinal)
			? throw new IOException($"{item.FullName} has a name or a target that may not be UTF-8.")
			: Encoding.UTF8.GetBytes(text);
	}

	private static void Discard(string temporary)
	{
		try
		{
			File.Delete(temporary);
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
		}
	}

	// \z and not $, which would also match before a second newline.
	[GeneratedRegex(
		@"\A(?<tree>[0-9a-fA-F]{40}|[0-9a-fA-F]{64}) (?<tests>[0-9]+)\n?\z", RegexOptions.CultureInvariant,
		matchTimeoutMilliseconds: 1000)]
	private static partial Regex Whole();
}
