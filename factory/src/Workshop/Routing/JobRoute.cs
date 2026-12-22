// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobRoute.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Routing;

/// <summary>
///   <c>factory/jobs/&lt;issue&gt;/route.json</c>: the spec-writer's, spec reviewer's and builder's models and
///   the reviewers a job gets.
/// </summary>
/// <param name="Issue">The job's issue number.</param>
/// <param name="SpecWriter">The spec-writer's model alias.</param>
/// <param name="Reviewers">The reviewers, code review first.</param>
/// <param name="Builder">The builder's model alias, or null when <c>routing.builder</c> is left out.</param>
/// <param name="SpecReviewer">
///   The spec reviewer's model alias, or null in a route written before the spec review existed.
/// </param>
public sealed record JobRoute(
	int Issue,
	string SpecWriter,
	IReadOnlyList<ReviewerAssignment> Reviewers,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Builder = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SpecReviewer = null);
