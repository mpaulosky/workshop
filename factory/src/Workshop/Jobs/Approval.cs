// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Approval.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   The approver's saved answer, as the scripts read it back.
/// </summary>
/// <param name="Decision">Its decision: <c>approve</c>, <c>changes</c> or <c>escalate</c>.</param>
public sealed record Approval(string Decision);
