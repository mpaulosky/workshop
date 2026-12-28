// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateSettings.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Gates;

namespace Workshop.Config;

/// <summary>
///   The Gate's settings a repository may change (ADOPTING.md in mpaulosky/workshop). A config without <c>gate</c> gets
///   <see cref="Default" />.
/// </summary>
/// <param name="MaxLineWidth">
///   The widest a C# or Razor line a branch adds may be, counting a tab as 2 columns; 0 turns the rule off. Lines in
///   the files the Workshop owns (<see cref="OwnedFiles" />) aren't judged.
/// </param>
/// <param name="CodeFolders">
///   The folders holding the app's code, each ending in <c>/</c>: the test-first, coverage and test-fix rules judge
///   files under them. Left out, <c>src/</c>.
/// </param>
/// <param name="TestFolders">
///   The folders holding the tests, each ending in <c>/</c>: a commit under one counts as the tests committed first, and
///   a refactor may change none. Left out, <c>tests/</c>.
/// </param>
/// <param name="JobsMayAddFiles">
///   Whether a Workshop job may change or add a protected file its issue doesn't name, when the issue's author has
///   write access: never one of <see cref="OnlyByIssue" /> and never a file the Workshop owns. Left out, <c>false</c>.
/// </param>
/// <param name="IssueMustName">
///   Globs of the protected paths beside <see cref="ProtectedPaths.KeptBack" /> that only an issue may name, whatever
///   <paramref name="JobsMayAddFiles" /> says; left out, none.
/// </param>
public sealed record GateSettings(
	int MaxLineWidth = 120,
	IReadOnlyList<string>? CodeFolders = null,
	IReadOnlyList<string>? TestFolders = null,
	bool JobsMayAddFiles = false,
	IReadOnlyList<string>? IssueMustName = null)
{
	/// <summary>Lines stop at 120 columns, the code is under <c>src/</c> and the tests under <c>tests/</c>.</summary>
	public static GateSettings Default { get; } = new();

	/// <summary>
	///   Globs of the protected paths a job changes only when its issue names the file: the ones every repository keeps
	///   back, then its own <see cref="IssueMustName" />.
	/// </summary>
	public IReadOnlyList<string> OnlyByIssue => [.. ProtectedPaths.KeptBack, .. IssueMustName ?? []];

	/// <summary>The code folders: <see cref="CodeFolders" />, or <c>src/</c> when it's left out.</summary>
	public IReadOnlyList<string> Code => CodeFolders ?? ["src/"];

	/// <summary>The test folders: <see cref="TestFolders" />, or <c>tests/</c> when it's left out.</summary>
	public IReadOnlyList<string> Tests => TestFolders ?? ["tests/"];

	/// <summary>Whether <paramref name="path" /> is under one of <paramref name="folders" />.</summary>
	/// <param name="folders">Folders, each ending in <c>/</c>.</param>
	/// <param name="path">A path from the repository's root, with <c>/</c> between its parts.</param>
	/// <returns><see langword="true" /> when the path starts with one of the folders.</returns>
	public static bool Under(IReadOnlyList<string> folders, string path)
	{
		return folders.Any(folder => path.StartsWith(folder, StringComparison.Ordinal));
	}
}
