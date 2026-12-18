// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobActivityTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Jobs;
using Workshop.Telemetry;

namespace Workshop.Tests.Unit.Telemetry;

public sealed class JobActivityTests
{
	private static readonly HashSet<string> s_sessions = [Otlp.Session];

	// Intake at 0, Spec from 10, Build (round 1) from 20, sent back to Build (round 2) at 60.
	private static readonly Job s_job = new(
		42, "Add a thing", JobStage.Build, 2,
		[
			new JobEvent(JobStage.Intake, JobStage.Spec, Otlp.At(10), "accepted"),
			new JobEvent(JobStage.Spec, JobStage.Build, Otlp.At(20), null),
			new JobEvent(JobStage.Build, JobStage.Gate, Otlp.At(40), null),
			new JobEvent(JobStage.Gate, JobStage.Review, Otlp.At(45), null),
			new JobEvent(JobStage.Review, JobStage.Build, Otlp.At(60), "changes"),
		]);

	[Fact]
	public void Collect_AgentRun_AddsUpTheSpansUnderItsAgentCall()
	{
		// Arrange: a background Agent call returns at once; its subagent's spans nest under its execution span.
		string[] lines =
		[
			Otlp.Spans(
				Otlp.Span("t1", "agent", "turn", "claude_code.tool", 21, 21.1, Session(), ("tool_name", "Agent"),
					("tool_use_id", "toolu_1")),
				Otlp.Span("t1", "agent-run", "agent", "claude_code.tool.execution", 21, 21.1, Session(), ("success", "true")),
				Otlp.Span("t1", "llm-1", "agent-run", "claude_code.llm_request", 21.5, 23, Session(), ("cost_usd", 0.5),
					("input_tokens", 1000L), ("output_tokens", 200L), ("cache_read_tokens", 50_000L),
					("cache_creation_tokens", 4000L)),
				Otlp.Span("t1", "bash", "agent-run", "claude_code.tool", 24, 25, Session(), ("tool_name", "Bash")),
				Otlp.Span("t1", "bash-run", "bash", "claude_code.tool.execution", 24, 25, Session(), ("success", "false")),
				Otlp.Span("t1", "llm-2", "agent-run", "claude_code.llm_request", 26, 30, Session(), ("cost_usd", 0.25),
					("input_tokens", 3000L), ("output_tokens", 100L)),
				Otlp.Span("t1", "elsewhere", "turn", "claude_code.llm_request", 22, 90, Session(), ("cost_usd", 9.0))),
			Otlp.Logs(Otlp.AgentResult("toolu_1", "#42 builder round 1", 30)),
		];

		// Act
		JobActivity activity = JobActivity.Collect(s_job, OtlpLines.Read(lines, s_sessions));

		// Assert
		AgentActivity run = activity.Agents.Should().ContainSingle().Subject;
		run.Should().BeEquivalentTo(new AgentActivity(
			"builder", "#42 builder round 1", 1, Otlp.At(21), TimeSpan.FromMinutes(9), 2, 58_000, 300, 0.75m, 1, 1, true));
	}

	[Fact]
	public void Collect_AgentRuns_TakeTheRoundTheJobWasInWhenTheyStarted()
	{
		// Arrange
		string[] lines =
		[
			Otlp.Spans(
				AgentSpan("t1", "a", "toolu_1", 5),
				AgentSpan("t2", "b", "toolu_2", 61),
				AgentSpan("t3", "c", "toolu_3", 62)),
			Otlp.Logs(
				Otlp.AgentResult("toolu_1", "#42 intake", 6),
				Otlp.AgentResult("toolu_2", "#42 builder round 2", 62),
				Otlp.AgentResult("toolu_3", "#7 builder round 1", 63)),
		];

		// Act
		JobActivity activity = JobActivity.Collect(s_job, OtlpLines.Read(lines, s_sessions));

		// Assert
		activity.Agents.Select(run => (run.Role, run.Round)).Should().Equal(("intake", 0), ("builder", 2));
	}

	[Fact]
	public void Collect_ScriptCalls_ListsOnlyThisIssuesWithTheirOutcome()
	{
		// Arrange
		string[] lines =
		[
			Otlp.Spans(
				ScriptSpan(
					"t1", "g", "dotnet run --no-launch-profile factory/bin/gate.cs -- 42 --push 2>&1 | tail -15", 39, 40),
				Otlp.Span("t1", "g-run", "g", "claude_code.tool.execution", 39, 40, Session(), ("success", "false")),
				ScriptSpan("t1", "m", "dotnet run --no-launch-profile factory/bin/job.cs -- move 42 review", 44, 44.5),
				Otlp.Span("t1", "m-run", "m", "claude_code.tool.execution", 44, 44.5, Session(), ("success", "true")),
				ScriptSpan("t1", "o", "dotnet run --no-launch-profile factory/bin/job.cs -- move 421 review", 44, 45),
				ScriptSpan("t1", "x", "dotnet run --no-launch-profile factory/bin/gate.cs -- --long-lines .", 46, 47)),
		];

		// Act
		JobActivity activity = JobActivity.Collect(s_job, OtlpLines.Read(lines, s_sessions));

		// Assert
		activity.Scripts.Should().BeEquivalentTo(
			[
				new ScriptActivity("gate", "gate.cs -- 42 --push", Otlp.At(39), TimeSpan.FromMinutes(1), false),
				new ScriptActivity("job", "job.cs -- move 42 review", Otlp.At(44), TimeSpan.FromSeconds(30), true),
			],
			options => options.WithStrictOrdering());
	}

	private static (string Key, object Value) Session()
	{
		return ("session.id", Otlp.Session);
	}

	private static string AgentSpan(string trace, string id, string toolUseId, double minutes)
	{
		return Otlp.Span(trace, id, null, "claude_code.tool", minutes, minutes + 1, Session(), ("tool_name", "Agent"),
			("tool_use_id", toolUseId));
	}

	private static string ScriptSpan(string trace, string id, string command, double start, double end)
	{
		return Otlp.Span(trace, id, null, "claude_code.tool", start, end, Session(), ("tool_name", "Bash"),
			("full_command", command));
	}
}
