// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Doctor.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Setup;

/// <summary>
///   Checks that a repository has everything the Workshop needs beyond its files: its config, a <c>Checks</c> job, the
///   clone's hook and test baseline, and on GitHub its labels, merge settings, <c>main</c>'s rules, CodeQL and secrets.
///   With <c>fix</c> it makes what can be made without a person's choice, and only adds but for one value: it creates
///   labels and the <c>Workshop</c> ruleset, turns squash merging and auto-merge on, turns CodeQL's default setup off
///   (the repository runs <c>codeql.yml</c>) and sets the clone's <c>core.hooksPath</c> when it has none. It never
///   changes a ruleset or a hook path that's there, and never touches a secret. The one value it changes is the
///   config's <c>repository</c> when it names another GitHub repository than the clone's <c>origin</c>, as in an app
///   made from a Template, which would have the Gate judge jobs against the Template's <c>main</c>.
/// </summary>
/// <param name="repositoryRoot">The repository's root folder.</param>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="gh">Runs <c>gh</c>.</param>
/// <param name="cloneChecks">
///   Whether to check this clone's hook and test baseline, the config's <c>repository</c> against its
///   <c>origin</c>, and the trusted repositories; <see langword="false" /> on CI, where there's no clone of a
///   person's to check and no gate runs.
/// </param>
/// <param name="trustedRepositories">
///   The repositories the person names in <see cref="TrustedRepositories.Variable" />; none when left out.
/// </param>
public sealed partial class Doctor(
	string repositoryRoot,
	ICommandRunner git,
	ICommandRunner gh,
	bool cloneChecks,
	IReadOnlyCollection<string>? trustedRepositories = null)
{
	/// <summary>
	///   The name of the ruleset <c>--fix</c> creates on <c>main</c>.
	/// </summary>
	public const string RulesetName = "Workshop";

	private const string HooksPath = ".github/hooks";
	private const string ChecksJob = "Checks";
	private const string MilestoneJob = "Milestone";
	private const string LockFile = "factory/tests/Workshop.Tests.Repository/packages.lock.json";
	private const string SeedMarker = "<!-- Seeded by";

	// The start of an origin's URL up to its host, which is matched ignoring case: any scheme and any user.
	private const string GitHubUrlStart = """^(?:[a-zA-Z][a-zA-Z0-9+.-]*://)?(?:[^@/\s]+@)?""";
	private const string GitHubHost = """(?:ssh\.|www\.)?github\.com(?::[0-9]+)?""";

	// The seeded files a person fills in for this repository: each starts with a SeedMarker comment, which goes once
	// it's filled in.
	private static readonly string[] FilledSeeds =
		["CLAUDE.md", "CONTEXT.md", "docs/CODING_STANDARDS.md", ".claude/rules/testing.md", "factory/review.md"];

	private static readonly string[] GitHubChecks = ["labels", "merging", "main rules", "CodeQL", "RELEASE_PR_PAT"];

	// Each rule a job's merge relies on, by what a person reads, with the rule that has it.
	private const string PullRequestsOnly = "pull requests only";
	private const string LinearHistory = "a linear history";
	private const string ChecksRequired = "Checks required";
	private const string MilestoneRequired = "Milestone required";
	private const string UpToDate = "up to date before merging";

	private const string RulesetJson = """
		{
		  "name": "Workshop",
		  "target": "branch",
		  "enforcement": "active",
		  "conditions": { "ref_name": { "include": [ "~DEFAULT_BRANCH" ], "exclude": [] } },
		  "rules": [
		    { "type": "deletion" },
		    { "type": "non_fast_forward" },
		    { "type": "required_linear_history" },
		    { "type": "pull_request", "parameters": {
		      "allowed_merge_methods": [ "squash" ],
		      "dismiss_stale_reviews_on_push": false,
		      "require_code_owner_review": false,
		      "require_last_push_approval": false,
		      "required_approving_review_count": 0,
		      "required_review_thread_resolution": false } },
		    { "type": "required_status_checks", "parameters": {
		      "strict_required_status_checks_policy": true,
		      "required_status_checks": [ { "context": "Checks" }, { "context": "Milestone" } ] } }
		  ]
		}
		""";

	/// <summary>
	///   Runs every check, in a fixed order, and with <paramref name="fix" /> makes what it can.
	/// </summary>
	/// <param name="fix">Whether to make what's missing where no person's choice is needed.</param>
	/// <param name="cancellationToken">Cancels a call to git or GitHub.</param>
	/// <returns>One finding per check.</returns>
	public async Task<IReadOnlyList<DoctorFinding>> ExamineAsync(bool fix, CancellationToken cancellationToken)
	{
		List<DoctorFinding> findings = [];
		Outcome<WorkshopConfig> loaded = WorkshopConfig.Load(Path.Combine(repositoryRoot, "factory", "config.json"));
		WorkshopConfig? config = loaded.Value;
		findings.Add(config is null
			? Missing("config", loaded.Message ?? "it can't be read", "Correct factory/config.json.")
			: Ok("config", "factory/config.json is valid"));
		string? repo = await GitHubRepositoryAsync(cancellationToken).ConfigureAwait(false);
		if (config is not null)
		{
			(DoctorFinding repositoryFinding, string? named) = await RepositoryAsync(config, repo, fix, cancellationToken)
				.ConfigureAwait(false);
			findings.Add(repositoryFinding);
			if (named is not null)
			{
				findings.Add(TrustedRepositoryFinding(named));
			}

			findings.Add(config.HumanPaths.Count > 0
				? Ok("humanPaths", "lists " + Count(config.HumanPaths.Count, "path") + " whose change a person decides on")
				: Missing("humanPaths", "no file's change escalates a job to a person",
					"List the sign-in, access and secrets files in factory/config.json's humanPaths."));
		}

		string workflows = ReadWorkflows();
		bool hasChecksJob = JobPattern(ChecksJob).IsMatch(workflows);
		bool hasMilestoneJob = JobPattern(MilestoneJob).IsMatch(workflows);
		findings.Add(hasChecksJob
			? Ok("Checks job", "a workflow runs the Checks job")
			: Missing("Checks job", "no workflow has a job named Checks, which main's rules require",
				"Name CI's job Checks (the Workshop's .github/workflows/ci.yml does), running factory/checks.sh --merge."));
		findings.Add(File.Exists(Path.Combine(repositoryRoot, LockFile))
			? Ok("lock file", LockFile + " is there")
			: Missing("lock file", LockFile + " isn't there, so a locked restore fails",
				"Run factory/checks.sh once and commit the lock file it writes."));
		findings.Add(Seeds());

		if (cloneChecks)
		{
			findings.Add(await HooksAsync(fix, cancellationToken).ConfigureAwait(false));
			findings.Add(Baseline());
		}
		else
		{
			findings.Add(new DoctorFinding("pre-push hook", DoctorStatus.Skipped, "on CI, a clone's hook doesn't apply"));
			findings.Add(new DoctorFinding("test baseline", DoctorStatus.Skipped, "on CI, a clone's baseline doesn't apply"));
		}

		if (repo is null)
		{
			findings.AddRange(GitHubChecks.Select(
				check => new DoctorFinding(check, DoctorStatus.Skipped, "the origin isn't a GitHub repository")));
			return findings;
		}

		findings.Add(await LabelsAsync(repo, config, fix, cancellationToken).ConfigureAwait(false));
		findings.Add(await MergingAsync(repo, fix, cancellationToken).ConfigureAwait(false));
		findings.Add(await RulesAsync(repo, hasChecksJob, hasMilestoneJob, fix, cancellationToken).ConfigureAwait(false));
		findings.Add(await CodeQlAsync(repo, fix, cancellationToken).ConfigureAwait(false));
		findings.Add(await SecretAsync(repo, "release", "RELEASE_PR_PAT", cancellationToken).ConfigureAwait(false));
		// The Workshop's ci.yml names TEST_ENV in every repository, so a ci section says whether the tests need it.
		if (config?.Ci is { } ci ? ci.TestEnv : workflows.Contains("secrets.TEST_ENV", StringComparison.Ordinal))
		{
			findings.Add(await SecretAsync(repo, "ci", "TEST_ENV", cancellationToken).ConfigureAwait(false));
		}

		return findings;
	}

	// The repository the config names, and the name the Gate reads once this has run. A clone whose config names
	// another GitHub repository than its origin, as an app made from a Template does, has the Gate judge its jobs
	// against that other repository's main; --fix writes the origin's name in its place, changing nothing else. On CI,
	// or with an origin that isn't on GitHub, any well-formed name is taken as it is.
	private async Task<(DoctorFinding Finding, string? Named)> RepositoryAsync(
		WorkshopConfig config, string? origin, bool fix, CancellationToken cancellationToken)
	{
		const string Check = "repository";
		if (config.Repository is not { } named)
		{
			return (Missing(Check, "the Gate refuses every job, as it can't check origin/main against GitHub",
				"Add \"repository\": \"<owner>/<name>\" to factory/config.json, or run apply.sh again, which writes it "
				+ "from the origin."), null);
		}

		if (!cloneChecks || origin is null || string.Equals(named, origin, StringComparison.OrdinalIgnoreCase))
		{
			return (Ok(Check, $"factory/config.json names {named}"), named);
		}

		string detail = $"factory/config.json names {named}, but the origin is {origin}";
		const string Wrong = ", so the Gate checks origin/main against the wrong repository's main";
		if (!WorkshopConfig.IsRepositoryName(origin))
		{
			return (Missing(Check, detail + Wrong,
				$"The origin's {origin} isn't an owner/name factory/config.json takes: set \"repository\" to this "
				+ "repository's by hand."), named);
		}

		if (!fix)
		{
			return (Missing(Check, detail + Wrong,
				$"Run doctor with --fix, or set \"repository\": \"{origin}\" in factory/config.json."), named);
		}

		if (await RenameRepositoryAsync(named, origin, cancellationToken).ConfigureAwait(false))
		{
			return (new DoctorFinding(Check, DoctorStatus.Fixed, $"{detail}: it names {origin} now"), origin);
		}

		return (Missing(Check, detail + Wrong,
			$"factory/config.json doesn't write {named} once as a plain string, so set \"repository\": \"{origin}\" "
			+ "there by hand."), named);
	}

	// Rewrites only the repository's value, leaving the rest of the file as it's written, its key's case and any byte
	// order mark included; false when the text doesn't hold that value exactly once, as a plain string.
	private async Task<bool> RenameRepositoryAsync(string named, string origin, CancellationToken cancellationToken)
	{
		string path = Path.Combine(repositoryRoot, "factory", "config.json");
		byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
		byte[] mark = Encoding.UTF8.GetPreamble();
		bool marked = bytes.AsSpan().StartsWith(mark);
		string text = Encoding.UTF8.GetString(marked ? bytes[mark.Length..] : bytes);
		Regex value = new("((?i:\"repository\")\\s*:\\s*)\"" + Regex.Escape(named) + "\"");
		if (value.Count(text) != 1)
		{
			return false;
		}

		string renamed = value.Replace(text, match => match.Groups[1].Value + $"\"{origin}\"");
		await File.WriteAllTextAsync(path, renamed, new UTF8Encoding(marked), cancellationToken).ConfigureAwait(false);
		return true;
	}

	private async Task<DoctorFinding> HooksAsync(bool fix, CancellationToken cancellationToken)
	{
		const string Check = "pre-push hook";
		CommandResult current = await git.RunAsync(
			["-C", repositoryRoot, "config", "--get", "core.hooksPath"], cancellationToken).ConfigureAwait(false);
		string path = current.ExitCode == 0 ? current.Output.Trim() : string.Empty;
		if (path == HooksPath)
		{
			return Ok(Check, "core.hooksPath is " + HooksPath);
		}

		if (path.Length > 0)
		{
			return Missing(Check, $"core.hooksPath is {path}, so a push skips the Workshop's checks",
				$"Run the Workshop's hook from {path}, or set core.hooksPath to {HooksPath}.");
		}

		const string Unset = "core.hooksPath isn't set, so a push skips factory/checks.sh";
		if (fix)
		{
			CommandResult set = await git.RunAsync(
				["-C", repositoryRoot, "config", "core.hooksPath", HooksPath], cancellationToken).ConfigureAwait(false);
			if (set.ExitCode == 0)
			{
				return new DoctorFinding(Check, DoctorStatus.Fixed, "set core.hooksPath to " + HooksPath);
			}
		}

		return Missing(Check, Unset, $"git config core.hooksPath {HooksPath}");
	}

	private DoctorFinding Seeds()
	{
		const string Check = "seeds";
		string[] unfilled = [.. FilledSeeds.Where(seeded =>
		{
			string path = Path.Combine(repositoryRoot, seeded);
			return File.Exists(path) && File.ReadAllText(path).Contains(SeedMarker, StringComparison.Ordinal);
		})];
		return unfilled.Length == 0
			? Ok(Check, "no seeded file still holds its placeholders")
			: Missing(Check, "still as seeded: " + string.Join(", ", unfilled),
				"Replace each placeholder comment with what holds here, and remove the " + SeedMarker + " comment.");
	}

	private DoctorFinding Baseline()
	{
		const string Check = "test baseline";
		const string Make =
			"Push and fetch main, then run dotnet run --no-launch-profile factory/bin/gate.cs -- --baseline, which counts "
			+ "origin/main.";
		string path = new JobFolders(repositoryRoot).BaselinePath;
		TestBaseline? baseline = null;
		try
		{
			baseline = File.Exists(path)
				? JsonSerializer.Deserialize(JobJson.ReadPlainText(path), WorkshopJson.Default.TestBaseline)
				: null;
		}
		catch (Exception exception) when (exception is JsonException or InvalidDataException)
		{
			// An unreadable baseline, or one that isn't a plain file, is as good as none: the Gate can't compare a branch's
			// tests with it.
		}

		return baseline switch
		{
			null => Missing(Check, "there's no test count for main, so the Gate can't see a branch drop tests", Make),
			{ Tests: <= 0 } => Missing(Check, "main ran no tests: checks.sh found no test project in the solution",
				"Add the test projects to the solution, then: " + Make),
			_ => Ok(Check, Count(baseline.Tests, "test") + " on main"),
		};
	}

	private async Task<string?> GitHubRepositoryAsync(CancellationToken cancellationToken)
	{
		CommandResult origin = await git.RunAsync(["-C", repositoryRoot, "remote", "get-url", "origin"], cancellationToken)
			.ConfigureAwait(false);
		Match match = GitHubOriginPattern().Match(origin.ExitCode == 0 ? origin.Output.Trim() : string.Empty);
		return match.Success ? match.Groups["repo"].Value : null;
	}

	private async Task<DoctorFinding> LabelsAsync(
		string repo, WorkshopConfig? config, bool fix, CancellationToken cancellationToken)
	{
		const string Check = "labels";
		string file = Path.Combine(repositoryRoot, "factory", "labels.tsv");
		if (config is null || !File.Exists(file))
		{
			return Unknown(Check, config is null ? "the config can't be read" : "factory/labels.tsv isn't there");
		}

		CommandResult listed = await gh.RunAsync(
			["label", "list", "--repo", repo, "--limit", "500", "--json", "name", "--jq", ".[].name"], cancellationToken)
			.ConfigureAwait(false);
		if (listed.ExitCode != 0)
		{
			return Unknown(Check, listed.Error.Trim());
		}

		HashSet<string> existing = [.. Lines(listed.Output)];
		List<(string Name, string Color, string Description)> missing =
			[.. WantedLabels(file, config.Labels).Where(label => !existing.Contains(label.Name))];
		if (missing.Count == 0)
		{
			return Ok(Check, "every label the Workshop uses is there");
		}

		if (fix)
		{
			List<string> failed = [];
			foreach ((string name, string color, string description) in missing)
			{
				CommandResult created = await gh.RunAsync(
					["label", "create", name, "--repo", repo, "--color", color, "--description", description],
					cancellationToken).ConfigureAwait(false);
				if (created.ExitCode != 0)
				{
					failed.Add(name);
				}
			}

			if (failed.Count == 0)
			{
				return new DoctorFinding(Check, DoctorStatus.Fixed, "created " + string.Join(", ", missing.Select(label => label.Name)));
			}

			return Missing(Check, "couldn't create " + string.Join(", ", failed), "Create them with gh label create.");
		}

		return Missing(Check, "missing " + string.Join(", ", missing.Select(label => label.Name)),
			"Run doctor with --fix, or create them with gh label create.");
	}

	// factory/labels.tsv: name, color and description, tab-separated. labels.<key> is that key of the config's labels.
	private static IEnumerable<(string Name, string Color, string Description)> WantedLabels(string file, WorkshopLabels labels)
	{
		foreach (string line in File.ReadLines(file))
		{
			string[] parts = line.Split('\t');
			if (line.StartsWith('#', StringComparison.Ordinal) || parts.Length < 3)
			{
				continue;
			}

			string? name = parts[0] switch
			{
				"labels.queue" => labels.Queue,
				"labels.inProgress" => labels.InProgress,
				"labels.needsInfo" => labels.NeedsInfo,
				"labels.needsHuman" => labels.NeedsHuman,
				{ } other when other.StartsWith("labels.", StringComparison.Ordinal) => null,
				{ } other => other,
			};
			if (name is not null)
			{
				yield return (name, parts[1], parts[2]);
			}
		}
	}

	private async Task<DoctorFinding> MergingAsync(string repo, bool fix, CancellationToken cancellationToken)
	{
		const string Check = "merging";
		CommandResult read = await gh.RunAsync(["api", $"repos/{repo}"], cancellationToken).ConfigureAwait(false);
		if (read.ExitCode != 0)
		{
			return Unknown(Check, read.Error.Trim());
		}

		using JsonDocument settings = JsonDocument.Parse(read.Output);
		bool? squash = Flag(settings.RootElement, "allow_squash_merge");
		bool? autoMerge = Flag(settings.RootElement, "allow_auto_merge");
		if (squash is null || autoMerge is null)
		{
			return Unknown(Check, "the token can't see the merge settings; they need a repository admin");
		}

		List<string> off = [];
		if (squash == false)
		{
			off.Add("squash merging");
		}

		if (autoMerge == false)
		{
			off.Add("auto-merge");
		}

		if (off.Count == 0)
		{
			return Ok(Check, "squash merging and auto-merge are on");
		}

		string detail = string.Join(" and ", off) + " off";
		if (fix)
		{
			CommandResult turned = await gh.RunAsync(
				["api", "-X", "PATCH", $"repos/{repo}", "-F", "allow_squash_merge=true", "-F", "allow_auto_merge=true"],
				cancellationToken).ConfigureAwait(false);
			if (turned.ExitCode == 0)
			{
				return new DoctorFinding(Check, DoctorStatus.Fixed, "turned on " + string.Join(" and ", off));
			}

			detail += $" ({turned.Error.Trim()})";
		}

		return Missing(Check, detail, "Turn them on in Settings, General, Pull Requests, or run doctor with --fix.");
	}

	private async Task<DoctorFinding> RulesAsync(
		string repo, bool hasChecksJob, bool hasMilestoneJob, bool fix, CancellationToken cancellationToken)
	{
		const string Check = "main rules";
		CommandResult read = await gh.RunAsync(["api", $"repos/{repo}/rules/branches/main"], cancellationToken)
			.ConfigureAwait(false);
		if (read.ExitCode != 0)
		{
			return Unknown(Check, read.Error.Trim());
		}

		List<string> missing = MissingRules(read.Output);
		if (missing.Count == 0)
		{
			return Ok(Check, "main takes pull requests only, with Checks and Milestone passing on an up-to-date branch");
		}

		string detail = "main lacks " + string.Join(", ", missing);
		if (!hasChecksJob)
		{
			return Missing(Check, detail, "Add the Checks job first: a rule requiring it would stop every merge.");
		}

		if (!hasMilestoneJob)
		{
			return Missing(Check, detail, "Add the Milestone job first (apply.sh copies .github/workflows/milestone.yml): "
				+ "a rule requiring it would stop every merge.");
		}

		// Rules from before the Milestone check, which --fix never changes: a person adds it to the ruleset.
		if (missing is [MilestoneRequired])
		{
			return Missing(Check, detail,
				"Add Milestone to the required checks of the ruleset that requires Checks, in Settings, Rules, Rulesets: "
				+ "doctor never changes a ruleset that's there.");
		}

		if (!fix)
		{
			return Missing(Check, detail, $"Run doctor with --fix to add the {RulesetName} ruleset.");
		}

		CommandResult rulesets = await gh.RunAsync(["api", $"repos/{repo}/rulesets"], cancellationToken).ConfigureAwait(false);
		if (rulesets.ExitCode != 0)
		{
			return Unknown(Check, detail + "; " + rulesets.Error.Trim());
		}

		using (JsonDocument listed = JsonDocument.Parse(rulesets.Output))
		{
			if (listed.RootElement.EnumerateArray().Any(ruleset => Text(ruleset, "name") == RulesetName))
			{
				return Missing(Check, detail,
					$"The {RulesetName} ruleset is there but changed: correct it in Settings, Rules, Rulesets.");
			}
		}

		string payload = Path.GetTempFileName();
		try
		{
			await File.WriteAllTextAsync(payload, RulesetJson, cancellationToken).ConfigureAwait(false);
			CommandResult created = await gh.RunAsync(
				["api", "-X", "POST", $"repos/{repo}/rulesets", "--input", payload], cancellationToken).ConfigureAwait(false);
			return created.ExitCode == 0
				? new DoctorFinding(Check, DoctorStatus.Fixed, $"added the {RulesetName} ruleset: " + string.Join(", ", missing))
				: Missing(Check, $"{detail} ({created.Error.Trim()})", "Add the ruleset in Settings, Rules, Rulesets.");
		}
		finally
		{
			File.Delete(payload);
		}
	}

	// GitHub's rules for a branch, from every ruleset that applies to it.
	private static List<string> MissingRules(string json)
	{
		using JsonDocument rules = JsonDocument.Parse(json);
		List<JsonElement> all = [.. rules.RootElement.EnumerateArray()];
		bool Has(string type) => all.Any(rule => Text(rule, "type") == type);
		List<JsonElement> Requiring(string job) => [.. all.Where(rule => Text(rule, "type") == "required_status_checks"
			&& rule.TryGetProperty("parameters", out JsonElement parameters)
			&& parameters.TryGetProperty("required_status_checks", out JsonElement contexts)
			&& contexts.EnumerateArray().Any(context => Text(context, "context") == job))];
		List<JsonElement> checks = Requiring(ChecksJob);

		List<string> missing = [];
		if (!Has("pull_request"))
		{
			missing.Add(PullRequestsOnly);
		}

		if (!Has("required_linear_history"))
		{
			missing.Add(LinearHistory);
		}

		if (checks.Count == 0)
		{
			missing.Add(ChecksRequired);
		}
		else if (!checks.Any(rule => Flag(rule.GetProperty("parameters"), "strict_required_status_checks_policy") == true))
		{
			missing.Add(UpToDate);
		}

		if (Requiring(MilestoneJob).Count == 0)
		{
			missing.Add(MilestoneRequired);
		}

		return missing;
	}

	private async Task<DoctorFinding> CodeQlAsync(string repo, bool fix, CancellationToken cancellationToken)
	{
		const string Check = "CodeQL";
		CommandResult read = await gh.RunAsync(["api", $"repos/{repo}/code-scanning/default-setup"], cancellationToken)
			.ConfigureAwait(false);
		if (read.ExitCode != 0)
		{
			return Unknown(Check, read.Error.Trim());
		}

		using JsonDocument setup = JsonDocument.Parse(read.Output);
		if (Text(setup.RootElement, "state") != "configured")
		{
			return Ok(Check, "default setup is off, so codeql.yml scans");
		}

		const string On = "default setup is on, so codeql.yml's uploads are refused";
		if (fix)
		{
			CommandResult turned = await gh.RunAsync(
				["api", "-X", "PATCH", $"repos/{repo}/code-scanning/default-setup", "-f", "state=not-configured"],
				cancellationToken).ConfigureAwait(false);
			if (turned.ExitCode == 0)
			{
				return new DoctorFinding(Check, DoctorStatus.Fixed, "turned default setup off");
			}
		}

		return Missing(Check, On, "Turn it off in Settings, Code security, or run doctor with --fix.");
	}

	private async Task<DoctorFinding> SecretAsync(
		string repo, string environment, string secret, CancellationToken cancellationToken)
	{
		string set = $"Set it: gh secret set {secret} --env {environment}.";
		CommandResult read = await gh.RunAsync(
			["api", $"repos/{repo}/environments/{environment}/secrets"], cancellationToken).ConfigureAwait(false);
		if (read.ExitCode != 0)
		{
			return read.Error.Contains("HTTP 404", StringComparison.Ordinal)
				? Missing(secret, $"there's no {environment} environment", $"Create it, then: {set}")
				: Unknown(secret, read.Error.Trim());
		}

		using JsonDocument secrets = JsonDocument.Parse(read.Output);
		bool found = secrets.RootElement.TryGetProperty("secrets", out JsonElement list)
			&& list.EnumerateArray().Any(entry => Text(entry, "name") == secret);
		return found
			? Ok(secret, $"set in the {environment} environment")
			: Missing(secret, $"not set in the {environment} environment", set);
	}

	private string ReadWorkflows()
	{
		string folder = Path.Combine(repositoryRoot, ".github", "workflows");
		return Directory.Exists(folder)
			? string.Join('\n', Directory.EnumerateFiles(folder)
				.Where(file => file.EndsWith(".yml", StringComparison.Ordinal) || file.EndsWith(".yaml", StringComparison.Ordinal))
				.Order(StringComparer.Ordinal)
				.Select(File.ReadAllText))
			: string.Empty;
	}

	private static string[] Lines(string text)
	{
		return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private static string? Text(JsonElement element, string property)
	{
		return element.ValueKind == JsonValueKind.Object
			&& element.TryGetProperty(property, out JsonElement value)
			&& value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
	}

	private static bool? Flag(JsonElement element, string property)
	{
		return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value)
			? value.ValueKind switch
			{
				JsonValueKind.True => true,
				JsonValueKind.False => false,
				_ => null,
			}
			: null;
	}

	private static string Count(int count, string noun)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");
	}

	private static DoctorFinding Ok(string check, string detail)
	{
		return new DoctorFinding(check, DoctorStatus.Ok, detail);
	}

	// Whether the person vouches for the repository the config names, which the gate needs before it judges a job.
	private DoctorFinding TrustedRepositoryFinding(string repository)
	{
		if (!cloneChecks)
		{
			return new DoctorFinding("trusted repository", DoctorStatus.Skipped, "on CI, no gate runs");
		}

		return TrustedRepositories.Contains(trustedRepositories ?? [], repository)
			? Ok("trusted repository", $"{TrustedRepositories.Variable} lists {repository}")
			: Missing("trusted repository",
				$"the Gate refuses every job, as {TrustedRepositories.Variable} doesn't list {repository}",
				$"Add {repository} to {TrustedRepositories.Variable} in your shell's profile (owner/name, separated by "
				+ "spaces), if it's this repository.");
	}

	private static DoctorFinding Missing(string check, string detail, string fix)
	{
		return new DoctorFinding(check, DoctorStatus.Missing, detail, fix);
	}

	private static DoctorFinding Unknown(string check, string detail)
	{
		return new DoctorFinding(check, DoctorStatus.Unknown, "couldn't check: " + detail);
	}

	// A job of that name: the name GitHub reports its check run under, which main's rules require. Only an indented
	// name is a job's: the workflow's own, at the start of the line, isn't reported as a check.
	private static Regex JobPattern(string job)
	{
		return new Regex($"""^[ \t]+name:[ \t]*["']?{Regex.Escape(job)}["']?[ \t]*\r?$""", RegexOptions.Multiline);
	}

	// github.com, ssh.github.com or www.github.com as the URL's host: after the scheme and any user, with any port, or
	// before the colon of scp-like syntax.
	[GeneratedRegex(GitHubUrlStart + "(?i:" + GitHubHost + ")" + """[:/](?<repo>[^/\s]+/[^/\s]+?)(?:\.git)?/?$""")]
	private static partial Regex GitHubOriginPattern();
}
