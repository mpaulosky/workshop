// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Triage.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using Workshop.Jobs;

namespace Workshop.Routing;

/// <summary>
///   What intake decided about a job that decides its spec-writer's model and its reviewers.
/// </summary>
/// <param name="Kind">The job's kind.</param>
/// <param name="Risk">The job's risk.</param>
/// <param name="Surfaces">The surfaces it touches.</param>
public sealed record Triage(JobKind Kind, Risk Risk, IReadOnlyList<Surface> Surfaces);
