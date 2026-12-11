// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobRoute.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Routing;

/// <summary>
///   <c>factory/jobs/&lt;issue&gt;/route.json</c>: the spec-writer's model and the reviewers a job gets.
/// </summary>
/// <param name="Issue">The job's issue number.</param>
/// <param name="SpecWriter">The spec-writer's model alias.</param>
/// <param name="Reviewers">The reviewers, code review first.</param>
public sealed record JobRoute(int Issue, string SpecWriter, IReadOnlyList<ReviewerAssignment> Reviewers);
