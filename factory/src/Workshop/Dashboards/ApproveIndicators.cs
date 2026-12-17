// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ApproveIndicators.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   The steps of the Approve stage a job's card shows, so a person sees what the job waits on there: the branch
///   synced with <c>main</c>, the approval (the approver's, or a person's go-ahead as "manual approved") and GitHub's
///   checks. A job shows them from its move to Approve, while it's escalated from there, and once it's merged after
///   reaching Approve, when every step was met; a job that never reached Approve, or went back to Build, shows none.
/// </summary>
public static class ApproveIndicators
{
	/// <summary>
	///   Whether the job's sync and checks are worth asking git and GitHub about: it's at Approve, or escalated from it.
	/// </summary>
	/// <param name="job">The job.</param>
	/// <returns>True when its live signals show on its card.</returns>
	public static bool Probes(Job job)
	{
		ArgumentNullException.ThrowIfNull(job);
		return job.Stage == JobStage.Approve
			|| (job.Stage == JobStage.Escalated && job.History[^1].From == JobStage.Approve);
	}

	/// <summary>
	///   The job's indicators, in the order the stage meets them.
	/// </summary>
	/// <param name="job">The job.</param>
	/// <param name="approval">Its <c>approval.json</c>, or null when it has none or it can't be read.</param>
	/// <param name="approvedAt">
	///   When <c>approval.json</c> was written: an answer from before the job's latest move to Approve, as one left by a
	///   send-back for a conflict with <c>main</c>, isn't this visit's.
	/// </param>
	/// <param name="signals">What git and GitHub said of its branch, for a job <see cref="Probes" /> is true of.</param>
	/// <returns>The indicators; none for a job not at Approve, escalated from it, or merged after it.</returns>
	public static IReadOnlyList<JobIndicator> For(
		Job job, Approval? approval, DateTimeOffset? approvedAt, ApproveSignals signals)
	{
		ArgumentNullException.ThrowIfNull(job);
		ArgumentNullException.ThrowIfNull(signals);
		if (job.Stage == JobStage.Merged)
		{
			return job.History.Any(move => move.To == JobStage.Approve)
				? [Synced(true)!, MergedApproval(job, approval, approvedAt), Checks(ChecksState.Passed)!]
				: [];
		}

		if (!Probes(job))
		{
			return [];
		}

		JobIndicator approvalIndicator = job.Stage == JobStage.Approve && job.GoAhead is not null
			? new JobIndicator("approval", "manual approved", IndicatorTone.Done)
			: job.Stage == JobStage.Approve && Approved(job, approval, approvedAt)
				? new JobIndicator("approval", "approved", IndicatorTone.Done)
				: new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting);
		return [.. new[] { Synced(signals.Synced), approvalIndicator, Checks(signals.Checks) }.OfType<JobIndicator>()];
	}

	// Merged on the approver's word only when its approve answers the visit to Approve the merge left from; a go-ahead,
	// or a merge a person made outside job.cs, is a person's approval.
	private static JobIndicator MergedApproval(Job job, Approval? approval, DateTimeOffset? approvedAt)
	{
		bool approver = job.GoAhead is null && job.History[^1].From == JobStage.Approve
			&& Approved(job, approval, approvedAt);
		return approver
			? new JobIndicator("approval", "approved", IndicatorTone.Done)
			: new JobIndicator("approval", "manual approved", IndicatorTone.Done);
	}

	private static bool Approved(Job job, Approval? approval, DateTimeOffset? approvedAt)
	{
		DateTimeOffset? arrived = job.History.LastOrDefault(move => move.To == JobStage.Approve)?.At;
		return approval?.Decision == "approve" && approvedAt is DateTimeOffset written && arrived is DateTimeOffset at
			&& written >= at;
	}

	private static JobIndicator? Synced(bool? synced)
	{
		return synced switch
		{
			true => new JobIndicator("sync", "synced", IndicatorTone.Done),
			false => new JobIndicator("sync", "awaiting sync", IndicatorTone.Waiting),
			null => null,
		};
	}

	private static JobIndicator? Checks(ChecksState? checks)
	{
		return checks switch
		{
			ChecksState.Passed => new JobIndicator("checks", "checks passed", IndicatorTone.Done),
			ChecksState.Failed => new JobIndicator("checks", "checks failed", IndicatorTone.Failed),
			ChecksState.None or ChecksState.Pending => new JobIndicator("checks", "awaiting checks", IndicatorTone.Waiting),
			_ => null,
		};
	}
}
