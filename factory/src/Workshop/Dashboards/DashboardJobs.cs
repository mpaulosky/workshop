// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardJobs.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;

using Workshop.Costs;
using Workshop.Jobs;
using Workshop.Routing;

namespace Workshop.Dashboards;

/// <summary>
///   What the board shows of each job, read through <see cref="JobFolder" />: its files, cut to what a page can hold,
///   and the chips of the one Stage its card shows, so moving on clears the last Stage's chips. Intake, Spec, Build and
///   Gate show <see cref="StageIndicators" />, Review a chip per reviewer (each one <c>route.json</c> names, then any
///   other that answered), and Approve its steps (<see cref="ApproveIndicators" />) with the approver's answer when it
///   isn't the approve they show. A review answer that can't be read stays an answer with no verdict. An escalated
///   job, or one waiting on its issue's author, shows the Stage its last move left; a merged job the green Approve
///   steps when it reached Approve; a rejected or delivered one none. A cost that can't be read shows at every Stage.
///   Given a <see cref="StallCheck" />, a job it says is stalled gets an amber <c>stalled?</c> chip after the shown
///   Stage's chips; it's asked about the job itself, not the Stage its card shows, and a <c>job.json</c> or
///   worktree it can't read costs only that chip. A job its person stopped gets an amber <c>stopped</c> chip there
///   instead, with or without a <see cref="StallCheck" />, until it's resumed or finished. A job that hasn't finished
///   also gets the question it waits on its person with, and when it was asked, whatever its Stage; a
///   <c>question.json</c> that isn't a valid question gives it none.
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
		return Load(folders, null);
	}

	/// <summary>
	///   Reads every job, with only the chips its folder tells, and the <c>stalled?</c> chip on each one
	///   <paramref name="stalls" /> says is stalled.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <param name="stalls">Says which jobs are stalled; with none, no card gets the chip.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static IReadOnlyList<DashboardJob> Load(JobFolders folders, StallCheck? stalls)
	{
		ArgumentNullException.ThrowIfNull(folders);
		return
		[
			.. folders.ListJobs()
				.Select(job => Read(folders, job, ApproveSignals.Unknown, BuildSignals.Unknown, stalls)),
		];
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
		return await LoadAsync(folders, probe, null, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///   Reads every job, asking <paramref name="approveProbe" /> about each one at Approve or escalated from it, and
	///   <paramref name="buildProbe" /> about each one whose card shows Build, for its commits.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <param name="approveProbe">Asks git and GitHub about a job at Approve; with none, none is asked.</param>
	/// <param name="buildProbe">Asks git about a job at Build; with none, none is asked.</param>
	/// <param name="cancellationToken">Stops the probes.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static Task<IReadOnlyList<DashboardJob>> LoadAsync(
		JobFolders folders, IApproveProbe? approveProbe, IBuildProbe? buildProbe, CancellationToken cancellationToken)
	{
		return LoadAsync(folders, approveProbe, buildProbe, null, cancellationToken);
	}

	/// <summary>
	///   Reads every job, asking <paramref name="approveProbe" /> about each one at Approve or escalated from it,
	///   <paramref name="buildProbe" /> about each one whose card shows Build, for its commits, and
	///   <paramref name="stalls" /> whether each one is stalled.
	/// </summary>
	/// <param name="folders">The jobs' folders.</param>
	/// <param name="approveProbe">Asks git and GitHub about a job at Approve; with none, none is asked.</param>
	/// <param name="buildProbe">Asks git about a job at Build; with none, none is asked.</param>
	/// <param name="stalls">Says which jobs are stalled; with none, no card gets the <c>stalled?</c> chip.</param>
	/// <param name="cancellationToken">Stops the probes.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public static async Task<IReadOnlyList<DashboardJob>> LoadAsync(
		JobFolders folders,
		IApproveProbe? approveProbe,
		IBuildProbe? buildProbe,
		StallCheck? stalls,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(folders);
		List<DashboardJob> jobs = [];
		foreach (Job job in folders.ListJobs())
		{
			ApproveSignals approve = approveProbe is not null && ApproveIndicators.Probes(job)
				? await approveProbe.ReadAsync(job, cancellationToken).ConfigureAwait(false)
				: ApproveSignals.Unknown;
			BuildSignals build = buildProbe is not null && Shown(job) == JobStage.Build
				? await buildProbe.ReadAsync(job, cancellationToken).ConfigureAwait(false)
				: BuildSignals.Unknown;
			jobs.Add(Read(folders, job, approve, build, stalls));
		}

		return jobs;
	}

	private static DashboardJob Read(
		JobFolders folders, Job job, ApproveSignals signals, BuildSignals build, StallCheck? stalls)
	{
		JobFolder folder = folders.For(job.Issue);
		IReadOnlyList<JobFile> files = [.. folder.ReadTextFiles().Select(Cut)];
		Outcome<JobCost> cost = folder.ReadCost();
		Outcome<Approval> approval = folder.ReadApproval();
		JobStage shown = Shown(job);
		IReadOnlyList<ReviewAnswer> reviews = shown == JobStage.Review ? folder.ReadReviews() : [];
		IReadOnlyList<JobIndicator> indicators = shown switch
		{
			JobStage.Intake or JobStage.Spec or JobStage.Build or JobStage.Gate =>
				StageIndicators.For(job, shown, folder, build),
			JobStage.Review => Reviewers(folder, reviews),
			JobStage.Approve or JobStage.Merged =>
				ApproveIndicators.For(job, approval.Value, folder.ApprovalWrittenAt(), signals),
			_ => [],
		};
		// A stopped job waits on its person, so it's never asked whether it stalled: its chip says why it's quiet.
		if (job.IsStopped)
		{
			indicators = [.. indicators, new JobIndicator("stopped", "stopped", IndicatorTone.Waiting)];
		}
		else if (Stalled(job, stalls))
		{
			indicators = [.. indicators, new JobIndicator("stalled", "stalled?", IndicatorTone.Waiting)];
		}

		List<JobAnswer> answers = Answers(reviews, shown, approval, cost);
		// The approval indicator says what an approve chip would, so the card shows it once.
		if (indicators.Count > 0)
		{
			answers.RemoveAll(answer => answer is { Key: "approval", Verdict: "approve" });
		}

		// A finished job waits on nobody. A question.json that isn't a valid question, as agents can write the job's
		// folder, costs only the question: the job still loads, without one.
		JobQuestion? question = Finished(job) ? null : folder.ReadQuestion().Value;
		DateTimeOffset? askedAt = question is null ? null : folder.QuestionWrittenAt();
		return new DashboardJob(
			job, cost.Value, files, answers, approval.Value?.Risks ?? [], indicators, askedAt is null ? null : question,
			askedAt);
	}

	private static bool Finished(Job job)
	{
		return job.Stage is JobStage.Merged or JobStage.Rejected or JobStage.Delivered;
	}

	// Asked about the job itself, not the Stage its card shows. A job.json or worktree the check can't read, as when a
	// folder is deleted while the check walks it, costs only the chip, so the board still loads.
	private static bool Stalled(Job job, StallCheck? stalls)
	{
		if (stalls is null || Finished(job))
		{
			return false;
		}

		try
		{
			return stalls.IsStalled(job);
		}
		catch (Exception exception) when (exception is InvalidDataException or IOException)
		{
			return false;
		}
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

	// One chip per reviewer at Review: each one route.json names, in its order, then any other that answered, in name
	// order. A reviewer with no answer since the latest move to Review is reviewing; an answer that can't be read shows
	// no chip, since it stays an answer with no verdict.
	private static List<JobIndicator> Reviewers(JobFolder folder, IReadOnlyList<ReviewAnswer> reviews)
	{
		IEnumerable<ReviewerAssignment?> assignments = folder.ReadRoute().Value?.Reviewers ?? [];
		List<string> routed =
		[
			.. assignments.OfType<ReviewerAssignment>()
				.Select(assignment => JsonNamingPolicy.CamelCase.ConvertName(assignment.Reviewer.ToString()))
				.Distinct(StringComparer.Ordinal),
		];
		List<JobIndicator> chips = [];
		foreach (string reviewer in routed)
		{
			ReviewAnswer? answer = reviews.FirstOrDefault(review => review.Reviewer == reviewer);
			if (answer is null)
			{
				chips.Add(new JobIndicator($"review-{reviewer}", $"{reviewer}: reviewing", IndicatorTone.Waiting));
			}
			else if (answer.Review.Value is Review review)
			{
				chips.Add(Verdict(reviewer, review.Verdict));
			}
		}

		foreach (ReviewAnswer answer in reviews.Where(review => !routed.Contains(review.Reviewer)))
		{
			if (answer.Review.Value is Review review)
			{
				chips.Add(Verdict(answer.Reviewer, review.Verdict));
			}
		}

		return chips;
	}

	private static JobIndicator Verdict(string reviewer, string verdict)
	{
		return new JobIndicator(
			$"review-{reviewer}",
			$"{reviewer}: {verdict}",
			verdict == "pass" ? IndicatorTone.Done : IndicatorTone.Failed);
	}

	// The shown Stage's saved answers, then the cost: at Review each reviewer's answer that can't be read, and the
	// approver's at Approve. A file that isn't there yet has no answer; one that can't be read is an answer without a
	// verdict, so the board shows it instead of hiding it.
	private static List<JobAnswer> Answers(
		IReadOnlyList<ReviewAnswer> reviews, JobStage shown, Outcome<Approval> approval, Outcome<JobCost> cost)
	{
		List<JobAnswer> answers = [];
		foreach (ReviewAnswer review in reviews.Where(review => review.Review.Value is null))
		{
			answers.Add(new JobAnswer($"review-{review.Reviewer}", review.Reviewer, null));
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
