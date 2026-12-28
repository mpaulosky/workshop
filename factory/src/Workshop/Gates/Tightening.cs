// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Tightening.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Workshop.Gates;

/// <summary>
///   What the tightening check made of one protected file a job changed, for the person who reads the change. It's
///   advisory: no verdict fails a job, holds or releases a push, or skips a person.
/// </summary>
/// <param name="Path">The file's repository-relative path.</param>
/// <param name="Verdict">
///   <c>tightens</c> when the change widens nothing the check judges, <c>loosens</c> when it widens something, or
///   <c>cantJudge</c> when the check couldn't tell.
/// </param>
/// <param name="Reasons">
///   What the change loosens, then what the check couldn't judge; none for <c>tightens</c>.
/// </param>
public sealed record TighteningVerdict(string Path, string Verdict, IReadOnlyList<string> Reasons);

/// <summary>
///   Judges whether a change to a workflow, the Claude Code settings, an agent or <c>checks.sh</c> only tightens it
///   (factory/docs/workshop.md, "Protected paths"). It reads only what its verdicts need and answers
///   <c>cantJudge</c> for anything else, so it never says <c>tightens</c> about a file it couldn't read.
/// </summary>
public static class Tightening
{
	/// <summary>The verdict of a change that widens nothing the check judges.</summary>
	public const string Tightens = "tightens";

	/// <summary>The verdict of a change that widens something.</summary>
	public const string Loosens = "loosens";

	/// <summary>The verdict of a change the check couldn't judge.</summary>
	public const string CantJudge = "cantJudge";

	private const string SettingsPath = ".claude/settings.json";
	private const string ChecksPath = "factory/checks.sh";
	private const string WorkflowsFolder = ".github/workflows/";
	private const string AgentsFolder = ".claude/agents/";

	private const string NotRead = "this line isn't read";
	private const string Anchors = "anchors, aliases, tags and merge keys aren't read";
	private const string FlowMappings = "flow mappings aren't read";
	private const string TabIndent = "a tab in indentation isn't read";

	// Deeper nesting than any workflow has: past it the reader refuses the file rather than recurse on.
	private const int MaxDepth = 64;

	// The most of one piece of a file's text a reason quotes.
	private const int MaxShown = 200;

	// Past this many cells the removed lines are matched greedily, which still never misses one.
	private const long MaxTable = 4_000_000;

	private static readonly string[] s_removalLoosens =
		["permissions.deny", "permissions.ask", "sandbox.filesystem.denyWrite", "sandbox.filesystem.denyRead"];

	private static readonly string[] s_additionLoosens =
	[
		"permissions.allow", "sandbox.filesystem.allowWrite", "sandbox.filesystem.allowRead", "sandbox.excludedCommands",
	];

	private static readonly string[] s_settingsObjects = ["permissions", "sandbox", "sandbox.filesystem"];
	private static readonly string[] s_riskyTriggers = ["pull_request_target", "workflow_run"];

	// The agent keys judged by what they give the agent, and the ones that count only in an agent that was there before.
	private static readonly string[] s_grantKeys = ["tools", "mcpServers"];
	private static readonly string[] s_describingKeys = ["name", "description", "model"];

	private static readonly Permissions s_none = new(null, []);
	private static readonly SearchValues<char> s_hex = SearchValues.Create("0123456789abcdefABCDEF");
	private static readonly SearchValues<char> s_blockIndicators = SearchValues.Create("+-123456789");

	// The line breaks YAML knows besides the line feed, and the two Unicode adds: a reader that splits only at line
	// feeds would take the lines one of them divides for one line.
	private static readonly SearchValues<char> s_otherBreaks = SearchValues.Create("\r\u0085\u2028\u2029");

	/// <summary>
	///   Judges one file's change. It never throws: a file it can't read is <c>cantJudge</c> with why.
	/// </summary>
	/// <param name="path">The file's repository-relative path, with <c>/</c> separators.</param>
	/// <param name="before">
	///   The file's text where the branch left <c>main</c>; <see langword="null" /> for a file the branch adds.
	/// </param>
	/// <param name="after">
	///   The file's text at the branch's head; <see langword="null" /> for a file the branch deletes.
	/// </param>
	/// <returns>The verdict, with its reasons.</returns>
	public static TighteningVerdict Judge(string path, string? before, string? after)
	{
		Findings findings = new();
		if (path is null)
		{
			findings.Cant("not a file the check judges");
		}
		else if (IsWorkflow(path))
		{
			JudgeWorkflow(before, after, findings);
		}
		else if (path == SettingsPath)
		{
			JudgeSettings(before, after, findings);
		}
		else if (IsAgent(path))
		{
			JudgeAgent(before, after, findings);
		}
		else if (path == ChecksPath)
		{
			JudgeChecks(before, after, findings);
		}
		else
		{
			findings.Cant("not a file the check judges");
		}

		return findings.ToVerdict(path ?? string.Empty);
	}

