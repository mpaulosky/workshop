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
///   <see cref="JobStage.Escalated" /> to <see cref="JobStage.Approve" />. It holds until the job escalates again,
///   goes back to Spec, or goes back to Build on a move that ends it (<see cref="Job.GoAhead" />). Left out of the
///   file when there's none.
/// </param>
/// <param name="ProtectedPatch">
///   On a go-ahead for a Workshop job whose Gate listed <c>protectedChanged</c>, the <c>git patch-id --verbatim</c> of
///   <c>git diff &lt;main&gt;...&lt;head&gt; -- &lt;files&gt;</c> against GitHub's <c>main</c>, over the protected
///   files intake listed and the ones <c>gate.json</c> lists as <c>addedFiles</c>, read with 3 lines of context
///   (<c>-U3</c>) and with 10 (<c>-U10</c>), joined with a hash of those files' modes and paths at the head: the
///   protected changes the person saw, and where they stand. The go-ahead holds only while the branch's protected
///   changes still have it, so a merge of <c>main</c> keeps it unless it changes the job's hunks or a line within 10
///   lines of them. Left out of the file when there's none.
/// </param>
/// <param name="ProtectedFiles">
///   On the move to <see cref="JobStage.Spec" />, the protected files intake listed, which the move checked the issue's
///   author may name. Of the files <c>intake.json</c> lists, the Gate trusts only these, whatever it lists later. Left
///   out of the file when there are none.
/// </param>
/// <param name="Tests">
///   A move back to <see cref="JobStage.Spec" /> from Review, for the spec-writer to give a test to each criterion
///   Review found untested. It keeps the round, and so does the build that follows it. Left out of the file when
///   false.
/// </param>
/// <param name="GoAheadEnded">
///   A move back to <see cref="JobStage.Build" /> from <see cref="JobStage.Approve" /> that ends the go-ahead given
///   before it, whatever its note says: only one given after it holds. Left out of the file when false.
/// </param>
/// <param name="AuthorCanWrite">
///   On a Workshop job's move to <see cref="JobStage.Spec" /> where <c>gate.jobsMayAddFiles</c> is <c>true</c>, whether
///   the issue's author had write access to the repository. It's only a record: the Gate asks GitHub itself before the
///   job adds a protected file. A later move back to Spec carries it forward. Left out of the file when false.
/// </param>
public sealed record JobEvent(
	JobStage From,
	JobStage To,
	DateTimeOffset At,
	string? Note,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Conflict = false,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? GoAhead = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? ProtectedPatch = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
	IReadOnlyList<string>? ProtectedFiles = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Tests = false,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool GoAheadEnded = false,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool AuthorCanWrite = false);
