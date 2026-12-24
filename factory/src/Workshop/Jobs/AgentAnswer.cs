// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AgentAnswer.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workshop.Jobs;

/// <summary>
///   One agent's answer, checked and ready to save in its job's folder.
/// </summary>
/// <param name="FileName">The file it's saved as, such as <c>review-code.json</c>.</param>
/// <param name="Json">The JSON object, as the agent wrote it.</param>
public sealed record AgentAnswerFile(string FileName, string Json)
{
	/// <summary>
	///   Gets the code reviewer's valid test lessons, in its findings' order; none for every other role.
	/// </summary>
	public IReadOnlyList<string> Lessons { get; init; } = [];
}

/// <summary>
///   Takes the JSON out of an agent's answer and checks it has what its role must give, so an answer reaches the job's
///   files whole, or not at all.
/// </summary>
public static partial class AgentAnswer
{
	private const string Unparseable = "Answer.Unparseable";
	private const string MissingField = "Answer.MissingField";
	private const string MalformedFinding = "Answer.MalformedFinding";
	private const string MalformedApproval = "Answer.MalformedApproval";
	private const string MalformedRuling = "Answer.MalformedRuling";

	// The agent that reads the spec before Build, named apart from the reviewers of the diff: it names itself in role.
	private const string SpecReview = "spec-review";

	private static readonly string[] s_reviewers = ["code", "security", "ux", "ui"];

	private static readonly string[] s_rulings = ["build", "spec", "follow-up", "drop"];

	private static readonly JsonDocumentOptions s_noDuplicates = new() { AllowDuplicateProperties = false };

	/// <summary>
	///   Reads an answer: its last fenced <c>json</c> block or, with no fenced block, the one JSON object it holds.
	/// </summary>
	/// <param name="answer">The agent's whole answer.</param>
	/// <param name="issue">The job's issue, which the answer must name.</param>
	/// <param name="role">
	///   <c>intake</c>, <c>spec-review</c>, <c>approver</c>, or a reviewer's name: <c>code</c>, <c>security</c>,
	///   <c>ux</c> or <c>ui</c>. A reviewer's answer names it in <c>reviewer</c>, and the spec review's in <c>role</c>.
	/// </param>
	/// <param name="round">
	///   The job's current Round: a reviewer's finding may repeat only an earlier one, from 1 up to one before it.
	/// </param>
	/// <returns>
	///   The file to save, or <c>Answer.UnknownRole</c>, <c>Answer.NoJson</c>, <c>Answer.Unparseable</c>,
	///   <c>Answer.WrongIssue</c>, <c>Answer.WrongRole</c>, <c>Answer.MissingField</c> (also for a spec review whose
	///   verdict contradicts its findings: <c>pass</c> with any, or <c>changes</c> with none) or
	///   <c>Answer.MalformedFinding</c>, naming the finding whose <c>instances</c> isn't a list of text or whose
	///   <c>repeats</c> isn't an earlier Round, or <c>Answer.MalformedApproval</c>, for an approval whose
	///   <c>needsSpec</c> isn't <c>true</c> or <c>false</c>, or is <c>true</c> on a decision other than <c>changes</c>,
	///   or <c>Answer.MalformedRuling</c>, naming by its place the ruling of an approval's <c>rulings</c> that isn't
	///   <c>build</c>, <c>spec</c>, <c>follow-up</c> or <c>drop</c> with a <c>leftover</c> and a <c>reason</c>, that
	///   is <c>spec</c> without a <c>widens</c> of <c>true</c> or <c>false</c>, or that is <c>build</c> or
	///   <c>spec</c> on an <c>approve</c> decision. An approval without the list is still saved.
	/// </returns>
	public static Outcome<AgentAnswerFile> Read(string answer, int issue, string role, int round)
	{
		ArgumentNullException.ThrowIfNull(answer);
		ArgumentNullException.ThrowIfNull(role);
		bool reviewer = s_reviewers.Contains(role, StringComparer.Ordinal);
		if (!reviewer && role is not ("intake" or SpecReview or "approver"))
		{
			return Fail(
				"Answer.UnknownRole",
				$"There's no role called '{role}': intake, {SpecReview}, approver, {string.Join(", ", s_reviewers)}.");
		}

		Outcome<string> json = TakeJson(answer);
		if (json.Value is not string text)
		{
			return Fail(json.ErrorCode!, json.Message!); // A failed outcome always has both.
		}

		IReadOnlyList<string> lessons;
		try
		{
			// A key given twice could have one reader take one value and another the other.
			using JsonDocument document = JsonDocument.Parse(text, s_noDuplicates);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return Fail(Unparseable, "The answer's JSON isn't an object.");
			}

			if (!root.TryGetProperty("issue", out JsonElement named)
				|| named.ValueKind != JsonValueKind.Number || !named.TryGetInt32(out int number) || number != issue)
			{
				return Fail("Answer.WrongIssue", $"The answer doesn't name issue {issue} as its issue.");
			}

			if (reviewer && Text(root, "reviewer") != role)
			{
				return Fail("Answer.WrongRole", $"The answer doesn't name '{role}' as its reviewer.");
			}

			if (role == SpecReview && Text(root, "role") != role)
			{
				return Fail("Answer.WrongRole", $"The answer doesn't name '{role}' as its role.");
			}

			string? missing = role switch
			{
				"intake" => CheckIntake(root),
				SpecReview => CheckSpecReview(root),
				"approver" => CheckDecision(root, "approve", "changes", "escalate"),
				_ => CheckReview(root),
			};
			if (missing is not null)
			{
				return Fail(MissingField, missing);
			}

			string? malformed = reviewer ? CheckFindings(root, round) : null;
			if (malformed is not null)
			{
				return Fail(MalformedFinding, malformed);
			}

			string? approval = role == "approver" ? CheckNeedsSpec(root) : null;
			if (approval is not null)
			{
				return Fail(MalformedApproval, approval);
			}

			string? ruling = role == "approver" ? CheckRulings(root) : null;
			if (ruling is not null)
			{
				return Fail(MalformedRuling, ruling);
			}

			lessons = role == "code" ? Lessons(root) : [];
		}
		catch (JsonException exception)
		{
			return Fail(Unparseable, $"The answer's JSON doesn't parse: {exception.Message}");
		}

