// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AlertClicks.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.RegularExpressions;

using Workshop.Shots;

namespace Workshop.Config;

/// <summary>
///   The button <c>shoot.cs</c> clicks on a page in <see cref="PreviewSettings.AlertRoutes" /> to bring up each alert,
///   by its accessible name as a regular expression, such as <c>^Cancel order 1042$</c>. The buttons are the
///   repository's own, often on its preview host's made-up data, so the Workshop names none.
/// </summary>
/// <param name="ChangeFailed">
///   The button whose change fails, so nothing changes. Left out, that alert isn't shot.
/// </param>
/// <param name="ReloadFailed">
///   The button whose change saves and then fails to reload the page's data. Left out, that alert isn't shot.
/// </param>
public sealed record AlertClicks(string? ChangeFailed = null, string? ReloadFailed = null)
{
	/// <summary>
	///   The alerts with a button to click, as <see cref="AlertClick" />s. A failed change comes first: it changes
	///   nothing, so its shots show the preview's data as it started.
	/// </summary>
	/// <returns>The configured alerts, in the order they're shot.</returns>
	public IReadOnlyList<AlertClick> InOrder() =>
	[
		.. new[] { new AlertClick(Shot.ChangeFailed, ChangeFailed), new AlertClick(Shot.ReloadFailed, ReloadFailed) }
			.Where(click => click.Button is not null),
	];

	/// <summary>
	///   Whether there's at least one button, and each one given is a regular expression that isn't blank.
	/// </summary>
	/// <returns><c>true</c> when the clicks can be used.</returns>
	public bool IsValid() =>
		InOrder() is { Count: > 0 } clicks && clicks.All(click => IsPattern(click.Button));

	/// <summary>
	///   Whether <paramref name="pattern" /> is a regular expression that isn't blank.
	/// </summary>
	/// <param name="pattern">An accessible name's pattern.</param>
	/// <returns><c>true</c> when it can be matched.</returns>
	internal static bool IsPattern(string? pattern)
	{
		if (string.IsNullOrWhiteSpace(pattern))
		{
			return false;
		}

		try
		{
			_ = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
			return true;
		}
		catch (ArgumentException)
		{
			return false;
		}
	}
}

/// <summary>
///   One alert <c>shoot.cs</c> brings up, and the button it clicks for it.
/// </summary>
/// <param name="State">The alert's <see cref="Shot.State" />, such as <see cref="Shot.ChangeFailed" />.</param>
/// <param name="Button">The button's accessible name, as a regular expression.</param>
public sealed record AlertClick(string State, string? Button);
