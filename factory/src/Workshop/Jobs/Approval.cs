// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Approval.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   The approver's saved answer, as the scripts read it back.
/// </summary>
/// <param name="Decision">Its decision: <c>approve</c>, <c>changes</c> or <c>escalate</c>.</param>
/// <param name="Risks">
///   Each open finding an escalation leaves for the person: one that lets someone get or keep access, or leaves a
///   criterion unproven. Empty for any other decision.
/// </param>
public sealed record Approval(string Decision, IReadOnlyList<string> Risks);
