using System.Text.RegularExpressions;

using Workshop.Gates;

namespace Workshop.Shots;

/// <summary>
///   The pages a job's screenshots cover: the routes of the pages it changed.
/// </summary>
/// <param name="Routes">The routes to shoot, in the order found.</param>
/// <param name="Skipped">Changed routes with parameters, which have no one page to shoot.</param>
public sealed partial record ShotPages(IReadOnlyList<string> Routes, IReadOnlyList<string> Skipped)
{
	private const string UiFolder = "src/UI/";

	/// <summary>
	///   Finds the pages to shoot among a job's changed files. A changed component, style or other UI file that isn't a
	///   page can show on any page, so it brings in the home page, which renders the shared layout.
	/// </summary>
	/// <param name="changed">The job's changed files.</param>
	/// <param name="read">Reads a changed file from the job's worktree, or gives <c>null</c> when it can't.</param>
	/// <returns>The routes to shoot and the ones skipped.</returns>
	public static ShotPages Find(IReadOnlyList<ChangedFile> changed, Func<string, string?> read)
	{
		ArgumentNullException.ThrowIfNull(changed);
		ArgumentNullException.ThrowIfNull(read);
		List<string> routes = [];
		List<string> skipped = [];
		bool otherUiChange = false;
		foreach (ChangedFile file in changed.Where(file => file.Status != "D" && file.Path.StartsWith(UiFolder, StringComparison.Ordinal)))
		{
			string[] pageRoutes = file.Path.EndsWith(".razor", StringComparison.Ordinal) && read(file.Path) is string text
				? [.. PageDirective().Matches(text).Select(match => match.Groups["route"].Value)]
				: [];
			otherUiChange |= pageRoutes.Length == 0;
			foreach (string route in pageRoutes)
			{
				List<string> list = route.Contains('{', StringComparison.Ordinal) ? skipped : routes;
				if (!list.Contains(route))
				{
					list.Add(route);
				}
			}
		}

		if (routes.Count == 0 && otherUiChange)
		{
			routes.Add("/");
		}

		return new ShotPages(routes, skipped);
	}

	[GeneratedRegex("""^@page\s+"(?<route>/[^"]*)"\s*$""", RegexOptions.Multiline)]
	private static partial Regex PageDirective();
}
