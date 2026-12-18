// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     OtlpLines.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;

namespace Workshop.Telemetry;

/// <summary>
///   Reads Claude Code's telemetry as an OpenTelemetry Collector's file exporter writes it: one OTLP JSON batch a line
///   (<c>resourceSpans</c>, <c>resourceLogs</c> or <c>resourceMetrics</c>). It keeps only what the job report reads,
///   from the sessions it's given, so a month of data never sits in memory whole: spans with a few attributes, and the
///   description of each Agent call. Metrics are left out, since the spans carry the same tokens and cost.
/// </summary>
public static class OtlpLines
{
	private const string SessionKey = "session.id";

	private static readonly FrozenSet<string> s_kept = new[]
	{
		SessionKey, "tool_name", "tool_use_id", "full_command", "success", "cost_usd", "input_tokens", "output_tokens",
		"cache_read_tokens", "cache_creation_tokens",
	}.ToFrozenSet(StringComparer.Ordinal);

	private static readonly JsonElement s_empty = JsonElement.Parse("[]");

	/// <summary>
	///   Reads the lines.
	/// </summary>
	/// <param name="lines">The file's lines, read lazily.</param>
	/// <param name="sessions">The Claude Code sessions whose records count.</param>
	/// <returns>What was kept, and how many lines weren't an OTLP batch.</returns>
	public static TelemetryData Read(IEnumerable<string> lines, IReadOnlySet<string> sessions)
	{
		ArgumentNullException.ThrowIfNull(lines);
		ArgumentNullException.ThrowIfNull(sessions);
		List<TelemetrySpan> spans = [];
		List<AgentCall> calls = [];
		int skipped = 0;
		foreach (string line in lines)
		{
			if (string.IsNullOrWhiteSpace(line))
			{
				continue;
			}

			try
			{
				using JsonDocument document = JsonDocument.Parse(line);
				if (document.RootElement.ValueKind != JsonValueKind.Object)
				{
					skipped++;
					continue;
				}

				ReadSpans(document.RootElement, sessions, spans);
				ReadAgentCalls(document.RootElement, sessions, calls);
			}
			catch (JsonException)
			{
				skipped++;
			}
		}

		return new TelemetryData(spans, calls, skipped);
	}

	private static void ReadSpans(JsonElement batch, IReadOnlySet<string> sessions, List<TelemetrySpan> spans)
	{
		foreach (JsonElement span in Records(batch, "resourceSpans", "scopeSpans", "spans"))
		{
			Dictionary<string, string> attributes = Attributes(span, s_kept);
			if (!attributes.TryGetValue(SessionKey, out string? session) || !sessions.Contains(session))
			{
				continue;
			}

			string? parent = Text(span, "parentSpanId");
			spans.Add(new TelemetrySpan(
				Text(span, "traceId") ?? string.Empty,
				Text(span, "spanId") ?? string.Empty,
				parent is { Length: > 0 } ? parent : null,
				Text(span, "name") ?? string.Empty,
				Time(span, "startTimeUnixNano"),
				Time(span, "endTimeUnixNano"),
				attributes));
		}
	}

	private static void ReadAgentCalls(JsonElement batch, IReadOnlySet<string> sessions, List<AgentCall> calls)
	{
		HashSet<string> wanted = new(StringComparer.Ordinal) { SessionKey, "tool_name", "tool_use_id", "tool_input" };
		foreach (JsonElement log in Records(batch, "resourceLogs", "scopeLogs", "logRecords"))
		{
			if (!log.TryGetProperty("body", out JsonElement body) || Text(body, "stringValue") != "claude_code.tool_result")
			{
				continue;
			}

			Dictionary<string, string> attributes = Attributes(log, wanted);
			if (attributes.GetValueOrDefault("tool_name") != "Agent"
				|| !attributes.TryGetValue(SessionKey, out string? session) || !sessions.Contains(session)
				|| !attributes.TryGetValue("tool_use_id", out string? toolUseId)
				|| Description(attributes.GetValueOrDefault("tool_input")) is not string description)
			{
				continue;
			}

			calls.Add(new AgentCall(toolUseId, description));
		}
	}

	// tool_input is the call's input as JSON text; Claude Code may cut a long prompt short, which can leave it
	// unreadable, so the description is read with a reader that stops once it has it.
	private static string? Description(string? input)
	{
		if (input is null)
		{
			return null;
		}

		Utf8JsonReader reader = new(System.Text.Encoding.UTF8.GetBytes(input), isFinalBlock: false, default);
		try
		{
			while (reader.Read())
			{
				if (reader is { TokenType: JsonTokenType.PropertyName, CurrentDepth: 1 }
					&& reader.ValueTextEquals("description"u8) && reader.Read())
				{
					return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
				}
			}
		}
		catch (JsonException)
		{
			return null;
		}

		return null;
	}

	private static IEnumerable<JsonElement> Records(JsonElement batch, string resources, string scopes, string records)
	{
		foreach (JsonElement resource in Array(batch, resources))
		{
			foreach (JsonElement scope in Array(resource, scopes))
			{
				foreach (JsonElement record in Array(scope, records))
				{
					yield return record;
				}
			}
		}
	}

	private static JsonElement.ArrayEnumerator Array(JsonElement element, string name)
	{
		return element.ValueKind == JsonValueKind.Object
			&& element.TryGetProperty(name, out JsonElement array) && array.ValueKind == JsonValueKind.Array
				? array.EnumerateArray()
				: s_empty.EnumerateArray();
	}

	private static Dictionary<string, string> Attributes(JsonElement record, IReadOnlySet<string> keys)
	{
		Dictionary<string, string> attributes = new(StringComparer.Ordinal);
		foreach (JsonElement attribute in Array(record, "attributes"))
		{
			if (Text(attribute, "key") is string key && keys.Contains(key)
				&& attribute.TryGetProperty("value", out JsonElement value) && Value(value) is string text)
			{
				attributes[key] = text;
			}
		}

		return attributes;
	}

	// OTLP's JSON writes an AnyValue as one of stringValue, intValue (a string, being 64-bit), doubleValue or boolValue.
	private static string? Value(JsonElement value)
	{
		if (value.ValueKind != JsonValueKind.Object)
		{
			return null;
		}

		foreach (JsonProperty property in value.EnumerateObject())
		{
			return (property.Name, property.Value.ValueKind) switch
			{
				("stringValue", JsonValueKind.String) or ("intValue", JsonValueKind.String) => property.Value.GetString(),
				("intValue", JsonValueKind.Number) => property.Value.GetRawText(),
				("doubleValue", JsonValueKind.Number) =>
					property.Value.GetDouble().ToString(CultureInfo.InvariantCulture),
				("boolValue", JsonValueKind.True) => "true",
				("boolValue", JsonValueKind.False) => "false",
				_ => null,
			};
		}

		return null;
	}

	private static string? Text(JsonElement element, string name)
	{
		return element.ValueKind == JsonValueKind.Object
			&& element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
				? value.GetString()
				: null;
	}

	private static DateTimeOffset Time(JsonElement element, string name)
	{
		return long.TryParse(Text(element, name), NumberStyles.None, CultureInfo.InvariantCulture, out long nanos)
			? DateTimeOffset.UnixEpoch.AddTicks(nanos / 100)
			: DateTimeOffset.UnixEpoch;
	}
}
