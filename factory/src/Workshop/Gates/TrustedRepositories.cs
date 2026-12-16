// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TrustedRepositories.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;

namespace Workshop.Gates;

/// <summary>
///   The GitHub repositories a person vouches for, which the gate checks <c>origin/main</c> against. They're named in
///   <c>WORKSHOP_TRUSTED_REPOSITORIES</c> as <c>owner/name</c>, separated by spaces or commas: the environment a
///   person's shell gives <c>gate.cs</c>, which no sandboxed command can change, unlike <c>factory/config.json</c>.
/// </summary>
public static class TrustedRepositories
{
	/// <summary>The environment variable that names them.</summary>
	public const string Variable = "WORKSHOP_TRUSTED_REPOSITORIES";

	private static readonly char[] Separators = [' ', ',', '\t', '\n', '\r'];

	/// <summary>
	///   Reads the variable's value: each <c>owner/name</c> once, ignoring case as GitHub does, and nothing for any
	///   other word.
	/// </summary>
	/// <param name="value">The variable's value, or null when it isn't set.</param>
	/// <returns>The trusted repositories, as first written.</returns>
	public static IReadOnlyList<string> Parse(string? value)
	{
		return [.. (value ?? string.Empty)
			.Split(Separators, StringSplitOptions.RemoveEmptyEntries)
			.Where(WorkshopConfig.IsRepositoryName)
			.Distinct(StringComparer.OrdinalIgnoreCase)];
	}

	/// <summary>Whether <paramref name="repository" /> is among <paramref name="trusted" />, ignoring case.</summary>
	/// <param name="trusted">The trusted repositories.</param>
	/// <param name="repository">The repository's <c>owner/name</c>.</param>
	/// <returns><see langword="true" /> when it's trusted.</returns>
	public static bool Contains(IReadOnlyCollection<string> trusted, string repository)
	{
		return trusted.Contains(repository, StringComparer.OrdinalIgnoreCase);
	}
}
