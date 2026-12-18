// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Otlp.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Workshop.Tests.Unit.Telemetry;

/// Writes the OTLP JSON lines an OpenTelemetry Collector's file exporter writes, one batch a line, for the tests.
/// Times are minutes after <see cref="FixedTime.Noon" />.
internal static class Otlp
{
	public const string Session = "0f8e2c55-6c1b-4a8e-9a43-0a7b3c2d1e9f";

	public static DateTimeOffset At(double minutes)
	{
		return FixedTime.Noon.AddMinutes(minutes);
	}

	public static string Spans(params string[] spans)
	{
		return """{"resourceSpans":[{"resource":{"attributes":[]},"scopeSpans":[{"scope":{"name":"cc"},"spans":["""
			+ string.Join(",", spans) + "]}]}]}";
	}

	public static string Logs(params string[] logs)
	{
		return """{"resourceLogs":[{"resource":{"attributes":[]},"scopeLogs":[{"scope":{"name":"cc"},"logRecords":["""
			+ string.Join(",", logs) + "]}]}]}";
	}

	public static string Span(
		string trace, string id, string? parent, string name, double startMinutes, double endMinutes,
		params (string Key, object Value)[] attributes)
	{
		string parentPart = parent is null ? string.Empty : $"\"parentSpanId\":\"{parent}\",";
		return $"{{\"traceId\":\"{trace}\",\"spanId\":\"{id}\",{parentPart}\"name\":\"{name}\",\"kind\":1,"
			+ $"\"startTimeUnixNano\":\"{Nanos(startMinutes)}\",\"endTimeUnixNano\":\"{Nanos(endMinutes)}\","
			+ $"\"status\":{{}},\"attributes\":[{Attributes(attributes)}]}}";
	}

	public static string Log(string name, double minutes, params (string Key, object Value)[] attributes)
	{
		return $"{{\"timeUnixNano\":\"{Nanos(minutes)}\",\"body\":{{\"stringValue\":\"{name}\"}},"
			+ $"\"traceId\":\"t\",\"spanId\":\"s\",\"attributes\":[{Attributes(attributes)}]}}";
	}

	// An Agent call the orchestrator named, as Claude Code logs it once the call returns.
	public static string AgentResult(string toolUseId, string description, double minutes, string session = Session)
	{
		string input = Quote($$"""{"description":"{{description}}","prompt":"…","subagent_type":"workshop-builder"}""");
		return Log(
			"claude_code.tool_result", minutes, ("session.id", session), ("tool_name", "Agent"),
			("tool_use_id", toolUseId), ("tool_input", new Raw(input)), ("success", "true"));
	}

	private static string Quote(string text)
	{
		return "\"" + JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
	}

	private static string Nanos(double minutes)
	{
		return (At(minutes).ToUnixTimeMilliseconds() * 1_000_000).ToString(CultureInfo.InvariantCulture);
	}

	private static string Attributes((string Key, object Value)[] attributes)
	{
		return string.Join(",", attributes.Select(attribute =>
			"{\"key\":\"" + attribute.Key + "\",\"value\":{" + Value(attribute.Value) + "}}"));
	}

	private static string Value(object value)
	{
		return value switch
		{
			Raw raw => $"\"stringValue\":{raw.Json}",
			string text => $"\"stringValue\":{Quote(text)}",
			bool flag => $"\"boolValue\":{(flag ? "true" : "false")}",
			int or long => string.Create(CultureInfo.InvariantCulture, $"\"intValue\":\"{value}\""),
			double number => string.Create(CultureInfo.InvariantCulture, $"\"doubleValue\":{number}"),
			_ => throw new ArgumentOutOfRangeException(nameof(value)),
		};
	}

	// A string attribute already written as a JSON string literal.
	private sealed record Raw(string Json);
}
