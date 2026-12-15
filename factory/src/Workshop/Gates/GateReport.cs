// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateReport.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Gates;

/// <summary>
///   <c>factory/jobs/&lt;issue&gt;/gate.json</c>: the last gate run on a job.
/// </summary>
/// <param name="Issue">The job's issue number.</param>
/// <param name="Head">The commit the gate judged.</param>
/// <param name="Passed">Whether every check passed.</param>
/// <param name="At">When the run finished.</param>
/// <param name="Failures">Every failed check.</param>
/// <param name="HumanPaths">
///   The changed files that match <c>humanPaths</c> in <c>factory/config.json</c>, which a person decides on; none when
///   no file does, and <see langword="null" /> in a report written before the Gate listed them.
/// </param>
/// <param name="ProtectedChanged">
///   The protected paths a manual job changed, which the Manual Gate lists instead of failing it, or on a
///   <see cref="Jobs.JobTrack.Workshop" /> job the ones intake's <c>protectedFiles</c> names, which hold its push for a
///   person; <see langword="null" /> in a report written before the Gate listed them.
/// </param>
/// <param name="FlakyTests">
///   The tests that failed and then passed when <c>checks.sh</c> reran them, as <c>Project: Class.Method</c>, which
///   don't fail the gate; none when no test did, and <see langword="null" /> in a report written before the Gate listed
///   them.
/// </param>
/// <param name="UiPaths">
///   The changed files that match <c>uiPaths</c> in <c>factory/config.json</c>, which add the UX and UI reviewers; none
///   when no file does, and <see langword="null" /> in a report written before the Gate listed them.
/// </param>
/// <param name="Held">
///   Whether the Gate passed a Workshop job with <paramref name="ProtectedChanged" /> and, asked to push, held the push
///   for a person's go-ahead instead.
/// </param>
public sealed record GateReport(
	int Issue,
	string Head,
	bool Passed,
	DateTimeOffset At,
	IReadOnlyList<GateFailure> Failures,
	IReadOnlyList<string>? HumanPaths,
	IReadOnlyList<string>? ProtectedChanged = null,
	IReadOnlyList<string>? FlakyTests = null,
	IReadOnlyList<string>? UiPaths = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Held = false);
