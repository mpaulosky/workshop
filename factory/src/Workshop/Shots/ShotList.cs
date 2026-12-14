// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotList.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   Every screenshot a job needs: each page in Light and Dark and in each Palette on a wide and a narrow screen, and
///   for each page the repository names also the failed-change and reload-failure alerts, which only a click brings up.
/// </summary>
public static class ShotList
{
	private static readonly string[] Themes = ["light", "dark"];
	private static readonly (int Width, string Suffix)[] Screens = [(Shot.Wide, string.Empty), (Shot.Narrow, "-narrow")];

	// A failed change comes first: it changes nothing, so its shots show the preview's Roles as they started.
	private static readonly string[] UsersStates = [Shot.ChangeFailed, Shot.ReloadFailed];

	/// <summary>
	///   Lists the shots for <paramref name="routes" />: each page as it loads, then the states a click brings up.
	/// </summary>
	/// <param name="routes">The pages.</param>
	/// <param name="palettes">The Palettes.</param>
	/// <param name="alertRoutes">The pages whose alerts are clicked through to (<see cref="Config.PreviewSettings.Alerts" />).</param>
	/// <returns>The shots, each with its file name.</returns>
	public static IReadOnlyList<Shot> For(
		IReadOnlyList<string> routes, IReadOnlyList<string> palettes, IReadOnlyList<string> alertRoutes)
	{
		ArgumentNullException.ThrowIfNull(routes);
		ArgumentNullException.ThrowIfNull(palettes);
		ArgumentNullException.ThrowIfNull(alertRoutes);
		return
		[
			.. from route in routes
			from theme in Themes
			from palette in palettes
			from screen in Screens
			select new Shot(route, theme, palette, $"{Slug(route)}{screen.Suffix}-{theme}-{palette}.png", screen.Width),
			.. from route in routes.Where(alertRoutes.Contains)
			from state in UsersStates
			from theme in Themes
			from palette in palettes
			from screen in Screens
			select new Shot(
				route,
				theme,
				palette,
				$"{Slug(route)}-{state}{screen.Suffix}-{theme}-{palette}.png",
				screen.Width,
				state),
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
