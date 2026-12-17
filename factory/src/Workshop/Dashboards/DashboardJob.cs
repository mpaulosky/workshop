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
/// <param name="Answers">The gate's, each reviewer's and the approver's saved answers, in Pipeline order.</param>
/// <param name="Risks">Each open finding the approver's escalation left for the person.</param>
/// <param name="Indicators">The steps of the Approve stage its card shows (<see cref="ApproveIndicators" />).</param>
public sealed record DashboardJob(
	Job Job,
	JobCost? Cost,
	IReadOnlyList<JobFile> Files,
	IReadOnlyList<JobAnswer> Answers,
	IReadOnlyList<string> Risks,
	IReadOnlyList<JobIndicator> Indicators);
