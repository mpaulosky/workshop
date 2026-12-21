// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardJobs.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   What the board shows of each job, read through <see cref="JobFolder" />: its files, cut to what a page can hold,
///   and the chips of the one Stage its card shows, so moving on clears the last Stage's chips. Intake, Spec, Build and
///   Gate show <see cref="StageIndicators" />, Review each reviewer's verdict, and Approve its steps
///   (<see cref="ApproveIndicators" />) with the approver's answer when it isn't the approve they show. An escalated
///   job, or one waiting on its issue's author, shows the Stage its last move left; a merged job the green Approve
///   steps when it reached Approve; a rejected or delivered one none. A cost that can't be read shows at every Stage.
/// </summary>
public static class DashboardJobs
{
	// The page shows a job's answers, not what's too big to read there: a file past this many characters is cut.
	private const int MaxFileLength = 100_000;

	/// <summary>
	///   Reads every job, with only the chips its folder tells: at Approve the approval, and every step of a merged job.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static IReadOnlyList<DashboardJob> Load(JobFolders folders)
	{
		ArgumentNullException.ThrowIfNull(folders);
		return [.. folders.ListJobs().Select(job => Read(folders, job, ApproveSignals.Unknown))];
	}

	/// <summary>
	///   Reads every job, asking <paramref name="probe" /> about each one at Approve or escalated from it, for its sync
	///   and checks.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <param name="probe">Asks git and GitHub about a job at Approve.</param>
	/// <param name="cancellationToken">Stops the probe.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static async Task<IReadOnlyList<DashboardJob>> LoadAsync(
		JobFolders folders, IApproveProbe probe, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(folders);
		ArgumentNullException.ThrowIfNull(probe);
		List<DashboardJob> jobs = [];
		foreach (Job job in folders.ListJobs())
		{
			ApproveSignals signals = ApproveIndicators.Probes(job)
				? await probe.ReadAsync(job, cancellationToken).ConfigureAwait(false)
				: ApproveSignals.Unknown;
			jobs.Add(Read(folders, job, signals));
		}

		return jobs;
	}

	private static DashboardJob Read(JobFolders folders, Job job, ApproveSignals signals)
	{
		JobFolder folder = folders.For(job.Issue);
		IReadOnlyList<JobFile> files = [.. folder.ReadTextFiles().Select(Cut)];
		Outcome<JobCost> cost = folder.ReadCost();
		Outcome<Approval> approval = folder.ReadApproval();
		JobStage shown = Shown(job);
		IReadOnlyList<JobIndicator> indicators = shown switch
		{
			JobStage.Intake or JobStage.Spec or JobStage.Build or JobStage.Gate => StageIndicators.For(job, shown, folder),
			JobStage.Approve or JobStage.Merged =>
				ApproveIndicators.For(job, approval.Value, folder.ApprovalWrittenAt(), signals),
			_ => [],
		};
		List<JobAnswer> answers = Answers(folder, shown, approval, cost);
		// The approval indicator says what an approve chip would, so the card shows it once.
		if (indicators.Count > 0)
		{
			answers.RemoveAll(answer => answer is { Key: "approval", Verdict: "approve" });
		}

		return new DashboardJob(job, cost.Value, files, answers, approval.Value?.Risks ?? [], indicators);
	}

	private static JobFile Cut(JobFile file)
	{
		return file.Text.Length > MaxFileLength ? file with { Text = $"{file.Text[..MaxFileLength]}\n… (cut)" } : file;
	}

	// The Stage whose chips the card shows: an escalated job, or one waiting on its issue's author, shows the one its
	// last move left; a finished one its own, which shows none unless it merged.
	private static JobStage Shown(Job job)
	{
		return job.Stage is JobStage.Escalated or JobStage.NeedsInfo && job.History.Count > 0
			? job.History[^1].From
			: job.Stage;
	}

	// The shown Stage's saved answers, then the cost: each reviewer's verdict at Review and the approver's at Approve. A
	// file that isn't there yet has no answer; one that can't be read is an answer without a verdict, so the board shows
	// it instead of hiding it.
	private static List<JobAnswer> Answers(
		JobFolder folder, JobStage shown, Outcome<Approval> approval, Outcome<JobCost> cost)
	{
		List<JobAnswer> answers = [];
		if (shown == JobStage.Review)
		{
			foreach (ReviewAnswer review in folder.ReadReviews())
			{
				answers.Add(new JobAnswer($"review-{review.Reviewer}", review.Reviewer, review.Review.Value?.Verdict));
			}
		}

		if (shown == JobStage.Approve && approval.ErrorCode != "JobFile.Missing")
		{
			answers.Add(new JobAnswer("approval", "approver", approval.Value?.Decision));
		}

		if (cost.ErrorCode is string code && code != "JobFile.Missing")
		{
			answers.Add(new JobAnswer("cost", "cost", null));
		}

		return answers;
	}
}