		string file = role switch
		{
			"intake" => "intake.json",
			SpecReview => "spec-review.json",
			"approver" => "approval.json",
			_ => $"review-{role}.json",
		};
		return Outcome<AgentAnswerFile>.Ok(new AgentAnswerFile(file, text) { Lessons = lessons });
	}

	private static Outcome<string> TakeJson(string answer)
	{
		MatchCollection fences = FencedJson().Matches(answer);
		if (fences.Count > 0)
		{
			return Outcome<string>.Ok(fences[^1].Groups["json"].Value.Trim());
		}

		List<string> objects = Objects(answer);
		return objects.Count switch
		{
			1 => Outcome<string>.Ok(objects[0]),
			0 => Outcome<string>.Fail("Answer.NoJson", "The answer has no fenced json block and no JSON object."),
			_ => Outcome<string>.Fail(
				Unparseable, $"The answer has no fenced json block and {objects.Count} JSON objects, so none is its answer."),
		};
	}

	// Each whole JSON object outside another one, as written.
	private static List<string> Objects(string answer)
	{
		List<string> objects = [];
		int start = answer.IndexOf('{', StringComparison.Ordinal);
		while (start >= 0)
		{
			byte[] rest = Encoding.UTF8.GetBytes(answer[start..]);
			Utf8JsonReader reader = new(rest, isFinalBlock: true, state: default);
			int next = start + 1;
			try
			{
				if (reader.Read() && reader.TrySkip())
				{
					int length = Encoding.UTF8.GetCharCount(rest.AsSpan(0, (int)reader.BytesConsumed));
					objects.Add(answer.Substring(start, length));
					next = start + length;
				}
			}
			catch (JsonException)
			{
				// Not an object: look on from the next brace.
			}

			start = next < answer.Length ? answer.IndexOf('{', next, StringComparison.Ordinal) : -1;
		}

		return objects;
	}

	// Each check gives what the answer lacks, or null when it has all its role needs.
	private static string? CheckVerdict(JsonElement root)
	{
		if (Text(root, "verdict") is not ("pass" or "changes"))
		{
			return "Its verdict must be pass or changes.";
		}

		if (!root.TryGetProperty("findings", out JsonElement findings) || findings.ValueKind != JsonValueKind.Array)
		{
			return "It has no findings list.";
		}

		return findings.EnumerateArray().Any(finding => finding.ValueKind != JsonValueKind.Object)
			? "A finding isn't an object."
			: null;
	}

	// The spec review's verdict decides whether the spec-writer runs again, so it must say what its findings say.
	private static string? CheckSpecReview(JsonElement root)
	{
		string? missing = CheckVerdict(root);
		if (missing is not null)
		{
			return missing;
		}

		bool passes = Text(root, "verdict") == "pass";
		bool found = root.GetProperty("findings").GetArrayLength() > 0;
		return (passes, found) switch
		{
			(true, true) => "Its verdict is pass, but it has findings: a spec review with findings is changes.",
			(false, false) => "Its verdict is changes, but it has no findings: a spec review with none is pass.",
			_ => null,
		};
	}

	private static string? CheckReview(JsonElement root)
	{
		string? missing = CheckVerdict(root);
		if (missing is not null)
		{
			return missing;
		}

		foreach (JsonElement finding in root.GetProperty("findings").EnumerateArray())
		{
			bool blocking = Text(finding, "severity") is string severity
				&& (severity.Equals("critical", StringComparison.OrdinalIgnoreCase)
					|| severity.Equals("warning", StringComparison.OrdinalIgnoreCase));
			if (blocking && !(finding.TryGetProperty("specForbidsFix", out JsonElement forbids)
				&& forbids.ValueKind is JsonValueKind.True or JsonValueKind.False))
			{
				return "A critical or warning finding has no specForbidsFix of true or false.";
			}

			// A fix that needs a criterion or test the spec doesn't name sends the job back to Spec, not Build.
			if (blocking && !(finding.TryGetProperty("needsSpec", out JsonElement needs)
				&& needs.ValueKind is JsonValueKind.True or JsonValueKind.False))
			{
				return "A critical or warning finding has no needsSpec of true or false.";
			}
		}

		return null;
	}

	// A finding's instances and repeats are optional, and null reads as left out; given, each must be well formed.
	// CheckReview has already found findings to be an array of objects.
	private static string? CheckFindings(JsonElement root, int round)
	{
		int place = 0;
		foreach (JsonElement finding in root.GetProperty("findings").EnumerateArray())
		{
			place++;
			if (Given(finding, "instances") is JsonElement instances
				&& (instances.ValueKind != JsonValueKind.Array
					|| instances.EnumerateArray().Any(entry => entry.ValueKind != JsonValueKind.String)))
			{
				return $"Finding {place} has an instances that isn't a list of text.";
			}

			if (Given(finding, "repeats") is JsonElement repeats
				&& !(repeats.ValueKind == JsonValueKind.Number && repeats.TryGetInt32(out int earlier)
					&& earlier >= 1 && earlier < round))
			{
				return $"Finding {place} has a repeats that isn't a Round before Round {round}.";
			}
		}

		return null;
	}

	// A lesson is a note for later jobs, so one that isn't valid is left out and never refuses the review. CheckReview
	// has already found findings to be an array of objects.
	private static IReadOnlyList<string> Lessons(JsonElement root)
	{
		return [.. root.GetProperty("findings").EnumerateArray().Select(Lesson).OfType<string>()];
	}

	private static string? Lesson(JsonElement finding)
	{
		try
		{
			return TestLessons.Clean(Text(finding, "lesson"));
		}
		catch (InvalidOperationException)
		{
			// Half a character, such as "\ud800", is valid JSON that no text can hold.
			return null;
		}
	}

	private static JsonElement? Given(JsonElement element, string name)
	{
		return element.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null
			? value
			: null;
	}

	private static string? CheckIntake(JsonElement root)
	{
		string? why = CheckDecision(root, "accept", "needs-info", "reject");
		if (why is not null || Text(root, "decision") != "accept")
		{
			return why;
		}

		return Text(root, "risk") is null || Text(root, "kind") is null
			|| !root.TryGetProperty("surfaces", out JsonElement surfaces) || surfaces.ValueKind != JsonValueKind.Array
			? "An accepted intake needs risk, surfaces and kind."
			: null;
	}

	// needsSpec sends an approver's changes to Spec rather than Build, so it means something only as a boolean on
	// changes; left out, it reads as false.
	private static string? CheckNeedsSpec(JsonElement root)
	{
		if (!root.TryGetProperty("needsSpec", out JsonElement needsSpec))
		{
			return null;
		}

		if (needsSpec.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
		{
			return "Its needsSpec must be true or false.";
		}

		return needsSpec.ValueKind == JsonValueKind.True && Text(root, "decision") != "changes"
			? "Its needsSpec can be true only on a changes decision."
			: null;
	}

	// The approver rules on each leftover, and the orchestrator acts on the rulings: every build and spec one goes back
	// in mustFix, and each follow-up one is filed. So each says which it is and why, and an approval, which sends
	// nothing back, holds neither build nor spec. An answer without the list is saved, and asked for again.
	private static string? CheckRulings(JsonElement root)
	{
		if (!root.TryGetProperty("rulings", out JsonElement rulings))
		{
			return null;
		}

		if (rulings.ValueKind != JsonValueKind.Array)
		{
			return "Its rulings must be a list.";
		}

		bool approves = Text(root, "decision") == "approve";
		int place = 0;
		foreach (JsonElement ruling in rulings.EnumerateArray())
		{
			place++;
			string? wrong = CheckRuling(ruling, approves);
			if (wrong is not null)
			{
				return $"Ruling {place} {wrong}";
			}
		}

		return null;
	}

	// What's wrong with one ruling, to follow its place, or null.
	private static string? CheckRuling(JsonElement ruling, bool approves)
	{
		if (ruling.ValueKind != JsonValueKind.Object)
		{
			return "isn't an object.";
		}

		if (Text(ruling, "ruling") is not string name || !s_rulings.Contains(name, StringComparer.Ordinal))
		{
			return $"must have a ruling of {string.Join(", ", s_rulings)}.";
		}

		if (string.IsNullOrWhiteSpace(Text(ruling, "leftover")) || string.IsNullOrWhiteSpace(Text(ruling, "reason")))
		{
			return "must have a leftover and a reason that aren't blank.";
		}

		if (approves && name is "build" or "spec")
		{
			return $"is {name} on an approve decision: a leftover that still needs a fix is changes or escalate.";
		}

		JsonValueKind? widens = ruling.TryGetProperty("widens", out JsonElement given) ? given.ValueKind : null;
		if (name == "spec")
		{
			return widens is JsonValueKind.True or JsonValueKind.False
				? null
				: "is spec without a widens of true or false.";
		}

		return widens is null or JsonValueKind.False
			? null
			: "has a widens that isn't false, which only a spec ruling may have.";
	}

	private static string? CheckDecision(JsonElement root, params string[] decisions)
	{
		return Text(root, "decision") is string decision && decisions.Contains(decision, StringComparer.Ordinal)
			? null
			: $"Its decision must be {string.Join(", ", decisions)}.";
	}

	private static string? Text(JsonElement element, string name)
	{
		return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
	}

	private static Outcome<AgentAnswerFile> Fail(string errorCode, string message)
	{
		return Outcome<AgentAnswerFile>.Fail(errorCode, message);
	}

	[GeneratedRegex(
		@"^[ \t]*```json[ \t]*\r?\n(?<json>.*?)^[ \t]*```[ \t]*$", RegexOptions.Multiline | RegexOptions.Singleline)]
	private static partial Regex FencedJson();
}
