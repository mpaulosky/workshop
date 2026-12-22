// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelinePullRequestTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class PipelinePullRequestTests : IDisposable
{
	private const string Branch = "feature/42-add-search";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(
			new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private static readonly Outcome<int> s_serverError =
		Outcome<int>.Fail(
			"GitHub.ServerError", "GitHub answered HTTP 500 Internal Server Error: unexpected end of JSON input");

	private readonly TempDirectory _folder = new();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly IIssueTracker _issues = Substitute.For<IIssueTracker>();
	private readonly IWorktreeBranch _branches = Substitute.For<IWorktreeBranch>();
	private readonly List<TimeSpan> _waits = [];
	private readonly JobFolders _jobs;
	private readonly Pipeline _pipeline;

	public PipelinePullRequestTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_pipeline = new Pipeline(
			_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon), branches: _branches, delay: Wait);
		_jobs.For(42).WriteJob(new Job(42, "Add search", JobStage.Gate, 1, []));
		_branches.ReadAsync(_jobs.For(42).Worktree, Arg.Any<CancellationToken>()).Returns(Outcome<string>.Ok(Branch));
		OnBranch();
		_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(3));
		_pulls.SetMilestoneAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public async Task OpenPullRequestAsync_NoneOpen_CreatesADraftAndGivesItTheIssuesMilestone()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, "feat(a): B", "body", Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(7));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(7, Created: true));
		await _pulls.Received(1).SetMilestoneAsync(7, 3, Arg.Any<CancellationToken>());
		_waits.Should().BeEmpty();
	}

	[Fact]
	public async Task OpenPullRequestAsync_OneAlreadyOpen_CreatesNoOtherAndStillSetsTheMilestone()
	{
		// Arrange
		OnBranch(new BranchPull(5, Open: false, Merged: false, "old"), new BranchPull(6, Open: true, Merged: false, "abc"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(6, Created: false));
		await _pulls.DidNotReceiveWithAnyArgs()
			.CreateDraftAsync(default!, default!, default!, TestContext.Current.CancellationToken);
		await _pulls.Received(1).SetMilestoneAsync(6, 3, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task OpenPullRequestAsync_ServerErrorThenSuccess_RetriesAfterAWait()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(s_serverError, Outcome<int>.Ok(7));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(7, Created: true));
		_waits.Should().Equal(TimeSpan.FromSeconds(2));
		await _pulls.Received(2).ListForBranchAsync(Branch, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task OpenPullRequestAsync_ServerErrorThatOpenedOne_TakesItInsteadOfOpeningASecond()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(s_serverError);
		_pulls.ListForBranchAsync(Branch, Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<BranchPull>>.Ok([]),
			Outcome<IReadOnlyList<BranchPull>>.Ok([new BranchPull(8, Open: true, Merged: false, "abc")]));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(8, Created: true));
		await _pulls.Received(1).CreateDraftAsync(
			Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _pulls.Received(1).SetMilestoneAsync(8, 3, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task OpenPullRequestAsync_ServerErrorEveryTime_GivesUpAfterFourTriesNamingTheStatus()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(s_serverError);

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("GitHub.ServerError");
		opened.Message.Should().Be(
			"No pull request was opened after 4 tries: GitHub answered HTTP 500 Internal Server Error: "
			+ "unexpected end of JSON input");
		_waits.Should().Equal(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
		await _pulls.Received(4).CreateDraftAsync(
			Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task OpenPullRequestAsync_ClientErrorAfterAServerError_TakesOneTheServerErrorOpened()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(s_serverError, Outcome<int>.Fail("GitHub.Failed", "GitHub answered HTTP 422 Unprocessable Entity"));
		_pulls.ListForBranchAsync(Branch, Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<BranchPull>>.Ok([]),
			Outcome<IReadOnlyList<BranchPull>>.Ok([]),
			Outcome<IReadOnlyList<BranchPull>>.Ok([new BranchPull(8, Open: true, Merged: false, "abc")]));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(8, Created: true));
	}

	[Fact]
	public async Task OpenPullRequestAsync_ClientError_FailsWithoutRetrying()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Fail("GitHub.Failed", "GitHub answered HTTP 422 Unprocessable Entity"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("GitHub.Failed");
		opened.Message.Should().Be("GitHub answered HTTP 422 Unprocessable Entity");
		_waits.Should().BeEmpty();
		await _pulls.Received(1).ListForBranchAsync(Branch, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task OpenPullRequestAsync_CheckFails_OpensNothing()
	{
		// Arrange
		_pulls.ListForBranchAsync(Branch, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<BranchPull>>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("GitHub.Failed");
		await _pulls.DidNotReceiveWithAnyArgs()
			.CreateDraftAsync(default!, default!, default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task OpenPullRequestAsync_CheckBeforeARetryFails_StopsWithThatFailure()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(s_serverError);
		_pulls.ListForBranchAsync(Branch, Arg.Any<CancellationToken>()).Returns(
			Outcome<IReadOnlyList<BranchPull>>.Ok([]),
			Outcome<IReadOnlyList<BranchPull>>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("GitHub.Failed");
		await _pulls.Received(1).CreateDraftAsync(
			Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task OpenPullRequestAsync_IssueWithoutAMilestone_SetsNone()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>()).Returns(Outcome<int>.Ok(0));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(7, Created: true));
		await _pulls.DidNotReceiveWithAnyArgs().SetMilestoneAsync(default, default, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task OpenPullRequestAsync_MilestoneNotSet_RefusesNamingThePullRequest()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_pulls.SetMilestoneAsync(7, 3, Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("PullRequest.MilestoneNotSet");
		opened.Message.Should().Be("PR 7 is open, but it has no milestone yet: GitHub.Failed: HTTP 502");
	}

	[Fact]
	public async Task OpenPullRequestAsync_MilestoneUnread_RefusesNamingThePullRequest()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_issues.ReadMilestoneAsync(42, Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("PullRequest.MilestoneNotSet");
		opened.Message.Should().Be("PR 7 is open, but it has no milestone yet: GitHub.Failed: HTTP 502");
	}

	[Fact]
	public async Task OpenPullRequestAsync_NotAJobBranch_RefusesBeforeGitHub()
	{
		// Arrange
		_branches.ReadAsync(_jobs.For(42).Worktree, Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Ok("feature/43-other"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("PullRequest.NotJobBranch");
		await _pulls.DidNotReceiveWithAnyArgs().ListForBranchAsync(default!, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task OpenPullRequestAsync_WorktreeOnNoBranch_RefusesWithItsReason()
	{
		// Arrange
		_branches.ReadAsync(_jobs.For(42).Worktree, Arg.Any<CancellationToken>())
			.Returns(Outcome<string>.Fail("Job.NoBranch", "detached"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("Job.NoBranch");
		opened.Message.Should().Be("detached");
	}

	[Fact]
	public async Task OpenPullRequestAsync_NoBranchReader_RefusesWithNoBranch()
	{
		// Arrange
		Pipeline pipeline = new(_jobs, s_config, _issues, _pulls, new FixedTime(FixedTime.Noon));

		// Act
		Outcome<OpenedPull> opened = await pipeline.OpenPullRequestAsync(
			42, "feat(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		opened.ErrorCode.Should().Be("Job.NoBranch");
	}

	[Fact]
	public async Task OpenPullRequestAsync_NoJob_RefusesWithNotFound()
	{
		// Arrange

		// Act
		Outcome<OpenedPull> opened = await _pipeline.OpenPullRequestAsync(
			43, "feat(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		opened.ErrorCode.Should().Be("Job.NotFound");
	}

	[Theory]
	[InlineData(false, 7)]
	[InlineData(true, 6)]
	public async Task OpenPullRequestAsync_OpenedOrFound_SavesItsNumberOnTheJob(bool alreadyOpen, int expected)
	{
		// Arrange
		JobEvent[] history = [new JobEvent(JobStage.Build, JobStage.Gate, FixedTime.Noon, "built")];
		_jobs.For(42).WriteJob(new Job(42, "Add search", JobStage.Gate, 1, history));
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		if (alreadyOpen)
		{
			OnBranch(new BranchPull(6, Open: true, Merged: false, "abc"));
		}

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.PullRequest.Should().Be(expected);
		saved.Stage.Should().Be(JobStage.Gate);
		saved.Round.Should().Be(1);
		saved.History.Should().Equal(history);
	}

	[Fact]
	public async Task OpenPullRequestAsync_MilestoneNotSet_StillSavesTheNumber()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Ok(7));
		_pulls.SetMilestoneAsync(7, 3, Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("GitHub.Failed", "HTTP 502"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("PullRequest.MilestoneNotSet");
		_jobs.For(42).ReadJob().Value!.PullRequest.Should().Be(7);
	}

	[Fact]
	public async Task OpenPullRequestAsync_NoneOpened_SavesNoNumber()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<int>.Fail("GitHub.Failed", "GitHub answered HTTP 422 Unprocessable Entity"));

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().Be("GitHub.Failed");
		_jobs.For(42).ReadJob().Value!.PullRequest.Should().BeNull();
	}

	[Fact]
	public async Task OpenPullRequestAsync_JobMovedWhileOpening_KeepsTheMoveAndSavesTheNumber()
	{
		// Arrange
		Job moved = new Job(42, "Add search", JobStage.Gate, 1, [])
			.MoveTo(JobStage.Escalated, 3, FixedTime.Noon, "a person decides").Value!;
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				_jobs.For(42).WriteJob(moved);
				return Outcome<int>.Ok(7);
			});

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.ErrorCode.Should().BeNull();
		Job saved = _jobs.For(42).ReadJob().Value!;
		saved.Stage.Should().Be(JobStage.Escalated);
		saved.History.Should().Equal(moved.History);
		saved.PullRequest.Should().Be(7);
	}

	[Fact]
	public async Task OpenPullRequestAsync_JobUnreadableAfterOpening_StillAnswersThePullRequest()
	{
		// Arrange
		_pulls.CreateDraftAsync(Branch, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				File.WriteAllText(JobJsonPath(), "{ not json");
				return Outcome<int>.Ok(7);
			});

		// Act
		Outcome<OpenedPull> opened = await OpenAsync();

		// Assert
		opened.Value.Should().Be(new OpenedPull(7, Created: true));
		(await File.ReadAllTextAsync(JobJsonPath(), TestContext.Current.CancellationToken)).Should().Be("{ not json");
	}

	private string JobJsonPath()
	{
		return Path.Combine(_jobs.For(42).Path, "job.json");
	}

	private Task<Outcome<OpenedPull>> OpenAsync()
	{
		return _pipeline.OpenPullRequestAsync(42, "feat(a): B", "body", TestContext.Current.CancellationToken);
	}

	private void OnBranch(params BranchPull[] pulls)
	{
		_pulls.ListForBranchAsync(Branch, Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<BranchPull>>.Ok(pulls));
	}

	private Task Wait(TimeSpan wait, CancellationToken cancellationToken)
	{
		_waits.Add(wait);
		return Task.CompletedTask;
	}
}
