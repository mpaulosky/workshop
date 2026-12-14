// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobEvent.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Jobs;

/// <summary>
///   One move in a job's history.
/// </summary>
/// <param name="From">The stage the job left.</param>
/// <param name="To">The stage the job entered.</param>
/// <param name="At">When it moved.</param>
/// <param name="Note">Why, when the caller said.</param>
/// <param name="Conflict">
///   A move back to <see cref="JobStage.Build" /> because the branch conflicts with <c>main</c>, which keeps the round.
///   Left out of the file when false.
/// </param>
/// <param name="GoAhead">
///   The branch's head when a person gave their go-ahead to merge an escalated job when it's green, on the move from
///   <see cref="JobStage.Escalated" /> to <see cref="JobStage.Approve" />. It holds until the job escalates again
///   (<see cref="Job.GoAhead" />). Left out of the file when there's none.
/// </param>
public sealed record JobEvent(
	JobStage From,
	JobStage To,
	DateTimeOffset At,
	string? Note,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Conflict = false,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? GoAhead = null);
