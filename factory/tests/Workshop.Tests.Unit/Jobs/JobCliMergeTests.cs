// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCliMergeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobCliMergeTests : IDisposable
{
	private const string Head = "abc123";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [],
		new ReviewRouting(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku"),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly JobFolders _jobs;
	private readonly JobCli _cli;

	public JobCliMergeTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_cli = new JobCli(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), _output, _error);
		_issues.RemoveLabelAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
		_pulls.GetBranchHeadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Outcome<string>.Ok(Head));
		_pulls.MarkReadyAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Outcome<bool>.Ok(true));
		_pulls.SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Fact]
	public async Task RunAsync_Merge_ClearsTheInProgressLabel()
	{
		// Arrange
		AtApprove();
		Green();

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _issues.Received(1).RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_MergeWhenTheLabelCantBeCleared_StillRecordsTheMergeAndSaysSo()
	{
		// Arrange
		AtApprove();
		Green();
		_issues.RemoveLabelAsync(42, "workshop:in-progress", Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Merged });
		_error.ToString().Should().Contain("workshop:in-progress").And.Contain("HTTP 502");
	}

	[Fact]
	public async Task RunAsync_MergeJobNotAtApprove_IsRefusedWithoutCallingGitHub()
	{
		// Arrange
		Save(new Job(42, "Add User search", JobStage.Review, 1, []));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Job.IllegalMove");
		_pulls.ReceivedCalls().Should().BeEmpty();
	}

	[Fact]
	public async Task RunAsync_MergeWithNoPullRequestOnTheJobsBranch_IsRefused()
	{
		// Arrange
		AtApprove();
		Open(
			new PullRequest(7, "feature/420-other-job", "def456", false),
			new PullRequest(8, "feature/1-mentions-42", "fed654", false));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Merge.NoPullRequest");
	}

	[Fact]
	public async Task RunAsync_MergeWhenGitHubCantListPullRequests_IsRefused()
	{
		// Arrange
		AtApprove();
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<PullRequest>>.Fail("GitHub.Failed", "HTTP 401"));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("GitHub.Failed: HTTP 401");
	}

	[Fact]
	public async Task RunAsync_MergeWithTwoPullRequestsForTheJob_IsRefused()
	{
		// Arrange
		AtApprove();
		Open(
			new PullRequest(7, "feature/42-add-search", Head, false),
			new PullRequest(8, "fix/42-add-search", "def456", false));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Merge.AmbiguousPullRequest");
	}

	[Theory]
	[MemberData(nameof(UnmergeableChecks))]
	public async Task RunAsync_MergeWhenChecksArentAllGreen_IsRefusedAndLeavesTheJobAtApprove(
		CheckRun[] runs, string errorCode)
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, true));
		_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok(runs));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain(errorCode);
		await _pulls.DidNotReceive().SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().MarkReadyAsync(Arg.Any<int>(), Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 0)]
	public async Task RunAsync_MergeWithGreenChecks_MarksADraftReadySquashMergesTheHeadAndMovesTheJobToMerged(
		bool draft, int readyCalls)
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "feature/42-add-search", Head, draft));
		Checks(new CheckRun("Checks", "completed", "success"), new CheckRun("Lint", "completed", "skipped"));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _pulls.Received(readyCalls).MarkReadyAsync(7, Arg.Any<CancellationToken>());
		await _pulls.Received(1).SquashMergeAsync(7, Head, Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Merged,
			History = new[] { new JobEvent(JobStage.Approve, JobStage.Merged, FixedTime.Noon, "Squash-merged PR #7") },
		});
		_output.ToString().Should().Be($"MERGED 42 PR 7 at {Head}{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_MergeThatGitHubRefuses_IsRefusedAndLeavesTheJobAtApprove()
	{
		// Arrange
		AtApprove();
		Open(new PullRequest(7, "fix/42-sign-out", Head, false));
		Checks(new CheckRun("Checks", "completed", "success"));
		_pulls.SquashMergeAsync(7, Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "Head branch was modified (HTTP 409)"));

		// Act
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("GitHub.Failed: Head branch was modified (HTTP 409)");
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
	}

	[Theory]
	[InlineData("def456", null, "Merge.HeadNotCurrent")]
	[InlineData(null, "GitHub.Failed", "GitHub.Failed")]
	public async Task RunAsync_MergeWhenThePullRequestIsntKnownToBeAtItsBranchsHead_IsRefusedWithoutJudgingChecks(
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
		int exitCode = await _cli.RunAsync(["merge", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain(errorCode);
		await _pulls.DidNotReceive().ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().SquashMergeAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		_jobs.For(42).ReadJob().Value.Should().BeEquivalentTo(new { Stage = JobStage.Approve });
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

	private void AtApprove()
	{
		Save(new Job(42, "Add User search", JobStage.Approve, 1, []));
	}

	private void Green()
	{
		Open(new PullRequest(7, "feature/42-add-search", Head, false));
		Checks(new CheckRun("Checks", "completed", "success"));
	}

	private void Open(params PullRequest[] pulls)
	{
		_pulls.ListOpenAsync(Arg.Any<CancellationToken>()).Returns(Outcome<IReadOnlyList<PullRequest>>.Ok(pulls));
	}

	private void Checks(params CheckRun[] runs)
	{
		_pulls.ListCheckRunsAsync(Head, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok(runs));
	}

	private void Save(Job job)
	{
		_jobs.For(job.Issue).WriteJob(job);
	}
}
