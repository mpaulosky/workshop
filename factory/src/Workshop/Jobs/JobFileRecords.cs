// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFileRecords.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;

namespace Workshop.Jobs;

/// <summary>
///   <c>intake.json</c> as intake wrote it. Each value is read as text and parsed by name, so a number never stands in
///   for a risk and a missing field is never taken as the first value.
/// </summary>
/// <param name="Kind">The kind's name.</param>
/// <param name="Risk">The risk's name.</param>
/// <param name="Surfaces">The surfaces' names.</param>
/// <param name="ProtectedFiles">The protected files the issue names, as exact paths.</param>
internal sealed record IntakeFile(
	string? Kind, string? Risk, IReadOnlyList<string?>? Surfaces, IReadOnlyList<string?>? ProtectedFiles = null);

/// <summary>
///   A <c>review-&lt;reviewer&gt;.json</c> as the orchestrator saved it.
/// </summary>
/// <param name="Verdict">The verdict.</param>
/// <param name="Findings">
///   The findings: the retro reads them, and each critical and warning one must say whether the spec forbids its fix.
/// </param>
internal sealed record ReviewFile(string? Verdict, IReadOnlyList<FindingFile?>? Findings = null);

/// <summary>
///   One finding in a <c>review-&lt;reviewer&gt;.json</c>.
/// </summary>
/// <param name="Severity">critical, warning or advisory.</param>
/// <param name="Axis">The code reviewer's spec or standards; the other reviewers give none.</param>
/// <param name="File">The file it's about.</param>
/// <param name="Problem">What's wrong.</param>
/// <param name="SpecForbidsFix">
///   Whether the spec forbids the builder's fix, which every critical and warning finding must say.
/// </param>
/// <param name="NeedsSpec">
///   Whether the fix needs a criterion or test the spec doesn't name, which sends the job back to Spec; saved answers
///   must say, but one saved before the field existed reads as null.
/// </param>
/// <param name="Instances">
///   Every place that breaks the finding's rule, as the reviewer wrote them. Read as it stands, so a value that isn't
///   an array of text never fails the whole answer: <see cref="JobFolder.ReadAnswers" /> keeps only its text.
/// </param>
/// <param name="Repeats">
///   The earlier Round whose finding named the same rule, read as it stands for the same reason.
/// </param>
internal sealed record FindingFile(
	string? Severity,
	string? Axis,
	string? File,
	string? Problem,
	bool? SpecForbidsFix = null,
	JsonElement? Instances = null,
	JsonElement? Repeats = null,
	bool? NeedsSpec = null);

/// <summary>
///   <c>approval.json</c> as the orchestrator saved it.
/// </summary>
/// <param name="Decision">The decision.</param>
/// <param name="FollowUps">What the approver left for later, which only the retro reads.</param>
/// <param name="Risks">Each open finding an escalation leaves the person, which the board and the retro show.</param>
/// <param name="Rulings">
///   The approver's ruling on each leftover. Null for an answer saved before approvals held them, or without the list.
/// </param>
internal sealed record ApprovalFile(
	string? Decision,
	IReadOnlyList<string?>? FollowUps = null,
	IReadOnlyList<string?>? Risks = null,
	IReadOnlyList<RulingFile?>? Rulings = null);

/// <summary>
///   The approver's ruling on one leftover: an open finding, or an entry in the builder's notes that names later work.
/// </summary>
/// <param name="Leftover">The leftover, in the approver's words.</param>
/// <param name="Ruling">build, spec, follow-up or drop.</param>
/// <param name="Widens">
///   On a spec ruling, whether it goes against the spec or adds behavior the issue doesn't ask for. Null when left out.
/// </param>
/// <param name="Reason">Why the approver ruled so.</param>
internal sealed record RulingFile(string? Leftover, string? Ruling, bool? Widens, string? Reason);
