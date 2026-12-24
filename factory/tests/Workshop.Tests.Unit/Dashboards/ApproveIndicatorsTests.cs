// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ApproveIndicatorsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Dashboards;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class ApproveIndicatorsTests
{
	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

	private static readonly DateTimeOffset s_start = new(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);

	private static readonly JobStage[] s_toApprove =
		[JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve];

	private static readonly Approval s_approved = new("approve", []);

	[Theory]
	[InlineData(JobStage.Intake)]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	public void For_JobBeforeApprove_ShowsNone(JobStage stage)
	{
		// Arrange
		Job job = stage == JobStage.Intake
			? Job.Start(7, "x")
			: Moved(Job.Start(7, "x"), [.. s_toApprove.TakeWhile(step => step != stage), stage]);

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, Live(true, ChecksState.Passed));

		// Assert
		indicators.Should().BeEmpty();
		ApproveIndicators.Probes(job).Should().BeFalse();
	}

	[Fact]
	public void For_JobSentBackToBuildFromApprove_ShowsNone()
	{
		// Arrange
		Job job = Moved(Job.Start(7, "x"), [.. s_toApprove, JobStage.Build]);

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, s_approved, null, Live(true, ChecksState.Passed));

		// Assert
		indicators.Should().BeEmpty();
	}

	[Fact]
	public void For_JobMergedWithoutReachingApprove_ShowsNone()
	{
		// Arrange
		Job job = Moved(Job.Start(7, "x"), JobStage.Spec, JobStage.Build)
			.RecordMerge(s_start.AddHours(1), "merged by hand");

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, ApproveSignals.Unknown);

		// Assert
		indicators.Should().BeEmpty();
	}

	[Fact]
	public void For_JustAtApprove_WaitsOnEveryStep()
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, Live(false, ChecksState.Pending));

		// Assert
		indicators.Should().Equal(
			new JobIndicator("sync", "awaiting sync", IndicatorTone.Waiting),
			new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting),
			new JobIndicator("checks", "awaiting checks", IndicatorTone.Waiting));
		ApproveIndicators.Probes(job).Should().BeTrue();
	}

	[Fact]
	public void For_SyncedApprovedAndGreen_ShowsEachDone()
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, s_approved, ApprovedAt(job), Live(true, ChecksState.Passed));

		// Assert
		indicators.Should().Equal(
			new JobIndicator("sync", "synced", IndicatorTone.Done),
			new JobIndicator("approval", "approved", IndicatorTone.Done),
			new JobIndicator("checks", "checks passed", IndicatorTone.Done));
	}

	[Fact]
	public void For_FailedChecks_ShowsThemStopped()
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, s_approved, ApprovedAt(job), Live(true, ChecksState.Failed));

		// Assert
		indicators.Should().Contain(new JobIndicator("checks", "checks failed", IndicatorTone.Failed));
	}

	[Fact]
	public void For_NoCheckRunOnTheHeadYet_AwaitsChecks()
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, Live(true, ChecksState.None));

		// Assert
		indicators.Should().Contain(new JobIndicator("checks", "awaiting checks", IndicatorTone.Waiting));
	}

	[Fact]
	public void For_SyncAndChecksUnknown_ShowsOnlyTheApproval()
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting));
	}

	[Fact]
	public void For_ApprovalFromAnEarlierRound_StillAwaitsTheApprover()
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, s_approved, job.History[^1].At.AddMinutes(-1), ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting));
	}

	[Theory]
	[InlineData("changes")]
	[InlineData("escalate")]
	public void For_ApproverDidNotApprove_StillAwaitsApproval(string decision)
	{
		// Arrange
		Job job = AtApprove();

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, new Approval(decision, []), ApprovedAt(job), ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting));
	}

	[Fact]
	public void For_EscalatedAtApprove_AwaitsThePersonsApproval()
	{
		// Arrange
		Job job = AtApprove();
		job = job.MoveTo(JobStage.Escalated, 3, job.History[^1].At.AddMinutes(5), "humanPaths").Value!;

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, s_approved, ApprovedAt(job), Live(false, ChecksState.Passed));

		// Assert
		indicators.Should().Equal(
			new JobIndicator("sync", "awaiting sync", IndicatorTone.Waiting),
			new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting),
			new JobIndicator("checks", "checks passed", IndicatorTone.Done));
		ApproveIndicators.Probes(job).Should().BeTrue();
	}

	[Fact]
	public void For_EscalatedBeforeApprove_ShowsNone()
	{
		// Arrange
		Job job = Moved(
			Job.Start(7, "x"), JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Escalated);

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, Live(true, ChecksState.Passed));

		// Assert
		indicators.Should().BeEmpty();
		ApproveIndicators.Probes(job).Should().BeFalse();
	}

	[Fact]
	public void For_PersonsGoAhead_IsManualApprovedEvenOverTheApprover()
	{
		// Arrange
		Job job = GoAhead();

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, new Approval("escalate", []), ApprovedAt(job), ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(new JobIndicator("approval", "manual approved", IndicatorTone.Done));
	}

	[Fact]
	public void For_GoAheadTheMoveBackEnded_AwaitsApprovalAgain()
	{
		// Arrange: the approver sent the job back with the option, and it's at Approve again with no approval yet
		Job job = GoAhead();
		DateTimeOffset at = job.History[^1].At;
		job = job.MoveTo(JobStage.Build, 3, at.AddMinutes(5), "approver: changes", endGoAhead: true).Value!
			.MoveTo(JobStage.Gate, 3, at.AddMinutes(10), null).Value!
			.MoveTo(JobStage.Review, 3, at.AddMinutes(15), null).Value!
			.MoveTo(JobStage.Approve, 3, at.AddMinutes(20), null).Value!;

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting));
	}

	[Fact]
	public void For_MergedAfterTheApprover_ShowsEveryStepDone()
	{
		// Arrange
		Job job = AtApprove();
		DateTimeOffset approvedAt = ApprovedAt(job);
		job = job.MoveTo(JobStage.Merged, 3, approvedAt.AddMinutes(5), "Squash-merged PR #9").Value!;

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, s_approved, approvedAt, ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(
			new JobIndicator("sync", "synced", IndicatorTone.Done),
			new JobIndicator("approval", "approved", IndicatorTone.Done),
			new JobIndicator("checks", "checks passed", IndicatorTone.Done));
		ApproveIndicators.Probes(job).Should().BeFalse();
	}

	[Fact]
	public void For_MergedOnAGoAhead_IsManualApproved()
	{
		// Arrange
		Job job = GoAhead();
		job = job.MoveTo(JobStage.Merged, 3, job.History[^1].At.AddMinutes(5), "Squash-merged PR #9").Value!;

		// Act
		IReadOnlyList<JobIndicator> indicators = ApproveIndicators.For(job, null, null, ApproveSignals.Unknown);

		// Assert
		indicators.Should().Contain(new JobIndicator("approval", "manual approved", IndicatorTone.Done));
	}

	[Fact]
	public void For_MergedByAPersonAfterEscalatingAtApprove_IsManualApproved()
	{
		// Arrange
		Job job = AtApprove();
		DateTimeOffset at = job.History[^1].At;
		job = job.MoveTo(JobStage.Escalated, 3, at.AddMinutes(5), "risks").Value!
			.RecordMerge(at.AddMinutes(10), "PR #9 was merged outside job.cs");

		// Act
		IReadOnlyList<JobIndicator> indicators =
			ApproveIndicators.For(job, new Approval("escalate", []), at, ApproveSignals.Unknown);

		// Assert
		indicators.Should().Equal(
			new JobIndicator("sync", "synced", IndicatorTone.Done),
			new JobIndicator("approval", "manual approved", IndicatorTone.Done),
			new JobIndicator("checks", "checks passed", IndicatorTone.Done));
	}

	private static Job AtApprove()
	{
		return Moved(Job.Start(7, "x"), s_toApprove);
	}

	// Approve → Escalated → Approve on the person's go-ahead.
	private static Job GoAhead()
	{
		Job job = AtApprove();
		DateTimeOffset at = job.History[^1].At;
		job = job.MoveTo(JobStage.Escalated, 3, at.AddMinutes(5), "humanPaths").Value!;
		return job.MoveTo(JobStage.Approve, 3, at.AddMinutes(10), "go-ahead", goAhead: GoAheadHead).Value!;
	}

	// The approver answered after the job's latest move to Approve.
	private static DateTimeOffset ApprovedAt(Job job)
	{
		return job.History.Last(move => move.To == JobStage.Approve).At.AddMinutes(1);
	}

	private static ApproveSignals Live(bool synced, ChecksState checks)
	{
		return new ApproveSignals(synced, checks);
	}

	private static Job Moved(Job job, params JobStage[] stages)
	{
		DateTimeOffset at = s_start;
		foreach (JobStage stage in stages)
		{
			at = at.AddMinutes(5);
			job = job.MoveTo(stage, 3, at, null).Value!;
		}

		return job;
	}
}
