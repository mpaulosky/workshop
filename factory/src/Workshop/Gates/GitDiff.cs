// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitDiff.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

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
}
