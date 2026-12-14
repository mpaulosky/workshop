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
	/// <summary>
	///   Plans the steps for the repository at <paramref name="root" />.
	/// </summary>
	/// <param name="root">The repository's root, which each tag's file is relative to.</param>
	/// <param name="ci">The <c>ci</c> section, already checked by <see cref="WorkshopConfig.Load" />; null plans nothing.</param>
	/// <returns>The plan, or <c>Ci.NoTagFile</c> or <c>Ci.NoTag</c> when an image's tag can't be read.</returns>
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
			if (!File.Exists(path))
			{
				return Outcome<CiPlan>.Fail(
					"Ci.NoTagFile", $"ci.prePull reads {image.Image}'s tag from {tag.File}, which isn't there.");
			}

			Match match = Regex.Match(File.ReadAllText(path), tag.Pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
			if (!match.Success || match.Groups[1].Value.Length == 0)
			{
				return Outcome<CiPlan>.Fail(
					"Ci.NoTag", $"ci.prePull found no tag for {image.Image} in {tag.File} with {tag.Pattern}.");
			}

			images.Add(image.Image.Replace(CiSettings.TagPlaceholder, match.Groups[1].Value, StringComparison.Ordinal));
		}

		return Outcome<CiPlan>.Ok(new CiPlan(
			[.. ci?.Env ?? new Dictionary<string, string>()],
			[.. ci?.Setup ?? []],
			images,
			ci?.PrePullTimeoutMinutes ?? CiSettings.DefaultPrePullTimeoutMinutes));
	}
}
