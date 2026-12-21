// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubIssue.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workshop.Issues;

/// <summary>
///   The fields the Workshop reads from GitHub's issues API. GitHub lists pull requests there too, marked by
///   <c>pull_request</c>.
/// </summary>
/// <param name="Number">The issue number.</param>
/// <param name="Title">The title.</param>
/// <param name="PullRequest">Present only on a pull request.</param>
/// <param name="Dependencies">The counts of GitHub's "blocked by" relationship.</param>
/// <param name="Labels">The labels it carries.</param>
/// <param name="Milestone">Its milestone, or <see langword="null" /> when it has none.</param>
/// <param name="Id">GitHub's own id for it, which names it as a blocker and is larger than an <see cref="int" />.</param>
/// <param name="State"><c>open</c> or <c>closed</c>.</param>
internal sealed record GitHubIssue(
	int Number,
	string Title,
	[property: JsonPropertyName("pull_request")] JsonElement? PullRequest,
	[property: JsonPropertyName("issue_dependencies_summary")] GitHubDependencies? Dependencies,
	List<GitHubLabel>? Labels = null,
	GitHubMilestone? Milestone = null,
	long Id = 0,
	string? State = null);

/// <summary>An issue's milestone, as GitHub's REST API returns it: only its number is read.</summary>
/// <param name="Number">The milestone's number.</param>
internal sealed record GitHubMilestone(int Number);
