// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateRun.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   How a job's gate went: what it found, and whether its branch was pushed. A push that fails after a pass keeps the
///   pass and carries the push's error, so the caller can report both.
/// </summary>
/// <param name="Issue">The job's issue number.</param>
/// <param name="Head">The commit the gate judged.</param>
/// <param name="Failures">Every rule the commits broke; none when they passed.</param>
/// <param name="Tests">How many tests the checks ran.</param>
/// <param name="Pushed">
///   Whether the branch was pushed to the trusted repository <c>factory/config.json</c> names on GitHub.
/// </param>
/// <param name="ErrorCode">The push's error code, such as <c>Gate.PushFailed</c>, or <see langword="null" />.</param>
/// <param name="Message">The push's error, or <see langword="null" />.</param>
/// <param name="Held">
///   Whether a pass with protected changes kept the branch local for a person's go-ahead, instead of pushing it.
/// </param>
/// <param name="ReusedFrom">
///   When the passing run whose checks this one reused finished, at the same head and GitHub <c>main</c>; every other
///   rule was judged afresh. <see langword="null" /> when the checks ran.
/// </param>
/// <param name="NoPersonReview">
///   Whether no person reviews this job's protected or <c>humanPaths</c> changes, as
///   <see cref="GateReport.NoPersonReview" /> says: the one word <c>gate.cs</c> prints for <c>/workshop</c> to go by.
/// </param>
public sealed record GateRun(
	int Issue,
	string Head,
	IReadOnlyList<GateFailure> Failures,
	int Tests,
	bool Pushed,
	string? ErrorCode,
	string? Message,
	bool Held = false,
	DateTimeOffset? ReusedFrom = null,
	bool NoPersonReview = false)
{
	/// <summary>
	///   Gets a value indicating whether the commits broke no rule.
	/// </summary>
	public bool Passed => Failures.Count == 0;
}
