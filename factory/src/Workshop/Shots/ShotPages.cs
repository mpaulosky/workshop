// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotPages.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.RegularExpressions;

using Workshop.Config;
using Workshop.Gates;

namespace Workshop.Shots;

/// <summary>
///   The pages a job's screenshots cover: the routes of the pages it changed, or that show a component it changed.
/// </summary>
/// <param name="Routes">The routes to shoot, in the order found.</param>
/// <param name="Skipped">Routes with parameters, which have no one page to shoot.</param>
public sealed partial record ShotPages(IReadOnlyList<string> Routes, IReadOnlyList<string> Skipped)
{
	private const string RazorExtension = ".razor";

	/// <summary>
	///   Finds the pages to shoot among a job's changed files. A changed component brings in the pages that use it,
	///   directly or through other components. Another file of a feature's folder, such as a handler or its messages,
	///   brings in that feature's pages. A component no page uses (such as the layout's), a style or another UI file can
	///   show on any page, so it brings in the home page, which renders the shared layout.
	/// </summary>
	/// <param name="preview">Where the app's pages and feature slices are.</param>
	/// <param name="changed">The job's changed files.</param>
	/// <param name="files">The paths of the worktree's files, to find which pages host a component.</param>
	/// <param name="read">Reads a changed file from the job's worktree, or gives <c>null</c> when it can't.</param>
	/// <returns>The routes to shoot and the ones skipped.</returns>
	public static ShotPages Find(
		PreviewSettings preview, IReadOnlyList<ChangedFile> changed, IEnumerable<string> files, Func<string, string?> read)
	{
		ArgumentNullException.ThrowIfNull(preview);
		ArgumentNullException.ThrowIfNull(changed);
		ArgumentNullException.ThrowIfNull(files);
		ArgumentNullException.ThrowIfNull(read);
		List<string> routes = [];
		List<string> skipped = [];
		bool otherUiChange = false;
		string[] components = [.. files.Where(path => path.StartsWith(preview.PagesFolder, StringComparison.Ordinal)
			&& path.EndsWith(RazorExtension, StringComparison.Ordinal))];
		foreach (ChangedFile file in changed.Where(
			file => file.Status != "D" && file.Path.StartsWith(preview.PagesFolder, StringComparison.Ordinal)))
		{
			string[] pageRoutes = ComponentOf(file.Path) is string component
				? [.. RoutesShowing(component, components, read)]
				: [.. FeatureRoutes(preview.FeaturesFolder, file.Path, components, read)];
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

	// A component's markup, code-behind and scoped styles all change what it shows.
	private static string? ComponentOf(string path)
	{
		int extension = path.LastIndexOf(RazorExtension, StringComparison.Ordinal);
		return extension >= 0 && path[extension..] is RazorExtension or ".razor.cs" or ".razor.css"
			? path[..(extension + RazorExtension.Length)]
			: null;
	}

	// A slice is self-contained, so what its code says shows on its own pages. A file outside every slice has none.
	private static IEnumerable<string> FeatureRoutes(
		string? featuresFolder, string path, string[] components, Func<string, string?> read)
	{
		int end = featuresFolder is not null && path.StartsWith(featuresFolder, StringComparison.Ordinal)
			? path.IndexOf('/', featuresFolder.Length, StringComparison.Ordinal)
			: -1;
		if (end < 0)
		{
			return [];
		}

		string folder = path[..(end + 1)];
		return components.Where(component => component.StartsWith(folder, StringComparison.Ordinal))
			.SelectMany(component => RoutesOf(component, read));
	}

	private static IEnumerable<string> RoutesOf(string component, Func<string, string?> read)
	{
		return read(component) is string text
			? PageDirective().Matches(text).Select(match => match.Groups["route"].Value)
			: [];
	}

	// Follows a component up through the components that use it until each way ends at a page, or at nothing. A use is
	// the component's tag in another's file, so a match in a comment or in code costs only an extra screenshot.
	private static IEnumerable<string> RoutesShowing(string component, string[] components, Func<string, string?> read)
	{
		HashSet<string> seen = new(StringComparer.Ordinal) { component };
		Queue<string> pending = new([component]);
		while (pending.TryDequeue(out string? current))
		{
			string[] routes = [.. RoutesOf(current, read)];
			if (routes.Length > 0)
			{
				foreach (string route in routes)
				{
					yield return route;
				}

				continue;
			}

			Regex tag = new($@"<{Regex.Escape(Path.GetFileNameWithoutExtension(current))}(?=[\s/>])");
			foreach (string host in components.Where(host => !seen.Contains(host) && read(host) is string markup && tag.IsMatch(markup)))
			{
				seen.Add(host);
				pending.Enqueue(host);
			}
		}
	}

	[GeneratedRegex("""^@page\s+"(?<route>/[^"]*)"\s*$""", RegexOptions.Multiline)]
	private static partial Regex PageDirective();
}
