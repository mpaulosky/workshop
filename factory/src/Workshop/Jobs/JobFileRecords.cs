// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFileRecords.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   <c>intake.json</c> as intake wrote it. Each value is read as text and parsed by name, so a number never stands in
///   for a risk and a missing field is never taken as the first value.
/// </summary>
/// <param name="Kind">The kind's name.</param>
/// <param name="Risk">The risk's name.</param>
/// <param name="Surfaces">The surfaces' names.</param>
internal sealed record IntakeFile(string? Kind, string? Risk, IReadOnlyList<string?>? Surfaces);

/// <summary>
///   A <c>review-&lt;reviewer&gt;.json</c> as the orchestrator saved it.
/// </summary>
/// <param name="Verdict">The verdict.</param>
internal sealed record ReviewFile(string? Verdict);

/// <summary>
///   <c>approval.json</c> as the orchestrator saved it.
/// </summary>
/// <param name="Decision">The decision.</param>
internal sealed record ApprovalFile(string? Decision);
