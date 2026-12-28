// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public class JobTests
{
	private const int MaxRounds = 3;

	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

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
		{ JobStage.Escalated, JobStage.Rejected },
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
		{ JobStage.Build, JobStage.Delivered },
		{ JobStage.Escalated, JobStage.Delivered },
		{ JobStage.Delivered, JobStage.Build },
		{ JobStage.Review, JobStage.Spec },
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
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Escalated)]
	public void MoveTo_DeliveredOnTheManualTrack_EndsTheJobAndRecordsWhy(JobStage from)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Delivered, MaxRounds, FixedTime.Noon, "delivered by the reapply");

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Delivered,
			Round = 1,
			IsActive = false,
			History = new[] { new JobEvent(from, JobStage.Delivered, FixedTime.Noon, "delivered by the reapply") },
		});
	}

	[Theory]
	[InlineData(JobStage.Intake)]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_DeliveredOnTheManualTrackFromAnotherStage_IsRefused(JobStage from)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Delivered, MaxRounds, FixedTime.Noon, "delivered by the reapply");

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
	}

	[Theory]
	[InlineData(null)]
	[InlineData(" ")]
	public void MoveTo_DeliveredWithoutANote_IsRefusedSoTheHistorySaysWhatDeliveredIt(string? note)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Build, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Delivered, MaxRounds, FixedTime.Noon, note);

		// Assert
		outcome.ErrorCode.Should().Be("Job.NoteRequired");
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

	[Fact]
	public void MoveTo_ApproveFromEscalatedWithAGoAhead_RecordsTheGoAheadThatTheJobThenHolds()
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Escalated, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(
			JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Approve,
			History = new[]
			{
				new JobEvent(JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "merge it when green", GoAhead: GoAheadHead),
			},
		});
		outcome.Value!.GoAhead.Should().Be(outcome.Value.History[^1]);
	}

	[Theory]
	[InlineData(JobStage.Review, JobStage.Approve)]
	[InlineData(JobStage.Escalated, JobStage.Build)]
	[InlineData(JobStage.Approve, JobStage.Merged)]
	public void MoveTo_GoAheadOtherThanFromEscalatedToApprove_IsRefused(JobStage from, JobStage to)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(to, MaxRounds, FixedTime.Noon, "go ahead", goAhead: GoAheadHead);

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
	}

	[Fact]
	public void GoAhead_ThroughAFailedCheckAConflictAndAnotherRoundToApprove_StillHolds()
	{
		// Arrange: a go-ahead, then a failed check, a conflict with main and the round back through Gate and Review.
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		JobEvent goAhead = job.History[^1];

		// Act
		job = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "merge gate failed").Value!
			.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "conflicts with main", conflict: true).Value!
			.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, null).Value!;

		// Assert
		job.GoAhead.Should().Be(goAhead);
	}

	// A Workshop job may change only the protected files its move to Spec checked; a manual job's person names them.
	[Theory]
	[InlineData(JobTrack.Workshop, new[] { ".github/workflows/ci.yml" })]
	[InlineData(JobTrack.Manual, new[] { ".github/workflows/ci.yml", "global.json" })]
	public void TrustedProtectedFiles_ListedBesideTheCheckedOnes_KeepsTheOnesTheTrackAllows(
		JobTrack track, string[] trusted)
	{
		// Arrange
		Job started = Job.Start(42, "Pin the CI image", track);
		JobEvent spec = new(
			JobStage.Intake, JobStage.Spec, FixedTime.Noon, null, ProtectedFiles: [".github/workflows/ci.yml"]);
		Job job = started with { Stage = JobStage.Spec, History = [.. started.History, spec] };

		// Act
		IReadOnlyList<string> files = job.TrustedProtectedFiles([".github/workflows/ci.yml", "global.json"]);

		// Assert
		files.Should().Equal(trusted);
	}

	[Fact]
	public void TrustedProtectedFiles_WorkshopJobNeverCheckedAtSpec_HasNone()
	{
		// Arrange
		Job job = Job.Start(42, "Pin the CI image") with { Stage = JobStage.Build };

		// Act
		IReadOnlyList<string> files = job.TrustedProtectedFiles([".github/workflows/ci.yml"]);

		// Assert
		files.Should().BeEmpty();
	}

	[Fact]
	public void GoAhead_AfterTheJobEscalatesAgain_HasLapsed()
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;

		// Act
		job = job.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "go-ahead lapsed: a review finding").Value!;

		// Assert
		job.GoAhead.Should().BeNull();
	}

	// A send-back to Spec rewrites what the job does, which the person never saw, so it ends the go-ahead as an
	// escalation does, whether Review or the builder sent it.
	[Theory]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Review)]
	public void GoAhead_AfterASendBackToSpec_HasLapsed(JobStage from)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		job = job with { Stage = from };

		// Act
		job = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "spec: a case", tests: true).Value!;

		// Assert
		job.GoAhead.Should().BeNull();
	}

	[Fact]
	public void GoAhead_GivenAgainAfterOneLapsed_IsTheNewOne()
	{
		// Arrange
		const string newHead = "fedcba9876543210fedcba9876543210fedcba98";
		Job job = Job.Start(42, "Rotate the release token", JobTrack.Manual) with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		job = job.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "go-ahead lapsed: a review finding").Value!;

		// Act
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead again", goAhead: newHead).Value!;

		// Assert
		job.GoAhead.Should().BeEquivalentTo(new { GoAhead = newHead, Note = "go ahead again" });
	}

	[Theory]
	[InlineData("")]
	[InlineData("  ")]
	[InlineData("HEAD")]
	[InlineData("0123456")]
	[InlineData("0123456789ABCDEF0123456789ABCDEF01234567")]
	[InlineData("0123456789abcdef0123456789abcdef0123456g")]
	public void MoveTo_GoAheadWithoutAHead_IsRefused(string head)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead", goAhead: head);

		// Assert
		outcome.ErrorCode.Should().Be("Job.HeadRequired");
	}

	[Fact]
	public void GoAhead_ForAJobApprovedWithoutOne_IsNull()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 1 };

		// Act
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead").Value!;

		// Assert
		job.GoAhead.Should().BeNull();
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

	// Review found behavior the spec left untested: the spec-writer gives it a test, and the Round goes on.
	[Fact]
	public void MoveTo_SpecFromReviewForTests_KeepsTheRoundAndRecordsTheSendBack()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Review, Round = 2 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "tests: 1, 3", tests: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			Round = 2,
			History = new[] { new JobEvent(JobStage.Review, JobStage.Spec, FixedTime.Noon, "tests: 1, 3", Tests: true) },
		});
	}

	// The approver found an in-scope follow-up whose fix needs a test the spec doesn't name: the spec-writer adds it
	// first, and the Round goes on.
	[Fact]
	public void MoveTo_SpecFromApproveForTests_KeepsTheRoundAndRecordsTheSendBack()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Approve, Round = 2 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", tests: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			Round = 2,
			History = new[]
			{
				new JobEvent(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case", Tests: true),
			},
		});
	}

	// The builder found a case that needs a test the spec doesn't name: the spec-writer adds it, and the Round goes on.
	[Fact]
	public void MoveTo_SpecFromBuildForTests_KeepsTheRoundAndRecordsTheSendBack()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Build, Round = 2 };

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "spec: an empty name", tests: true);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			Round = 2,
			History = new[]
			{
				new JobEvent(JobStage.Build, JobStage.Spec, FixedTime.Noon, "spec: an empty name", Tests: true),
			},
		});
	}

	[Theory]
	[InlineData(JobStage.Gate, JobStage.Spec)]
	[InlineData(JobStage.Approve, JobStage.Build)]
	[InlineData(JobStage.Review, JobStage.Build)]
	[InlineData(JobStage.Gate, JobStage.Build)]
	[InlineData(JobStage.Spec, JobStage.Build)]
	public void MoveTo_TestsOtherThanReviewBuildOrApproveBackToSpec_IsRefused(JobStage from, JobStage to)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = 1 };

		// Act
		Outcome<Job> outcome = job.MoveTo(to, MaxRounds, FixedTime.Noon, note: null, tests: true);

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
		outcome.Value.Should().BeNull();
	}

	// Send-backs for tests keep the Round, so they're capped on their own; conflicts, the Round and the first move to
	// Spec don't count toward that cap.
	// Review and the builder share the cap, so send-backs from either count toward it, wherever the next one comes from.
	[Theory]
	[InlineData(JobStage.Review, 3, 0, 0, 1, "Job.TestsExhausted")]
	[InlineData(JobStage.Review, 2, 0, 3, 3, null)]
	[InlineData(JobStage.Build, 0, 3, 0, 1, "Job.TestsExhausted")]
	[InlineData(JobStage.Build, 2, 1, 0, 2, "Job.TestsExhausted")]
	[InlineData(JobStage.Review, 1, 2, 0, 2, "Job.TestsExhausted")]
	[InlineData(JobStage.Build, 1, 1, 3, 2, null)]
	public void MoveTo_TestsAfterAsManySendBacksForTestsAsRounds_IsRefusedSoAPersonIsAsked(
		JobStage from, int fromReview, int fromBuild, int conflicts, int round, string? expectedError)
	{
		// Arrange
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		JobEvent reviewSentBack = new(JobStage.Review, JobStage.Spec, FixedTime.Noon, "tests: 1", Tests: true);
		JobEvent buildSentBack = new(JobStage.Build, JobStage.Spec, FixedTime.Noon, "spec: a case", Tests: true);
		JobEvent conflict = new(JobStage.Gate, JobStage.Build, FixedTime.Noon, "conflicts with main", Conflict: true);
		Job job = Job.Start(42, "Add User search") with
		{
			Stage = from,
			Round = round,
			History =
			[
				accepted,
				.. Enumerable.Repeat(reviewSentBack, fromReview),
				.. Enumerable.Repeat(buildSentBack, fromBuild),
				.. Enumerable.Repeat(conflict, conflicts),
			],
		};

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "tests: 1", tests: true);

		// Assert
		JobStage? expectedStage = expectedError is null ? JobStage.Spec : null;
		int? expectedRound = expectedError is null ? round : null;
		outcome.ErrorCode.Should().Be(expectedError);
		(outcome.Value?.Stage).Should().Be(expectedStage);
		(outcome.Value?.Round).Should().Be(expectedRound);
	}

	[Fact]
	public void MoveTo_ConflictAfterSendBacksForTests_IsNotRefused()
	{
		// Arrange
		JobEvent sentBack = new(JobStage.Review, JobStage.Spec, FixedTime.Noon, "tests: 1", Tests: true);
		Job job = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Gate,
			Round = 2,
			History = [sentBack, sentBack, sentBack],
		};

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "conflicts with main", conflict: true);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 2 });
		outcome.Value!.History[^1].Should().Be(
			new JobEvent(JobStage.Gate, JobStage.Build, FixedTime.Noon, "conflicts with main", Conflict: true));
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
	[InlineData(JobStage.Delivered, false)]
	public void IsActive_Stage_CountsAgainstConcurrencyUnlessWaitingOnTheAuthorOrFinished(JobStage stage, bool expected)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = stage };

		// Act
		bool active = job.IsActive;

		// Assert
		active.Should().Be(expected);
	}

	[Fact]
	public void Serialize_PullRequest_IsWrittenOnlyWhenTheJobHasOne()
	{
		// Arrange
		Job without = new(42, "Add search", JobStage.Gate, 1, []);
		Job with = without with { PullRequest = 7 };

		// Act
		string withJson = JsonSerializer.Serialize(with, WorkshopJson.Default.Job);
		string withoutJson = JsonSerializer.Serialize(without, WorkshopJson.Default.Job);

		// Assert
		withJson.Should().Contain("\"pullRequest\": 7");
		withoutJson.Should().NotContain("pullRequest");
	}

	[Fact]
	public void Deserialize_WithoutAPullRequest_HasNone()
	{
		// Arrange
		const string json = """
			{ "issue": 42, "title": "Add search", "stage": "Gate", "round": 1, "history": [] }
			""";

		// Act
		Job? job = JsonSerializer.Deserialize(json, WorkshopJson.Default.Job);

		// Assert
		job.Should().NotBeNull();
		job!.Issue.Should().Be(42);
		job.PullRequest.Should().BeNull();
	}

	[Fact]
	public void MoveTo_JobWithAPullRequest_KeepsItsNumber()
	{
		// Arrange
		Job job = new Job(42, "Add search", JobStage.Gate, 1, []) with { PullRequest = 7 };

		// Act
		Job moved = job.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, null).Value!;

		// Assert
		moved.Stage.Should().Be(JobStage.Escalated);
		moved.PullRequest.Should().Be(7);
	}

	[Theory]
	[InlineData(JobStage.Gate, JobStage.Build, true, false, JobTrack.Workshop)]
	[InlineData(JobStage.Review, JobStage.Spec, false, true, JobTrack.Workshop)]
	[InlineData(JobStage.Build, JobStage.Delivered, false, false, JobTrack.Manual)]
	public void MoveTo_ConflictTestsOrDeliveryOfAJobWithAPullRequest_KeepsItsNumber(
		JobStage from, JobStage to, bool conflict, bool tests, JobTrack track)
	{
		// Arrange
		Job job = new Job(42, "Add search", from, 1, [], track) with { PullRequest = 7 };

		// Act
		Outcome<Job> moved = job.MoveTo(to, MaxRounds, FixedTime.Noon, "why", conflict: conflict, tests: tests);

		// Assert
		moved.ErrorCode.Should().BeNull();
		moved.Value!.Stage.Should().Be(to);
		moved.Value.PullRequest.Should().Be(7);
	}

	public static TheoryData<JobStage, JobStage, string, JobTrack> ForwardMoves => new()
	{
		{ JobStage.Intake, JobStage.Spec, "plain", JobTrack.Workshop },
		{ JobStage.Intake, JobStage.NeedsInfo, "plain", JobTrack.Workshop },
		{ JobStage.NeedsInfo, JobStage.Intake, "plain", JobTrack.Workshop },
		{ JobStage.Spec, JobStage.Build, "plain", JobTrack.Workshop },
		{ JobStage.Build, JobStage.Gate, "plain", JobTrack.Workshop },
		{ JobStage.Gate, JobStage.Review, "plain", JobTrack.Workshop },
		{ JobStage.Gate, JobStage.Build, "plain", JobTrack.Workshop },
		{ JobStage.Review, JobStage.Approve, "plain", JobTrack.Workshop },
		{ JobStage.Review, JobStage.Build, "plain", JobTrack.Workshop },
		{ JobStage.Approve, JobStage.Merged, "plain", JobTrack.Workshop },
		{ JobStage.Approve, JobStage.Build, "plain", JobTrack.Workshop },
		{ JobStage.Escalated, JobStage.Build, "plain", JobTrack.Workshop },
		{ JobStage.Escalated, JobStage.Approve, "plain", JobTrack.Workshop },
		{ JobStage.Gate, JobStage.Build, "conflict", JobTrack.Workshop },
		{ JobStage.Approve, JobStage.Build, "conflict", JobTrack.Workshop },
		{ JobStage.Review, JobStage.Spec, "tests", JobTrack.Workshop },
		{ JobStage.Build, JobStage.Spec, "tests", JobTrack.Workshop },
		{ JobStage.Approve, JobStage.Spec, "tests", JobTrack.Workshop },
		{ JobStage.Escalated, JobStage.Approve, "go-ahead", JobTrack.Workshop },
		{ JobStage.Build, JobStage.Delivered, "plain", JobTrack.Manual },
		{ JobStage.Escalated, JobStage.Delivered, "plain", JobTrack.Manual },
	};

	[Theory]
	[InlineData(JobStage.Merged)]
	[InlineData(JobStage.Rejected)]
	[InlineData(JobStage.Delivered)]
	public void Stop_FinishedJob_IsRefused(JobStage stage)
	{
		// Arrange
		Job job = At(stage);

		// Act
		Outcome<Job> stopped = job.Stop(FixedTime.Noon, "hold on");

		// Assert
		stopped.ErrorCode.Should().Be("Job.Finished");
		stopped.Value.Should().BeNull();
	}

	[Fact]
	public void Stop_JobAlreadyStopped_KeepsTheFirstStop()
	{
		// Arrange
		Job first = At(JobStage.Build).Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> second = first.Stop(FixedTime.Noon.AddHours(1), "hold on, I said");

		// Assert
		second.ErrorCode.Should().BeNull();
		second.Value!.IsStopped.Should().BeTrue();
		second.Value.Stops.Should().BeEquivalentTo([new JobStop(FixedTime.Noon, "hold on", 0)]);
		second.Value.Resume(FixedTime.Noon.AddHours(2), "go on").Value!.IsStopped.Should().BeFalse();
	}

	[Theory]
	[InlineData("stop", null)]
	[InlineData("stop", "")]
	[InlineData("stop", "  ")]
	[InlineData("resume", null)]
	[InlineData("resume", "")]
	[InlineData("resume", "  ")]
	public void StopOrResume_WithoutANote_IsRefused(string command, string? note)
	{
		// Arrange
		Job running = At(JobStage.Build);
		Job stopped = running.Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> outcome = command == "stop"
			? running.Stop(FixedTime.Noon, note)
			: stopped.Resume(FixedTime.Noon.AddHours(1), note);

		// Assert
		outcome.ErrorCode.Should().Be("Job.NoteRequired");
		outcome.Value.Should().BeNull();
	}

	[Theory]
	[MemberData(nameof(ForwardMoves))]
	public void MoveTo_ForwardWhileStopped_IsRefused(JobStage from, JobStage to, string how, JobTrack track)
	{
		// Arrange
		Job running = At(from, track);
		Job stopped = running.Stop(FixedTime.Noon, "hold on").Value!;
		string? goAhead = how == "go-ahead" ? GoAheadHead : null;

		// Act
		Outcome<Job> whileRunning = running.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", conflict: how == "conflict", goAhead: goAhead, tests: how == "tests");
		Outcome<Job> whileStopped = stopped.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", conflict: how == "conflict", goAhead: goAhead, tests: how == "tests");

		// Assert: the same move is legal for the job that isn't stopped, so only the stop refuses it
		whileRunning.ErrorCode.Should().BeNull();
		whileStopped.ErrorCode.Should().Be("Job.Stopped");
		whileStopped.Value.Should().BeNull();
	}

	[Theory]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_EscalatedWhileStopped_MovesAndStaysStopped(JobStage from)
	{
		// Arrange
		Job stopped = At(from).Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> escalated = stopped.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "needs a person");

		// Assert
		escalated.ErrorCode.Should().BeNull();
		escalated.Value!.Stage.Should().Be(JobStage.Escalated);
		escalated.Value.IsStopped.Should().BeTrue();
	}

	[Theory]
	[InlineData(JobStage.Intake)]
	[InlineData(JobStage.NeedsInfo)]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	[InlineData(JobStage.Escalated)]
	public void MoveTo_RejectedWhileStopped_NeedsOnlyANote(JobStage from)
	{
		// Arrange
		Job stopped = At(from).Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> dropped = stopped.MoveTo(JobStage.Rejected, MaxRounds, FixedTime.Noon, "replaced by #50");
		Outcome<Job> withoutANote = stopped.MoveTo(JobStage.Rejected, MaxRounds, FixedTime.Noon, null);
		Outcome<Job> withABlankNote = stopped.MoveTo(JobStage.Rejected, MaxRounds, FixedTime.Noon, "  ");

		// Assert
		dropped.ErrorCode.Should().BeNull();
		dropped.Value!.Stage.Should().Be(JobStage.Rejected);
		dropped.Value.IsStopped.Should().BeFalse();
		dropped.Value.History[^1].Should().BeEquivalentTo(
			new JobEvent(from, JobStage.Rejected, FixedTime.Noon, "replaced by #50"));
		withoutANote.ErrorCode.Should().Be("Job.NoteRequired");
		withABlankNote.ErrorCode.Should().Be("Job.NoteRequired");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void MoveTo_MergedAfterAResume_NeedsANewGoAhead(bool goAheadBeforeTheStop)
	{
		// Arrange: approved on a go-ahead, or on the approver's word, then stopped and resumed
		Job approved = goAheadBeforeTheStop
			? At(JobStage.Escalated)
				.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead", goAhead: GoAheadHead).Value!
			: At(JobStage.Review).MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "approved").Value!;
		Job resumed = approved.Stop(FixedTime.Noon, "hold on").Value!.Resume(FixedTime.Noon.AddHours(1), "go on").Value!;
		Job givenAgain = resumed
			.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon.AddHours(2), "needs a new go-ahead").Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon.AddHours(3), "go ahead again", goAhead: GoAheadHead).Value!;

		// Act
		Outcome<Job> withoutOne = resumed.MoveTo(JobStage.Merged, MaxRounds, FixedTime.Noon.AddHours(2), null);
		Outcome<Job> withOne = givenAgain.MoveTo(JobStage.Merged, MaxRounds, FixedTime.Noon.AddHours(4), null);

		// Assert
		withoutOne.ErrorCode.Should().Be("Job.NoGoAhead");
		withoutOne.Value.Should().BeNull();
		withOne.ErrorCode.Should().BeNull();
		withOne.Value!.Stage.Should().Be(JobStage.Merged);
	}

	[Fact]
	public void GoAhead_GivenAfterAResume_IsTheNewOne()
	{
		// Arrange: the go-ahead is the first move after the stop
		Job escalated = At(JobStage.Approve).MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "needs a person").Value!;
		Job resumed = escalated.Stop(FixedTime.Noon, "hold on").Value!.Resume(FixedTime.Noon.AddHours(1), "go on").Value!;

		// Act
		Job approved = resumed.MoveTo(
			JobStage.Approve, MaxRounds, FixedTime.Noon.AddHours(2), "merge it when green", goAhead: GoAheadHead).Value!;

		// Assert
		approved.Stops.Should().ContainSingle().Which.Moves.Should().Be(1);
		approved.GoAhead.Should().NotBeNull().And.BeSameAs(approved.History[^1]);
		approved.GoAhead!.GoAhead.Should().Be(GoAheadHead);
	}

	[Theory]
	[InlineData("never stopped")]
	[InlineData("stopped and resumed")]
	[InlineData("stopped and since rejected")]
	public void Resume_JobNotStopped_IsRefused(string scenario)
	{
		// Arrange
		Job stopped = At(JobStage.Build).Stop(FixedTime.Noon, "hold on").Value!;
		Job job = scenario switch
		{
			"never stopped" => At(JobStage.Build),
			"stopped and resumed" => stopped.Resume(FixedTime.Noon.AddHours(1), "go on").Value!,
			_ => stopped.MoveTo(JobStage.Rejected, MaxRounds, FixedTime.Noon.AddHours(1), "dropped").Value!,
		};

		// Act
		Outcome<Job> resumed = job.Resume(FixedTime.Noon.AddHours(2), "go on");

		// Assert
		resumed.ErrorCode.Should().Be("Job.NotStopped");
		resumed.Value.Should().BeNull();
	}

	[Fact]
	public void Stop_AgainAfterAResume_StopsTheJobAndEndsTheNewGoAhead()
	{
		// Arrange: stopped, resumed and given a new go-ahead on its move to Approve
		Job approved = At(JobStage.Escalated).Stop(FixedTime.Noon, "hold on").Value!
			.Resume(FixedTime.Noon.AddHours(1), "go on").Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon.AddHours(2), "merge it when green", goAhead: GoAheadHead)
			.Value!;

		// Act
		Job stoppedAgain = approved.Stop(FixedTime.Noon.AddHours(3), "not yet").Value!;
		Job resumedAgain = stoppedAgain.Resume(FixedTime.Noon.AddHours(4), "go on").Value!;

		// Assert
		approved.GoAhead.Should().NotBeNull();
		stoppedAgain.IsStopped.Should().BeTrue();
		stoppedAgain.GoAhead.Should().BeNull();
		stoppedAgain.Stops.Should().BeEquivalentTo(
		[
			new JobStop(FixedTime.Noon, "hold on", 0, FixedTime.Noon.AddHours(1), "go on"),
			new JobStop(FixedTime.Noon.AddHours(3), "not yet", 1),
		]);
		resumedAgain.IsStopped.Should().BeFalse();
		resumedAgain.GoAhead.Should().BeNull();
	}

	// The approver ruled a leftover needs the spec changed: the Job goes back to Spec without the Tests mark, and neither
	// that move nor the build after it starts a Round.
	[Fact]
	public void MoveTo_SpecFromApproveAsAWidening_KeepsTheRoundThroughTheNextBuild()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Approve, Round = 2 };

		// Act
		Outcome<Job> widened = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true);
		Outcome<Job> built = widened.Value!.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "spec ready");

		// Assert
		widened.Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			Round = 2,
			History = new[] { new JobEvent(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case") },
		});
		widened.Value!.History[^1].Tests.Should().BeFalse();
		widened.Value.ExtraRounds.Should().BeNull();
		built.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 2 });
	}

	[Theory]
	[InlineData(2, 0, false, null)]
	[InlineData(2, 1, false, "Job.WideningsExhausted")]
	[InlineData(3, 0, false, "Job.RoundsExhausted")]
	[InlineData(3, 1, false, "Job.RoundsExhausted")]
	[InlineData(4, 0, false, "Job.RoundsExhausted")]
	[InlineData(4, 1, true, null)]
	[InlineData(4, 2, true, "Job.WideningsExhausted")]
	[InlineData(5, 1, true, "Job.RoundsExhausted")]
	[InlineData(6, 1, true, "Job.RoundsExhausted")]
	public void MoveTo_Widening_IsRefusedOnceTheCapOrTheRoundsAreUsedUp(
		int round, int widenings, bool extraRoundsGiven, string? expectedError)
	{
		// Arrange
		Job job = WithLeftovers(JobStage.Approve, round, widenings, extraRoundsGiven);

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true);

		// Assert
		JobStage? expectedStage = expectedError is null ? JobStage.Spec : null;
		int? expectedRound = expectedError is null ? round : null;
		outcome.ErrorCode.Should().Be(expectedError);
		(outcome.Value?.Stage).Should().Be(expectedStage);
		(outcome.Value?.Round).Should().Be(expectedRound);

		// A plain widening neither gives the extra Rounds nor forgets the ones the job has
		int? expectedExtraRounds = expectedError is null && extraRoundsGiven ? 0 : null;
		(outcome.Value?.ExtraRounds).Should().Be(expectedExtraRounds);
	}

	[Fact]
	public void MoveTo_WideningsAndSendBacksForTests_DontCountTowardEachOthersCap()
	{
		// Arrange
		JobEvent sentBack = new(JobStage.Review, JobStage.Spec, FixedTime.Noon, "tests: 1", Tests: true);
		JobEvent sentBackByTheApprover = new(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "tests: 1", Tests: true);
		JobEvent widening = new(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case");
		Job neverWidened = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Approve,
			Round = 2,
			History = [sentBack, sentBack, sentBackByTheApprover],
		};
		Job widenedOnce = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Review,
			Round = 2,
			History = [sentBack, sentBack, widening],
		};

		// Act
		Outcome<Job> firstWidening = neverWidened.MoveTo(
			JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true);
		Outcome<Job> thirdSendBack = widenedOnce.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "tests: 2", tests: true);

		// Assert
		firstWidening.ErrorCode.Should().BeNull();
		firstWidening.Value!.Stage.Should().Be(JobStage.Spec);
		thirdSendBack.ErrorCode.Should().BeNull();
		thirdSendBack.Value!.Stage.Should().Be(JobStage.Spec);
	}

	// Each row's move is legal, or refused for another reason, without its flags: Round 1 for a move no flag is listed
	// for, and for a mix the Round its flag needs.
	[Theory]
	[InlineData(JobStage.Review, JobStage.Spec, 1, true, false, false, false)]
	[InlineData(JobStage.Build, JobStage.Spec, 1, true, false, false, false)]
	[InlineData(JobStage.Gate, JobStage.Spec, 1, true, false, false, false)]
	[InlineData(JobStage.Intake, JobStage.Spec, 1, true, false, false, false)]
	[InlineData(JobStage.Approve, JobStage.Build, 1, true, false, false, false)]
	[InlineData(JobStage.Approve, JobStage.Escalated, 1, true, false, false, false)]
	[InlineData(JobStage.Approve, JobStage.Build, 3, true, true, false, false)]
	[InlineData(JobStage.Gate, JobStage.Build, 1, false, true, false, false)]
	[InlineData(JobStage.Escalated, JobStage.Build, 1, false, true, false, false)]
	[InlineData(JobStage.Spec, JobStage.Build, 1, false, true, false, false)]
	[InlineData(JobStage.Gate, JobStage.Build, 3, false, true, false, false)]
	[InlineData(JobStage.Review, JobStage.Spec, 3, true, true, false, false)]
	[InlineData(JobStage.Approve, JobStage.Spec, 3, false, true, false, false)]
	[InlineData(JobStage.Approve, JobStage.Spec, 2, true, false, true, false)]
	[InlineData(JobStage.Approve, JobStage.Spec, 2, true, false, false, true)]
	[InlineData(JobStage.Review, JobStage.Build, 3, false, true, true, false)]
	[InlineData(JobStage.Review, JobStage.Build, 3, false, true, false, true)]
	[InlineData(JobStage.Approve, JobStage.Build, 3, false, true, true, false)]
	[InlineData(JobStage.Approve, JobStage.Build, 3, false, true, false, true)]
	[InlineData(JobStage.Approve, JobStage.Spec, 3, true, true, true, false)]
	[InlineData(JobStage.Approve, JobStage.Spec, 3, true, true, false, true)]
	public void MoveTo_WideningOrExtraRoundsOnAnotherMove_IsRefused(
		JobStage from, JobStage to, int round, bool widen, bool extraRounds, bool tests, bool conflict)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = round };

		// Act
		Outcome<Job> outcome = job.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", conflict: conflict, tests: tests, widen: widen, extraRounds: extraRounds);

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
		outcome.Value.Should().BeNull();
	}

	[Fact]
	public void MoveTo_WideningOrExtraRoundsWithAGoAhead_IsRefused()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Escalated, Round = 3 };

		// Act
		Outcome<Job> widened = job.MoveTo(
			JobStage.Approve, MaxRounds, FixedTime.Noon, "why", goAhead: GoAheadHead, widen: true);
		Outcome<Job> withExtraRounds = job.MoveTo(
			JobStage.Approve, MaxRounds, FixedTime.Noon, "why", goAhead: GoAheadHead, extraRounds: true);

		// Assert
		widened.ErrorCode.Should().Be("Job.IllegalMove");
		withExtraRounds.ErrorCode.Should().Be("Job.IllegalMove");
	}

	// Each move is legal without the go-ahead, so only the mix refuses it.
	[Theory]
	[InlineData(JobStage.Approve, JobStage.Spec, 2, true, false)]
	[InlineData(JobStage.Approve, JobStage.Build, 3, false, true)]
	[InlineData(JobStage.Review, JobStage.Build, 3, false, true)]
	[InlineData(JobStage.Approve, JobStage.Spec, 3, true, true)]
	public void MoveTo_WideningOrExtraRoundsThatIsLegalAlone_IsRefusedWithAGoAhead(
		JobStage from, JobStage to, int round, bool widen, bool extraRounds)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = round };

		// Act
		Outcome<Job> alone = job.MoveTo(to, MaxRounds, FixedTime.Noon, "why", widen: widen, extraRounds: extraRounds);
		Outcome<Job> mixed = job.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", goAhead: GoAheadHead, widen: widen, extraRounds: extraRounds);

		// Assert
		alone.ErrorCode.Should().BeNull();
		mixed.ErrorCode.Should().Be("Job.IllegalMove");
		mixed.Value.Should().BeNull();
	}

	// A stopped job may still escalate, but not with either flag: the plain move is the one that's left.
	[Theory]
	[InlineData(JobStage.Approve, true, false)]
	[InlineData(JobStage.Approve, false, true)]
	[InlineData(JobStage.Review, false, true)]
	public void MoveTo_EscalatedWithAWideningOrExtraRoundsWhileStopped_IsRefused(
		JobStage from, bool widen, bool extraRounds)
	{
		// Arrange
		Job running = Job.Start(42, "Add User search") with { Stage = from, Round = 3 };
		Job stopped = running.Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> plain = stopped.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "why");
		Outcome<Job> flagged = stopped.MoveTo(
			JobStage.Escalated, MaxRounds, FixedTime.Noon, "why", widen: widen, extraRounds: extraRounds);

		// Assert
		plain.ErrorCode.Should().BeNull();
		flagged.ErrorCode.Should().Be("Job.Stopped");
		flagged.Value.Should().BeNull();
	}

	[Theory]
	[InlineData(JobStage.Approve, JobStage.Spec, 2, true, false)]
	[InlineData(JobStage.Approve, JobStage.Build, 3, false, true)]
	[InlineData(JobStage.Review, JobStage.Build, 3, false, true)]
	[InlineData(JobStage.Approve, JobStage.Spec, 3, true, true)]
	public void MoveTo_WideningOrExtraRoundsWhileStopped_IsRefused(
		JobStage from, JobStage to, int round, bool widen, bool extraRounds)
	{
		// Arrange
		Job running = Job.Start(42, "Add User search") with { Stage = from, Round = round };
		Job stopped = running.Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> whileRunning = running.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", widen: widen, extraRounds: extraRounds);
		Outcome<Job> whileStopped = stopped.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", widen: widen, extraRounds: extraRounds);

		// Assert: the same move is legal for the job that isn't stopped, so only the stop refuses it
		whileRunning.ErrorCode.Should().BeNull();
		whileStopped.ErrorCode.Should().Be("Job.Stopped");
		whileStopped.Value.Should().BeNull();
	}

	// A widening rewrites what the job does, which the person never saw, so it ends the go-ahead as a send-back for
	// tests does.
	[Fact]
	public void GoAhead_AfterAWidening_HasLapsed()
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;

		// Act
		job = job.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true).Value!;

		// Assert
		job.GoAhead.Should().BeNull();
	}

	// Review findings ended the go-ahead and the approver sent the job back: the move's note says so, and the engine
	// stops counting the go-ahead, so the next Round's passing reviews bring it back neither for a push nor a merge.
	[Theory]
	[InlineData("plain", 1, "approver: changes; go-ahead ended")]
	[InlineData("conflict", 1, "conflicts with main; go-ahead ended")]
	[InlineData("extra rounds", MaxRounds, "approver: changes; go-ahead ended")]
	public void GoAhead_AfterAMoveBackToBuildThatSaysItEnded_HasLapsedThroughTheNextRounds(
		string form, int round, string note)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = round };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		JobEvent given = job.History[^1];

		// Act
		Job atBuild = job.MoveTo(
			JobStage.Build, MaxRounds, FixedTime.Noon, note, conflict: form == "conflict",
			extraRounds: form == "extra rounds").Value!;
		Job atGate = atBuild.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, null).Value!;
		Job atReview = atGate.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon, null).Value!;
		Job atApprove = atReview.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, null).Value!;

		// Assert
		job.GoAhead.Should().Be(given);
		atBuild.GoAhead.Should().BeNull();
		atGate.GoAhead.Should().BeNull();
		atReview.GoAhead.Should().BeNull();
		atApprove.GoAhead.Should().BeNull();
	}

	// The words end a go-ahead only on a move to Build: a merge's note that ends in them leaves it as it was.
	[Fact]
	public void GoAhead_AfterAMoveFromApproveToMergedWhoseNoteSaysItEnded_StillHolds()
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		JobEvent given = job.History[^1];

		// Act
		job = job.MoveTo(JobStage.Merged, MaxRounds, FixedTime.Noon, "merged; go-ahead ended").Value!;

		// Assert
		job.History[^1].Should().BeEquivalentTo(new { From = JobStage.Approve, To = JobStage.Merged });
		job.GoAhead.Should().Be(given);
	}

	// Only a move from Approve to Build whose note ends in the words ends a go-ahead this way.
	[Theory]
	[InlineData(JobStage.Approve, "merge gate failed: Gate.ChecksFailed")]
	[InlineData(JobStage.Approve, "approver: changes; go-ahead ended by nobody")]
	[InlineData(JobStage.Approve, "approver: changes; Go-Ahead Ended")]
	[InlineData(JobStage.Gate, "gate failed; go-ahead ended")]
	public void GoAhead_AfterAMoveBackToBuildThatDoesntSayItEnded_StillHolds(JobStage from, string note)
	{
		// Arrange
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		JobEvent given = job.History[^1];
		if (from == JobStage.Gate)
		{
			job = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "merge gate failed").Value!
				.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, null).Value!;
		}

		// Act
		job = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, note).Value!;

		// Assert
		job.History[^1].Should().BeEquivalentTo(new { From = from, To = JobStage.Build, Note = note });
		job.GoAhead.Should().Be(given);
	}

	[Fact]
	public void GoAhead_GivenAgainAfterAMoveBackSaidItEnded_IsTheNewOne()
	{
		// Arrange
		const string newHead = "fedcba9876543210fedcba9876543210fedcba98";
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!
			.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "approver: changes; go-ahead ended").Value!
			.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, null).Value!
			.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "needs a new go-ahead").Value!;

		// Act
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead again", goAhead: newHead).Value!;

		// Assert
		job.GoAhead.Should().BeEquivalentTo(new { GoAhead = newHead, Note = "go ahead again" });
	}

	// A job stopped earlier merges only on a go-ahead given since, and one the move back ended is none.
	[Fact]
	public void MoveTo_MergedAfterAStopAndAGoAheadTheMoveBackEnded_IsRefused()
	{
		// Arrange: stopped, resumed and given a new go-ahead, which merges the job while it holds
		Job resumed = At(JobStage.Approve).Stop(FixedTime.Noon, "hold on").Value!
			.Resume(FixedTime.Noon.AddHours(1), "go on").Value!;
		Job givenAgain = resumed
			.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon.AddHours(2), "needs a new go-ahead").Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon.AddHours(3), "go ahead again", goAhead: GoAheadHead).Value!;
		Job backAtApprove = givenAgain
			.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon.AddHours(4), "approver: changes; go-ahead ended").Value!
			.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon.AddHours(5), null).Value!
			.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon.AddHours(6), null).Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon.AddHours(7), null).Value!;

		// Act
		Outcome<Job> whileItHolds = givenAgain.MoveTo(JobStage.Merged, MaxRounds, FixedTime.Noon.AddHours(4), null);
		Outcome<Job> onceEnded = backAtApprove.MoveTo(JobStage.Merged, MaxRounds, FixedTime.Noon.AddHours(8), null);

		// Assert
		whileItHolds.ErrorCode.Should().BeNull();
		onceEnded.ErrorCode.Should().Be("Job.NoGoAhead");
		onceEnded.Value.Should().BeNull();
	}

	[Theory]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_BuildWithExtraRounds_StartsTheNextRoundAndRecordsThem(JobStage from)
	{
		// Arrange
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		JobEvent ready = new(JobStage.Spec, JobStage.Build, FixedTime.Noon, "spec ready");
		Job job = Job.Start(42, "Add User search") with { Stage = from, Round = 3, History = [accepted, ready] };

		// Act
		Outcome<Job> outcome = job.MoveTo(
			JobStage.Build, MaxRounds, FixedTime.Noon, "review findings", extraRounds: true);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 4, ExtraRounds = 2 });
		outcome.Value!.History[^1].Should().Be(new JobEvent(from, JobStage.Build, FixedTime.Noon, "review findings"));
	}

	// An ordinary widening's build keeps the Round; one given the extra Rounds starts the next, so the Round that ended
	// keeps its answers.
	[Fact]
	public void MoveTo_WideningWithExtraRounds_StartsTheNextRoundAtTheBuild()
	{
		// Arrange
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		Job job = Job.Start(42, "Add User search") with { Stage = JobStage.Approve, Round = 3, History = [accepted] };

		// Act
		Outcome<Job> widened = job.MoveTo(
			JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true, extraRounds: true);
		Outcome<Job> built = widened.Value!.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "spec ready");

		// Assert
		widened.Value.Should().BeEquivalentTo(new { Stage = JobStage.Spec, Round = 3, ExtraRounds = 1 });
		widened.Value!.History[^1].Should().Be(
			new JobEvent(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case"));
		built.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 4, ExtraRounds = 1 });
	}

	// Only the build right after the widening that gave the extra Rounds starts the next Round, not every later one.
	[Fact]
	public void MoveTo_BuildAfterAnOrdinaryWideningOfAJobWithExtraRounds_KeepsTheRound()
	{
		// Arrange
		Job widenedAgain = WithLeftovers(JobStage.Approve, round: 3, widenings: 0, extraRoundsGiven: false)
			.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true, extraRounds: true).Value!
			.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "spec ready").Value!
			.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, "built").Value!
			.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon, "gate passed").Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "reviewed").Value!
			.MoveTo(JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: another case", widen: true).Value!;

		// Act
		Outcome<Job> built = widenedAgain.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "spec ready");

		// Assert
		widenedAgain.Should().BeEquivalentTo(new { Stage = JobStage.Spec, Round = 4 });
		built.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 4 });
	}

	[Theory]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	public void MoveTo_BuildAfterExtraRounds_AllowsTwoRoundsBeyondTheMaximum(JobStage from)
	{
		// Arrange
		Job fourth = WithLeftovers(from, round: 4, widenings: 0, extraRoundsGiven: true);
		Job fifth = WithLeftovers(from, round: 5, widenings: 0, extraRoundsGiven: true);

		// Act
		Outcome<Job> allowed = fourth.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "review findings");
		Outcome<Job> refused = fifth.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "review findings");

		// Assert
		allowed.ErrorCode.Should().BeNull();
		allowed.Value.Should().BeEquivalentTo(new { Stage = JobStage.Build, Round = 5 });
		refused.ErrorCode.Should().Be("Job.RoundsExhausted");
		refused.Value.Should().BeNull();
	}

	// Each row is tried on a move to Build and on a widening, which take the extra Rounds by the same rules.
	[Theory]
	[InlineData(3, 0, false, null)]
	[InlineData(2, 1, false, null)]
	[InlineData(2, 0, false, "Job.ExtraRoundsNotNeeded")]
	[InlineData(4, 0, true, "Job.ExtraRoundsExhausted")]
	[InlineData(5, 1, true, "Job.ExtraRoundsExhausted")]
	[InlineData(5, 0, false, "Job.ExtraRoundsExhausted")]
	[InlineData(6, 0, false, "Job.ExtraRoundsExhausted")]
	[InlineData(4, 0, false, null)]
	[InlineData(2, 0, true, "Job.ExtraRoundsExhausted")]
	public void MoveTo_ExtraRounds_AreGivenOnceAndOnlyWhenARoundOrAWideningIsMissing(
		int round, int widenings, bool alreadyGiven, string? expectedError)
	{
		// Arrange
		Job job = WithLeftovers(JobStage.Approve, round, widenings, alreadyGiven);

		// Act
		Outcome<Job> toBuild = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "approver: a fix", extraRounds: true);
		Outcome<Job> toSpec = job.MoveTo(
			JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true, extraRounds: true);

		// Assert
		int? expectedGiven = expectedError is null ? job.History.Count : null;
		toBuild.ErrorCode.Should().Be(expectedError);
		(toBuild.Value?.ExtraRounds).Should().Be(expectedGiven);
		toSpec.ErrorCode.Should().Be(expectedError);
		(toSpec.Value?.ExtraRounds).Should().Be(expectedGiven);
	}

	// The extra Rounds raise only the Round limit: a conflict and a send-back for tests stay capped at maxBuildRounds,
	// so the fourth of either is refused at Round 4 of 5 as it is without them.
	[Theory]
	[InlineData(true, 2, null)]
	[InlineData(true, 3, "Job.ConflictsExhausted")]
	[InlineData(false, 2, null)]
	[InlineData(false, 3, "Job.TestsExhausted")]
	public void MoveTo_ConflictOrSendBackForTestsAfterExtraRounds_StaysCappedAtTheMaximum(
		bool conflict, int earlier, string? expectedError)
	{
		// Arrange
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		JobEvent earlierMove = conflict
			? new JobEvent(JobStage.Gate, JobStage.Build, FixedTime.Noon, "conflicts with main", Conflict: true)
			: new JobEvent(JobStage.Review, JobStage.Spec, FixedTime.Noon, "tests: 1", Tests: true);
		Job job = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Approve,
			Round = 4,
			History = [accepted, .. Enumerable.Repeat(earlierMove, earlier)],
			ExtraRounds = 0,
		};
		JobStage to = conflict ? JobStage.Build : JobStage.Spec;

		// Act
		Outcome<Job> outcome = job.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", conflict: conflict, tests: !conflict);

		// Assert
		JobStage? expectedStage = expectedError is null ? to : null;
		int? expectedRound = expectedError is null ? 4 : null;
		outcome.ErrorCode.Should().Be(expectedError);
		(outcome.Value?.Stage).Should().Be(expectedStage);
		(outcome.Value?.Round).Should().Be(expectedRound);
	}

	// An unlisted move, or a mix, is refused as that before anything else: each row's job has also used up its extra
	// Rounds, its Rounds or its widenings, which a listed move would be refused for.
	[Theory]
	[InlineData(JobStage.Gate, JobStage.Build, 4, 0, true, false, true, false, false)]
	[InlineData(JobStage.Approve, JobStage.Build, 4, 0, true, false, true, false, true)]
	[InlineData(JobStage.Review, JobStage.Spec, 3, 0, false, true, false, false, false)]
	[InlineData(JobStage.Review, JobStage.Spec, 2, 1, false, true, false, false, false)]
	[InlineData(JobStage.Approve, JobStage.Spec, 2, 1, false, true, false, true, false)]
	public void MoveTo_WideningOrExtraRoundsOnAnotherMoveOfAJobWithNothingLeft_IsRefusedAsAnIllegalMove(
		JobStage from, JobStage to, int round, int widenings, bool extraRoundsGiven, bool widen, bool extraRounds,
		bool tests, bool conflict)
	{
		// Arrange
		Job job = WithLeftovers(from, round, widenings, extraRoundsGiven);

		// Act
		Outcome<Job> outcome = job.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", conflict: conflict, tests: tests, widen: widen, extraRounds: extraRounds);

		// Assert
		outcome.ErrorCode.Should().Be("Job.IllegalMove");
		outcome.Value.Should().BeNull();
	}

	// The Round limit is counted from maxBuildRounds whatever Round the job is in, so a Round a person added by sending
	// an escalated job back counts toward it: a job past the limit goes back to Build no more than one at it.
	[Theory]
	[InlineData(JobStage.Gate, 4, false)]
	[InlineData(JobStage.Approve, 4, false)]
	[InlineData(JobStage.Gate, 6, true)]
	[InlineData(JobStage.Review, 6, true)]
	public void MoveTo_BuildFromARoundBeyondTheLimit_IsRefused(JobStage from, int round, bool extraRoundsGiven)
	{
		// Arrange
		Job job = WithLeftovers(from, round, widenings: 0, extraRoundsGiven);

		// Act
		Outcome<Job> outcome = job.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "review findings");

		// Assert
		outcome.ErrorCode.Should().Be("Job.RoundsExhausted");
		outcome.Value.Should().BeNull();
	}

	// A widening made with the extra Rounds is one of the two the job then has.
	[Fact]
	public void MoveTo_WideningAfterOneMadeWithExtraRounds_CountsThatOneTowardTheLimit()
	{
		// Arrange
		Job job = WithLeftovers(JobStage.Approve, round: 3, widenings: 0, extraRoundsGiven: false);
		Job widened = job.MoveTo(
			JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true, extraRounds: true).Value!;
		Job backAtApprove = widened with { Stage = JobStage.Approve, Round = 4 };

		// Act
		Outcome<Job> second = backAtApprove.MoveTo(
			JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true);
		Outcome<Job> third = (second.Value! with { Stage = JobStage.Approve }).MoveTo(
			JobStage.Spec, MaxRounds, FixedTime.Noon, "approver: a case", widen: true);

		// Assert
		widened.ExtraRounds.Should().Be(1);
		second.ErrorCode.Should().BeNull();
		third.ErrorCode.Should().Be("Job.WideningsExhausted");
		third.Value.Should().BeNull();
	}

	// Review takes the extra Rounds by the rule Approve does: not while a Round and a widening are both left.
	[Fact]
	public void MoveTo_BuildWithExtraRoundsFromReviewWhileARoundAndAWideningAreLeft_IsRefused()
	{
		// Arrange
		Job job = WithLeftovers(JobStage.Review, round: 2, widenings: 0, extraRoundsGiven: false);

		// Act
		Outcome<Job> outcome = job.MoveTo(
			JobStage.Build, MaxRounds, FixedTime.Noon, "review findings", extraRounds: true);

		// Assert
		outcome.ErrorCode.Should().Be("Job.ExtraRoundsNotNeeded");
		outcome.Value.Should().BeNull();
	}

	[Fact]
	public void Serialize_ExtraRounds_AreWrittenOnlyOnceGivenAndReadAsNoneWithoutTheKey()
	{
		// Arrange
		Job without = new(42, "Add search", JobStage.Gate, 1, []);
		Job with = without with { ExtraRounds = 7 };
		const string before = """
			{ "issue": 42, "title": "Add search", "stage": "Gate", "round": 1, "history": [] }
			""";

		// Act
		string withJson = JsonSerializer.Serialize(with, WorkshopJson.Default.Job);
		string withoutJson = JsonSerializer.Serialize(without, WorkshopJson.Default.Job);
		Job? read = JsonSerializer.Deserialize(before, WorkshopJson.Default.Job);
		Job? readBack = JsonSerializer.Deserialize(withJson, WorkshopJson.Default.Job);

		// Assert
		withJson.Should().Contain("\"extraRounds\": 7");
		withoutJson.Should().NotContain("extraRounds");
		read!.ExtraRounds.Should().BeNull();
		readBack!.ExtraRounds.Should().Be(7);
	}

	// The option ends the go-ahead in job.json itself, so nothing rests on the words of a note.
	[Theory]
	[InlineData("plain", 1)]
	[InlineData("conflict", 1)]
	[InlineData("extra rounds", MaxRounds)]
	public void GoAhead_AfterAMoveBackToBuildThatEndsIt_HoldsOnlyOnceGivenAgain(string form, int round)
	{
		// Arrange
		const string newHead = "fedcba9876543210fedcba9876543210fedcba98";
		Job job = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = round };
		job = job.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		JobEvent given = job.History[^1];

		// Act
		Job atBuild = job.MoveTo(
			JobStage.Build, MaxRounds, FixedTime.Noon, "approver: changes", conflict: form == "conflict",
			extraRounds: form == "extra rounds", endGoAhead: true).Value!;
		Job atGate = atBuild.MoveTo(JobStage.Gate, MaxRounds, FixedTime.Noon, null).Value!;
		Job atReview = atGate.MoveTo(JobStage.Review, MaxRounds, FixedTime.Noon, null).Value!;
		Job atApprove = atReview.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, null).Value!;
		Job givenAgain = atApprove.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "needs a new go-ahead").Value!
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "go ahead again", goAhead: newHead).Value!;

		// Assert
		job.GoAhead.Should().Be(given);
		atBuild.History[^1].Should().BeEquivalentTo(
			new { From = JobStage.Approve, To = JobStage.Build, Note = "approver: changes", Conflict = form == "conflict" });
		atBuild.GoAhead.Should().BeNull();
		atGate.GoAhead.Should().BeNull();
		atReview.GoAhead.Should().BeNull();
		atApprove.GoAhead.Should().BeNull();
		givenAgain.GoAhead.Should().BeEquivalentTo(new { GoAhead = newHead, Note = "go ahead again" });
	}

	[Theory]
	[InlineData("Review to Build", "Job.IllegalMove")]
	[InlineData("Gate to Build", "Job.IllegalMove")]
	[InlineData("Approve to Merged", "Job.IllegalMove")]
	[InlineData("Approve to Spec with tests", "Job.IllegalMove")]
	[InlineData("Escalated to Approve with a go-ahead", "Job.IllegalMove")]
	[InlineData("Approve to Build on a stopped job", "Job.Stopped")]
	public void MoveTo_EndingTheGoAheadOnAnotherMove_IsRefused(string move, string code)
	{
		// Arrange: each move is legal without the option, the stopped job's apart
		Job job = move switch
		{
			"Review to Build" => At(JobStage.Review),
			"Gate to Build" => At(JobStage.Gate),
			"Escalated to Approve with a go-ahead" => At(JobStage.Escalated),
			"Approve to Build on a stopped job" => At(JobStage.Approve).Stop(FixedTime.Noon, "hold on").Value!,
			_ => At(JobStage.Approve),
		};
		JobStage to = move switch
		{
			"Approve to Merged" => JobStage.Merged,
			"Approve to Spec with tests" => JobStage.Spec,
			"Escalated to Approve with a go-ahead" => JobStage.Approve,
			_ => JobStage.Build,
		};
		string? goAhead = move == "Escalated to Approve with a go-ahead" ? GoAheadHead : null;
		bool tests = move == "Approve to Spec with tests";

		// Act
		Outcome<Job> without = job.MoveTo(to, MaxRounds, FixedTime.Noon, "why", goAhead: goAhead, tests: tests);
		Outcome<Job> outcome = job.MoveTo(
			to, MaxRounds, FixedTime.Noon, "why", goAhead: goAhead, tests: tests, endGoAhead: true);

		// Assert
		without.ErrorCode.Should().Be(code == "Job.Stopped" ? "Job.Stopped" : null);
		outcome.ErrorCode.Should().Be(code);
		outcome.Value.Should().BeNull();
	}

	// A job.json saved before the option has no field for it: its move back still ends the go-ahead by its note.
	[Theory]
	[InlineData("approver: changes; go-ahead ended", false)]
	[InlineData("approver: changes", true)]
	public void GoAhead_ReadFromAJobJsonWrittenBeforeTheOption_FollowsTheNote(string note, bool holds)
	{
		// Arrange
		string json = $$"""
			{
			  "issue": 42,
			  "title": "Rotate the release token",
			  "stage": "Build",
			  "round": 2,
			  "history": [
			    {
			      "from": "Escalated",
			      "to": "Approve",
			      "at": "2026-01-05T12:00:00+00:00",
			      "note": "merge it when green",
			      "goAhead": "{{GoAheadHead}}"
			    },
			    {
			      "from": "Approve",
			      "to": "Build",
			      "at": "2026-01-05T13:00:00+00:00",
			      "note": "{{note}}"
			    }
			  ]
			}
			""";

		// Act
		Job? job = JsonSerializer.Deserialize(json, WorkshopJson.Default.Job);

		// Assert
		job!.History.Should().HaveCount(2);
		job.History[^1].Should().BeEquivalentTo(new { From = JobStage.Approve, To = JobStage.Build, Note = note });
		job.GoAhead?.GoAhead.Should().Be(holds ? GoAheadHead : null);
		(job.GoAhead is not null).Should().Be(holds);
	}

	[Fact]
	public void Serialize_MoveThatEndsTheGoAhead_AloneWritesTheField()
	{
		// Arrange
		Job approved = Job.Start(42, "Rotate the release token") with { Stage = JobStage.Escalated, Round = 1 };
		approved = approved
			.MoveTo(JobStage.Approve, MaxRounds, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!;
		Job plain = approved.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "approver: changes").Value!;
		Job ended = approved
			.MoveTo(JobStage.Build, MaxRounds, FixedTime.Noon, "approver: changes", endGoAhead: true).Value!;

		// Act
		string plainJson = JsonSerializer.Serialize(plain, WorkshopJson.Default.Job);
		string endedJson = JsonSerializer.Serialize(ended, WorkshopJson.Default.Job);
		Job? plainBack = JsonSerializer.Deserialize(plainJson, WorkshopJson.Default.Job);
		Job? endedBack = JsonSerializer.Deserialize(endedJson, WorkshopJson.Default.Job);

		// Assert
		plainJson.Should().NotContain("goAheadEnded");
		endedJson.Should().Contain("\"goAheadEnded\": true");
		endedJson.Split("goAheadEnded").Should().HaveCount(2, "only the move that ends the go-ahead carries the field");
		plainBack!.GoAhead.Should().BeEquivalentTo(new { GoAhead = GoAheadHead });
		endedBack!.GoAhead.Should().BeNull();
		endedBack.History[^1].GoAheadEnded.Should().BeTrue();
	}

	// A job moved away and back is at the same Stage with as many moves: only what the moves say tells.
	[Theory]
	[InlineData("another note")]
	[InlineData("another time")]
	[InlineData("another go-ahead's head")]
	[InlineData("another protected file")]
	public void MovedSince_HistoriesOfEqualLengthThatDifferInOneMove_IsTrue(string difference)
	{
		// Arrange: two reads at the same Stage whose first move, of three, differs
		JobEvent toSpec = new(
			JobStage.Escalated, JobStage.Approve, FixedTime.Noon, "merge it when green", GoAhead: GoAheadHead,
			ProtectedFiles: [".github/workflows/ci.yml", "global.json"]);
		JobEvent other = difference switch
		{
			"another note" => toSpec with { Note = "merge it once green" },
			"another time" => toSpec with { At = FixedTime.Noon.AddSeconds(1) },
			"another go-ahead's head" => toSpec with { GoAhead = "fedcba9876543210fedcba9876543210fedcba98" },
			_ => toSpec with { ProtectedFiles = [".github/workflows/ci.yml", "nuget.config"] },
		};
		JobEvent[] later =
		[
			new(JobStage.Approve, JobStage.Build, FixedTime.Noon, "approver: changes"),
			new(JobStage.Build, JobStage.Gate, FixedTime.Noon, null),
		];
		Job first = Job.Start(42, "Pin the CI image") with
		{
			Stage = JobStage.Gate,
			Round = 2,
			History = [toSpec, .. later],
		};
		Job now = first with { History = [other, .. later] };
		Job unchanged = first with { History = [toSpec with { ProtectedFiles = [.. toSpec.ProtectedFiles!] }, .. later] };

		// Act
		bool moved = now.MovedSince(first);

		// Assert
		now.Stage.Should().Be(first.Stage);
		now.History.Should().HaveSameCount(first.History);
		moved.Should().BeTrue();
		first.MovedSince(now).Should().BeTrue();
		unchanged.MovedSince(first).Should().BeFalse();
	}

	[Fact]
	public void MoveTo_EndingTheGoAheadWhileEscalatingAStoppedJob_IsRefusedAsStopped()
	{
		// Arrange
		Job stopped = At(JobStage.Approve).Stop(FixedTime.Noon, "hold on").Value!;

		// Act
		Outcome<Job> without = stopped.MoveTo(JobStage.Escalated, MaxRounds, FixedTime.Noon, "needs a person");
		Outcome<Job> outcome = stopped.MoveTo(
			JobStage.Escalated, MaxRounds, FixedTime.Noon, "needs a person", endGoAhead: true);

		// Assert
		without.ErrorCode.Should().BeNull();
		without.Value.Should().BeEquivalentTo(new { Stage = JobStage.Escalated, IsStopped = true });
		outcome.ErrorCode.Should().Be("Job.Stopped");
		outcome.Value.Should().BeNull();
	}

	private static Job At(JobStage stage, JobTrack track = JobTrack.Workshop)
	{
		return Job.Start(42, "Add User search", track) with { Stage = stage, Round = 1 };
	}

	// A job whose history holds its first move to Spec and then as many widenings, with the extra Rounds given, when
	// they were, at the first move.
	private static Job WithLeftovers(JobStage stage, int round, int widenings, bool extraRoundsGiven)
	{
		JobEvent accepted = new(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted");
		JobEvent widening = new(JobStage.Approve, JobStage.Spec, FixedTime.Noon, "approver: a case");
		return Job.Start(42, "Add User search") with
		{
			Stage = stage,
			Round = round,
			History = [accepted, .. Enumerable.Repeat(widening, widenings)],
			ExtraRounds = extraRoundsGiven ? 0 : null,
		};
	}
}
