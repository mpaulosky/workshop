// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestedTree.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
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
