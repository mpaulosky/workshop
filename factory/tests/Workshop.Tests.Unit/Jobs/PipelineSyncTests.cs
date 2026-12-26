// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelineSyncTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Costs;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class PipelineSyncTests : IDisposable
{
	private static readonly WorkshopConfig s_config = new(
		2, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private static readonly DateTimeOffset s_started = FixedTime.Noon.AddHours(-2);

	private readonly TempDirectory _folder = new();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly IJobCosts _costs = Substitute.For<IJobCosts>();
	private readonly JobFolders _jobs;
	private readonly Pipeline _pipeline;

	public PipelineSyncTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_pipeline = new Pipeline(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), costs: _costs);
		_costs.WriteAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(call => Outcome<JobCost>.Ok(new JobCost(call.Arg<int>(), 0m, [], [])));
		_issues.RemoveLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		Open();
		Merged();
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Theory]
	[InlineData(JobStage.Escalated, "workshop:needs-human")]
	[InlineData(JobStage.Approve, "workshop:in-progress")]
	[InlineData(JobStage.Review, "workshop:in-progress")]
	public async Task SyncAsync_JobWhosePullRequestWasMerged_EndsItAndClearsItsLabel(JobStage stage, string label)
	{
		// Arrange
		At(stage);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().BeNull();
		Job job = _jobs.For(42).ReadJob().Value!;
		job.Stage.Should().Be(JobStage.Merged);
		job.IsActive.Should().BeFalse();
		job.History[^1].Should().Be(new JobEvent(stage, JobStage.Merged, FixedTime.Noon, "PR #7 was merged outside job.cs"));
		await _issues.Received(1).RemoveLabelAsync(42, label, Arg.Any<CancellationToken>());
		synced.Ended.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Job = new { Issue = 42 }, PullRequest = 7 });
	}

	// A sync that ended a job frees its slot, whether it finished or stopped part-way after ending it.
	[Theory]
	[InlineData("finished")]
	[InlineData("stopped part-way")]
	public async Task SyncAsync_JobWhosePullRequestWasMerged_ReportsTheFreeSlotsLeftAfterItEnds(string scenario)
	{
		// Arrange
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, s_started, null)];
		Save(new Job(42, "Add User search", JobStage.Approve, 1, history));
		if (scenario == "finished")
		{
			Save(new Job(7, "Fix sign-out", JobStage.Build, 1, history));
			Merged(new MergedPull(9, "feature/42-add-search", s_started.AddHours(1), InThisRepository: true));
		}
		else
		{
			Save(new Job(7, "Fix sign-out", JobStage.Approve, 1, history));
			Merged(
				new MergedPull(8, "fix/7-sign-out", s_started.AddHours(1), InThisRepository: true),
				new MergedPull(9, "feature/42-add-search", s_started.AddHours(1), InThisRepository: true));
			_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		if (scenario == "finished")
		{
			synced.ErrorCode.Should().BeNull();
			_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		}
		else
		{
			synced.ErrorCode.Should().Be("GitHub.Failed");
			_jobs.For(7).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
			_jobs.For(42).ReadJob().Value!.IsActive.Should().BeTrue();
		}

		synced.FreeSlots.Should().Be(1);
	}

	// The slots are counted after the sync ended jobs, so a job.json that turns unreadable meanwhile must not turn the
	// sync into a crash, finished or stopped part-way: no slot is reported, and job.cs sync prints no NEXT: line.
	[Theory]
	[InlineData("finished")]
	[InlineData("stopped part-way")]
	public async Task SyncAsync_WhenAnotherJobTurnsUnreadable_StillReturnsTheJobsItEndedWithNoFreeSlot(string scenario)
	{
		// Arrange
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, s_started, null)];
		Save(new Job(7, "Fix sign-out", JobStage.Approve, 1, history));
		Save(new Job(42, "Add User search", JobStage.Approve, 1, history));
		Merged(
			new MergedPull(8, "fix/7-sign-out", s_started.AddHours(1), InThisRepository: true),
			new MergedPull(9, "feature/42-add-search", s_started.AddHours(1), InThisRepository: true));
		if (scenario != "finished")
		{
			_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
				.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		}

		_costs.WriteAsync(7, Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				string other = _jobs.For(99).Path;
				Directory.CreateDirectory(other);
				File.WriteAllText(Path.Combine(other, "job.json"), "{ not json");
				return Outcome<JobCost>.Ok(new JobCost(7, 0m, [], []));
			});

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().Be(scenario == "finished" ? null : "GitHub.Failed");
		synced.Ended.Select(job => job.Job.Issue).Should().Equal(scenario == "finished" ? [7, 42] : [7]);
		synced.FreeSlots.Should().Be(0);
	}

	[Fact]
	public async Task SyncAsync_JobWhosePullRequestWasMerged_WritesItsCostAfterItEnds()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		_costs.WriteAsync(42, Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
				return Outcome<JobCost>.Ok(new JobCost(42, 1.5m, [], []));
			});

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.Ended.Should().ContainSingle().Which.Warning.Should().BeNull();
		await _costs.Received(1).WriteAsync(42, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task SyncAsync_WhenTheCostCantBeWritten_StillEndsTheJobAndSaysSo()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		_costs.WriteAsync(42, Arg.Any<CancellationToken>())
			.Returns(Outcome<JobCost>.Fail("Cost.Unreadable", "transcript locked"));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().BeNull();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		synced.Ended.Should().ContainSingle().Which.Warning.Should()
			.Be("Merged, but its cost.json wasn't written: Cost.Unreadable: transcript locked");
	}

	[Fact]
	public async Task SyncAsync_MergeThatIsNotTheJobs_WritesNoCost()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/420-other-job", s_started.AddHours(1), InThisRepository: true));

		// Act
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		await _costs.DidNotReceive().WriteAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("fix/420-other-job", 1)]
	[InlineData("docs/42-notes", 1)]
	[InlineData("fix/42-sign-out", -1)]
	public async Task SyncAsync_MergeThatIsNotTheJobs_LeavesTheJobWaiting(string branch, int hoursAfterStart)
	{
		// Arrange
		At(JobStage.Escalated);
		Merged(new MergedPull(7, branch, s_started.AddHours(hoursAfterStart), InThisRepository: true));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.Ended.Should().BeEmpty();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
		_issues.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task SyncAsync_JobWithAPullRequestStillOpen_LeavesTheJobWaiting()
	{
		// Arrange
		At(JobStage.Escalated);
		Merged(new MergedPull(7, "fix/42-first-half", s_started.AddHours(1), InThisRepository: true));
		Open(new PullRequest(8, "fix/42-second-half", "abc123", false, InThisRepository: true));

		// Act
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
	}

	// A fork's branch can carry the job's name, so its open pull request doesn't keep the job waiting.
	[Fact]
	public async Task SyncAsync_WithAForksPullRequestStillOpen_EndsTheJob()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		Open(new PullRequest(8, "fix/42-x", "abc123", false, InThisRepository: false));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		synced.Ended.Should().ContainSingle()
			.Which.Should().BeEquivalentTo(new { Job = new { Issue = 42 }, PullRequest = 7 });
	}

	// Nor does a fork's merged pull request end the job: a person merging it didn't merge the job's work.
	[Fact]
	public async Task SyncAsync_WithOnlyAForksPullRequestMerged_LeavesTheJobWaiting()
	{
		// Arrange
		At(JobStage.Escalated);
		Merged(new MergedPull(8, "fix/42-x", s_started.AddHours(1), InThisRepository: false));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.Ended.Should().BeEmpty();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
		_issues.ReceivedCalls().Should().BeEmpty();
		await _costs.DidNotReceive().WriteAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task SyncAsync_WithAForksMergeListedFirst_EndsTheJobWithItsOwnPullRequest()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(
			new MergedPull(8, "fix/42-x", s_started.AddHours(1), InThisRepository: false),
			new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.Ended.Should().ContainSingle().Which.PullRequest.Should().Be(7);
		_jobs.For(42).ReadJob().Value!.History[^1].Note.Should().Be("PR #7 was merged outside job.cs");
	}

	[Fact]
	public async Task SyncAsync_WithNoActiveJob_DoesNotCallGitHub()
	{
		// Arrange
		At(JobStage.Merged);

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.Should().BeEquivalentTo(new { Ended = Array.Empty<EndedJob>(), ErrorCode = (string?)null });
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	// The early return, with no job waiting on a merge, still reports the slots, as every other return does.
	[Fact]
	public async Task SyncAsync_WithNoActiveJob_ReportsEverySlotFree()
	{
		// Arrange
		At(JobStage.Merged);

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.FreeSlots.Should().Be(2);
	}

	[Fact]
	public async Task SyncAsync_WhenTheLabelCantBeCleared_LeavesTheJobSoItCanBeRunAgain()
	{
		// Arrange
		At(JobStage.Escalated);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		_issues.RemoveLabelAsync(42, "workshop:needs-human", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().Be("GitHub.Failed");
		synced.Message.Should().Be("HTTP 502");
		synced.Ended.Should().BeEmpty();
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
	}

	[Fact]
	public async Task SyncAsync_WhenGitHubCantListTheMerges_Fails()
	{
		// Arrange
		At(JobStage.Escalated);
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<MergedPull>>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().Be("GitHub.Failed");
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
	}

	[Theory]
	[InlineData(JobStage.Escalated, "Workshop: Escalated → Merged, Round 1: PR #7.")]
	[InlineData(JobStage.Approve, "Workshop: Approve → Merged, Round 1: PR #7.")]
	[InlineData(JobStage.Review, "Workshop: Review → Merged, Round 1: PR #7.")]
	public async Task SyncAsync_JobWhosePullRequestWasMerged_CommentsItsEndOnTheIssue(JobStage stage, string body)
	{
		// Arrange
		At(stage);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));

		// Act
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		await _issues.Received(1).CommentAsync(42, body, Arg.Any<CancellationToken>());
		await _issues.ReceivedWithAnyArgs(1).CommentAsync(default, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task SyncAsync_WhenTheCommentIsPosted_TheJobIsAlreadyMerged()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		string? saved = null;
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				Outcome<Job> read = _jobs.For(42).ReadJob();
				saved = read.Value?.Stage.ToString() ?? read.ErrorCode;
				return Outcome<bool>.Ok(true);
			});

		// Act
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		saved.Should().Be("Merged");
	}

	[Fact]
	public async Task SyncAsync_ThatStopsPartWay_CommentsOnlyTheJobsItEnded()
	{
		// Arrange
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, s_started, null)];
		Save(new Job(7, "Fix sign-out", JobStage.Escalated, 1, history));
		Save(new Job(42, "Add User search", JobStage.Approve, 1, history));
		Merged(
			new MergedPull(8, "fix/7-sign-out", s_started.AddHours(1), InThisRepository: true),
			new MergedPull(9, "feature/42-add-search", s_started.AddHours(1), InThisRepository: true));
		_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().Be("GitHub.Failed");
		await _issues.Received(1).CommentAsync(
			7, "Workshop: Escalated → Merged, Round 1: PR #8.", Arg.Any<CancellationToken>());
		await _issues.DidNotReceive().CommentAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task SyncAsync_WhenCommentsFail_EndsEveryJobAndKeepsEveryWarning()
	{
		// Arrange
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, s_started, null)];
		Save(new Job(7, "Fix sign-out", JobStage.Approve, 1, history));
		Save(new Job(42, "Sign out", JobStage.Approve, 1, history));
		Merged(
			new MergedPull(8, "fix/7-sign-out", s_started.AddHours(1), InThisRepository: true),
			new MergedPull(9, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		_issues.CommentAsync(7, Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		_issues.CommentAsync(42, Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 503"));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().BeNull();
		synced.Ended.Should().HaveCount(2).And.OnlyContain(ended => ended.Warning == null);
		_jobs.For(7).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
		await _issues.ReceivedWithAnyArgs(2).CommentAsync(default, default!, TestContext.Current.CancellationToken);
		_pipeline.CommentWarning.Should().Be(
			"Job 7 is at Merged, but its issue wasn't commented: GitHub.Failed: HTTP 502"
			+ Environment.NewLine
			+ "Job 42 is at Merged, but its issue wasn't commented: GitHub.Failed: HTTP 503");
	}

	[Fact]
	public async Task CommentWarning_AfterAFailedSyncCommentThenASyncWithNothingToEnd_IsCleared()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true));
		_issues.CommentAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);
		string? afterTheSync = _pipeline.CommentWarning;

		// Act
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		afterTheSync.Should().Be("Job 42 is at Merged, but its issue wasn't commented: GitHub.Failed: HTTP 502");
		_pipeline.CommentWarning.Should().BeNull();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task SyncAsync_QuestionThatCantBeDeleted_EndsEveryJobAndWarnsOncePerJob(bool both)
	{
		// Arrange
		int[] damaged = both ? [42, 43] : [42];
		JobEvent[] history = [new JobEvent(JobStage.Intake, JobStage.Spec, s_started, null)];
		foreach (int issue in new[] { 42, 43 })
		{
			Save(new Job(issue, "Sign out", JobStage.Escalated, 1, history));
			if (damaged.Contains(issue))
			{
				Directory.CreateDirectory(QuestionPath(issue));
			}
			else
			{
				_jobs.For(issue).WriteQuestion(
					new JobQuestion("Merge it now?", [new QuestionOption("Go ahead", "go ahead")], 0, null));
			}
		}

		Merged(
			new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1), InThisRepository: true),
			new MergedPull(8, "fix/43-sign-out", s_started.AddHours(1), InThisRepository: true));

		// Act
		SyncResult synced = await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		synced.ErrorCode.Should().BeNull();
		synced.Ended.Select(ended => (ended.Job.Issue, ended.PullRequest, ended.Warning))
			.Should().Equal((42, 7, null), (43, 8, null));
		foreach ((int issue, int pull) in new[] { (42, 7), (43, 8) })
		{
			_jobs.For(issue).ReadJob().Value!.Stage.Should().Be(JobStage.Merged);
			await _issues.Received(1).CommentAsync(
				issue, $"Workshop: Escalated → Merged, Round 1: PR #{pull}.", Arg.Any<CancellationToken>());
			await _costs.Received(1).WriteAsync(issue, Arg.Any<CancellationToken>());
			File.Exists(QuestionPath(issue)).Should().BeFalse();
		}

		string[] warnings = _pipeline.CommentWarning!.Split(Environment.NewLine);
		warnings.Should().HaveSameCount(damaged);
		foreach ((string warning, int issue) in warnings.Zip(damaged))
		{
			warning.Should().StartWith($"Job {issue} is at Merged, but its question.json wasn't deleted: ")
				.And.Contain(QuestionPath(issue));
		}
	}

	private string QuestionPath(int issue)
	{
		return Path.Combine(_jobs.For(issue).Path, "question.json");
	}

	private void At(JobStage stage)
	{
		Save(new Job(42, "Sign out", stage, 1, [new JobEvent(JobStage.Intake, JobStage.Spec, s_started, null)]));
	}

	private void Open(params PullRequest[] pulls)
	{
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(pulls));
	}

	private void Merged(params MergedPull[] pulls)
	{
		_pulls.ListMergedAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<MergedPull>>.Ok(pulls));
	}

	private void Save(Job job)
	{
		_jobs.For(job.Issue).WriteJob(job);
	}
}
