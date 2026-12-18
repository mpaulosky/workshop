// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AgentActivity.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Telemetry;

/// <summary>
///   One agent run of a job, from Claude Code's telemetry.
/// </summary>
/// <param name="Role">The role the orchestrator named, such as <c>builder</c> or <c>reviewer-code</c>.</param>
/// <param name="Description">The whole name, such as <c>#42 builder round 1</c>.</param>
/// <param name="Round">The job's build round when it started: 0 before the first build.</param>
/// <param name="Start">When the orchestrator called it.</param>
/// <param name="Took">From the call to the run's last span.</param>
/// <param name="ModelCalls">Its requests to the model.</param>
/// <param name="InputTokens">
///   The input tokens of those requests, those read from the cache and written to it included.
/// </param>
/// <param name="OutputTokens">Their output tokens.</param>
/// <param name="CostUsd">What Claude Code priced them at.</param>
/// <param name="ToolCalls">The tools it called.</param>
/// <param name="FailedToolCalls">How many of those failed.</param>
/// <param name="Succeeded">
///   Whether the Agent call itself succeeded; <see langword="null" /> when it isn't known.
/// </param>
public sealed record AgentActivity(
	string Role,
	string Description,
	int Round,
	DateTimeOffset Start,
	TimeSpan Took,
	int ModelCalls,
	long InputTokens,
	long OutputTokens,
	decimal CostUsd,
	int ToolCalls,
	int FailedToolCalls,
	bool? Succeeded);
