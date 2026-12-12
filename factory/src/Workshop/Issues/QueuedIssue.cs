// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     QueuedIssue.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   An open issue labelled for the Workshop.
/// </summary>
/// <param name="Number">The issue number.</param>
/// <param name="Title">The issue's title, with any control characters replaced by spaces.</param>
/// <param name="IsBlocked">Whether an open issue blocks this one, by GitHub's "blocked by" relationship.</param>
/// <param name="Labels">
///   The names of every label it carries, as GitHub listed them with it, so <c>next</c> can skip an issue that carries
///   one of <c>labels.exclusive</c> without listing that label's issues too.
/// </param>
/// <param name="Body">
///   Its Markdown, as written, so <c>next</c> can skip an issue that names a protected path; <see langword="null" />
///   when it has none.
/// </param>
public sealed record QueuedIssue(
	int Number, string Title, bool IsBlocked = false, IReadOnlyList<string>? Labels = null, string? Body = null)
{
	/// <summary>Whether it carries any of <paramref name="labels" />, in any case, as GitHub matches label names.</summary>
	/// <param name="labels">The labels to look for.</param>
	/// <returns><see langword="true" /> when it carries one of them.</returns>
	public bool Carries(IEnumerable<string> labels)
	{
		return Labels is not null && labels.Any(label => Labels.Contains(label, StringComparer.OrdinalIgnoreCase));
	}
}
