// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitDiff.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;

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

	// "b/path", or /dev/null for a deleted file. Git quotes a path with unusual characters; its escapes are kept.
	private static string? NewPath(string header)
	{
		string path = header.Length > 1 && header[0] == '"' && header[^1] == '"' ? header[1..^1] : header;
		return path == "/dev/null" ? null : path.StartsWith("b/", StringComparison.Ordinal) ? path[2..] : path;
	}
}
