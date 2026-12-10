// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCost.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   <c>factory/jobs/&lt;issue&gt;/cost.json</c>: what a job's agent runs cost.
/// </summary>
/// <param name="Issue">The job's issue number.</param>
/// <param name="TotalUsd">The total in US dollars.</param>
/// <param name="Runs">Each agent run.</param>
/// <param name="Unpriced">Models the runs used that have no price, counted as zero.</param>
public sealed record JobCost(int Issue, decimal TotalUsd, IReadOnlyList<AgentRunCost> Runs, IReadOnlyList<string> Unpriced);
