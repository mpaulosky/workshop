// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateJob.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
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
/// <param name="Manual">
///   Whether a person builds the job, which holds it to the Manual Gate: every rule but the protected paths.
/// </param>
/// <param name="ProtectedFiles">
///   The protected files intake listed (<c>protectedFiles</c>), the ones a Workshop job may change; none when left out.
/// </param>
/// <param name="Head">
///   The full commit the run was told to judge, the one the job's reviewers saw: a worktree at any other is refused
///   before the checks. Left out, the worktree's own head is judged.
/// </param>
/// <param name="MayAddFiles">
///   Whether <c>gate.jobsMayAddFiles</c> is on in the config the Gate was handed and the job's move to Spec recorded an
///   author with write access, so a Workshop job may change protected files intake didn't list too. It counts only while
///   that config is the one GitHub's <c>main</c> holds.
/// </param>
internal sealed record GateJob(
	JobKind? Kind, bool Ui, bool Merge, bool Manual = false, IReadOnlyList<string>? ProtectedFiles = null,
	string? Head = null, bool MayAddFiles = false);
