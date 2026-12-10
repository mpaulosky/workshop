// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateJob.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using Workshop.Jobs;

namespace Workshop.Gates;

/// <summary>
///   What the gate knows about the job it judges.
/// </summary>
/// <param name="Kind">The job's kind from intake, or <see langword="null" /> when it isn't known.</param>
/// <param name="Ui">Whether intake flagged the <c>ui</c> surface, which lets the job change snapshot baselines.</param>
/// <param name="Merge">Whether to run the slow tier too (<c>checks.sh --merge</c>), as before a merge.</param>
internal sealed record GateJob(JobKind? Kind, bool Ui, bool Merge);
