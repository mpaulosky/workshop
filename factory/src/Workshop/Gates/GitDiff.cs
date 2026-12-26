// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitDiff.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;

namespace Workshop.Gates;

/// <summary>
///   Reads git's diff output.
/// </summary>
public static class GitDiff
{
	/// <summary>
	///   Parses <c>git diff -z --name-status --no-renames</c>: a status and a path per file, each ended by a NUL, so a
	///   path may hold any character.
	/// </summary>
	/// <param name="output">The command's output.</param>
	/// <returns>The changed files, in git's order.</returns>
	public static IReadOnlyList<ChangedFile> ParseNameStatus(string output)
	{
		ArgumentNullException.ThrowIfNull(output);
		string[] fields = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
		return [.. fields.Chunk(2).Where(pair => pair.Length == 2).Select(pair => new ChangedFile(pair[0], pair[1]))];
	}

	/// <summary>
	///   Parses <c>git diff -U0</c>: the lines each hunk adds, numbered in the new file. A hunk's header gives how many
	///   lines it removes and adds, so a removed <c>-- x</c> or an added <c>++ x</c> is never read as a file's header.
	/// </summary>
	/// <param name="output">The command's output.</param>
	/// <returns>The added lines, file by file in git's order; none for a deleted file.</returns>
	public static IReadOnlyList<AddedLine> ParseAddedLines(string output)
	{
		ArgumentNullException.ThrowIfNull(output);
		List<AddedLine> added = [];
		string? path = null;
		int next = 0;
		int removing = 0;
		int adding = 0;
		foreach (string raw in output.Split('\n'))
		{
			string line = raw.EndsWith('\r', StringComparison.Ordinal) ? raw[..^1] : raw;
			if (removing > 0 && line.StartsWith('-', StringComparison.Ordinal))
			{
				removing--;
			}
			else if (adding > 0 && line.StartsWith('+', StringComparison.Ordinal))
			{
				adding--;
				if (path is not null)
				{
					added.Add(new AddedLine(path, next, line[1..]));
				}

				next++;
			}
			else if (line.StartsWith("+++ ", StringComparison.Ordinal))
			{
				path = NewPath(line[4..]);
			}
			else if (line.StartsWith("@@ ", StringComparison.Ordinal))
			{
				(removing, (next, adding)) = HunkCounts(line);
			}
		}

		return added;
	}

	// "@@ -a,b +c,d @@": a count left out is 1.
	private static (int Removing, (int Start, int Adding)) HunkCounts(string header)
	{
		string[] parts = header.Split(' ');
		return (Range(parts[1]).Count, Range(parts[2]));
	}

	private static (int Start, int Count) Range(string range)
	{
		string[] numbers = range[1..].Split(',');
		int start = int.Parse(numbers[0], CultureInfo.InvariantCulture);
		int count = numbers.Length > 1 ? int.Parse(numbers[1], CultureInfo.InvariantCulture) : 1;
		return (start, count);
	}

	// "b/path", or /dev/null for a deleted file. Git quotes a path with unusual characters, and ends the header with a
	// tab when the path holds a space.
	private static string? NewPath(string header)
	{
		string written = header.EndsWith('\t', StringComparison.Ordinal) ? header[..^1] : header;
		string path = written.Length > 1 && written[0] == '"' && written[^1] == '"' ? Unescaped(written[1..^1]) : written;
		return path == "/dev/null" ? null : path.StartsWith("b/", StringComparison.Ordinal) ? path[2..] : path;
	}

	// The text git's escapes stand for: C's own, and three octal digits for each byte of a character's UTF-8.
	private static string Unescaped(string escaped)
	{
		StringBuilder text = new();
		List<byte> bytes = [];
		int place = 0;
		while (place < escaped.Length)
		{
			char next = escaped[place++];
			if (next == '\\' && place + 2 < escaped.Length && escaped[place] is >= '0' and <= '3')
			{
				bytes.Add(Convert.ToByte(escaped.Substring(place, 3), 8));
				place += 3;
				continue;
			}

			AppendBytes(text, bytes);
			text.Append(next == '\\' && place < escaped.Length ? EscapedCharacter(escaped[place++]) : next);
		}

		AppendBytes(text, bytes);
		return text.ToString();
	}

	private static char EscapedCharacter(char escape)
	{
		return escape switch
		{
			'a' => '\a',
			'b' => '\b',
			't' => '\t',
			'n' => '\n',
			'v' => '\v',
			'f' => '\f',
			'r' => '\r',
			_ => escape,
		};
	}

	// A character's bytes only mean something together, so they wait until the run of octal escapes ends.
	private static void AppendBytes(StringBuilder text, List<byte> bytes)
	{
		text.Append(Encoding.UTF8.GetString([.. bytes]));
		bytes.Clear();
	}
}
