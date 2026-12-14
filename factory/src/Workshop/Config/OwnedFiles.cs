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
	///   Reads the <c>owned</c> list of the repository <c>gate.cs</c> found, from its <c>factory/workshop.json</c>. With
	///   none found (no <c>factory/config.json</c> above, as in the Workshop's own repository), nothing is owned.
	///   <c>checks.sh</c> runs <c>gate.cs</c> from its own copy, so under <c>--in</c> the list is the copy's.
	/// </summary>
	/// <param name="root">The repository's root, or null when there's none.</param>
	/// <returns>The owned folders and files, or none.</returns>
	public static IReadOnlyList<string> ForRepository(string? root)
	{
		return root is null ? [] : Load(Path.Combine(root, "factory", "workshop.json"));
	}

	/// <summary>
	///   Reads the <c>owned</c> list from a <c>factory/workshop.json</c>. A missing file (the Workshop's own
	///   repository), a file without the list (one applied before <c>apply.sh</c> recorded it), one that isn't JSON or
	///   one that can't be read owns nothing, so every line is judged: the stricter rule. An empty entry, which only a
	///   hand edit writes, is left out.
	/// </summary>
	/// <param name="path">The path of <c>factory/workshop.json</c>.</param>
	/// <returns>The owned folders and files, or none.</returns>
	public static IReadOnlyList<string> Load(string path)
	{
		if (!File.Exists(path))
		{
			return [];
		}

		try
		{
			IReadOnlyList<string?> owned =
				JsonSerializer.Deserialize(File.ReadAllText(path), WorkshopJson.Default.WorkshopStamp)?.Owned ?? [];
			return [.. owned.OfType<string>().Where(entry => entry.Length > 0)];
		}
		catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}

	/// <summary>
	///   Whether <paramref name="path" /> is one of <paramref name="owned" />'s files or under one of its folders.
	/// </summary>
	/// <param name="owned">The owned folders, each ending in <c>/</c>, and files.</param>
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
public sealed record WorkshopStamp(IReadOnlyList<string?>? Owned);
