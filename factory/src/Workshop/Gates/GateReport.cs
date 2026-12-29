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
///   The changed files that match <c>humanPaths</c> in <c>factory/config.json</c> or, on a Workshop job while
///   <c>gate.jobsMayAddFiles</c> is on, only stand for one that does (<see cref="ProtectedPaths.StandingFor" />),
///   which a person decides on; none when no file does, and <see langword="null" /> in a report written before the Gate
///   listed them.
/// </param>
/// <param name="ProtectedChanged">
///   The protected paths a manual job changed, which the Manual Gate lists instead of failing it, or on a
///   <see cref="Jobs.JobTrack.Workshop" /> job the ones intake's <c>protectedFiles</c> names and the ones
///   <c>gate.jobsMayAddFiles</c> let it add, a path that only stands for a protected one
///   (<see cref="ProtectedPaths.StandingFor" />) among them while that setting is on, which hold its push where a
///   person reviews them; <see langword="null" /> in a report written before the Gate listed them.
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
/// <param name="Main">
///   GitHub's <c>main</c>, which the Gate compared the branch with; <see langword="null" /> in a report written before
///   the Gate recorded it.
/// </param>
/// <param name="Merge">Whether the checks ran their slow tier too (<c>checks.sh --merge</c>).</param>
/// <param name="Intake">
///   The SHA-256 of the <c>intake.json</c> the Gate judged by, in lowercase hex; <see langword="null" /> when there was
///   none.
/// </param>
/// <param name="ChecksFrom">
///   When the earlier passing run whose checks this one reused finished; left out when the checks ran.
/// </param>
/// <param name="Tightening">
///   The tightening check's verdict on each of <paramref name="ProtectedChanged" />, in their order, which is advisory
///   and decides nothing; none when no protected file changed, and <see langword="null" /> in a report written before
///   the Gate judged it.
/// </param>
/// <param name="NoPersonReview">
///   Whether no person reviews this job's protected or <c>humanPaths</c> changes: the run passed, the job isn't a
///   manual one, and the repository's <c>personReviewsProtected</c> is <see langword="false" /> in a main checkout
///   whose <c>factory/config.json</c> is the one GitHub's <c>main</c> holds. It's a record only: agents can write this
///   file, so <c>/workshop</c> and the approver go by the line <c>gate.cs</c> prints, never by this field. Left out
///   when <see langword="false" />, as <paramref name="Held" /> is.
/// </param>
/// <param name="AddedFiles">
///   The ones of <paramref name="ProtectedChanged" /> the issue doesn't name, which <c>gate.jobsMayAddFiles</c> let the
///   job change; left out when there are none.
/// </param>
/// <param name="FreshRunExitCode">
///   The exit code of the checks that ran in a fresh checkout of the judged commit and didn't pass, whatever the run in
///   the job's worktree then gave, which alone decides. It's a record only: it changes no verdict. Left out when no such
///   run failed, as in a run that reused an earlier one's checks, and <see langword="null" /> in a report written before
///   the Gate kept it.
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
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Held = false,
	string? Main = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Merge = false,
	string? Intake = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] DateTimeOffset? ChecksFrom = null,
	IReadOnlyList<TighteningVerdict>? Tightening = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NoPersonReview = false,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	IReadOnlyList<string>? AddedFiles = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int? FreshRunExitCode = null);
