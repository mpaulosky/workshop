// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CiSettings.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.RegularExpressions;

namespace Workshop.Config;

/// <summary>
///   What one repository's CI needs beyond the Workshop's <c>ci.yml</c>, which is the same in every repository:
///   <c>ci.cs</c> reads it before <c>Run checks</c> (factory/docs/workshop.md, "CI").
/// </summary>
/// <param name="Env">Environment variables every later step gets, such as one a test host needs.</param>
/// <param name="Setup">
///   Shell commands run, in order, before the checks, such as a script that puts a tool on PATH.
/// </param>
/// <param name="PrePull">
///   Docker images pulled in their own step, so a stuck registry fails there and not in a test.
/// </param>
/// <param name="PrePullTimeoutMinutes">
///   How long that step may take; left out, <see cref="DefaultPrePullTimeoutMinutes" />.
/// </param>
/// <param name="TestEnv">
///   Whether the tests need the <c>TEST_ENV</c> secret, so the doctor checks the <c>ci</c> environment has it.
/// </param>
public sealed record CiSettings(
	IReadOnlyDictionary<string, string>? Env = null,
	IReadOnlyList<string>? Setup = null,
	IReadOnlyList<PrePullImage>? PrePull = null,
	int? PrePullTimeoutMinutes = null,
	bool TestEnv = false)
{
	/// <summary>The pull step's timeout when <see cref="PrePullTimeoutMinutes" /> is left out.</summary>
	public const int DefaultPrePullTimeoutMinutes = 10;

	/// <summary>
	///   The longest the pull step may be given: half the Checks job's 30 minutes, leaving the rest to the checks.
	/// </summary>
	public const int MaxPrePullTimeoutMinutes = 15;

	/// <summary>The placeholder in <see cref="PrePullImage.Image" /> that its tag replaces.</summary>
	public const string TagPlaceholder = "{tag}";

	private static readonly Regex EnvName = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.None, TimeSpan.FromSeconds(1));

	/// <summary>
	///   What's wrong with the settings, or <see langword="null" /> when they can be used.
	/// </summary>
	/// <returns>The problem, worded to follow "is invalid: ".</returns>
	public string? FindProblem()
	{
		if (Env is not null && Env.Any(pair => !EnvName.IsMatch(pair.Key) || pair.Value is null || IsMultiline(pair.Value)))
		{
			return "ci.env needs names of letters, digits and _ (not starting with a digit), each with a one-line value";
		}

		if (Env is not null && Env.Keys.Any(IsRunnersOwn))
		{
			return "ci.env can't set NODE_OPTIONS or a GITHUB_ or RUNNER_ name: the runner refuses or ignores them";
		}

		if (Setup is not null && Setup.Any(command => string.IsNullOrWhiteSpace(command) || IsMultiline(command)))
		{
			return "ci.setup needs a list of one-line commands";
		}

		if (PrePull is not null && !PrePull.All(image => image is not null && image.IsValid()))
		{
			return "ci.prePull needs images without spaces, each with {tag} exactly when it has a tag: a file in the "
				+ "repository and a regular expression whose first group is the tag";
		}

		return PrePullTimeoutMinutes is < 1 or > MaxPrePullTimeoutMinutes
			? $"ci.prePullTimeoutMinutes must be 1 to {MaxPrePullTimeoutMinutes}"
			: null;
	}

	private static bool IsRunnersOwn(string name) =>
		name.Equals("NODE_OPTIONS", StringComparison.OrdinalIgnoreCase)
		|| name.StartsWith("GITHUB_", StringComparison.OrdinalIgnoreCase)
		|| name.StartsWith("RUNNER_", StringComparison.OrdinalIgnoreCase);

	private static bool IsMultiline(string text) =>
		text.Contains('\n', StringComparison.Ordinal) || text.Contains('\r', StringComparison.Ordinal);
}

/// <summary>
///   A Docker image CI pulls before the checks.
/// </summary>
/// <param name="Image">
///   The image, such as <c>redis:8</c>; with a <paramref name="Tag" />, <c>{tag}</c> marks where it goes.
/// </param>
/// <param name="Tag">Where the tag is read from, so the image follows the version the tests use; optional.</param>
public sealed record PrePullImage(string Image, ImageTag? Tag = null)
{
	/// <summary>Whether the image can be pulled as given.</summary>
	/// <returns><c>true</c> when it's usable.</returns>
	public bool IsValid()
	{
		if (string.IsNullOrWhiteSpace(Image) || Image.Any(char.IsWhiteSpace))
		{
			return false;
		}

		bool placeholder = Image.Contains(CiSettings.TagPlaceholder, StringComparison.Ordinal);
		return Tag is null ? !placeholder : placeholder && Tag.IsValid();
	}
}

/// <summary>
///   Where an image's tag is read from: the first group of <paramref name="Pattern" />'s first match in
///   <paramref name="File" />.
/// </summary>
/// <param name="File">A file in the repository, relative to its root, such as <c>Directory.Packages.props</c>.</param>
/// <param name="Pattern">A regular expression with at least one group.</param>
public sealed record ImageTag(string File, string Pattern)
{
	/// <summary>Whether the file is inside the repository and the pattern has a group.</summary>
	/// <returns><c>true</c> when it's usable.</returns>
	public bool IsValid()
	{
		if (string.IsNullOrWhiteSpace(File)
			|| Path.IsPathRooted(File)
			|| File.Replace('\\', '/').Split('/').Contains("..")
			|| string.IsNullOrEmpty(Pattern))
		{
			return false;
		}

		try
		{
			return new Regex(Pattern, RegexOptions.None, TimeSpan.FromSeconds(1)).GetGroupNumbers().Length > 1;
		}
		catch (ArgumentException)
		{
			return false;
		}
	}
}
