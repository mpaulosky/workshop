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
///   Matches changed paths against <c>protectedPaths</c> in <c>factory/config.json</c>: the paths a job may never change.
/// </summary>
public static partial class ProtectedPaths
{
	/// <summary>
	///   Returns the paths that match any pattern, in their given order. In a pattern, <c>**/</c> matches any number of
	///   folders, none included, as in a <c>.gitignore</c>, so <c>**/.npmrc</c> matches the root's too; any other
	///   <c>**</c> matches anything, <c>*</c> anything but <c>/</c>, and every other character itself, case-sensitively, as
	///   git compares paths.
	/// </summary>
	/// <param name="patterns">The protected patterns, such as <c>factory/**</c>.</param>
	/// <param name="paths">Repository-relative paths with <c>/</c> separators.</param>
	/// <returns>The protected paths among <paramref name="paths" />.</returns>
	public static IReadOnlyList<string> Touched(IReadOnlyList<string> patterns, IEnumerable<string> paths)
	{
		ArgumentNullException.ThrowIfNull(patterns);
		ArgumentNullException.ThrowIfNull(paths);
		Regex[] matchers = [.. patterns.Select(ToRegex)];
		return [.. paths.Where(path => matchers.Any(matcher => matcher.IsMatch(path)))];
	}

	/// <summary>
	///   Returns the protected paths a piece of Markdown names, such as an issue's, each once, in the order it first
	///   names them. A path counts wherever it stands: in prose, a code span or a fenced block. A leading <c>./</c> or
	///   <c>/</c>, a trailing <c>.</c>, <c>:</c> or line number (<c>:12</c>) is left out, so <c>./global.json.</c> names
	///   <c>global.json</c>; a URL names nothing.
	/// </summary>
	/// <param name="patterns">The protected patterns, such as <c>factory/**</c>.</param>
	/// <param name="text">The Markdown.</param>
	/// <returns>The protected paths it names.</returns>
	public static IReadOnlyList<string> NamedIn(IReadOnlyList<string> patterns, string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		IEnumerable<string> words = WordPattern().Matches(text)
			.Select(word => word.Value)
			.Where(word => !word.Contains("://", StringComparison.Ordinal))
			.Select(word => EndPattern().Replace(word, string.Empty))
			.Select(word => word.StartsWith("./", StringComparison.Ordinal) ? word[2..] : word.TrimStart('/'))
			.Where(word => word.Length > 0);
		return Touched(patterns, words.Distinct(StringComparer.Ordinal));
	}

	private static Regex ToRegex(string pattern)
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

		return new Regex(regex.Append('$').ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
	}

	// A word ends at white space or at the Markdown and punctuation that wraps a path: code spans, quotes, brackets and
	// emphasis.
	[GeneratedRegex("""[^\s`'"()\[\]<>{},;|*]+""", RegexOptions.CultureInvariant)]
	private static partial Regex WordPattern();

	// What a sentence or a line reference adds after a path: `global.json.`, `factory/checks.sh:12`.
	[GeneratedRegex("""(?::\d+)*[.:!?]*$""", RegexOptions.CultureInvariant)]
	private static partial Regex EndPattern();
}
