// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public class JobTests
{
	private const int MaxRounds = 3;

	public static TheoryData<JobStage, JobStage> LegalMoves => new()
	{
		{ JobStage.Intake, JobStage.Spec },
		{ JobStage.Intake, JobStage.NeedsInfo },
		{ JobStage.Intake, JobStage.Rejected },
		{ JobStage.NeedsInfo, JobStage.Intake },
		{ JobStage.Spec, JobStage.Build },
		{ JobStage.Spec, JobStage.Escalated },
		{ JobStage.Build, JobStage.Gate },
		{ JobStage.Build, JobStage.Escalated },
		{ JobStage.Gate, JobStage.Review },
		{ JobStage.Gate, JobStage.Build },
		{ JobStage.Gate, JobStage.Escalated },
		{ JobStage.Review, JobStage.Approve },
		{ JobStage.Review, JobStage.Build },
		{ JobStage.Review, JobStage.Escalated },
		{ JobStage.Approve, JobStage.Merged },
		{ JobStage.Approve, JobStage.Escalated },
		{ JobStage.Approve, JobStage.Build },
		{ JobStage.Escalated, JobStage.Build },
		{ JobStage.Escalated, JobStage.Approve },
	};

	public static TheoryData<JobStage, JobStage> IllegalMoves => new()
	{
		{ JobStage.Intake, JobStage.Build },
		{ JobStage.Spec, JobStage.Gate },
		{ JobStage.Build, JobStage.Review },
		{ JobStage.Gate, JobStage.Merged },
		{ JobStage.Review, JobStage.Merged },
		{ JobStage.Merged, JobStage.Build },
		{ JobStage.Rejected, JobStage.Intake },
		{ JobStage.Build, JobStage.Build },
	};

	[Fact]
	public void Start_NewIssue_IsAtIntakeInRoundZero()
	{
		// Arrange

		// Act
		Job job = Job.Start(42, "Add User search");

		// Assert
		job.Should().BeEquivalentTo(new { Issue = 42, Title = "Add User search", Stage = JobStage.Intake, Round = 0 });
		job.History.Should().BeEmpty();
	}

	[Fact]
	public void Start_WithoutATrack_IsAWorkshopJob()
	{
		// Arrange

		// Act
		Job job = Job.Start(42, "Add User search");

		// Assert
		job.Track.Should().Be(JobTrack.Workshop);
	}

	[Fact]
	public void Start_OnTheManualTrack_KeepsItsTrackThroughEveryMove()
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual);

		// Act
		Job moved = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, null).Value!;

		// Assert
		moved.Track.Should().Be(JobTrack.Manual);
	}

	[Theory]
	[MemberData(nameof(LegalMoves))]
	public void MoveTo_LegalMove_MovesAndRecordsIt(JobStage from, JobStage to)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(to, MaxRounds, FixedTime.Noon, "why");

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = to,
			History = new[] { new JobEvent(from, to, FixedTime.Noon, "why") },
		});
	}

	[Theory]
	[MemberData(nameof(IllegalMoves))]
	public void MoveTo_IllegalMove_IsRefused(JobStage from, JobStage to)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(to, MaxRounds, FixedTime.Noon, note: null);

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
		outcome.Value.Should().BeNull();
	}

	[Theory]
	[InlineData(JobStage.Spec, 0, 1)]
	[InlineData(JobStage.Gate, 1, 2)]
	[InlineData(JobStage.Review, 2, 3)]
	[InlineData(JobStage.Escalated, 3, 4)]
	public void MoveTo_Build_StartsTheNextRound(JobStage from, int round, int expectedRound)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = round };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, note: null);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Round = expectedRound });
	}

	[Fact]
	public void MoveTo_ApproveFromEscalatedAfterTheLastRound_KeepsTheRoundSoAPersonCanGoAhead()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = MaxRounds };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead");

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve, Round = MaxRounds });
	}

	[Theory]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_BuildAfterTheLastRound_IsRefusedSoAHumanIsAsked(JobStage from)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = MaxRounds };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, note: null);

		// Assert
		outcome.ErrorCode.Should().Be("Job.RoundsExhausted");
	}

	[Theory]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_BuildForAConflictWithMain_KeepsTheRoundAndRecordsTheConflict(JobStage from)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = 2 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "conflicts with main", conflict: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Build,
			Round = 2,
			History = new[] { new JobEvent(from, JobStage.Build, FixedTime.Noon, "conflicts with main", Conflict: true) },
		});
	}

	[Theory]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_BuildForAConflictAfterTheLastRound_IsNotRefused(JobStage from)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = MaxRounds };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, note: null, conflict: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = MaxRounds });
	}

	[Theory]
	[InlineData(JobStage.Review, JobStage.Build)]
	[InlineData(JobStage.Escalated, JobStage.Build)]
	[InlineData(JobStage.Spec, JobStage.Build)]
	[InlineData(JobStage.Gate, JobStage.Escalated)]
	[InlineData(JobStage.Approve, JobStage.Merged)]
	public void MoveTo_ConflictOtherThanGateOrApproveBackToBuild_IsRefused(JobStage from, JobStage to)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(to, MaxRounds, FixedTime.Noon, note: null, conflict: true);

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
	}

	[Fact]
	public void MoveTo_ConflictAfterAsManyConflictsAsRounds_IsRefusedSoAPersonIsAsked()
	{
		// Arrange
		JobEvent conflict = new(JobStage.Gate, JobStage.Build, FixedTime.Noon, "conflicts with main", Conflict: true);
		JobEvent other = new(JobStage.Gate, JobStage.Build, FixedTime.Noon, "gate failed");
		Job job = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Gate,
			Round = 2,
			History = [conflict, other, conflict, conflict],
		};

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, note: null, conflict: true);

		// Assert
		outcome.ErrorCode.Should().Be("Job.ConflictsExhausted");
	}

	[Theory]
	[InlineData(JobStage.Intake, true)]
	[InlineData(JobStage.Spec, true)]
	[InlineData(JobStage.Build, true)]
	[InlineData(JobStage.Gate, true)]
	[InlineData(JobStage.Review, true)]
	[InlineData(JobStage.Approve, true)]
	[InlineData(JobStage.Escalated, true)]
	[InlineData(JobStage.NeedsInfo, false)]
	[InlineData(JobStage.Rejected, false)]
	[InlineData(JobStage.Merged, false)]
	public void IsActive_Stage_CountsAgainstConcurrencyUnlessWaitingOnTheAuthorOrFinished(JobStage stage, bool expected)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = stage };

		// Act
		bool active = job.IsActive;

		// Assert
		active.Should().Be(expected);
	}
}
