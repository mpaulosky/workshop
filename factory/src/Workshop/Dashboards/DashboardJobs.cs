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
///   and a chip for each saved answer.
/// </summary>
public static class DashboardJobs
{
	// The page shows a job's answers, not what's too big to read there: a file past this many characters is cut.
	private const int MaxFileLength = 100_000;

	/// <summary>
	///   Reads every job.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static IReadOnlyList<DashboardJob> Load(JobFolders folders)
	{
		ArgumentNullException.ThrowIfNull(folders);
		List<DashboardJob> jobs = [];
		foreach (Job job in folders.ListJobs())
		{
			JobFolder folder = folders.For(job.Issue);
			IReadOnlyList<JobFile> files = [.. folder.ReadTextFiles().Select(Cut)];
			Outcome<JobCost> cost = folder.ReadCost();
			Outcome<Approval> approval = folder.ReadApproval();
			jobs.Add(new DashboardJob(job, cost.Value, files, Answers(folder, approval, cost), approval.Value?.Risks ?? []));
		}

		return jobs;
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
