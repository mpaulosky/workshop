// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotList.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;

namespace Workshop.Shots;

/// <summary>
///   Every screenshot a job needs: each page in Light and Dark and in each Palette on a wide and a narrow screen, and
///   for each page the repository names also the failed-change and reload-failure alerts and the states, such as an
///   opened menu, which only a click brings up.
/// </summary>
public static class ShotList
{
	private static readonly string[] Themes = ["light", "dark"];
	private static readonly (int Width, string Suffix)[] Screens = [(Shot.Wide, string.Empty), (Shot.Narrow, "-narrow")];

	/// <summary>
	///   Lists the shots for <paramref name="routes" />: each page as it loads, then the states a click brings up.
	/// </summary>
	/// <param name="routes">The pages.</param>
	/// <param name="palettes">The Palettes.</param>
	/// <param name="alertRoutes">
	///   The pages whose alerts are clicked through to (<see cref="Config.PreviewSettings.AlertPages" />).
	/// </param>
	/// <param name="clicks">The button that brings up each alert; an alert with none isn't shot.</param>
	/// <param name="opens">
	///   The states a click opens (<see cref="Config.PreviewSettings.Opens" />), each shot at its own width. Left out,
	///   none.
	/// </param>
	/// <returns>The shots, each with its file name.</returns>
	public static IReadOnlyList<Shot> For(
		IReadOnlyList<string> routes,
		IReadOnlyList<string> palettes,
		IReadOnlyList<string> alertRoutes,
		AlertClicks clicks,
		IReadOnlyList<OpenState>? opens = null)
	{
		ArgumentNullException.ThrowIfNull(routes);
		ArgumentNullException.ThrowIfNull(palettes);
		ArgumentNullException.ThrowIfNull(alertRoutes);
		ArgumentNullException.ThrowIfNull(clicks);
		IReadOnlyList<AlertClick> alerts = clicks.InOrder();
		return
		[
			.. from route in routes
			from theme in Themes
			from palette in palettes
			from screen in Screens
			select new Shot(route, theme, palette, $"{Slug(route)}{screen.Suffix}-{theme}-{palette}.png", screen.Width),
			.. from route in routes.Where(alertRoutes.Contains)
			from alert in alerts
			from theme in Themes
			from palette in palettes
			from screen in Screens
			select new Shot(
				route,
				theme,
				palette,
				$"{Slug(route)}-{alert.State}{screen.Suffix}-{theme}-{palette}.png",
				screen.Width,
				alert.State,
				alert.Button),
			.. from open in (opens ?? []).Where(open => routes.Contains(open.Route))
			from theme in Themes
			from palette in palettes
			select new Shot(
				open.Route,
				theme,
				palette,
				$"{Slug(open.Route)}-{open.State}-{theme}-{palette}.png",
				open.Width,
				open.State,
				open.Control,
				Opens: true),
		];
	}

	// "/" is the home page; any other route becomes its segments joined by hyphens, with nothing that isn't a letter, a
	// digit or a hyphen, so it's always a safe file name.
	private static string Slug(string route)
	{
		string slug = string.Join(
			'-',
			route.Split('/', StringSplitOptions.RemoveEmptyEntries)
				.Select(segment => new string([.. segment.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Select(char.ToLowerInvariant)]))
				.Where(segment => segment.Length > 0));
		return slug.Length == 0 ? "home" : slug;
	}
}
