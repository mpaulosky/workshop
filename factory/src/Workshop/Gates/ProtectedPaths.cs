// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProtectedPaths.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text;
using System.Text.RegularExpressions;

namespace Workshop.Gates;

/// <summary>
///   Matches changed paths against <c>protectedPaths</c> in <c>factory/config.json</c>: the paths a job changes only
///   when intake names the file or <c>gate.jobsMayAddFiles</c> lets the job add it, and then only after a person's
///   review where <c>personReviewsProtected</c> is <c>true</c>.
/// </summary>
public static class ProtectedPaths
{
	/// <summary>
	///   Gets the patterns a job changes only when its issue names the file, in every repository and whatever
	///   <c>gate.jobsMayAddFiles</c> says: the Claude Code settings and hooks, which hold an agent back, and
	///   <c>factory/workshop.json</c>, whose list says which files the Workshop owns.
	/// </summary>
	public static IReadOnlyList<string> KeptBack { get; } =
		[".claude/settings.json", ".claude/settings.local.json", ".claude/hooks/**", "factory/workshop.json"];

	/// <summary>
	///   Returns the paths that match any pattern, in their given order. In a pattern, <c>**/</c> matches any number of
	///   folders, none included, as in a <c>.gitignore</c>, so <c>**/.npmrc</c> matches the root's too; any other
	///   <c>**</c> matches anything, <c>*</c> anything but <c>/</c>, and every other character itself, case-sensitively, as
	///   git compares paths. Both wildcards match a line break too, which git allows in a file name, and a pattern
	///   matches only the whole path.
	/// </summary>
	/// <param name="patterns">The protected patterns, such as <c>factory/**</c>.</param>
	/// <param name="paths">Repository-relative paths with <c>/</c> separators.</param>
	/// <returns>The protected paths among <paramref name="paths" />.</returns>
	public static IReadOnlyList<string> Touched(IReadOnlyList<string> patterns, IEnumerable<string> paths)
	{
		ArgumentNullException.ThrowIfNull(patterns);
		ArgumentNullException.ThrowIfNull(paths);
		Regex[] matchers = [.. patterns.Select(pattern => ToRegex(pattern))];
		return [.. paths.Where(path => matchers.Any(matcher => matcher.IsMatch(path)))];
	}

	/// <summary>
	///   Returns the paths that could stand for a file a pattern matches, in their given order: the ones
	///   <see cref="Touched" /> gives, in any letter case, since a file system that ignores it reads both as one file, and
	///   an entry in the place of a folder whose files a pattern matches, such as a link at <c>.claude/hooks</c>.
	/// </summary>
	/// <param name="patterns">The patterns, such as <c>.claude/hooks/**</c>.</param>
	/// <param name="paths">Repository-relative paths with <c>/</c> separators.</param>
	/// <returns>The paths among <paramref name="paths" /> that stand for such a file.</returns>
	public static IReadOnlyList<string> StandingFor(IReadOnlyList<string> patterns, IEnumerable<string> paths)
	{
		ArgumentNullException.ThrowIfNull(patterns);
		ArgumentNullException.ThrowIfNull(paths);
		Regex[] matchers = [.. patterns.Select(pattern => ToRegex(pattern, RegexOptions.IgnoreCase))];
		return [.. paths.Where(path => matchers.Any(matcher => matcher.IsMatch(path) || matcher.IsMatch(path + "/")))];
	}

	private static Regex ToRegex(string pattern, RegexOptions options = RegexOptions.None)
	{
		StringBuilder regex = new("^");
		for (int i = 0; i < pattern.Length; i++)
		{
			bool doubleStar = pattern[i] == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*';
			if (doubleStar && (i == 0 || pattern[i - 1] == '/') && i + 2 < pattern.Length && pattern[i + 2] == '/')
			{
				regex.Append("(?:.*/)?");
				i += 2;
			}
			else if (doubleStar)
			{
				regex.Append(".*");
				i++;
			}
			else if (pattern[i] == '*')
			{
				regex.Append("[^/]*");
			}
			else
			{
				regex.Append(Regex.Escape(pattern[i].ToString()));
			}
		}

		// Singleline makes . match a line break; \z is the very end, where $ also matches before a final line break.
		return new Regex(
			regex.Append(@"\z").ToString(),
			options | RegexOptions.CultureInvariant | RegexOptions.Singleline,
			TimeSpan.FromSeconds(1));
	}
}
