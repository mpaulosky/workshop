// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     OwnedFiles.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;

namespace Workshop.Config;

/// <summary>
///   The files the Workshop owns in a repository it was applied to: the lines of its <c>owned.txt</c>, which
///   <c>apply.sh</c> records as <c>owned</c> in <c>factory/workshop.json</c>. A line ending in <c>/</c> is a folder.
/// </summary>
public static class OwnedFiles
{
	/// <summary>
	///   Reads the <c>owned</c> list from a <c>factory/workshop.json</c>. A missing file (the Workshop's own
	///   repository), a file without the list (one applied before <c>apply.sh</c> recorded it) or one that isn't JSON
	///   owns nothing, so every line is judged: the stricter rule.
	/// </summary>
	/// <param name="path">The path of <c>factory/workshop.json</c>.</param>
	/// <returns>The Owned folders and files, or none.</returns>
	public static IReadOnlyList<string> Load(string path)
	{
		if (!File.Exists(path))
		{
			return [];
		}

		try
		{
			return JsonSerializer.Deserialize(File.ReadAllText(path), WorkshopJson.Default.WorkshopStamp)?.Owned ?? [];
		}
		catch (JsonException)
		{
			return [];
		}
	}

	/// <summary>
	///   Whether <paramref name="path" /> is one of <paramref name="owned" />'s files or under one of its folders.
	/// </summary>
	/// <param name="owned">The Owned folders, each ending in <c>/</c>, and files.</param>
	/// <param name="path">A path from the repository's root, with <c>/</c> between its parts.</param>
	/// <returns><see langword="true" /> when the Workshop owns the path.</returns>
	public static bool Contains(IReadOnlyList<string> owned, string path)
	{
		return owned.Any(entry => entry.EndsWith('/', StringComparison.Ordinal)
			? path.StartsWith(entry, StringComparison.Ordinal)
			: string.Equals(path, entry, StringComparison.Ordinal));
	}
}

/// <summary>The part of <c>factory/workshop.json</c> the engine reads.</summary>
/// <param name="Owned">
///   The lines of <c>owned.txt</c> that <c>apply.sh</c> copied, or null before it recorded them.
/// </param>
public sealed record WorkshopStamp(IReadOnlyList<string>? Owned);
