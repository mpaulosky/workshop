// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CiPlan.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.RegularExpressions;

using Workshop.Config;

namespace Workshop.Ci;

/// <summary>
///   What CI does for one repository before <c>Run checks</c>, from the <c>ci</c> section of its
///   <c>factory/config.json</c>: the variables it exports, the commands it runs and the images it pulls, each tag read.
/// </summary>
/// <param name="Env">The variables, in the config's order.</param>
/// <param name="Setup">The commands, in order.</param>
/// <param name="Images">The images, each with its tag filled in.</param>
/// <param name="PullTimeoutMinutes">How long the pull step may take.</param>
public sealed record CiPlan(
	IReadOnlyList<KeyValuePair<string, string>> Env,
	IReadOnlyList<string> Setup,
	IReadOnlyList<string> Images,
	int PullTimeoutMinutes)
{
	// A Docker tag: what's read from a file a job may change can't add an image or a line to $GITHUB_OUTPUT.
	private static readonly Regex DockerTag =
		new("^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$", RegexOptions.None, TimeSpan.FromSeconds(1));

	/// <summary>
	///   Plans the steps for the repository at <paramref name="root" />.
	/// </summary>
	/// <param name="root">The repository's root, which each tag's file is relative to.</param>
	/// <param name="ci">
	///   The <c>ci</c> section, already checked by <see cref="WorkshopConfig.Load" />; null plans nothing.
	/// </param>
	/// <returns>
	///   The plan; or <c>Ci.NoTagFile</c> when an image's tag file isn't a file in the repository (a symlink on the way
	///   isn't), <c>Ci.NoTag</c> when the pattern finds nothing in it, and <c>Ci.BadTag</c> when what it finds isn't a
	///   Docker tag.
	/// </returns>
	public static Outcome<CiPlan> For(string root, CiSettings? ci)
	{
		List<string> images = [];
		foreach (PrePullImage image in ci?.PrePull ?? [])
		{
			if (image.Tag is not { } tag)
			{
				images.Add(image.Image);
				continue;
			}

			string path = Path.Combine(root, tag.File);
			if (!File.Exists(path) || PassesASymlink(root, tag.File))
			{
				return Outcome<CiPlan>.Fail(
					"Ci.NoTagFile",
					$"ci.prePull reads {image.Image}'s tag from {tag.File}, "
						+ "which isn't a file in the repository (a symlink isn't).");
			}

			Match? match = FindTag(File.ReadAllText(path), tag.Pattern);
			if (match is null || !match.Success || match.Groups[1].Value.Length == 0)
			{
				return Outcome<CiPlan>.Fail(
					"Ci.NoTag", $"ci.prePull found no tag for {image.Image} in {tag.File} with {tag.Pattern}.");
			}

			if (!DockerTag.IsMatch(match.Groups[1].Value))
			{
				return Outcome<CiPlan>.Fail(
					"Ci.BadTag",
					$"ci.prePull found a tag for {image.Image} in {tag.File} "
						+ "that isn't a Docker tag (letters, digits, _, . and -).");
			}

			images.Add(image.Image.Replace(CiSettings.TagPlaceholder, match.Groups[1].Value, StringComparison.Ordinal));
		}

		return Outcome<CiPlan>.Ok(new CiPlan(
			[.. ci?.Env ?? new Dictionary<string, string>()],
			[.. ci?.Setup ?? []],
			images,
			ci?.PrePullTimeoutMinutes ?? CiSettings.DefaultPrePullTimeoutMinutes));
	}

	// Whether the file, or a folder between the root and it, is a symlink, which could lead out of the repository.
	// A pattern that backtracks past the timeout finds no tag, so CI fails with its code and not a stack trace.
	private static Match? FindTag(string text, string pattern)
	{
		try
		{
			return Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
		}
		catch (RegexMatchTimeoutException)
		{
			return null;
		}
	}

	private static bool PassesASymlink(string root, string file)
	{
		string path = root;
		foreach (string part in file.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
		{
			path = Path.Combine(path, part);
			FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
			if (entry.LinkTarget is not null)
			{
				return true;
			}
		}

		return false;
	}
}
