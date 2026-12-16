// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TrustedBuildFiles.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   The build files above a repository a person keeps on purpose, such as a <c>nuget.config</c> beside their
///   checkouts, which the gate then lets a job's build read. They're named in
///   <c>WORKSHOP_TRUSTED_BUILD_FILES</c>, as full paths separated as in <c>PATH</c>.
/// </summary>
public static class TrustedBuildFiles
{
	/// <summary>The environment variable that names them.</summary>
	public const string Variable = "WORKSHOP_TRUSTED_BUILD_FILES";

	/// <summary>
	///   Reads the variable's value: each full path once, and nothing for a relative one, whose file would depend on
	///   where <c>gate.cs</c> runs.
	/// </summary>
	/// <param name="value">The variable's value, or null when it isn't set.</param>
	/// <returns>The trusted files' full paths.</returns>
	public static IReadOnlyList<string> Parse(string? value)
	{
		return [.. (value ?? string.Empty)
			.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Where(Path.IsPathFullyQualified)
			.Select(Path.GetFullPath)
			.Distinct(StringComparer.Ordinal)];
	}
}
