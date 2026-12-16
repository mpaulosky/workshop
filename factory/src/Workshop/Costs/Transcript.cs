// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Transcript.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;

namespace Workshop.Costs;

/// <summary>
///   Reads the token usage out of a Claude Code transcript (<c>.jsonl</c>, one JSON object a line).
/// </summary>
public static class Transcript
{
	/// <summary>
	///   The usage of each model reply in <paramref name="lines" />, in order. A reply recorded over several lines with
	///   the same message ID counts once, with its largest output: earlier lines can carry a partial count.
	/// </summary>
	/// <param name="lines">The transcript's lines.</param>
	/// <param name="mainThreadOnly">
	///   Leave out replies marked <c>isSidechain</c>: a subagent's, which a session's own transcript can carry and which
	///   are priced with their run.
	/// </param>
	/// <returns>One entry per reply.</returns>
	public static IReadOnlyList<TokenUsage> ReadUsage(IEnumerable<string> lines, bool mainThreadOnly = false)
	{
		ArgumentNullException.ThrowIfNull(lines);
		List<TokenUsage> replies = [];
		Dictionary<string, int> byId = new(StringComparer.Ordinal);
		foreach (string line in lines)
		{
			if (Parse(line, mainThreadOnly) is not (string id, TokenUsage usage))
			{
				continue;
			}

			if (!byId.TryGetValue(id, out int index))
			{
				byId[id] = replies.Count;
				replies.Add(usage);
			}
			else if (usage.Output > replies[index].Output)
			{
				replies[index] = usage;
			}
		}

		return replies;
	}

	private static (string Id, TokenUsage Usage)? Parse(string line, bool mainThreadOnly)
	{
		if (string.IsNullOrWhiteSpace(line))
		{
			return null;
		}

		try
		{
			using JsonDocument document = JsonDocument.Parse(line);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !root.TryGetProperty("type", out JsonElement type) || Text(type) != "assistant"
				|| (mainThreadOnly && root.TryGetProperty("isSidechain", out JsonElement side)
					&& side.ValueKind == JsonValueKind.True)
				|| !root.TryGetProperty("message", out JsonElement message) || message.ValueKind != JsonValueKind.Object
				|| !message.TryGetProperty("usage", out JsonElement usage) || usage.ValueKind != JsonValueKind.Object
				|| !message.TryGetProperty("model", out JsonElement modelElement)
				|| Text(modelElement) is not string model
				|| model is ['<', ..])
			{
				return null;
			}

			string id = message.TryGetProperty("id", out JsonElement idElement) && Text(idElement) is string found
				? found
				: Guid.NewGuid().ToString();

			// Without the split by lifetime, a cache write is a five-minute one, the default.
			long cacheWrite = Count(usage, "cache_creation_input_tokens");
			long write5m = cacheWrite;
			long write1h = 0;
			if (usage.TryGetProperty("cache_creation", out JsonElement split) && split.ValueKind == JsonValueKind.Object)
			{
				write5m = Count(split, "ephemeral_5m_input_tokens");
				write1h = Count(split, "ephemeral_1h_input_tokens");
			}

			return (id, new TokenUsage(
				model,
				Count(usage, "input_tokens"),
				Count(usage, "output_tokens"),
				write5m,
				write1h,
				Count(usage, "cache_read_input_tokens")));
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static long Count(JsonElement element, string name)
	{
		return element.TryGetProperty(name, out JsonElement value)
			&& value.ValueKind == JsonValueKind.Number
			&& value.TryGetInt64(out long count)
				? count
				: 0;
	}

	// A field of another type is as good as missing, so one odd reply never stops a job's cost.
	private static string? Text(JsonElement element)
	{
		return element.ValueKind == JsonValueKind.String ? element.GetString() : null;
	}
}