	private static bool IsWorkflow(string path)
	{
		return path.StartsWith(WorkflowsFolder, StringComparison.Ordinal)
			&& (path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
				|| path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));
	}

	// Only the folder's own files are agents.
	private static bool IsAgent(string path)
	{
		return path.StartsWith(AgentsFolder, StringComparison.Ordinal)
			&& path.EndsWith(".md", StringComparison.Ordinal)
			&& !path[AgentsFolder.Length..].Contains('/', StringComparison.Ordinal);
	}

	/// <summary>
	///   Text a branch wrote, as a reason shows it: on one line and no longer than 200 characters. The person reads the
	///   reasons in a terminal and in the issue's comment, where a line break, an escape sequence or a character that
	///   reorders or hides text would pass for the Workshop's own words.
	/// </summary>
	/// <param name="text">The text taken from a file, or from git's answer about one.</param>
	/// <returns>
	///   The text with each control, format, line separator, paragraph separator and unassigned character as a space,
	///   and each other invisible code point a move's note hides, cut at 200 characters with an ellipsis after them.
	/// </returns>
	internal static string Shown(string text)
	{
		StringBuilder shown = new(Math.Min(text.Length, MaxShown + 1));
		foreach (Rune rune in text.EnumerateRunes())
		{
			// A character outside the BMP is kept or cut whole.
			if (shown.Length + rune.Utf16SequenceLength > MaxShown)
			{
				return shown.Append('…').ToString();
			}

			shown.Append(HiddenText.BreaksOrHides(rune) ? " " : rune.ToString());
		}

		return shown.ToString();
	}

	// The lines between line feeds, each without the carriage return that may end it.
	private static string[] SplitLines(string text)
	{
		string[] lines = text.TrimStart('\uFEFF').Split('\n');
		for (int index = 0; index < lines.Length; index++)
		{
			lines[index] = lines[index].TrimEnd('\r');
		}

		return lines;
	}

	// ---- Workflows ----

	private static void JudgeWorkflow(string? before, string? after, Findings findings)
	{
		// A deleted workflow runs nothing.
		if (after is null)
		{
			return;
		}

		// Secrets are found in the text itself, so a file the reader refuses still names the ones it gains.
		AddSecrets(before ?? string.Empty, after, findings);
		Workflow? now = ReadWorkflow(after, findings);
		Workflow? was = before is null ? new Workflow(null, [], [], []) : ReadWorkflow(before, findings);
		if (now is null || was is null)
		{
			return;
		}

		// A new file's workflow block has nothing before it to compare with: each of its jobs is judged as new instead.
		if (before is not null)
		{
			JudgeWorkflowBlock(was.Permissions, now.Permissions, findings);
		}

		foreach (WorkflowJob job in now.Jobs)
		{
			JudgeJob(job, was, now, findings);
		}

		foreach (string trigger in now.Triggers)
		{
			if (s_riskyTriggers.Contains(trigger, StringComparer.OrdinalIgnoreCase)
				&& !was.Triggers.Contains(trigger, StringComparer.OrdinalIgnoreCase))
			{
				findings.Loosen($"adds trigger {Shown(trigger)}");
			}
		}

		foreach (string uses in now.Uses.Where(uses => !was.Uses.Contains(uses, StringComparer.Ordinal)))
		{
			string shown = Shown(uses);
			findings.Loosen(IsPinned(uses) ? $"adds uses {shown}" : $"uses {shown} isn't pinned to a commit SHA");
		}
	}

	private static void JudgeWorkflowBlock(Permissions? was, Permissions? now, Findings findings)
	{
		if (was is not null && now is not null)
		{
			Compare("workflow", was, now, findings);
		}
		else if (was is not null)
		{
			findings.Loosen("workflow drops its permissions");
		}
		else if (now is not null)
		{
			findings.Cant("workflow had the repository's default permissions");
		}
	}

	private static void JudgeJob(WorkflowJob job, Workflow was, Workflow now, Findings findings)
	{
		string label = $"job {Shown(job.Id)}";
		WorkflowJob? prior = was.Jobs.FirstOrDefault(other => other.Id == job.Id);
		if (prior is null)
		{
			// A new job starts from nothing: its own block, or else the workflow's, is all a rise.
			if ((job.Own ?? now.Permissions) is Permissions granted)
			{
				Compare(label, s_none, granted, findings);
			}
			else
			{
				findings.Cant($"{label} has the repository's default permissions");
			}
		}
		else if (job.Own is null)
		{
			if (prior.Own is not null)
			{
				findings.Loosen($"{label} drops its permissions");
			}
		}
		else if ((prior.Own ?? was.Permissions) is Permissions had)
		{
			Compare(label, had, job.Own, findings);
		}
		else
		{
			findings.Cant($"{label} had the repository's default permissions");
		}
	}

	// Levels run none (0), read (1), write (2); read-all and write-all give every scope theirs.
	private static void Compare(string label, Permissions was, Permissions now, Findings findings)
	{
		if (now.All is int all)
		{
			// A block that named its scopes left every other one at none, so either word raises those.
			if (was.All is not int before || all > before)
			{
				findings.Loosen($"{label} gets {(all == 2 ? "write-all" : "read-all")}");
			}

			return;
		}

		foreach ((string scope, int level) in now.Scopes)
		{
			if (level > (was.All ?? was.Level(scope)))
			{
				findings.Loosen($"{label} widens {Shown(scope)} to {(level == 2 ? "write" : "read")}");
			}
		}
	}

	// A ref is pinned only as a full commit id: a tag or a short id can move to other code.
	private static bool IsPinned(string uses)
	{
		int at = uses.LastIndexOf('@', StringComparison.Ordinal);
		return at >= 0 && uses.Length - at - 1 == 40 && !uses.AsSpan(at + 1).ContainsAnyExcept(s_hex);
	}

	private static void AddSecrets(string before, string after, Findings findings)
	{
		// How many times the file held each line that names secrets another way: a line it gains once more is new.
		HashSet<string> known = new(StringComparer.Ordinal);
		Dictionary<string, int> held = new(StringComparer.Ordinal);
		foreach (string line in SplitLines(before))
		{
			if (ScanSecrets(line, known))
			{
				held[line.Trim()] = held.GetValueOrDefault(line.Trim()) + 1;
			}
		}

		foreach (string line in SplitLines(after))
		{
			List<string> named = [];
			bool other = ScanSecrets(line, named);
			foreach (string name in named.Where(name => !known.Contains(name)))
			{
				findings.Loosen($"references secrets.{name}");
			}

			if (!other)
			{
				continue;
			}

			// Each line from before answers for one line now.
			string trimmed = line.Trim();
			int left = held.GetValueOrDefault(trimmed);
			held[trimmed] = left - 1;
			if (left <= 0)
			{
				findings.Loosen($"references secrets in \"{Shown(trimmed)}\"");
			}
		}
	}

	// Collects each secrets.<NAME> a line holds, and says whether it names secrets any other way.
	private static bool ScanSecrets(string line, ICollection<string> names)
	{
		const string Word = "secrets";
		bool other = false;
		int from = 0;
		while (line.IndexOf(Word, from, StringComparison.OrdinalIgnoreCase) is int at and >= 0)
		{
			int start = at + Word.Length + 1;
			int end = start;
			while (end < line.Length && (char.IsAsciiLetterOrDigit(line[end]) || line[end] is '_' or '-'))
			{
				end++;
			}

			if (start <= line.Length && line[start - 1] == '.' && end > start && !char.IsAsciiDigit(line[start]))
			{
				names.Add(line[start..end]);
			}
			else
			{
				other = true;
			}

			from = at + Word.Length;
		}

		return other;
	}

	private static Workflow? ReadWorkflow(string text, Findings findings)
	{
		if (ReadYaml(SplitLines(text), 0, findings) is not YamlNode root)
		{
			return null;
		}

		List<WorkflowJob> jobs = [];
		YamlNode? jobsNode = Find(root, "jobs", findings);
		bool read = ReadPermissions(Find(root, "permissions", findings), findings, out Permissions? permissions)
			&& IsMapOrNothing(jobsNode, findings);
		foreach (YamlEntry job in jobsNode?.Map ?? [])
		{
			read &= ReadPermissions(Find(job.Value, "permissions", findings), findings, out Permissions? own);
			jobs.Add(new WorkflowJob(job.Key, own));
		}

		read &= ReadTriggers(Find(root, "on", findings), findings, out List<string> triggers);
		List<string> uses = [];
		CollectUses(root, uses);
		return read && findings.Readable ? new Workflow(permissions, jobs, triggers, uses) : null;
	}

	private static bool IsMapOrNothing(YamlNode? node, Findings findings)
	{
		return node is null || node.Map is not null || node.IsNothing || Unread(node, findings);
	}

	private static bool Unread(YamlNode node, Findings findings)
	{
		findings.Unreadable($"line {node.Line}: {NotRead}");
		return false;
	}

	// A workflow's keys are looked up whatever their case, so one written another way can't hide from the check.
	private static YamlNode? Find(YamlNode map, string key, Findings findings)
	{
		YamlEntry[] found = [.. (map.Map ?? []).Where(entry => entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase))];
		if (found.Length > 1)
		{
			findings.Unreadable($"line {found[1].Value.Line}: key {Shown(found[1].Key)} appears twice");
		}

		return found.Length == 0 ? null : found[0].Value;
	}

	private static bool ReadPermissions(YamlNode? node, Findings findings, out Permissions? permissions)
	{
		permissions = null;
		if (node is null)
		{
			return true;
		}

		if (node.Map is null)
		{
			int? all = node.Scalar?.ToUpperInvariant() switch { "READ-ALL" => 1, "WRITE-ALL" => 2, _ => null };
			permissions = new Permissions(all, []);
			return all is not null || Unread(node, findings);
		}

		List<(string Scope, int Level)> scopes = [];
		foreach (YamlEntry entry in node.Map)
		{
			int? level = entry.Value.Scalar?.ToUpperInvariant() switch { "NONE" => 0, "READ" => 1, "WRITE" => 2, _ => null };
			if (level is not int known)
			{
				return Unread(entry.Value, findings);
			}

			scopes.Add((entry.Key, known));
		}

		permissions = new Permissions(null, scopes);
		return true;
	}

	private static bool ReadTriggers(YamlNode? node, Findings findings, out List<string> triggers)
	{
		triggers = [];
		if (node is null)
		{
			return true;
		}

		if (node.Map is not null)
		{
			triggers.AddRange(node.Map.Select(entry => entry.Key));
			return true;
		}

		foreach (YamlNode item in node.Items ?? [node])
		{
			if (item.Scalar is not { Length: > 0 } trigger)
			{
				return Unread(item, findings);
			}

			triggers.Add(trigger);
		}

		return true;
	}

	private static void CollectUses(YamlNode node, List<string> uses)
	{
		foreach (YamlEntry entry in node.Map ?? [])
		{
			if (entry.Key.Equals("uses", StringComparison.OrdinalIgnoreCase)
				&& entry.Value.Scalar is { Length: > 0 } value
				&& !uses.Contains(value, StringComparer.Ordinal))
			{
				uses.Add(value);
			}

			CollectUses(entry.Value, uses);
		}

		foreach (YamlNode item in node.Items ?? [])
		{
			CollectUses(item, uses);
		}
	}

	// ---- .claude/settings.json ----

	private static void JudgeSettings(string? before, string? after, Findings findings)
	{
		if (after is null)
		{
			findings.Loosen("removes the file");
			return;
		}

		using JsonDocument? now = ReadJson(after, findings);
		using JsonDocument? was = ReadJson(before ?? "{}", findings);
		if (now is not null && was is not null)
		{
			JudgeObject(was.RootElement, now.RootElement, string.Empty, findings);
		}
	}

	private static JsonDocument? ReadJson(string text, Findings findings)
	{
		JsonDocument document;
		try
		{
			document = JsonDocument.Parse(text);
		}
		catch (JsonException exception)
		{
			findings.Cant($"not JSON: {Shown(exception.Message)}");
			return null;
		}

		string? refusal = document.RootElement.ValueKind != JsonValueKind.Object
			? "not JSON: the root isn't an object"
			: FindDuplicate(document.RootElement, string.Empty) is string twice
				? $"key {Shown(twice)} appears twice"
				: null;
		if (refusal is null)
		{
			return document;
		}

		findings.Cant(refusal);
		document.Dispose();
		return null;
	}

	// The first key given twice in one object, as its dotted path: which of the two a program reads isn't ours to guess.
	private static string? FindDuplicate(JsonElement element, string path)
	{
		if (element.ValueKind == JsonValueKind.Array)
		{
			return element.EnumerateArray().Select(item => FindDuplicate(item, path))
				.FirstOrDefault(found => found is not null);
		}

		if (element.ValueKind != JsonValueKind.Object)
		{
			return null;
		}

		HashSet<string> seen = new(StringComparer.Ordinal);
		foreach (JsonProperty property in element.EnumerateObject())
		{
			string dotted = Dotted(path, property.Name);
			if (!seen.Add(property.Name))
			{
				return dotted;
			}

			if (FindDuplicate(property.Value, dotted) is string nested)
			{
				return nested;
			}
		}

		return null;
	}

	private static string Dotted(string path, string key)
	{
		return path.Length == 0 ? key : $"{path}.{key}";
	}

	private static void JudgeObject(JsonElement? was, JsonElement? now, string path, Findings findings)
	{
		foreach (string key in Keys(now).Union(Keys(was), StringComparer.Ordinal))
		{
			string dotted = Dotted(path, key);
			JsonElement? old = Property(was, key);
			JsonElement? current = Property(now, key);
			if (s_removalLoosens.Contains(dotted, StringComparer.Ordinal))
			{
				JudgeList(dotted, current, old, "removes", findings);
			}
			else if (s_additionLoosens.Contains(dotted, StringComparer.Ordinal))
			{
				JudgeList(dotted, old, current, "adds", findings);
			}
			else if (dotted == "sandbox.enabled")
			{
				JudgeSandbox(old, current, findings);
			}
			else if (s_settingsObjects.Contains(dotted, StringComparer.Ordinal) && IsObjectOrMissing(old)
				&& IsObjectOrMissing(current))
			{
				JudgeObject(old, current, dotted, findings);
			}
			else if (!Same(old, current))
			{
				findings.Cant($"changes {Shown(dotted)}");
				// What a judged object held before is still compared, as against an empty one.
				if (s_settingsObjects.Contains(dotted, StringComparer.Ordinal))
				{
					JudgeObject(IsObject(old) ? old : null, IsObject(current) ? current : null, dotted, findings);
				}
			}
		}
	}

	private static bool IsObject(JsonElement? element)
	{
		return element is { ValueKind: JsonValueKind.Object };
	}

	private static bool IsObjectOrMissing(JsonElement? element)
	{
		return element is null || IsObject(element);
	}

	private static IEnumerable<string> Keys(JsonElement? element)
	{
		return element is { ValueKind: JsonValueKind.Object } value
			? value.EnumerateObject().Select(each => each.Name)
			: [];
	}

	private static JsonElement? Property(JsonElement? element, string key)
	{
		return element is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(key, out JsonElement found)
			? found
			: null;
	}

	private static bool Same(JsonElement? was, JsonElement? now)
	{
		return was is JsonElement old ? now is JsonElement current && JsonElement.DeepEquals(old, current) : now is null;
	}

	// Reports each entry the wider list holds that the narrower one doesn't.
	private static void JudgeList(string key, JsonElement? narrower, JsonElement? wider, string verb, Findings findings)
	{
		if (Strings(narrower) is not List<string> kept || Strings(wider) is not List<string> held)
		{
			findings.Cant($"{key} isn't a list of strings");
			return;
		}

		foreach (string entry in held.Where(entry => !kept.Contains(entry, StringComparer.Ordinal)))
		{
			findings.Loosen($"{verb} {key} \"{Shown(entry)}\"");
		}
	}

	private static List<string>? Strings(JsonElement? element)
	{
		if (element is not JsonElement value)
		{
			return [];
		}

		return value.ValueKind == JsonValueKind.Array
			&& value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String)
				? [.. value.EnumerateArray().Select(item => item.GetString()!)]
				: null;
	}

	private static void JudgeSandbox(JsonElement? was, JsonElement? now, Findings findings)
	{
		if (was is { ValueKind: JsonValueKind.True } && now is not { ValueKind: JsonValueKind.True })
		{
			findings.Loosen("turns the sandbox off");
		}
		else if (!IsBooleanOrMissing(was) || !IsBooleanOrMissing(now))
		{
			findings.Cant("changes sandbox.enabled");
		}
	}

	private static bool IsBooleanOrMissing(JsonElement? element)
	{
		return element is null or { ValueKind: JsonValueKind.True or JsonValueKind.False };
	}

	// ---- Agents ----

	private static void JudgeAgent(string? before, string? after, Findings findings)
	{
		// A deleted agent can do nothing.
		if (after is null)
		{
			return;
		}

		YamlNode? now = ReadFrontmatter(after, findings);
		YamlNode? was = before is null ? YamlNode.EmptyMap(0) : ReadFrontmatter(before, findings);
		if (now is null || was is null)
		{
			return;
		}

		YamlNode? tools = Listed(Get(now, "tools"));
		YamlNode? hadTools = Listed(Get(was, "tools"));
		if (tools is null)
		{
			// Without the list an agent has every tool.
			if (before is null)
			{
				findings.Loosen("has no tools list");
			}
			else if (hadTools is not null)
			{
				findings.Loosen("removes the tools list");
			}
		}
		else if ((before is null || hadTools is not null)
			&& Names(tools, findings) is List<string> names
			&& Names(hadTools, findings) is List<string> had)
		{
			foreach (string name in names.Where(name => !had.Contains(name, StringComparer.Ordinal)))
			{
				findings.Loosen($"adds tool {Shown(name)}");
			}
		}

		if (Servers(Get(now, "mcpServers"), findings) is List<(string Name, string Text)> servers
			&& Servers(Get(was, "mcpServers"), findings) is List<(string Name, string Text)> hadServers)
		{
			foreach ((string name, string text) in servers)
			{
				string[] prior = [.. hadServers.Where(server => server.Name == name).Select(server => server.Text)];
				if (prior.Length == 0)
				{
					findings.Loosen($"adds mcpServers server {Shown(name)}");
				}
				else if (prior[0] != text)
				{
					findings.Loosen($"changes mcpServers server {Shown(name)}");
				}
			}
		}

		// A new agent's name, description and model change nothing.
		string[] skipped = before is null ? [.. s_grantKeys, .. s_describingKeys] : s_grantKeys;
		IEnumerable<string> keys = now.Map!.Concat(was.Map!).Select(entry => entry.Key).Distinct(StringComparer.Ordinal);
		foreach (string key in keys.Where(key => !skipped.Contains(key, StringComparer.Ordinal)))
		{
			if (Get(now, key)?.Text != Get(was, key)?.Text)
			{
				findings.Cant($"changes frontmatter key {Shown(key)}");
			}
		}

		// Only a person can tell whether other instructions give the agent fewer reasons to stop a job.
		if (before is not null && !TextBelow(before).SequenceEqual(TextBelow(after)))
		{
			findings.Cant("changes the text below the frontmatter");
		}
	}

	// The frontmatter is the lines between a first line of --- and the next such line.
	private static YamlNode? ReadFrontmatter(string text, Findings findings)
	{
		string[] lines = SplitLines(text);
		int end = FrontmatterEnd(lines);
		if (lines[0].TrimEnd() != "---" || end < 0)
		{
			findings.Cant("no frontmatter");
			return null;
		}

		return ReadYaml(lines[1..end], 1, findings);
	}

	// The lines after the frontmatter, of an agent whose frontmatter could be read.
	private static string[] TextBelow(string text)
	{
		string[] lines = SplitLines(text);
		return lines[(FrontmatterEnd(lines) + 1)..];
	}

	// The index of the line that closes the frontmatter: a later --- line belongs to the text below it.
	private static int FrontmatterEnd(string[] lines)
	{
		return Array.FindIndex(lines, 1, line => line.TrimEnd() == "---");
	}

	private static YamlNode? Get(YamlNode map, string key)
	{
		return map.Map!.FirstOrDefault(entry => entry.Key == key)?.Value;
	}

	// A tools key with no value, or with a blank one, lists nothing, so the agent has every tool, as without the key.
	private static YamlNode? Listed(YamlNode? tools)
	{
		bool blank = tools is null
			|| tools.IsNothing
			|| (!tools.Block && tools.Scalar is not null && string.IsNullOrWhiteSpace(tools.Scalar));
		return blank ? null : tools;
	}

	// The tools of a comma-separated scalar, a flow sequence or a block sequence.
	private static List<string>? Names(YamlNode? node, Findings findings)
	{
		if (node is null || node.IsNothing)
		{
			return [];
		}

		if (node.Items is not null && node.Items.All(item => item.Scalar is not null))
		{
			return [.. node.Items.Select(item => item.Scalar!)];
		}

		if (node.Scalar is not null && !node.Block)
		{
			return [.. node.Scalar.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];
		}

		findings.Cant($"line {node.Line}: {NotRead}");
		return null;
	}

	// Each server with the lines that set it up: a mapping's entries, or a list of names and one-key mappings.
	private static List<(string Name, string Text)>? Servers(YamlNode? node, Findings findings)
	{
		if (node is null || node.IsNothing)
		{
			return [];
		}

		if (node.Map is not null)
		{
			return [.. node.Map.Select(entry => (entry.Key, entry.Value.Text))];
		}

		List<(string Name, string Text)> servers = [];
		foreach (YamlNode item in node.Items ?? [node])
		{
			string? name = item.Map is { Count: 1 } ? item.Map[0].Key : item.Block || node.Items is null ? null : item.Scalar;
			if (name is null)
			{
				findings.Cant($"line {item.Line}: {NotRead}");
				return null;
			}

			servers.Add((name, item.Text));
		}

		return servers;
	}

	// ---- factory/checks.sh ----

	private static void JudgeChecks(string? before, string? after, Findings findings)
	{
		if (after is null)
		{
			findings.Loosen("removes the file");
			return;
		}

		string[] old = [.. SplitLines(before ?? string.Empty).Select(line => line.TrimEnd())];
		string[] current = [.. SplitLines(after).Select(line => line.TrimEnd())];
		int[] numbers = [.. Enumerable.Range(0, old.Length).Where(index => old[index].Length > 0)];
		bool[] kept = Kept([.. numbers.Select(index => old[index])], current);
		for (int index = 0; index < numbers.Length; index++)
		{
			if (!kept[index])
			{
				findings.Loosen($"removes line {numbers[index] + 1}: {Shown(old[numbers[index]].Trim())}");
			}
		}
	}

	// Which of the old lines the new ones keep, as the same line in the same order: the longest such run, so one
	// removed line never takes the lines after it with it.
	private static bool[] Kept(string[] old, string[] current)
	{
		bool[] kept = new bool[old.Length];
		int width = current.Length + 1;
		if ((long)(old.Length + 1) * width > MaxTable)
		{
			// Too large to table: each line takes the next one like it, which may name more lines than were removed.
			int next = 0;
			for (int index = 0; index < old.Length; index++)
			{
				int at = Array.IndexOf(current, old[index], next);
				kept[index] = at >= 0;
				next = at >= 0 ? at + 1 : next;
			}

			return kept;
		}

		int[] longest = new int[(old.Length + 1) * width];
		for (int row = old.Length - 1; row >= 0; row--)
		{
			for (int column = current.Length - 1; column >= 0; column--)
			{
				longest[(row * width) + column] = old[row] == current[column]
					? longest[((row + 1) * width) + column + 1] + 1
					: Math.Max(longest[((row + 1) * width) + column], longest[(row * width) + column + 1]);
			}
		}

		for (int row = 0, column = 0; row < old.Length && column < current.Length;)
		{
			if (old[row] == current[column])
			{
				kept[row++] = true;
				column++;
			}
			else if (longest[((row + 1) * width) + column] >= longest[(row * width) + column + 1])
			{
				row++;
			}
			else
			{
				column++;
			}
		}

		return kept;
	}

	// ---- The YAML reader ----

	// Reads the lines as one YAML document, or reports the first line it doesn't read and answers null.
	private static YamlNode? ReadYaml(string[] lines, int offset, Findings findings)
	{
		// GitHub's parser also ends a line at a lone carriage return, a next line, or a line or paragraph separator,
		// wherever it stands: in a comment or a block scalar too, which would end there.
		int broken = Array.FindIndex(lines, line => line.AsSpan().ContainsAny(s_otherBreaks));
		if (broken >= 0)
		{
			findings.Unreadable($"line {broken + offset + 1}: {NotRead}");
			return null;
		}

		YamlReader reader = new(lines, offset);
		YamlNode root = reader.Read();
		if (reader.Error is null && root.Map is null && !root.IsNothing)
		{
			reader.Refuse(root.Line - offset - 1, NotRead);
		}

		if (reader.Error is string error)
		{
			findings.Unreadable(error);
			return null;
		}

		return root.Map is null ? YamlNode.EmptyMap(root.Line) : root;
	}

	// The reasons found so far, and whether a reader refused a file.
	private sealed class Findings
	{
		private readonly List<string> _loosens = [];
		private readonly List<string> _cant = [];

		public bool Readable { get; private set; } = true;

		public void Loosen(string reason)
		{
			Add(_loosens, reason);
		}

		public void Cant(string reason)
		{
			Add(_cant, reason);
		}

		public void Unreadable(string reason)
		{
			Readable = false;
			Add(_cant, reason);
		}

		public TighteningVerdict ToVerdict(string path)
		{
			string verdict = _loosens.Count > 0 ? Loosens : _cant.Count > 0 ? CantJudge : Tightens;
			return new TighteningVerdict(path, verdict, [.. _loosens, .. _cant]);
		}

		private static void Add(List<string> reasons, string reason)
		{
			if (!reasons.Contains(reason, StringComparer.Ordinal))
			{
				reasons.Add(reason);
			}
		}
	}

	private sealed record Permissions(int? All, IReadOnlyList<(string Scope, int Level)> Scopes)
	{
		// A scope the block doesn't name is at none; one it names twice counts at its lowest.
		public int Level(string scope)
		{
			return Scopes.Where(each => each.Scope.Equals(scope, StringComparison.OrdinalIgnoreCase))
				.Select(each => each.Level)
				.DefaultIfEmpty(0)
				.Min();
		}
	}

	private sealed record WorkflowJob(string Id, Permissions? Own);

	private sealed record Workflow(
		Permissions? Permissions,
		IReadOnlyList<WorkflowJob> Jobs,
		IReadOnlyList<string> Triggers,
		IReadOnlyList<string> Uses);

	private sealed record YamlEntry(string Key, YamlNode Value);

	// A value: a scalar, a sequence's items, a mapping's entries, or nothing at all.
	private sealed class YamlNode(int line)
	{
		// The 1-based line of the file the value starts on.
		public int Line { get; } = line;

		public string? Scalar { get; init; }

		// Whether the scalar is a block one (| or >), whose text isn't kept.
		public bool Block { get; init; }

		public List<YamlNode>? Items { get; init; }

		public List<YamlEntry>? Map { get; init; }

		// The non-blank lines that make up the entry or item this value belongs to.
		public string Text { get; set; } = string.Empty;

		public bool IsNothing => Scalar is null && Items is null && Map is null;

		public static YamlNode EmptyMap(int line)
		{
			return new YamlNode(line) { Map = [] };
		}
	}

	// A line with content: its indentation, its text from there on, and its index in the lines.
	private readonly record struct Row(int Indent, string Content, int Index);

	// A strict line reader: it reads block mappings and sequences of one-line scalars, skips block scalars, and refuses
	// everything else, so nothing it doesn't understand passes unseen.
	private sealed class YamlReader(string[] lines, int offset)
	{
		private int _position;
		private Row? _peeked;
		private bool _virtual;
		private bool _started;

		public string? Error { get; private set; }

		public YamlNode Read()
		{
			YamlNode root = Peek() is Row first ? ReadBlock(first.Indent, 0) : new YamlNode(offset + 1);
			if (Peek() is Row extra)
			{
				Refuse(extra.Index, NotRead);
			}

			return root;
		}

		public void Refuse(int index, string what)
		{
			Error ??= $"line {index + offset + 1}: {what}";
			_peeked = null;
		}

		// The next line with content, left in place; null at the end, or once a line was refused.
		private Row? Peek()
		{
			while (Error is null && _peeked is null && _position < lines.Length)
			{
				string raw = lines[_position];
				int indent = raw.Length - raw.TrimStart(' ').Length;
				string content = raw[indent..].TrimEnd();
				if (content.Length == 0 || content[0] == '#')
				{
					_position++;
				}
				else if (content[0] == '\t')
				{
					Refuse(_position, TabIndent);
				}
				else if (indent == 0 && !_started
					&& (content == "---" || content.StartsWith("--- #", StringComparison.Ordinal)))
				{
					// The one marker that may open a document.
					_started = true;
					_position++;
				}
				else if (indent == 0 && (content is "---" or "..." || content[0] == '%'
					|| content.StartsWith("--- ", StringComparison.Ordinal)))
				{
					Refuse(_position, NotRead);
				}
				else
				{
					_started = true;
					_virtual = false;
					_peeked = new Row(indent, content, _position);
				}
			}

			return Error is null ? _peeked : null;
		}

		private void Take()
		{
			_position += _virtual ? 0 : 1;
			_peeked = null;
		}

		private Row? Deeper(int indent)
		{
			return Peek() is Row row && row.Indent > indent ? row : null;
		}

		private int LineOf(int index)
		{
			return index + offset + 1;
		}

		private YamlNode ReadBlock(int indent, int depth)
		{
			Row row = Peek()!.Value;
			if (depth > MaxDepth)
			{
				Refuse(row.Index, NotRead);
				return new YamlNode(LineOf(row.Index));
			}

			if (IsDash(row.Content))
			{
				return ReadSequence(indent, depth);
			}

			if (TrySplitKey(row.Content, out _, out _))
			{
				return ReadMapping(indent, depth);
			}

			// A value on the line after its key.
			Take();
			return ReadInline(row.Content, row.Index, indent - 1);
		}

		private YamlNode ReadSequence(int indent, int depth)
		{
			YamlNode sequence = new(LineOf(Peek()!.Value.Index)) { Items = [] };
			while (Peek() is Row row && row.Indent == indent && IsDash(row.Content))
			{
				Take();
				string rest = row.Content[1..].TrimStart(' ');
				int column = indent + row.Content.Length - rest.Length;
				YamlNode item;
				if (IsEmpty(rest))
				{
					item = ReadNested(indent, depth, row.Index, sameIndentSequence: false);
				}
				else if (IsDash(rest))
				{
					Refuse(row.Index, NotRead);
					break;
				}
				else if (!"{[&*!|>".Contains(rest[0], StringComparison.Ordinal) && TrySplitKey(rest, out _, out _))
				{
					// The item is a mapping whose first key shares the dash's line.
					_peeked = new Row(column, rest, row.Index);
					_virtual = true;
					item = ReadMapping(column, depth + 1);
				}
				else
				{
					item = ReadInline(rest, row.Index, indent);
				}

				item.Text = Span(row.Index);
				sequence.Items.Add(item);
			}

			if (Deeper(indent) is Row deeper)
			{
				Refuse(deeper.Index, NotRead);
			}

			return sequence;
		}

		private YamlNode ReadMapping(int indent, int depth)
		{
			YamlNode mapping = YamlNode.EmptyMap(LineOf(Peek()!.Value.Index));
			while (Peek() is Row row && row.Indent == indent && !IsDash(row.Content))
			{
				if (!TrySplitKey(row.Content, out string key, out string rest))
				{
					Refuse(row.Index, row.Content[0] == '{' ? FlowMappings : NotRead);
					break;
				}

				if (RefusalOfKey(key) is string refusal)
				{
					Refuse(row.Index, refusal);
					break;
				}

				if (mapping.Map!.Any(entry => entry.Key == key))
				{
					Refuse(row.Index, $"key {Shown(key)} appears twice");
					break;
				}

				Take();
				YamlNode value = IsEmpty(rest)
					? ReadNested(indent, depth, row.Index, sameIndentSequence: true)
					: ReadInline(rest, row.Index, indent);
				value.Text = Span(row.Index);
				mapping.Map!.Add(new YamlEntry(key, value));
			}

			if (Deeper(indent) is Row deeper)
			{
				Refuse(deeper.Index, NotRead);
			}

			return mapping;
		}

		// The value on the lines under a key or a dash: a deeper block, a sequence at the key's own indentation, or
		// nothing.
		private YamlNode ReadNested(int indent, int depth, int index, bool sameIndentSequence)
		{
			if (Deeper(indent) is Row deeper)
			{
				return ReadBlock(deeper.Indent, depth + 1);
			}

			return sameIndentSequence && Peek() is Row row && row.Indent == indent && IsDash(row.Content)
				? ReadSequence(indent, depth + 1)
				: new YamlNode(LineOf(index));
		}

		// A value that starts on its key's or its dash's line.
		private YamlNode ReadInline(string text, int index, int indent)
		{
			int line = LineOf(index);
			string plain = StripComment(text);
			switch (text[0])
			{
				case '&' or '*' or '!':
					Refuse(index, Anchors);
					break;
				case '{' when plain == "{}":
					return YamlNode.EmptyMap(line);
				case '{':
					Refuse(index, FlowMappings);
					break;
				case '[':
					return ReadFlow(text, index);
				case '|' or '>' when plain.Length <= 3 && !plain.AsSpan(1).ContainsAnyExcept(s_blockIndicators):
					SkipBlock(indent);
					return new YamlNode(line) { Scalar = string.Empty, Block = true };
				case '"' or '\'' when TryQuoted(text, out string quoted, out int end) && IsEmpty(text[end..].TrimStart(' ')):
					return new YamlNode(line) { Scalar = quoted };
				case '|' or '>' or '"' or '\'' or '@' or '`' or '%' or ',' or ']' or '}':
					Refuse(index, NotRead);
					break;
				default:
					if (IsDash(plain) || plain == "?" || plain.StartsWith("? ", StringComparison.Ordinal)
						|| plain.Contains(": ", StringComparison.Ordinal) || plain[^1] == ':')
					{
						Refuse(index, NotRead);
						break;
					}

					return new YamlNode(line) { Scalar = plain };
			}

			return new YamlNode(line);
		}

		// A flow sequence of scalars that closes on its own line.
		private YamlNode ReadFlow(string text, int index)
		{
			YamlNode sequence = new(LineOf(index)) { Items = [] };
			StringBuilder item = new();
			char quote = '\0';
			for (int at = 1; at < text.Length; at++)
			{
				char next = text[at];
				if (quote != '\0')
				{
					item.Append(next);
					if (next == '\\' && quote == '"' && at + 1 < text.Length)
					{
						item.Append(text[++at]);
					}
					else if (next == quote)
					{
						quote = '\0';
					}
				}
				else if (next is '"' or '\'')
				{
					quote = next;
					item.Append(next);
				}
				else if (next is ',' or ']')
				{
					if (!AddFlowItem(sequence, item.ToString().Trim(), index))
					{
						return sequence;
					}

					item.Clear();
					if (next == ']')
					{
						if (!IsEmpty(text[(at + 1)..].TrimStart(' ')))
						{
							Refuse(index, NotRead);
						}

						return sequence;
					}
				}
				else if (next is '{' or '}' or '[' or '#')
				{
					Refuse(index, next == '{' ? FlowMappings : NotRead);
					return sequence;
				}
				else
				{
					item.Append(next);
				}
			}

			Refuse(index, NotRead);
			return sequence;
		}

		private bool AddFlowItem(YamlNode sequence, string item, int index)
		{
			if (item.Length == 0)
			{
				return true;
			}

			string? refusal = null;
			string value = item;
			if (item[0] is '"' or '\'')
			{
				refusal = TryQuoted(item, out value, out int end) && end == item.Length ? null : NotRead;
			}
			else if (item[0] is '&' or '*' or '!')
			{
				refusal = Anchors;
			}
			else if (item.Contains(": ", StringComparison.Ordinal) || item[^1] == ':' || item[0] is '?' or '|' or '>' or '@')
			{
				refusal = NotRead;
			}

			if (refusal is not null)
			{
				Refuse(index, refusal);
				return false;
			}

			sequence.Items!.Add(new YamlNode(LineOf(index)) { Scalar = value, Text = value });
			return true;
		}

		// A block scalar's lines are the blank ones and those indented deeper than its key.
		private void SkipBlock(int indent)
		{
			while (_position < lines.Length
				&& (string.IsNullOrWhiteSpace(lines[_position])
					|| lines[_position].Length - lines[_position].TrimStart(' ').Length > indent))
			{
				_position++;
			}
		}

		// The non-blank lines from one entry's or item's first line up to the next line with content.
		private string Span(int start)
		{
			_ = Peek();
			return string.Join(
				'\n', lines[start.._position].Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.TrimEnd()));
		}

		private static bool IsDash(string content)
		{
			return content == "-" || content.StartsWith("- ", StringComparison.Ordinal);
		}

		private static bool IsEmpty(string text)
		{
			return text.Length == 0 || text[0] == '#';
		}

		private static string StripComment(string text)
		{
			int comment = text.IndexOf(" #", StringComparison.Ordinal);
			return comment < 0 ? text : text[..comment].TrimEnd();
		}

		private static string? RefusalOfKey(string key)
		{
			return key.Length == 0 || key[0] is '[' or ']' or '}' or ',' or '|' or '>' or '@' or '`' or '%' or '#'
				|| key == "?" || key.StartsWith("? ", StringComparison.Ordinal)
					? NotRead
					: key[0] == '{' ? FlowMappings : key[0] is '&' or '*' or '!' || key == "<<" ? Anchors : null;
		}

		// Splits "key: value" or "key:", with a plain or a quoted key; false for a line that's no mapping entry.
		private static bool TrySplitKey(string content, out string key, out string rest)
		{
			rest = string.Empty;
			if (content[0] is '"' or '\'')
			{
				if (!TryQuoted(content, out key, out int end))
				{
					return false;
				}

				string after = content[end..].TrimStart(' ');
				if (after.Length == 0 || after[0] != ':' || (after.Length > 1 && after[1] != ' '))
				{
					return false;
				}

				rest = after[1..].TrimStart(' ');
				// A quoted key keeps its quotes' protection: one that starts with an indicator is still only a name.
				key = key.Length > 0 && "{[&*!|>@`%#?<,]}".Contains(key[0], StringComparison.Ordinal) ? $"'{key}'" : key;
				return true;
			}

			key = string.Empty;
			int comment = content.IndexOf(" #", StringComparison.Ordinal);
			int colon = -1;
			for (int at = 0; at < content.Length && colon < 0; at++)
			{
				if (content[at] == ':' && (at + 1 == content.Length || content[at + 1] == ' '))
				{
					colon = at;
				}
			}

			if (colon < 0 || (comment >= 0 && comment < colon))
			{
				return false;
			}

			key = content[..colon].TrimEnd();
			rest = content[(colon + 1)..].TrimStart(' ');
			return true;
		}

		// Reads a quoted scalar from the text's start. Only \\ and \" are read as escapes, so no other spelling of a
		// name passes as a different one.
		private static bool TryQuoted(string text, out string value, out int end)
		{
			StringBuilder read = new();
			char quote = text[0];
			value = string.Empty;
			end = 0;
			for (int at = 1; at < text.Length; at++)
			{
				char next = text[at];
				if (next == quote && quote == '\'' && at + 1 < text.Length && text[at + 1] == '\'')
				{
					read.Append(text[++at]);
				}
				else if (next == quote)
				{
					value = read.ToString();
					end = at + 1;
					return true;
				}
				else if (next == '\\' && quote == '"')
				{
					if (at + 1 >= text.Length || text[at + 1] is not ('\\' or '"'))
					{
						return false;
					}

					read.Append(text[++at]);
				}
				else
				{
					read.Append(next);
				}
			}

			return false;
		}
	}
}
