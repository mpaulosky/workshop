// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardJob.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   What the dashboard knows of one job: its <c>job.json</c>, its <c>cost.json</c> once its merge or <c>cost.cs</c>
///   wrote one, and the answers saved in its folder.
/// </summary>
/// <param name="Job">The job.</param>
/// <param name="Cost">
///   What its agents cost, or <see langword="null" /> before its merge or <c>cost.cs</c> wrote it.
/// </param>
/// <param name="Files">Its Markdown and JSON files, other than <c>job.json</c>.</param>
/// <param name="Answers">
///   The shown Stage's saved answers: each reviewer's at Review, the approver's at Approve; and a cost that can't be
///   read, at every Stage.
/// </param>
/// <param name="Risks">Each open finding the approver's escalation left for the person.</param>
/// <param name="Indicators">
///   The shown Stage's chips: <see cref="StageIndicators" /> at Intake, Spec, Build and Gate, and the steps of the
///   Approve stage (<see cref="ApproveIndicators" />) at Approve.
/// </param>
/// <param name="Question">
///   The question the job waits on its person with, or <see langword="null" /> when it has none, its
///   <c>question.json</c> isn't a valid question, or the job has finished.
/// </param>
/// <param name="AskedAt">When that question was asked, which orders the board's <c>Needs you</c> panel.</param>
public sealed record DashboardJob(
	Job Job,
	JobCost? Cost,
	IReadOnlyList<JobFile> Files,
	IReadOnlyList<JobAnswer> Answers,
	IReadOnlyList<string> Risks,
	IReadOnlyList<JobIndicator> Indicators,
	JobQuestion? Question = null,
	DateTimeOffset? AskedAt = null)
{
	/// <summary>
	///   Gets how many times the job has moved to Build, whatever sent it there. It goes up where the Round is kept too:
	///   after a return to Spec for tests, after a widening that wasn't given the extra Rounds, and for a conflict with
	///   <c>main</c>.
	/// </summary>
	public int Builds => Job.History.Count(move => move.To == JobStage.Build);
}
