// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobAnswers.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   Every review and approval a job's folder holds, from each Round: what the retro counts.
/// </summary>
/// <param name="Reviewers">Each reviewer that answered in any Round, by name.</param>
/// <param name="Findings">Every Round's findings, oldest Round first.</param>
/// <param name="Approvals">Every Round's approval, oldest Round first.</param>
/// <param name="Unreadable">The answers that couldn't be read, relative to the job's folder.</param>
public sealed record JobAnswers(
	IReadOnlyList<string> Reviewers,
	IReadOnlyList<ReviewFinding> Findings,
	IReadOnlyList<RoundApproval> Approvals,
	IReadOnlyList<string> Unreadable);

/// <summary>
///   One reviewer's finding in one Round.
/// </summary>
/// <param name="Round">The Round it was raised in.</param>
/// <param name="Reviewer">The reviewer's name, such as <c>code</c>.</param>
/// <param name="Severity">critical, warning or advisory.</param>
/// <param name="Axis">The code reviewer's spec or standards, or <see langword="null" />.</param>
/// <param name="File">The file it's about, or <see langword="null" />.</param>
/// <param name="Problem">What's wrong, naming the rule it breaks.</param>
/// <param name="Instances">Every place the reviewer found that breaks the same rule, in the order written.</param>
/// <param name="Repeats">
///   The earlier Round whose finding named the same rule, or <see langword="null" /> when it's the first.
/// </param>
public sealed record ReviewFinding(
	int Round,
	string Reviewer,
	string Severity,
	string? Axis,
	string? File,
	string Problem,
	IReadOnlyList<string> Instances,
	int? Repeats);

/// <summary>
///   The approver's answer in one Round.
/// </summary>
/// <param name="Round">The Round.</param>
/// <param name="Decision">approve, changes or escalate.</param>
/// <param name="FollowUps">What it left for later.</param>
/// <param name="Risks">Each open finding it escalated for the person.</param>
public sealed record RoundApproval(
	int Round, string Decision, IReadOnlyList<string> FollowUps, IReadOnlyList<string> Risks);
