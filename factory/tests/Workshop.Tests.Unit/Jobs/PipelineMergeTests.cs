// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelineMergeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text;

using Workshop.Config;
using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class PipelineMergeTests : IDisposable
{
	private const string Head = "abc123";

	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly IJobCosts _costs = Substitute.For<IJobCosts>();
	private readonly JobFolders _jobs;
	private readonly Pipeline _pipeline;

	public PipelineMergeTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_pipeline = new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), costs: _costs);
		_costs.WriteAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<JobCost>.Ok(new JobCost(call.Arg<int>(), 0m, [], [])));
		_issues.RemoveLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_pulls.GetBranchHeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<string>.Ok(Head));
		_pulls.MarkReadyAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_pulls.SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public void ChecksRefusal_ChecksPassed_RefusesNothing()
	{
		// Arrange
		PullRequest pull = new(7, "feature/42-search", "abc", Draft: false);

		// Act
		(string Code, string Message)? refusal = Pipeline.ChecksRefusal(new ChecksVerdict(ChecksState.Passed, []), pull);

		// Assert
		refusal.Should().BeNull();
	}

	[Fact]
	public void ChecksRefusal_StateItDoesntKnow_Refuses()
	{
		// Arrange
		PullRequest pull = new(7, "feature/42-search", "abc", Draft: false);

		// Act
		(string Code, string Message)? refusal = Pipeline.ChecksRefusal(new ChecksVerdict((ChecksState)99, []), pull);

		// Assert
		refusal.Should().NotBeNull();
		refusal!.Value.Code.Should().Be("Merge.ChecksUnknown");
	}

	[Fact]
	public async Task MergeAsync_GreenChecks_ClearsTheInProgressLabel()
	{
		// Arrange
		AtApprove();
		Green();

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.Warning.Should().BeNull();
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
	}

	// A merge frees the job's slot, so job.cs merge can send the orchestrator to fill it at once.
	[Theory]
	[InlineData(0, 4)]
	[InlineData(2, 2)]
	[InlineData(3, 1)]
	[InlineData(5, 0)]
	public async Task MergeAsync_GreenChecks_ReportsTheFreeSlotsLeftAfterTheMerge(int others, int expected)
	{
		// Arrange
		Pipeline pipeline = new(
			_jobs, s_config with { Concurrency = 4 }, _issues, _pulls, new FixedTime(FixedTime.Noon), costs: _costs);
		AtApprove();
		Green();
		Save(new Job(99, "Waits on its author", JobStage.NeedsInfo, 1, []));
		for (int other = 1; other <= others; other++)
		{
			Save(new Job(100 + other, "Another job", JobStage.Build, 1, []));
		}

		// Act
		Outcome<MergeResult> merged = await pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.FreeSlots.Should().Be(expected);
	}

	// The slots are counted after the pull request merged, so an unreadable other job.json must not turn the merge
	// into a crash: no slot is reported, and job.cs merge prints no NEXT: line.
	[Fact]
	public async Task MergeAsync_WhenAnotherJobCantBeRead_StillReturnsTheMergeWithNoFreeSlot()
	{
		// Arrange
		AtApprove();
		Green();
		string other = _jobs.For(99).Path;
		Directory.CreateDirectory(other);
		await File.WriteAllTextAsync(Path.Combine(other, "job.json"), "{ not json", TestContext.Current.CancellationToken);

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().BeNull();
		merged.Value!.Job.Stage.Should().Be(JobStage.Merged);
		merged.Value.FreeSlots.Should().Be(0);
	}

	[Fact]
	public async Task MergeAsync_WhenTheLabelCantBeCleared_StillRecordsTheMergeAndSaysSo()
	{
		// Arrange
		AtApprove();
		Green();
		_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.Job.Stage.Should().Be(JobStage.Merged);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Merged });
		merged.Value.Warning.Should().Contain("workshop:in-progress").And.Contain("HTTP 502");
	}

	[Fact]
	public async Task MergeAsync_GreenChecks_WritesTheJobsCostAfterItsMerged()
	{
		// Arrange
		AtApprove();
		Green();
		_costs.WriteAsync(42, Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
				return Outcome<JobCost>.Ok(new JobCost(42, 1.5m, [], []));
			});

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.Warning.Should().BeNull();
		await _costs.Received(1).WriteAsync(42, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task MergeAsync_WhenTheCostCantBeWritten_StillRecordsTheMergeAndSaysSo()
	{
		// Arrange
		AtApprove();
		Green();
		_costs.WriteAsync(42, Arg.Any<CancellationToken>())
			.Returns(Outcome<JobCost>.Fail("Cost.Unreadable", "transcript locked"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.Job.Stage.Should().Be(JobStage.Merged);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Merged });
		merged.Value.Warning.Should().Be("Merged, but its cost.json wasn't written: Cost.Unreadable: transcript locked");
	}

	[Fact]
	public async Task MergeAsync_WhenNeitherTheLabelNorTheCostCanBeDone_SaysBoth()
	{
		// Arrange
		AtApprove();
		Green();
		_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		_costs.WriteAsync(42, Arg.Any<CancellationToken>())
			.Returns(Outcome<JobCost>.Fail("Cost.Unreadable", "transcript locked"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.Warning.Should().Be(
			"Merged, but workshop:in-progress is still on the issue: HTTP 502" + Environment.NewLine
			+ "Merged, but its cost.json wasn't written: Cost.Unreadable: transcript locked");
	}

	[Fact]
	public async Task MergeAsync_JobNotAtApprove_FailsWithoutCallingGitHub()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Review, 1, []));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Job.IllegalMove");
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task MergeAsync_NoPullRequestOnTheJobsBranch_Fails()
	{
		// Arrange
		AtApprove();
		Open(
			new PullRequest(7, "feature/420-other-job", "def456", false, InThisRepository: true),
			new PullRequest(8, "feature/1-mentions-42", "fed654", false, InThisRepository: true));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.NoPullRequest");
	}

	[Fact]
	public async Task MergeAsync_WhenGitHubCantListPullRequests_Fails()
	{
		// Arrange
		AtApprove();
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<PullRequest>>.Fail("GitHub.Failed", "HTTP 401"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("GitHub.Failed");
		merged.Message.Should().Be("HTTP 401");
	}

	[Fact]
	public async Task MergeAsync_TwoPullRequestsForTheJob_Fails()
	{
		// Arrange
		AtApprove();
		Open(
			new PullRequest(7, "feature/42-add-search", Head, false, InThisRepository: true),
			new PullRequest(8, "fix/42-add-search", "def456", false, InThisRepository: true));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.AmbiguousPullRequest");
	}

	// A fork's branch can carry the job's name, so its pull request neither makes the job's own ambiguous nor is merged.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task MergeAsync_WithAForksPullRequestOnAJobNamedBranch_MergesOnlyTheJobsOwn(bool forkListedFirst)
	{
		// Arrange
		AtApprove();
		PullRequest own = new(7, "feature/42-add-search", Head, false, InThisRepository: true);
		PullRequest forks = new(8, "fix/42-x", Head, false, InThisRepository: false);
		Open(forkListedFirst ? [forks, own] : [own, forks]);
		Checks(new CheckRun("Checks", "completed", "success"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().BeNull();
		merged.Value!.PullRequest.Should().Be(own);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Merged });
		await _pulls.Received(1).SquashMergeAsync(7, Head, Arg.Any<CancellationToken>());
		await _pulls.ReceivedWithAnyArgs(1).SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MergeAsync_WithOnlyAForksPullRequestOnAJobNamedBranch_FailsAndMergesNothing()
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(8, "fix/42-x", Head, true, InThisRepository: false));
		Checks(new CheckRun("Checks", "completed", "success"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.NoPullRequest");
		await _pulls.DidNotReceiveWithAnyArgs().MarkReadyAsync(default, TestContext.Current.CancellationToken);
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	[Theory]
	[MemberData(nameof(UnmergeableChecks))]
	public async Task MergeAsync_WhenChecksArentAllGreen_FailsAndLeavesTheJobAtApprove(
		CheckRun[] runs, string errorCode)
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, true, InThisRepository: true));
		_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok(runs));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be(errorCode);
		await _pulls.DidNotReceive().SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().MarkReadyAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 0)]
	public async Task MergeAsync_GreenChecks_MarksADraftReadySquashMergesTheHeadAndMovesTheJobToMerged(
		bool draft, int readyCalls)
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, draft, InThisRepository: true));
		Checks(new CheckRun("Checks", "completed", "success"), new CheckRun("Lint", "completed", "skipped"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.Value!.PullRequest.Should().Be(
			new PullRequest(7, "feature/42-add-search", Head, draft, InThisRepository: true));
		await _pulls.Received(readyCalls).MarkReadyAsync(7, Arg.Any<CancellationToken>());
		await _pulls.Received(1).SquashMergeAsync(7, Head, Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Merged,
			History = new[] { new JobEvent(JobStage.Approve, JobStage.Merged, FixedTime.Noon, "Squash-merged PR #7") },
		});
	}

	[Fact]
	public async Task MergeAsync_ACheckThatFailedThenPassedInALaterRun_JudgesOnlyTheLaterRun()
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, false, InThisRepository: true));
		Checks(
			new CheckRun("Checks", "completed", "success", 20, Ci, 2),
			new CheckRun("Checks", "completed", "failure", 10, Ci, 1),
			new CheckRun("Lint", "completed", "success", 12, Ci, 1));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().BeNull();
		await _pulls.Received(1).SquashMergeAsync(7, Head, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task MergeAsync_ACheckThatPassedThenFailedInALaterRun_RefusesWithMergeChecksFailed()
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, false, InThisRepository: true));
		Checks(
			new CheckRun("Checks", "completed", "success", 10, Ci), new CheckRun("Checks", "completed", "failure", 20, Ci));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.ChecksFailed");
		await _pulls.DidNotReceive().SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	public static TheoryData<CheckRun[]> FailuresALaterRunMayNotHide => new()
	{
		// Another workflow's job of the same name.
		{
			[
				new CheckRun("Checks", "completed", "failure", 10, Ci, 1),
				new CheckRun("Checks", "completed", "success", 20, Other, 2),
			]
		},
		// Two jobs of one name in the newest run of the workflow.
		{
			[
				new CheckRun("Checks", "completed", "failure", 10, Ci, 1),
				new CheckRun("Checks", "completed", "failure", 20, Ci, 2),
				new CheckRun("Checks", "completed", "success", 21, Ci, 2),
			]
		},
		// A run of the workflow from another event, such as one started by hand.
		{
			[
				new CheckRun("Checks", "completed", "failure", 10, Ci, 1),
				new CheckRun("Checks", "completed", "success", 20, CiByHand, 2),
			]
		},
		// Runs whose workflow or id GitHub didn't give.
		{
			[
				new CheckRun("Checks", "completed", "failure", 10, null, 1),
				new CheckRun("Checks", "completed", "success", 20, null, 2),
			]
		},
		{
			[
				new CheckRun("Checks", "completed", "failure", 0, Ci, 1),
				new CheckRun("Checks", "completed", "success", 20, Ci, 2),
			]
		},
		{
			[
				new CheckRun("Checks", "completed", "failure", 10, Ci, 1),
				new CheckRun("Checks", "completed", "success", 20, Ci, 0),
			]
		},
	};

	[Theory]
	[MemberData(nameof(FailuresALaterRunMayNotHide))]
	public async Task MergeAsync_ALaterRunOfTheNameFromAnotherSourceOrWithoutAnId_RefusesWithMergeChecksFailed(
		CheckRun[] runs)
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, false, InThisRepository: true));
		Checks(runs);

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.ChecksFailed");
		await _pulls.DidNotReceive().SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task MergeAsync_ThatGitHubRefuses_FailsAndLeavesTheJobAtApprove()
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "fix/42-sign-out", Head, false, InThisRepository: true));
		Checks(new CheckRun("Checks", "completed", "success"));
		_pulls.SquashMergeAsync(7, Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "Head branch was modified (HTTP 409)"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("GitHub.Failed");
		merged.Message.Should().Be("Head branch was modified (HTTP 409)");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
		await _costs.DidNotReceive().WriteAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("def456", null, "Merge.HeadNotCurrent")]
	[InlineData(null, "GitHub.Failed", "GitHub.Failed")]
	public async Task MergeAsync_WhenThePullRequestIsntKnownToBeAtItsBranchsHead_FailsWithoutJudgingChecks(
		string? branchHead, string? failure, string errorCode)
	{
		// Arrange
		AtApprove();
		Green();
		_pulls.GetBranchHeadAsync("feature/42-add-search", Arg.Any<CancellationToken>())
			.Returns(branchHead is null
				? Outcome<string>.Fail(failure ?? string.Empty, "HTTP 502")
				: Outcome<string>.Ok(branchHead));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be(errorCode);
		await _pulls.DidNotReceive().ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	[Fact]
	public async Task MergeAsync_GreenChecks_CommentsTheMergeOnTheIssue()
	{
		// Arrange
		AtApprove();
		Green();

		// Act
		await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		await _issues.Received(1).CommentAsync(
			42, "Workshop: Approve → Merged, Round 1: PR #7.", Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MergeAsync_WhenTheCommentIsPosted_TheJobIsAlreadyMerged()
	{
		// Arrange
		AtApprove();
		Green();
		string? saved = null;
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				Outcome<Job> read = _jobs.For(42).ReadJob();
				saved = read.Value?.Stage.ToString() ?? read.ErrorCode;
				return Outcome<bool>.Ok(true);
			});

		// Act
		await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		saved.Should().Be("Merged");
	}

	[Fact]
	public async Task MergeAsync_WhenTheCommentFails_StillMergesAndWarns()
	{
		// Arrange
		AtApprove();
		Green();
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().BeNull();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		merged.Value!.Warning.Should().BeNull();
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _costs.Received(1).WriteAsync(42, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
		_pipeline.CommentWarning.Should()
			.Be("Job 42 is at Merged, but its issue wasn't commented: GitHub.Failed: HTTP 502");
	}

	[Theory]
	[InlineData(false, "Job.IllegalMove")]
	[InlineData(true, "GitHub.Failed")]
	public async Task MergeAsync_Refused_CommentsNothing(bool approved, string errorCode)
	{
		// Arrange
		if (approved)
		{
			AtApprove();
			Green();
			_pulls.SquashMergeAsync(7, Head, Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 409"));
		}
		else
		{
			Save(new Job(42, "Add User search", JobStage.Review, 1, []));
		}

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be(errorCode);
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task CommentWarning_AfterAFailedMergeCommentThenARefusedMerge_IsCleared()
	{
		// Arrange
		AtApprove();
		Green();
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);
		string? afterTheMerge = _pipeline.CommentWarning;

		// Act
		Outcome<MergeResult> refused = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		afterTheMerge.Should().Be("Job 42 is at Merged, but its issue wasn't commented: GitHub.Failed: HTTP 502");
		refused.ErrorCode.Should().Be("Job.IllegalMove");
		_pipeline.CommentWarning.Should().BeNull();
	}

	public static TheoryData<CheckRun[], string> UnmergeableChecks()
	{
		return new TheoryData<CheckRun[], string>
		{
			{ [], "Merge.NoChecks" },
			{ [new CheckRun("Checks", "completed", "success"), new CheckRun("CodeQL", "in_progress", null)], "Merge.ChecksPending" },
			{ [new CheckRun("Checks", "completed", "failure")], "Merge.ChecksFailed" },
			{ [new CheckRun("Checks", "completed", "cancelled")], "Merge.ChecksFailed" },
		};
	}

	[Theory]
	[InlineData("before the merge")]
	[InlineData("while the merge reads the checks")]
	public async Task MergeAsync_StoppedBeforeOrDuringTheChecks_MergesNothing(string stopped)
	{
		// Arrange
		AtApprove();
		Green();
		if (stopped == "before the merge")
		{
			await StopAsync(resume: false);
		}
		else
		{
			_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>()).Returns(async _ =>
			{
				await StopAsync(resume: false);
				return Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]);
			});
		}

		_pulls.ClearReceivedCalls();

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Job.Stopped");
		merged.Value.Should().BeNull();
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
		if (stopped == "before the merge")
		{
			_pulls.ReceivedCalls().Should().BeEmpty();
		}

		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve, IsStopped = true });
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MergeAsync_ResumedWithoutANewGoAhead_IsRefused()
	{
		// Arrange
		AtApprove();
		Green();
		await StopAsync(resume: true);
		_pulls.ClearReceivedCalls();

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Job.NoGoAhead");
		merged.Value.Should().BeNull();
		_pulls.ReceivedCalls().Should().BeEmpty();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Approve);
	}

	[Fact]
	public async Task MergeAsync_StoppedAndResumedDuringTheChecks_MergesNothing()
	{
		// Arrange: the job holds a go-ahead when the merge starts
		Job escalated = new(42, "Add User search", JobStage.Escalated, 1, []);
		Save(escalated.MoveTo(JobStage.Approve, 3, FixedTime.Noon, "merge it when green", goAhead: GoAheadHead).Value!);
		Gated(Head, passed: true);
		Green();
		_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>()).Returns(async _ =>
		{
			await StopAsync(resume: true);
			return Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]);
		});
		bool heldAGoAhead = _jobs.For(42).ReadJob().Value!.GoAhead is not null;

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		heldAGoAhead.Should().BeTrue();
		merged.ErrorCode.Should().Be("Job.Stopped");
		merged.Value.Should().BeNull();
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve, IsStopped = false });
		_jobs.For(42).ReadJob().Value!.Stops.Should().ContainSingle().Which.ResumeNote.Should().Be("go on");
	}

	[Theory]
	[InlineData("a job.lock that never frees", "Job.Busy")]
	[InlineData("a job.json that turns unreadable during the squash-merge", "JobFile.Unreadable")]
	[InlineData("a job.lock that can't be opened for lack of permission", "Job.LockDenied")]
	public async Task MergeAsync_SaveCantBeMadeAfterTheMerge_SaysThePullRequestIsMerged(string scenario, string code)
	{
		// Arrange
		AtApprove();
		Green();
		bool denied = scenario == "a job.lock that can't be opened for lack of permission";
		Assert.SkipWhen(denied && !DenyLock(), LockStaysOpen);
		string jobPath = Path.Combine(_jobs.For(42).Path, "job.json");
		Pipeline pipeline = new(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), costs: _costs,
			delay: (_, _) => Task.CompletedTask);
		FileStream? held = null;
		_pulls.SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async call =>
		{
			if (scenario == "a job.lock that never frees")
			{
				held = HoldLock();
			}
			else if (scenario == "a job.json that turns unreadable during the squash-merge")
			{
				await File.WriteAllTextAsync(jobPath, "not a job", call.Arg<CancellationToken>());
			}

			return Outcome<bool>.Ok(true);
		});

		// Act
		Outcome<MergeResult> merged = await pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);
		byte[] after = await File.ReadAllBytesAsync(jobPath, TestContext.Current.CancellationToken);
		if (held is not null)
		{
			await held.DisposeAsync();
		}

		// Assert
		merged.ErrorCode.Should().Be(code);
		merged.Value.Should().BeNull();
		merged.Message.Should().Contain("PR #7 is merged").And.Contain("job.json wasn't updated")
			.And.Contain("job.cs sync");
		if (code != "JobFile.Unreadable")
		{
			_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(
				new { Stage = JobStage.Approve, History = Array.Empty<JobEvent>() });
		}
		else
		{
			after.Should().Equal(Encoding.UTF8.GetBytes("not a job"));
		}

		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
		await _pulls.ReceivedWithAnyArgs(1).SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task MergeAsync_JobUnreadableAfterTheChecks_MergesNothing()
	{
		// Arrange: job.json turns unreadable while the merge reads the check runs, all of them green
		AtApprove();
		Green();
		string jobPath = Path.Combine(_jobs.For(42).Path, "job.json");
		_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>()).Returns(async call =>
		{
			await File.WriteAllTextAsync(jobPath, "not a job", call.Arg<CancellationToken>());
			return Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]);
		});

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("JobFile.Unreadable");
		merged.Value.Should().BeNull();
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
		await _issues.DidNotReceiveWithAnyArgs().CommentAsync(default, default!, TestContext.Current.CancellationToken);
		(await File.ReadAllBytesAsync(jobPath, TestContext.Current.CancellationToken))
			.Should().Equal(Encoding.UTF8.GetBytes("not a job"));
	}

	// The reviewers saw one commit: a pull request that shows another, its branch with it, is never the one to merge.
	[Fact]
	public async Task MergeAsync_PullRequestAtAnotherHead_IsRefusedWithHeadMoved()
	{
		// Arrange: gate.json passed at the given commit, and the draft pull request and its branch are at a later one
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", "def456", true, InThisRepository: true));
		_pulls.GetBranchHeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<string>.Ok("def456"));
		_pulls.ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.HeadMoved");
		merged.Message.Should().Contain("def456").And.Contain(Head);
		merged.Value.Should().BeNull();
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
		await _pulls.DidNotReceiveWithAnyArgs().MarkReadyAsync(default, TestContext.Current.CancellationToken);
		await _pulls.DidNotReceiveWithAnyArgs().GetBranchHeadAsync(default!, TestContext.Current.CancellationToken);
		await _pulls.DidNotReceiveWithAnyArgs().ListCheckRunsAsync(default!, TestContext.Current.CancellationToken);
		await _pulls.DidNotReceiveWithAnyArgs().SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("no gate.json", "Merge.GateNotPassed")]
	[InlineData("a gate.json that isn't JSON", "Merge.GateNotPassed")]
	[InlineData("a gate.json at the given commit that didn't pass", "Merge.GateNotPassed")]
	[InlineData("a gate.json that passed at another head", "Merge.HeadMoved")]
	public async Task MergeAsync_GateNotPassedAtTheGivenCommit_IsRefusedWithoutCallingGitHub(string gate, string code)
	{
		// Arrange: the pull request is at the given commit and its checks are green
		Save(new Job(42, "Add User search", JobStage.Approve, 1, []));
		Green();
		switch (gate)
		{
			case "a gate.json that isn't JSON":
				await File.WriteAllTextAsync(
					Path.Combine(_jobs.For(42).Path, "gate.json"), "not a report", TestContext.Current.CancellationToken);
				break;
			case "a gate.json at the given commit that didn't pass":
				Gated(Head, passed: false);
				break;
			case "a gate.json that passed at another head":
				Gated("def456", passed: true);
				break;
			default:
				break;
		}

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be(code);
		merged.Message.Should().Contain(Head);
		if (code == "Merge.HeadMoved")
		{
			merged.Message.Should().Contain("def456");
		}

		merged.Value.Should().BeNull();
		_pulls.ReceivedCalls().Should().BeEmpty();
		_issues.ReceivedCalls().Should().BeEmpty();
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	// Only the merge gate runs the slow tier, so a pass of the plain Gate says nothing about what a merge needs.
	[Theory]
	[InlineData(Head)]
	[InlineData("def456")]
	public async Task MergeAsync_GatePassedWithoutTheMergeTier_IsRefusedWithoutCallingGitHub(string gateHead)
	{
		// Arrange: the pull request is at the given commit and its checks are green
		Save(new Job(42, "Add User search", JobStage.Approve, 1, []));
		Green();
		Gated(gateHead, passed: true, merge: false);

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.GateNotPassed");
		merged.Message.Should().Contain(Head);
		merged.Value.Should().BeNull();
		_pulls.ReceivedCalls().Should().BeEmpty();
		_issues.ReceivedCalls().Should().BeEmpty();
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	// A held run pushed nothing: its protected changes still wait for a person, so its pass is no word on a commit
	// GitHub has, whatever head it names.
	[Theory]
	[InlineData(Head)]
	[InlineData("def456")]
	public async Task MergeAsync_GateHeldForAPersonsReview_IsRefusedWithoutCallingGitHub(string gateHead)
	{
		// Arrange: the pull request is at the given commit and its checks are green
		Save(new Job(42, "Add User search", JobStage.Approve, 1, []));
		Green();
		Gated(gateHead, passed: true, held: true);

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.GateNotPassed");
		merged.Message.Should().Be(
			"Job 42 has no gate.json that a --merge run passed and didn't hold for a person's review, so " + Head
			+ " isn't merged: run the merge gate at it first, after a person's go-ahead when it's held.");
		merged.Value.Should().BeNull();
		_pulls.ReceivedCalls().Should().BeEmpty();
		_issues.ReceivedCalls().Should().BeEmpty();
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	// The merge is pinned to the commit the caller named, so a push that lands while it works can't ride along.
	[Fact]
	public async Task MergeAsync_HeadMovesAfterTheLook_PinsTheMergeToTheGivenCommit()
	{
		// Arrange: from the second read on, the pull request and its branch show another head
		AtApprove();
		Green();
		_pulls.ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "success")]));
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<PullRequest>>.Ok(
				[new PullRequest(7, "feature/42-add-search", Head, false, InThisRepository: true)]),
			Outcome<IReadOnlyList<PullRequest>>.Ok(
				[new PullRequest(7, "feature/42-add-search", "def456", false, InThisRepository: true)]));
		_pulls.GetBranchHeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok(Head), Outcome<string>.Ok("def456"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().BeNull();
		merged.Value!.Job.Stage.Should().Be(JobStage.Merged);
		await _pulls.Received(1).SquashMergeAsync(7, Head, Arg.Any<CancellationToken>());
		await _pulls.ReceivedWithAnyArgs(1).SquashMergeAsync(default, default!, TestContext.Current.CancellationToken);
	}

	// A commit can have more than one page of check runs, and the failed one can be on the second: the merge judges
	// every page, through the real adapter over a gh that answers each page by its own call.
	[Fact]
	public async Task MergeAsync_FailedCheckOnTheSecondPage_RefusesWithMergeChecksFailed()
	{
		// Arrange
		AtApprove();
		ScriptedGh gh = DraftAtTheHead(checkSuites: 1);
		gh.Answer(
			ChecksCall,
			CheckRunsPage(Enumerable.Range(1, 100).Select(id => CheckRunJson(id, $"Check {id}", "success"))));
		gh.Answer(ChecksCall + "|-f|page=2", CheckRunsPage([CheckRunJson(101, "Deploy", "failure")]));
		Pipeline pipeline = new(
			_jobs, s_config, _issues, new GhPullRequests(gh), new FixedTime(FixedTime.Noon), costs: _costs);

		// Act
		Outcome<MergeResult> merged = await pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.ChecksFailed", merged.Message);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
		gh.Calls.Should().Contain(ChecksCall + "|-f|page=2");
		gh.Calls.Should().NotContain(call => call.StartsWith("pr|", StringComparison.Ordinal))
			.And.NotContain(call => call.Contains("/merge", StringComparison.Ordinal));
	}

	// A failed check run can move onto a page the merge already read, when a run before it leaves between two calls:
	// the first read then holds no failure. The check runs are read again until two reads agree, so the merge judges
	// the list as it is since.
	[Fact]
	public async Task MergeAsync_FailedCheckHiddenByAMovedPage_RefusesWithMergeChecksFailed()
	{
		// Arrange
		AtApprove();
		ScriptedGh gh = DraftAtTheHead(checkSuites: 1);
		gh.Answer(
			ChecksCall,
			CheckRunsPage(Enumerable.Range(1, 100).Select(id => CheckRunJson(id, $"Check {id}", "success"))),
			CheckRunsPage(Enumerable.Range(2, 100).Select(
				id => CheckRunJson(id, $"Check {id}", id == 101 ? "failure" : "success"))));
		gh.Answer(ChecksCall + "|-f|page=2", CheckRunsPage([CheckRunJson(102, "Check 102", "success")]));
		Pipeline pipeline = new(
			_jobs, s_config, _issues, new GhPullRequests(gh), new FixedTime(FixedTime.Noon), costs: _costs);

		// Act
		Outcome<MergeResult> merged = await pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("Merge.ChecksFailed", merged.Message);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
		gh.Calls.Should().NotContain(call => call.StartsWith("pr|", StringComparison.Ordinal))
			.And.NotContain(call => call.Contains("/merge", StringComparison.Ordinal));
	}

	// GitHub gives check runs from only a commit's 1000 newest check suites, so a commit that has that many may lack
	// a failed run of an older one, though every run GitHub gives is green: the merge asks the commit's own number.
	[Fact]
	public async Task MergeAsync_CommitWithAThousandCheckSuites_RefusesWithTooManyCheckSuites()
	{
		// Arrange
		AtApprove();
		ScriptedGh gh = DraftAtTheHead(checkSuites: 1000);
		gh.Answer(
			ChecksCall,
			CheckRunsPage(Enumerable.Range(1, 3).Select(id => CheckRunJson(id, $"Check {id}", "success"))));
		Pipeline pipeline = new(
			_jobs, s_config, _issues, new GhPullRequests(gh), new FixedTime(FixedTime.Noon), costs: _costs);

		// Act
		Outcome<MergeResult> merged = await pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("GitHub.TooManyCheckSuites", merged.Message);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
		gh.Calls.Should().Contain(CountCall);
		gh.Calls.Should().NotContain(call => call.StartsWith("pr|", StringComparison.Ordinal))
			.And.NotContain(call => call.Contains("/merge", StringComparison.Ordinal));
	}

	// A merge may run while another job's gate does, since it changes only GitHub and its own job's folder: the gate
	// runs the main checkout's scripts, compares its build files and reads origin/main from its .git.
	[Theory]
	[InlineData("every check green")]
	[InlineData("a check still running")]
	public async Task MergeAsync_AnotherJobAtItsGate_ChangesOnlyGitHubAndItsOwnFolder(string checks)
	{
		// Arrange
		AtApprove();
		Save(new Job(7, "Sort the Users", JobStage.Gate, 1, []));
		_jobs.For(7).WriteGate(new GateReport(7, "def456", true, FixedTime.Noon, [], []), "job 7's log", null);
		foreach ((string path, string content) in new[]
		{
			("src/App/Program.cs", "// tracked"),
			("Directory.Build.props", "<Project />"),
			(".git/HEAD", "ref: refs/heads/main"),
			(".git/FETCH_HEAD", "000 branch 'main' of github.com:octo/app"),
			(".git/refs/remotes/origin/main", "000"),
		})
		{
			string file = Path.Combine(_folder.Path, path);
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllTextAsync(file, content, TestContext.Current.CancellationToken);
		}

		ScriptedGh gh = DraftAtTheHead(checkSuites: 1);
		gh.Answer(ChecksCall, CheckRunsPage([
			CheckRunJson(1, "Checks", "success"),
			checks == "every check green"
				? CheckRunJson(2, "CodeQL", "success")
				: """
					{ "id": 2, "name": "CodeQL", "status": "in_progress", "conclusion": null,
					  "app": { "id": 15368 }, "check_suite": { "id": 500 } }
					""",
		]));
		Pipeline pipeline = new(
			_jobs, s_config, _issues, new GhPullRequests(gh), new FixedTime(FixedTime.Noon), costs: _costs);
		string[] before = OutsideTheMergedJob();

		// Act
		Outcome<MergeResult> merged = await pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		OutsideTheMergedJob().Should().Equal(before);
		before.Select(file => file.Split('|')[0]).Should().Contain([
			"src/App/Program.cs", "Directory.Build.props", ".git/HEAD", ".git/FETCH_HEAD",
			".git/refs/remotes/origin/main", "factory/jobs/7/job.json", "factory/jobs/7/gate.json",
			"factory/jobs/7/gate.log",
		]);
		string[] merges = [.. gh.Calls.Where(call => call.Contains("/merge", StringComparison.Ordinal))];
		if (checks == "every check green")
		{
			merged.ErrorCode.Should().BeNull(merged.Message);
			merges.Should().Equal(
				"api|-X|PUT|repos/{owner}/{repo}/pulls/7/merge|-f|merge_method=squash|-f|sha=abc123");
			gh.Calls.Should().NotContain(call => call.StartsWith("pr|merge", StringComparison.Ordinal));
			_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Merged });
		}
		else
		{
			merged.ErrorCode.Should().Be("Merge.ChecksPending", merged.Message);
			merges.Should().BeEmpty();
			gh.Calls.Should().NotContain(call => call.StartsWith("pr|", StringComparison.Ordinal));
			_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
		}
	}

	// Every file of the repository but the merged job's own, as its path from the root and its bytes, in the paths'
	// order.
	private string[] OutsideTheMergedJob()
	{
		string own = _jobs.For(42).Path + Path.DirectorySeparatorChar;
		return [.. Directory.EnumerateFiles(_folder.Path, "*", SearchOption.AllDirectories)
			.Where(file => !file.StartsWith(own, StringComparison.Ordinal))
			.Select(file => $"{Path.GetRelativePath(_folder.Path, file).Replace('\\', '/')}|"
				+ Convert.ToBase64String(File.ReadAllBytes(file)))
			.Order(StringComparer.Ordinal)];
	}

	private const string ChecksCall = "api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100";

	private const string CountCall = "api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-suites";

	// A gh for job 42's one open pull request, a draft at its branch's head, on a commit GitHub says has that many
	// check suites. The check runs are each test's own.
	private static ScriptedGh DraftAtTheHead(int checkSuites)
	{
		ScriptedGh gh = new();
		gh.Answer(
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100",
			$$"""
			[
			  { "number": 7, "draft": true,
			    "head": { "ref": "feature/42-add-search", "sha": "{{Head}}", "repo": { "full_name": "octo/app" } },
			    "base": { "ref": "main", "sha": "000", "repo": { "full_name": "octo/app" } } }
			]
			""");
		gh.Answer(
			"api|-X|GET|repos/{owner}/{repo}/git/ref/heads/feature/42-add-search",
			$$"""{ "ref": "refs/heads/feature/42-add-search", "object": { "sha": "{{Head}}" } }""");
		gh.Answer(CountCall, $$"""{ "total_count": {{checkSuites}}, "check_suites": [ { "id": 500 } ] }""");
		return gh;
	}

	private static string CheckRunsPage(IEnumerable<string> runs)
	{
		return $$"""{ "check_runs": [{{string.Join(",\n", runs)}}] }""";
	}

	private static string CheckRunJson(int id, string name, string conclusion)
	{
		return $$"""
			{ "id": {{id}}, "name": "{{name}}", "status": "completed", "conclusion": "{{conclusion}}",
			  "app": { "id": 15368 }, "check_suite": { "id": 500 } }
			""";
	}

	// Stops job 42 through a second Pipeline, as another job.cs run would, and resumes it when asked.
	private async Task StopAsync(bool resume)
	{
		Pipeline other = new(_jobs, s_config, _issues, Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
		(await other.StopAsync(42, "hold on", TestContext.Current.CancellationToken)).ErrorCode.Should().BeNull();
		if (resume)
		{
			(await other.ResumeAsync(42, "go on", TestContext.Current.CancellationToken)).ErrorCode.Should().BeNull();
		}
	}

	// Holds job 42's lock as another job.cs run would while it saves.
	private FileStream HoldLock()
	{
		return new FileStream(
			Path.Combine(_jobs.For(42).Path, "job.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
	}

	[Fact]
	public async Task MergeAsync_QuestionThatCantBeDeleted_FinishesTheMergeAndWarnsOnce()
	{
		// Arrange
		AtApprove();
		Green();
		string question = Path.Combine(_jobs.For(42).Path, "question.json");
		Directory.CreateDirectory(question);

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().BeNull();
		merged.Value!.Warning.Should().BeNull();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		await _issues.Received(1).CommentAsync(
			42, "Workshop: Approve → Merged, Round 1: PR #7.", Arg.Any<CancellationToken>());
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
		await _costs.Received(1).WriteAsync(42, Arg.Any<CancellationToken>());
		_pipeline.CommentWarning!.Split(Environment.NewLine).Should().ContainSingle()
			.Which.Should().StartWith("Job 42 is at Merged, but its question.json wasn't deleted: ")
			.And.Contain(question);
	}

	[Fact]
	public async Task MergeAsync_GitHubRefusesTheMerge_KeepsTheQuestion()
	{
		// Arrange
		AtApprove();
		Green();
		_jobs.For(42).WriteQuestion(
			new JobQuestion("Merge it now?", [new QuestionOption("Go ahead", "go ahead")], 0, null));
		string question = Path.Combine(_jobs.For(42).Path, "question.json");
		byte[] asked = await File.ReadAllBytesAsync(question, TestContext.Current.CancellationToken);
		_pulls.SquashMergeAsync(7, Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 405"));

		// Act
		Outcome<MergeResult> merged = await _pipeline.MergeAsync(42, Head, TestContext.Current.CancellationToken);

		// Assert
		merged.ErrorCode.Should().Be("GitHub.Failed");
		await _pulls.Received(1).SquashMergeAsync(7, Head, Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Approve);
		(await File.ReadAllBytesAsync(question, TestContext.Current.CancellationToken)).Should().Equal(asked);
	}

	private const string LockStaysOpen =
		"Unix file modes keep job.lock from being opened, unless the user opens any file.";

	// Leaves job 42's lock where its user has no permission to open it; false when this user opens it all the same.
	private bool DenyLock()
	{
		string path = Path.Combine(_jobs.For(42).Path, "job.lock");
		File.WriteAllBytes(path, []);
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path, UnixFileMode.None);
		}

		try
		{
			using FileStream opened = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return true;
		}
	}

	private void AtApprove()
	{
		Save(new Job(42, "Add User search", JobStage.Approve, 1, []));
		Gated(Head, passed: true);
	}

	// Job 42's gate.json as the merge gate left it, or as a run without --merge did: at that head, passed or not, and
	// held for a person's review or not.
	private void Gated(string head, bool passed, bool merge = true, bool held = false)
	{
		_jobs.For(42).WriteGate(
			new GateReport(42, head, passed, FixedTime.Noon, [], [], Held: held, Merge: merge), "log", null);
	}

	private void Green()
	{
		Open(new PullRequest(7, "feature/42-add-search", Head, false, InThisRepository: true));
		Checks(new CheckRun("Checks", "completed", "success"));
	}

	private void Open(params PullRequest[] pulls)
	{
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(pulls));
	}

	private const string Ci = "app 15368, workflow .github/workflows/ci.yml on pull_request";

	private const string CiByHand = "app 15368, workflow .github/workflows/ci.yml on workflow_dispatch";

	private const string Other = "app 15368, workflow .github/workflows/other.yml on pull_request";

	private void Checks(params CheckRun[] runs)
	{
		_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok(runs));
	}

	private void Save(Job job)
	{
		_jobs.For(job.Issue).WriteJob(job);
	}

	// A gh that answers each call by its exact arguments, page included. A call made again gets its next answer, and
	// its last one from then on, as a list that changes between two reads does. It would mark a draft ready and
	// squash-merge if asked, and answers any other call it doesn't expect with exit code 1. It records every call, its
	// arguments joined with "|".
	private sealed class ScriptedGh : ICommandRunner
	{
		private readonly Dictionary<string, string[]> _answers = new(StringComparer.Ordinal);

		public List<string> Calls { get; } = [];

		public void Answer(string line, params string[] outputs)
		{
			_answers[line] = outputs;
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			string line = string.Join('|', args);
			int asked = Calls.Count(call => call == line);
			Calls.Add(line);
			if (_answers.TryGetValue(line, out string[]? outputs))
			{
				return Task.FromResult(new CommandResult(0, outputs[Math.Min(asked, outputs.Length - 1)], string.Empty));
			}

			bool changes = args[0] == "pr" || line.Contains("/merge", StringComparison.Ordinal);
			return Task.FromResult(changes
				? new CommandResult(0, "{}", string.Empty)
				: new CommandResult(1, string.Empty, "unexpected call: " + line));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return RunAsync(args, cancellationToken);
		}
	}
}
