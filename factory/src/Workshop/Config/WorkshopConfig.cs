// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorkshopConfig.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;

using Workshop.Jobs;

namespace Workshop.Config;

/// <summary>
///   The Workshop's settings, read from <c>factory/config.json</c>.
/// </summary>
/// <param name="Concurrency">How many jobs may be active at once.</param>
/// <param name="MaxBuildRounds">How many build rounds a job gets before a person is asked.</param>
/// <param name="Labels">The issue labels.</param>
/// <param name="ProtectedPaths">
///   Globs of the paths a job changes only when intake names the file or <see cref="GateSettings.JobsMayAddFiles" />
///   lets the job add it, and then only after a person's review, unless <paramref name="PersonReviewsProtected" /> is
///   <see langword="false" />.
/// </param>
/// <param name="HumanPaths">
///   Globs of the paths whose change a person decides on: a job that changes one is escalated at Approve, unless
///   <paramref name="PersonReviewsProtected" /> is <see langword="false" />, where the approver judges it.
/// </param>
/// <param name="Routing">Which model each reviewer, the spec-writer, the spec reviewer and the builder run on.</param>
/// <param name="Browser">Each job's ports and the Palettes of its screenshots.</param>
/// <param name="Gate">The Gate's line limit and folders; left out, <see cref="GateSettings.Default" />.</param>
/// <param name="Dashboard">The dashboard's port, when it isn't 5090; optional.</param>
/// <param name="UiPaths">
///   Globs of the paths a person sees, beyond the pages: a job that changes one gets the UX and UI reviewers, whatever
///   intake said; optional.
/// </param>
/// <param name="Ci">What this repository's CI needs beyond the Workshop's <c>ci.yml</c>; optional.</param>
/// <param name="Repository">
///   The repository's <c>owner/name</c> on GitHub, whose <c>main</c> the Gate checks the local <c>origin/main</c>
///   against; <c>apply.sh</c> writes it from the origin. Left out, the Gate refuses every job.
/// </param>
/// <param name="Queue">How <c>job.cs next</c> picks an issue; left out, <see cref="QueueSettings.Default" />.</param>
/// <param name="Stall">
///   How long a job may sit at Intake, Spec or Build before <c>job.cs list</c> marks it stalled; left out,
///   <see cref="StallSettings.Default" />.
/// </param>
/// <param name="PersonReviewsProtected">
///   Whether a person reviews a Workshop job's protected and <c>humanPaths</c> changes: the Gate holds the push of the
///   first for a go-ahead, and the second stop the job at Approve. Left out, it's <see langword="true" />. With
///   <see langword="false" />, the reviewers and the approver judge them instead. A value that isn't <c>true</c> or
///   <c>false</c> is refused.
/// </param>
/// <param name="ReadInFull">
///   The files <c>/workshop</c> has the spec-writer, the spec reviewer, the builder and the code, security, UI and UX
///   reviewers read in full before they work, as paths from the repository's root; optional. <c>job.cs files</c> hands
///   them over. A blank entry is refused, and so is one that starts with <c>~</c>, a slash, a backslash or a drive
///   letter or has a <c>..</c> part, whatever spaces stand at its ends, and one that holds a line break, a hidden
///   character, <c>&lt;</c> or <c>&gt;</c>.
/// </param>
public sealed record WorkshopConfig(
	int Concurrency,
	int MaxBuildRounds,
	WorkshopLabels Labels,
	IReadOnlyList<string> ProtectedPaths,
	IReadOnlyList<string> HumanPaths,
	ReviewRouting Routing,
	BrowserSettings Browser,
	GateSettings? Gate = null,
	DashboardSettings? Dashboard = null,
	IReadOnlyList<string>? UiPaths = null,
	CiSettings? Ci = null,
	string? Repository = null,
	QueueSettings? Queue = null,
	StallSettings? Stall = null,
	bool PersonReviewsProtected = true,
	IReadOnlyList<string>? ReadInFull = null)
{
	/// <summary>
	///   The queue's settings: <see cref="Queue" />, or <see cref="QueueSettings.Default" /> when it's left out.
	/// </summary>
	public QueueSettings QueueRules => Queue ?? QueueSettings.Default;

	/// <summary>
	///   The stall check's settings: <see cref="Stall" />, or <see cref="StallSettings.Default" /> when it's left out.
	/// </summary>
	public StallSettings StallRules => Stall ?? StallSettings.Default;

	/// <summary>The port the dashboard serves on when <c>dashboard</c> sets none.</summary>
	public const int DefaultDashboardPort = 5090;

	/// <summary>The Gate's settings: <see cref="Gate" />, or <see cref="GateSettings.Default" /> when it's left out.</summary>
	public GateSettings GateRules => Gate ?? GateSettings.Default;

	/// <summary>The paths a person sees: <see cref="UiPaths" />, or none when it's left out.</summary>
	public IReadOnlyList<string> UiPathRules => UiPaths ?? [];

	/// <summary>
	///   The files some agents read in full before they work: <see cref="ReadInFull" />, or none when it's left out.
	/// </summary>
	public IReadOnlyList<string> ReadInFullFiles => ReadInFull ?? [];

	private const string IssueMustNameProblem = "gate.issueMustName needs a list of non-empty globs";

	// The aliases the agent runner accepts for a model.
	private static readonly string[] ModelAliases = ["haiku", "sonnet", "opus", "fable"];

	// The risks intake can give a job, as config.json names them.
	private static readonly string[] RiskNames = ["low", "medium", "high"];

	/// <summary>
	///   Gets the port <c>dashboard.cs --serve</c> uses when given none: <c>dashboard.port</c>, or 5090 without it.
	/// </summary>
	public int DashboardPort => Dashboard?.Port ?? DefaultDashboardPort;

	/// <summary>
	///   Whether <paramref name="name" /> is a GitHub repository's <c>owner/name</c>, safe to put in an API path.
	/// </summary>
	/// <param name="name">The name to check.</param>
	/// <returns>
	///   Whether it's an owner of letters, digits and dashes, a slash, and a name that may also have dots and _.
	/// </returns>
	public static bool IsRepositoryName(string name)
	{
		ArgumentNullException.ThrowIfNull(name);
		return name.Split('/') is [string owner, string repository]
			&& owner.Length > 0 && owner.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
			&& repository.Length > 0 && repository is not ("." or "..")
			&& repository.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
	}

	/// <summary>
	///   Reads and checks the settings in <paramref name="path" />.
	/// </summary>
	/// <param name="path">The path of the config file.</param>
	/// <returns>The settings, or <c>Config.Missing</c> or <c>Config.Invalid</c>.</returns>
	public static Outcome<WorkshopConfig> Load(string path)
	{
		if (!File.Exists(path))
		{
			return Outcome<WorkshopConfig>.Fail("Config.Missing", $"There's no Workshop config at {path}.");
		}

		return Read(File.ReadAllBytes(path), path);
	}

	// The same for a file's bytes already read, so what was judged is what is loaded: path only names it in a refusal.
	internal static Outcome<WorkshopConfig> Read(byte[] content, string path)
	{
		WorkshopConfig? config;
		bool nullByIssue;
		try
		{
			using StreamReader reader = new(new MemoryStream(content));
			string json = reader.ReadToEnd();
			config = JsonSerializer.Deserialize(json, WorkshopJson.Default.WorkshopConfig);
			nullByIssue = HasNullIssueMustName(json);
		}
		catch (JsonException exception)
		{
			return Outcome<WorkshopConfig>.Fail("Config.Invalid", $"{path} isn't valid JSON: {exception.Message}");
		}

		string? problem = config is null ? "it's empty" : nullByIssue ? IssueMustNameProblem : FindProblem(config);
		return problem is null && config is not null
			? Outcome<WorkshopConfig>.Ok(config)
			: Outcome<WorkshopConfig>.Fail("Config.Invalid", $"{path} is invalid: {problem}.");
	}

	// The loaded settings can't tell a null list from one left out, and a null read as none would keep nothing of the
	// repository's own back.
	private static bool HasNullIssueMustName(string json)
	{
		using JsonDocument document = JsonDocument.Parse(json);
		return Member(Member(document.RootElement, "gate"), "issueMustName")?.ValueKind == JsonValueKind.Null;
	}

	// The member as the loader reads it: in any letter case, and the last of the ones that share the name.
	private static JsonElement? Member(JsonElement? parent, string name)
	{
		return parent is { ValueKind: JsonValueKind.Object } members
			? members.EnumerateObject()
				.Where(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
				.Select(member => (JsonElement?)member.Value)
				.LastOrDefault()
			: null;
	}

	private static string? FindProblem(WorkshopConfig config)
	{
		// Deserialization leaves a missing member null whatever its declared type, so each is checked here.
		if (config.Concurrency < 1)
		{
			return "concurrency must be at least 1";
		}

		if (config.MaxBuildRounds < 1)
		{
			return "maxBuildRounds must be at least 1";
		}

		if (config.Repository is { } repository && !IsRepositoryName(repository))
		{
			return "repository needs the GitHub repository's owner/name, such as \"owner/app\"";
		}

		if (config.Labels is null
			|| string.IsNullOrWhiteSpace(config.Labels.Queue)
			|| string.IsNullOrWhiteSpace(config.Labels.InProgress)
			|| string.IsNullOrWhiteSpace(config.Labels.NeedsInfo)
			|| string.IsNullOrWhiteSpace(config.Labels.NeedsHuman))
		{
			return "labels needs queue, inProgress, needsInfo and needsHuman";
		}

		if (config.Labels.Exclusive is not null && config.Labels.Exclusive.Any(string.IsNullOrWhiteSpace))
		{
			return "labels.exclusive needs a list of non-empty labels";
		}

		if (config.Gate is not null && config.Gate.MaxLineWidth < 0)
		{
			return "gate.maxLineWidth must be 0 (off) or more";
		}

		if (config.Stall is { MarginPercent: < 0 })
		{
			return "stall.marginPercent must be 0 or more";
		}

		if (config.Stall is { FloorMinutes: < 0 })
		{
			return "stall.floorMinutes must be 0 or more";
		}

		if (config.Gate?.CodeFolders is { } code && !AreFolders(code))
		{
			return "gate.codeFolders needs a list of folders, each ending in /";
		}

		if (config.Gate?.TestFolders is { } tests && !AreFolders(tests))
		{
			return "gate.testFolders needs a list of folders, each ending in /";
		}

		if (config.Gate?.IssueMustName is { } byIssue && byIssue.Any(string.IsNullOrWhiteSpace))
		{
			return IssueMustNameProblem;
		}

		if (config.ProtectedPaths is null)
		{
			return "protectedPaths is missing";
		}

		if (config.HumanPaths is null || config.HumanPaths.Any(string.IsNullOrWhiteSpace))
		{
			return "humanPaths needs a list of non-empty globs";
		}

		if (config.UiPaths is { } uiPaths && uiPaths.Any(string.IsNullOrWhiteSpace))
		{
			return "uiPaths needs a list of non-empty globs";
		}

		if (config.ReadInFull is { } readInFull && readInFull.Any(string.IsNullOrWhiteSpace))
		{
			return "readInFull needs a list of non-empty paths";
		}

		if (config.ReadInFull is { } listed && !listed.All(IsSafeInPrompt))
		{
			return "readInFull needs paths inside the repository: none may start with ~, a slash, a backslash or a drive "
				+ "letter, have a .. part, or hold a line break, a hidden character, < or >";
		}

		ReviewRouting? routing = config.Routing;
		string?[] models = routing?.Code is null
			? []
			: [routing.Code.Low, routing.Code.Medium, routing.Code.High, routing.Security, routing.Ux, routing.Ui];
		if (routing is null || models.Length == 0 || models.Any(model => !ModelAliases.Contains(model)))
		{
			return $"routing needs code (low, medium, high), security, ux and ui, each one of {string.Join(", ", ModelAliases)}";
		}

		if (routing.Builder is { } builder
			&& !new[] { builder.Low, builder.Medium, builder.High }.All(model => ModelAliases.Contains(model)))
		{
			return $"routing.builder needs low, medium and high, each one of {string.Join(", ", ModelAliases)}";
		}

		// Two different models, so whichever one wrote a job's spec, the other is left to review it.
		if (routing.SpecReview is { } review
			&& (!ModelAliases.Contains(review.Model)
				|| !ModelAliases.Contains(review.Alternate)
				|| review.Model == review.Alternate))
		{
			return "routing.specReview needs a model and a different alternate, each one of "
				+ string.Join(", ", ModelAliases);
		}

		return FindSpecProblem(routing.Spec) ?? FindBrowserProblem(config.Browser)
			?? (config.Dashboard is { Port: < 1024 or > 65535 } ? "dashboard needs port (1024 to 65535)" : null)
			?? config.Ci?.FindProblem();
	}

	// An entry goes into an agent's prompt, on a line of its own between <files> and </files>. This judges its text
	// alone, on every system the same: it neither names a place outside the repository nor breaks out of that block. The
	// spaces at its ends can't hide what it starts with or a .. part. It never looks at the disk: whether a link leads an
	// entry out of the repository is judged where the list is handed over, by job.cs files.
	private static bool IsSafeInPrompt(string file)
	{
		string path = file.Trim();
		return path[0] is not ('~' or '/' or '\\')
			&& !(path.Length > 1 && char.IsAsciiLetter(path[0]) && path[1] == ':')
			&& !path.Replace('\\', '/').Split('/').Contains("..")
			&& !HiddenText.IsIn(file)
			&& !file.Contains('<', StringComparison.Ordinal)
			&& !file.Contains('>', StringComparison.Ordinal);
	}

	// An empty list would switch the rules off, and a folder without its slash would also match src.old/ or tests-data/.
	private static bool AreFolders(IReadOnlyList<string> folders)
	{
		return folders.Count > 0
			&& folders.All(folder => !string.IsNullOrWhiteSpace(folder) && folder.EndsWith('/', StringComparison.Ordinal) && folder.Trim() == folder);
	}

	private static string? FindSpecProblem(SpecRouting? spec)
	{
		bool valid = spec is not null
			&& ModelAliases.Contains(spec.Default)
			&& spec.Overrides is not null
			&& spec.Overrides.All(rule => rule is not null
				&& JobKinds.Parse(rule.Kind) is not null
				&& RiskNames.Contains(rule.Risk)
				&& ModelAliases.Contains(rule.Model));
		return valid
			? null
			: "routing needs spec: a default model and overrides, each with a kind (feature, change, fix, refactor or test-fix), "
				+ $"a risk (low, medium or high) and a model, each model one of {string.Join(", ", ModelAliases)}";
	}

	private static string? FindBrowserProblem(BrowserSettings? browser)
	{
		// Ports below 1024 need privileges, and each job needs a port for the builder, the UX and the UI reviewer.
		if (browser is null || browser.PortBase is < 1024 or > 65535 || browser.PortStride < 3)
		{
			return "browser needs portBase (1024 to 65535) and portStride (at least 3)";
		}

		// A Palette name becomes a cookie value and part of a file name, so it's letters only.
		if (browser.Palettes is null
			|| browser.Palettes.Count == 0
			|| browser.Palettes.Any(palette => string.IsNullOrEmpty(palette) || !palette.All(char.IsAsciiLetterLower)))
		{
			return "browser needs palettes: one or more lowercase names, such as blue";
		}

		if (browser.Preview is not { } preview)
		{
			return null;
		}

		if (string.IsNullOrWhiteSpace(preview.Project)
			|| preview.PagesFolder is null
			|| !AreFolders([preview.PagesFolder])
			|| (preview.FeaturesFolder is not null && !AreFolders([preview.FeaturesFolder]))
			|| !preview.AlertPages.All(route => route is { Length: > 0 } && route[0] == '/'))
		{
			return "browser.preview needs project, pagesFolder (ending in /), and featuresFolder ending in / and alertRoutes "
				+ "starting with / when they're given";
		}

		// The buttons are the repository's own, so a page with alerts and no button to bring one up can't be shot.
		if (preview.AlertPages.Count > 0 && !preview.Clicks.IsValid())
		{
			return "browser.preview with alertRoutes needs alerts: changeFailed or reloadFailed, or both, each the name of "
				+ "the button that brings that alert up, as a regular expression";
		}

		// Each state names its page, its own file name and the control that opens it, which the Workshop can't guess.
		return preview.Opens.All(open => open is not null && open.IsValid())
			&& preview.Opens.DistinctBy(open => (open.Route, open.State)).Count() == preview.Opens.Count
			? null
			: "browser.preview.openStates needs, in each entry, a route starting with /, a state of lowercase words "
				+ "joined by hyphens, the control that opens it as a regular expression, and a width from "
				+ $"{OpenState.MinWidth} to {OpenState.MaxWidth}; no two entries name the same route and state";
	}
}

/// <summary>
///   How long a job may sit at Intake, Spec or Build before <c>job.cs list</c> marks it stalled: the Stage's longest
///   finished run, plus <paramref name="MarginPercent" /> percent of it, never under <paramref name="FloorMinutes" />.
/// </summary>
/// <param name="MarginPercent">The percent added to the longest finished run.</param>
/// <param name="FloorMinutes">The shortest limit, in minutes, and a Stage's limit before any run finished.</param>
public sealed record StallSettings(int MarginPercent = 20, int FloorMinutes = 5)
{
	/// <summary>Gets the settings used when <c>stall</c> is left out.</summary>
	public static StallSettings Default { get; } = new();
}
