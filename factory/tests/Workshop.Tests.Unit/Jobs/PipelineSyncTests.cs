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
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1)));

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

	[Fact]
	public async Task SyncAsync_JobWhosePullRequestWasMerged_WritesItsCostAfterItEnds()
	{
		// Arrange
		At(JobStage.Approve);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1)));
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
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1)));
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
		Merged(new MergedPull(7, "fix/420-other-job", s_started.AddHours(1)));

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
		Merged(new MergedPull(7, branch, s_started.AddHours(hoursAfterStart)));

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
		Merged(new MergedPull(7, "fix/42-first-half", s_started.AddHours(1)));
		Open(new PullRequest(8, "fix/42-second-half", "abc123", false));

		// Act
		await _pipeline.SyncAsync(TestContext.Current.CancellationToken);

		// Assert
		_jobs.For(42).ReadJob().Value!.Stage.Should().Be(JobStage.Escalated);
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

	[Fact]
	public async Task SyncAsync_WhenTheLabelCantBeCleared_LeavesTheJobSoItCanBeRunAgain()
	{
		// Arrange
		At(JobStage.Escalated);
		Merged(new MergedPull(7, "fix/42-sign-out", s_started.AddHours(1)));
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
