namespace Workshop.Shots;

/// <summary>
///   Every screenshot a job needs: each page in Light and Dark and in each Palette.
/// </summary>
public static class ShotList
{
	private static readonly string[] Themes = ["light", "dark"];

	/// <summary>
	///   Lists the shots for <paramref name="routes" />, page by page.
	/// </summary>
	/// <param name="routes">The pages.</param>
	/// <param name="palettes">The Palettes.</param>
	/// <returns>The shots, each with its file name.</returns>
	public static IReadOnlyList<Shot> For(IReadOnlyList<string> routes, IReadOnlyList<string> palettes)
	{
		ArgumentNullException.ThrowIfNull(routes);
		ArgumentNullException.ThrowIfNull(palettes);
		return
		[
			.. from route in routes
			from theme in Themes
			from palette in palettes
			select new Shot(route, theme, palette, $"{Slug(route)}-{theme}-{palette}.png"),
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
