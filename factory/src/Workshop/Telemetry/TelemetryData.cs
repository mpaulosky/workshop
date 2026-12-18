// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TelemetryData.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Telemetry;

/// <summary>
///   What <see cref="OtlpLines" /> kept from Claude Code's telemetry: the spans of this repository's sessions and the
///   Agent calls the orchestrator named.
/// </summary>
/// <param name="Spans">The spans, in the order they were read.</param>
/// <param name="AgentCalls">Each Agent call's tool use and the description it was given.</param>
/// <param name="SkippedLines">Lines that weren't an OTLP batch, such as one the collector is still writing.</param>
public sealed record TelemetryData(
	IReadOnlyList<TelemetrySpan> Spans, IReadOnlyList<AgentCall> AgentCalls, int SkippedLines);

/// <summary>
///   One span, with only the attributes the report reads.
/// </summary>
/// <param name="TraceId">Its trace.</param>
/// <param name="SpanId">Its own ID.</param>
/// <param name="ParentSpanId">Its parent's ID, or <see langword="null" /> at a trace's root.</param>
/// <param name="Name">Such as <c>claude_code.tool</c> or <c>claude_code.llm_request</c>.</param>
/// <param name="Start">When it started.</param>
/// <param name="End">When it ended.</param>
/// <param name="Attributes">The kept attributes, each value as text.</param>
public sealed record TelemetrySpan(
	string TraceId,
	string SpanId,
	string? ParentSpanId,
	string Name,
	DateTimeOffset Start,
	DateTimeOffset End,
	IReadOnlyDictionary<string, string> Attributes)
{
	/// <summary>
	///   Reads an attribute.
	/// </summary>
	/// <param name="key">Its key.</param>
	/// <returns>Its value, or <see langword="null" /> when the span hasn't one.</returns>
	public string? Attribute(string key)
	{
		return Attributes.TryGetValue(key, out string? value) ? value : null;
	}
}

/// <summary>
///   An Agent call, as Claude Code logs it once it returns.
/// </summary>
/// <param name="ToolUseId">The tool use, which its <c>claude_code.tool</c> span carries too.</param>
/// <param name="Description">What the orchestrator named it, such as <c>#42 builder round 1</c>.</param>
public sealed record AgentCall(string ToolUseId, string Description);
