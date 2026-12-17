// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardJobs.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Costs;
using Workshop.Gates;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   What the board shows of each job, read through <see cref="JobFolder" />: its files, cut to what a page can hold,
///   a chip for each saved answer, and the steps of the Approve stage (<see cref="ApproveIndicators" />).
/// </summary>
public static class DashboardJobs
{
	// The page shows a job's answers, not what's too big to read there: a file past this many characters is cut.
	private const int MaxFileLength = 100_000;

	/// <summary>
	///   Reads every job, with only the indicators its folder tells: the approval, and every step of a merged job.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static IReadOnlyList<DashboardJob> Load(JobFolders folders)
	{
		ArgumentNullException.ThrowIfNull(folders);
		return [.. folders.ListJobs().Select(job => Read(folders, job, ApproveSignals.Unknown))];
	}

	/// <summary>
	///   Reads every job, asking <paramref name="probe" /> about each one at Approve or escalated from it, for its sync and
	///   checks.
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
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, approval.Value, folder.ApprovalWrittenAt(), signals);
		List<JobAnswer> answers = Answers(folder, approval, cost);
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

	// Each saved answer in Pipeline order, then the cost. A file that isn't there yet has no answer; one that can't be
	// read is an answer without a verdict, so the board shows it instead of hiding it.
	private static List<JobAnswer> Answers(JobFolder folder, Outcome<Approval> approval, Outcome<JobCost> cost)
	{
		List<JobAnswer> answers = [];
		Outcome<GateReport> gate = folder.ReadGate();
		if (gate.ErrorCode != "JobFile.Missing")
		{
			answers.Add(new JobAnswer("gate", "gate", gate.Value is GateReport report ? report.Passed ? "pass" : "fail" : null));
		}

		foreach (ReviewAnswer review in folder.ReadReviews())
		{
			answers.Add(new JobAnswer($"review-{review.Reviewer}", review.Reviewer, review.Review.Value?.Verdict));
		}

		if (approval.ErrorCode != "JobFile.Missing")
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
