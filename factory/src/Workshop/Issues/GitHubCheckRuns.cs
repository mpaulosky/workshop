// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubCheckRuns.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Issues;

/// <summary>
///   GitHub's check-runs answer for one commit.
/// </summary>
/// <param name="CheckRuns">The runs.</param>
internal sealed record GitHubCheckRuns(
	[property: JsonPropertyName("check_runs")] IReadOnlyList<GitHubCheckRun> CheckRuns);

/// <summary>
///   One check run as GitHub gives it.
/// </summary>
/// <param name="Id">The run's id.</param>
/// <param name="Name">The check's name.</param>
/// <param name="Status">GitHub's status.</param>
/// <param name="Conclusion">GitHub's conclusion once completed.</param>
/// <param name="App">The app that made it.</param>
/// <param name="CheckSuite">The check suite it belongs to: one per workflow run.</param>
internal sealed record GitHubCheckRun(
	long Id,
	string Name,
	string Status,
	string? Conclusion,
	GitHubId? App,
	[property: JsonPropertyName("check_suite")] GitHubId? CheckSuite);

/// <summary>
///   An object GitHub names by its id alone here.
/// </summary>
/// <param name="Id">The id.</param>
internal sealed record GitHubId(long Id);

/// <summary>
///   GitHub's workflow-runs answer for one commit.
/// </summary>
/// <param name="WorkflowRuns">The runs.</param>
internal sealed record GitHubWorkflowRuns(
	[property: JsonPropertyName("workflow_runs")] IReadOnlyList<GitHubWorkflowRun> WorkflowRuns);

/// <summary>
///   One workflow run: its workflow file and the check suite its jobs' check runs belong to.
/// </summary>
/// <param name="Path">The workflow file, such as <c>.github/workflows/ci.yml</c>.</param>
/// <param name="CheckSuiteId">Its check suite.</param>
/// <param name="Event">What started it, such as <c>pull_request</c> or <c>workflow_dispatch</c>.</param>
internal sealed record GitHubWorkflowRun(
	string Path,
	[property: JsonPropertyName("check_suite_id")] long CheckSuiteId,
	string? Event);
