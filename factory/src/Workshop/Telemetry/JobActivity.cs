// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobActivity.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.RegularExpressions;

using Workshop.Jobs;

namespace Workshop.Telemetry;

/// <summary>
///   What Claude Code's telemetry shows of one job: the agent runs the orchestrator named
///   <c>#&lt;issue&gt; &lt;role&gt;</c> and the calls of <c>factory/bin</c> scripts that named the issue.
/// </summary>
/// <param name="Agents">The agent runs, by when they started.</param>
/// <param name="Scripts">The script calls, by when they started.</param>
public sealed partial record JobActivity(IReadOnlyList<AgentActivity> Agents, IReadOnlyList<ScriptActivity> Scripts)
{
	private const string ToolSpan = "claude_code.tool";
	private const string ExecutionSpan = "claude_code.tool.execution";
	private const string ModelSpan = "claude_code.llm_request";

	/// <summary>
	///   Finds the job's agent runs and script calls. An Agent call's description names the job; its
	///   <c>claude_code.tool</c> span has the same tool use, and the subagent's own spans nest under that span's
	///   execution, even when the call ran in the background and returned at once. So a run's time is from its call to
	///   its last span, and its model calls, tokens, cost and tool calls are the spans under it. The join is made after
	///   the fact: a subagent's spans are sent before the call that names them returns.
	/// </summary>
	/// <param name="job">The job, whose history gives each run its round.</param>
	/// <param name="data">The telemetry of the repository's sessions.</param>
	/// <returns>What the job did.</returns>
	public static JobActivity Collect(Job job, TelemetryData data)
	{
		ArgumentNullException.ThrowIfNull(job);
		ArgumentNullException.ThrowIfNull(data);
		Dictionary<string, TelemetrySpan> calls = [];
		Dictionary<(string Trace, string Parent), List<TelemetrySpan>> children = [];
		foreach (TelemetrySpan span in data.Spans)
		{
			if (span.Name == ToolSpan && span.Attribute("tool_use_id") is string toolUseId)
			{
				calls.TryAdd(toolUseId, span);
			}

			if (span.ParentSpanId is string parent)
			{
				(children.TryGetValue((span.TraceId, parent), out List<TelemetrySpan>? list)
					? list
					: children[(span.TraceId, parent)] = []).Add(span);
			}
		}

		List<AgentActivity> agents = [];
		HashSet<string> seen = new(StringComparer.Ordinal);
		foreach (AgentCall call in data.AgentCalls)
		{
			if (seen.Add(call.ToolUseId) && Role(call.Description, job.Issue) is string role
				&& calls.TryGetValue(call.ToolUseId, out TelemetrySpan? span))
			{
				agents.Add(Agent(job, role, call.Description, span, children));
			}
		}

		List<ScriptActivity> scripts = [];
		foreach (TelemetrySpan span in data.Spans)
		{
			if (span.Name == ToolSpan && span.Attribute("full_command") is string command
				&& Script(command, job.Issue) is (string script, string call))
			{
				scripts.Add(new ScriptActivity(script, call, span.Start, span.End - span.Start, Succeeded(span, children)));
			}
		}

		return new JobActivity([.. agents.OrderBy(run => run.Start)], [.. scripts.OrderBy(run => run.Start)]);
	}

	// The round the job was in at a moment: one more for each move to Build before it but a move for a conflict.
	internal static int RoundAt(Job job, DateTimeOffset at)
	{
		return job.History.Count(move => move.To == JobStage.Build && !move.Conflict && move.At <= at);
	}

	private static AgentActivity Agent(
		Job job, string role, string description, TelemetrySpan call,
		Dictionary<(string Trace, string Parent), List<TelemetrySpan>> children)
	{
		List<TelemetrySpan> under = [];
		Stack<TelemetrySpan> open = new([call]);
		while (open.TryPop(out TelemetrySpan? span))
		{
			foreach (TelemetrySpan child in children.GetValueOrDefault((span.TraceId, span.SpanId)) ?? [])
			{
				under.Add(child);
				open.Push(child);
			}
		}

		DateTimeOffset end = under.Select(span => span.End).Append(call.End).Max();
		List<TelemetrySpan> models = [.. under.Where(span => span.Name == ModelSpan)];
		List<TelemetrySpan> tools = [.. under.Where(span => span.Name == ToolSpan)];
		return new AgentActivity(
			role,
			description,
			RoundAt(job, call.Start),
			call.Start,
			end - call.Start,
			models.Count,
			models.Sum(span => Number(span.Attribute("input_tokens")) + Number(span.Attribute("cache_read_tokens"))
				+ Number(span.Attribute("cache_creation_tokens"))),
			models.Sum(span => Number(span.Attribute("output_tokens"))),
			models.Sum(span => Money(span.Attribute("cost_usd"))),
			tools.Count,
			tools.Count(tool => Succeeded(tool, children) == false),
			Succeeded(call, children));
	}

	// A tool call's outcome is on its execution span, a child of the call's own span.
	private static bool? Succeeded(
		TelemetrySpan call, Dictionary<(string Trace, string Parent), List<TelemetrySpan>> children)
	{
		return (children.GetValueOrDefault((call.TraceId, call.SpanId)) ?? [])
			.FirstOrDefault(span => span.Name == ExecutionSpan)?.Attribute("success") switch
		{
			"true" => true,
			"false" => false,
			_ => null,
		};
	}

	private static string? Role(string description, int issue)
	{
		Match match = AgentDescription().Match(description);
		return match.Success && Issue(match.Groups["issue"].Value) == issue ? match.Groups["role"].Value : null;
	}

	private static (string Script, string Call)? Script(string command, int issue)
	{
		Match match = ScriptCommand().Match(command);
		return match.Success && Issue(match.Groups["issue"].Value) == issue
			? (match.Groups["script"].Value, match.Groups["call"].Value.TrimEnd())
			: null;
	}

	private static int Issue(string text)
	{
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue) ? issue : 0;
	}

	private static long Number(string? text)
	{
		return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) ? number : 0;
	}

	private static decimal Money(string? text)
	{
		return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal usd) ? usd : 0;
	}

	[GeneratedRegex(
		@"^#(?<issue>[0-9]+) (?<role>[a-z][a-z-]*)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex AgentDescription();

	// factory/bin/<script>.cs -- [verb] <issue> [more], up to a pipe, a redirection such as 2>&1, or the next command.
	[GeneratedRegex(
		@"factory/bin/(?<call>(?<script>[a-z]+)\.cs -- (?:[a-z-]+ )?(?<issue>[0-9]+)(?![0-9])"
		+ @"(?:[^|;&<> ]| (?![0-9]*[<>]))*)",
		RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex ScriptCommand();
}
