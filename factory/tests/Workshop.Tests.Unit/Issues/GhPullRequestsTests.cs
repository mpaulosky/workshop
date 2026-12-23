// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhPullRequestsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Issues;

namespace Workshop.Tests.Unit.Issues;

public sealed class GhPullRequestsTests
{
	private static readonly string[] ListArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/pulls", "-f", "state=open", "-f", "per_page=100",
	];

	private static readonly string[] ListMergedArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/pulls", "-f", "state=closed", "-f", "base=main", "-f", "sort=updated",
		"-f", "direction=desc", "-f", "per_page=100",
	];

	private static readonly string[] ChecksArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/commits/abc123/check-runs", "-f", "per_page=100",
	];

	private static readonly string[] WorkflowRunsArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/actions/runs", "-f", "head_sha=abc123", "-f", "per_page=100",
	];

	private static readonly string[] BranchHeadArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/git/ref/heads/fix/42-a%23b",
	];

	private static readonly string[] BranchPullsArgs =
	[
		"api", "repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b",
	];

	private static readonly string[] ReadyArgs = ["pr", "ready", "42"];

	private static readonly string[] ReadyFallbackArgs =
	[
		"api", "-X", "POST", "repos/{owner}/{repo}/pulls/42/ccr/ready_for_review",
	];

	private static readonly string[] MergeArgs =
	[
		"api", "-X", "PUT", "repos/{owner}/{repo}/pulls/42/merge", "-f", "merge_method=squash", "-f", "sha=abc123",
	];

	private static readonly string[] CreateArgs =
	[
		"api", "-i", "-X", "POST", "repos/{owner}/{repo}/pulls", "-f", "title=fix(a): B", "-f", "head=fix/42-a",
		"-f", "base=main", "-F", "draft=true", "-f", "body=body",
	];

	private static readonly string[] MilestoneArgs =
	[
		"api", "-X", "PATCH", "repos/{owner}/{repo}/issues/7", "-F", "milestone=3",
	];

	private readonly ICommandRunner _gh = Substitute.For<ICommandRunner>();
	private readonly GhPullRequests _sut;

	public GhPullRequestsTests()
	{
		_sut = new GhPullRequests(_gh);
	}

	[Fact]
	public async Task ListMergedAsync_Response_LeavesOutPullRequestsClosedWithoutMerging()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[
			  { "number": 42, "draft": false, "merged_at": "2026-12-07T12:00:00Z", "head": { "ref": "fix/7-a", "sha": "abc" } },
			  { "number": 43, "draft": false, "merged_at": null, "head": { "ref": "fix/8-b", "sha": "def" } }
			]
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<MergedPull>> outcome = await _sut.ListMergedAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(new MergedPull(42, "fix/7-a",
			new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero)));
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ListMergedArgs)),
			Arg.Any<CancellationToken>());
	}

	// A merged pull request says whose branch it was too, since a person can merge a fork's on a job-named branch.
	[Fact]
	public async Task ListMergedAsync_HeadRepository_MarksOnlyThisRepositorysPullRequests()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[
			  { "number": 42, "draft": false, "merged_at": "2026-12-07T12:00:00Z",
			    "head": { "ref": "fix/7-a", "sha": "abc", "repo": { "name": "app", "full_name": "octo/app" } },
			    "base": { "ref": "main", "sha": "000", "repo": { "name": "app", "full_name": "octo/app" } } },
			  { "number": 43, "draft": false, "merged_at": "2026-12-07T12:00:00Z",
			    "head": { "ref": "fix/7-a", "sha": "def", "repo": { "name": "app", "full_name": "fork/app" } },
			    "base": { "ref": "main", "sha": "000", "repo": { "name": "app", "full_name": "octo/app" } } },
			  { "number": 44, "draft": false, "merged_at": "2026-12-07T12:00:00Z",
			    "head": { "ref": "fix/7-a", "sha": "ghi", "repo": null },
			    "base": { "ref": "main", "sha": "000", "repo": { "name": "app", "full_name": "octo/app" } } },
			  { "number": 45, "draft": false, "merged_at": "2026-12-07T12:00:00Z",
			    "head": { "ref": "fix/7-a", "sha": "jkl" },
			    "base": { "ref": "main", "sha": "000" } }
			]
			""", string.Empty));
		DateTimeOffset mergedAt = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

		// Act
		Outcome<IReadOnlyList<MergedPull>> outcome = await _sut.ListMergedAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new MergedPull(42, "fix/7-a", mergedAt, InThisRepository: true),
			new MergedPull(43, "fix/7-a", mergedAt, InThisRepository: false),
			new MergedPull(44, "fix/7-a", mergedAt, InThisRepository: false),
			new MergedPull(45, "fix/7-a", mergedAt, InThisRepository: false));
	}

	[Fact]
	public async Task ListOpenAsync_Response_ReturnsEachPullRequestsBranchHeadAndDraft()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[
			  { "number": 42, "draft": true, "head": { "ref": "feature/7-add-search", "sha": "abc123" } },
			  { "number": 43, "draft": false, "head": { "ref": "fix/8-sign-out", "sha": "def456" } }
			]
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<PullRequest>> outcome = await _sut.ListOpenAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new PullRequest(42, "feature/7-add-search", "abc123", true),
			new PullRequest(43, "fix/8-sign-out", "def456", false));
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ListArgs)),
			Arg.Any<CancellationToken>());
	}

	// A fork's pull request can carry any branch name, so each one says whether its head is the repository it's into.
	[Fact]
	public async Task ListOpenAsync_HeadRepository_MarksOnlyThisRepositorysPullRequests()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[
			  { "number": 42, "draft": false,
			    "head": { "ref": "fix/7-a", "sha": "abc", "repo": { "name": "app", "full_name": "octo/app" } },
			    "base": { "ref": "main", "sha": "000", "repo": { "name": "app", "full_name": "octo/app" } } },
			  { "number": 43, "draft": false,
			    "head": { "ref": "fix/7-a", "sha": "def", "repo": { "name": "app", "full_name": "fork/app" } },
			    "base": { "ref": "main", "sha": "000", "repo": { "name": "app", "full_name": "octo/app" } } },
			  { "number": 44, "draft": false,
			    "head": { "ref": "fix/7-a", "sha": "ghi", "repo": null },
			    "base": { "ref": "main", "sha": "000", "repo": { "name": "app", "full_name": "octo/app" } } },
			  { "number": 45, "draft": false,
			    "head": { "ref": "fix/7-a", "sha": "jkl" },
			    "base": { "ref": "main", "sha": "000" } }
			]
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<PullRequest>> outcome = await _sut.ListOpenAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new PullRequest(42, "fix/7-a", "abc", false, true),
			new PullRequest(43, "fix/7-a", "def", false, false),
			new PullRequest(44, "fix/7-a", "ghi", false, false),
			new PullRequest(45, "fix/7-a", "jkl", false, false));
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ListArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ListCheckRunsAsync_Response_ReturnsEachRunsStatusAndConclusion()
	{
		// Arrange
		Answer(new CommandResult(0, """
			{
			  "total_count": 2,
			  "check_runs": [
			    { "id": 11, "name": "Checks", "status": "completed", "conclusion": "success",
			      "app": { "id": 15368 }, "check_suite": { "id": 501 } },
			    { "id": 12, "name": "CodeQL", "status": "in_progress", "conclusion": null,
			      "app": { "id": 57789 }, "check_suite": { "id": 502 } }
			  ]
			}
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _sut.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new CheckRun("Checks", "completed", "success", 11, "app 15368, suite 501", 501),
			new CheckRun("CodeQL", "in_progress", null, 12, "app 57789, suite 502", 502));
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ChecksArgs)),
			Arg.Any<CancellationToken>());
		await _gh.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(WorkflowRunsArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ListCheckRunsAsync_ANameRunTwiceByOneApp_NamesEachRunsWorkflow()
	{
		// Arrange
		Answer(ChecksArgs, new CommandResult(0, """
			{
			  "check_runs": [
			    { "id": 21, "name": "Checks", "status": "completed", "conclusion": "success",
			      "app": { "id": 15368 }, "check_suite": { "id": 601 } },
			    { "id": 22, "name": "Checks", "status": "completed", "conclusion": "success",
			      "app": { "id": 15368 }, "check_suite": { "id": 602 } },
			    { "id": 23, "name": "Checks", "status": "completed", "conclusion": "failure",
			      "app": { "id": 15368 }, "check_suite": { "id": 603 } }
			  ]
			}
			""", string.Empty));
		Answer(WorkflowRunsArgs, new CommandResult(0, """
			{
			  "workflow_runs": [
			    { "path": ".github/workflows/ci.yml", "check_suite_id": 601, "event": "pull_request" },
			    { "path": ".github/workflows/other.yml", "check_suite_id": 602, "event": "workflow_dispatch" }
			  ]
			}
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _sut.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new CheckRun(
				"Checks", "completed", "success", 21, "app 15368, workflow .github/workflows/ci.yml on pull_request", 601),
			new CheckRun(
				"Checks", "completed", "success", 22, "app 15368, workflow .github/workflows/other.yml on workflow_dispatch",
				602),
			new CheckRun("Checks", "completed", "failure", 23, "app 15368, suite 603", 603));
	}

	[Fact]
	public async Task ListCheckRunsAsync_WorkflowRunsThatFail_ReturnsGitHubFailed()
	{
		// Arrange
		Answer(ChecksArgs, new CommandResult(0, """
			{
			  "check_runs": [
			    { "id": 21, "name": "Checks", "status": "completed", "conclusion": "failure",
			      "app": { "id": 15368 }, "check_suite": { "id": 601 } },
			    { "id": 22, "name": "Checks", "status": "completed", "conclusion": "success",
			      "app": { "id": 15368 }, "check_suite": { "id": 602 } }
			  ]
			}
			""", string.Empty));
		Answer(WorkflowRunsArgs, new CommandResult(1, string.Empty, "HTTP 502"));

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _sut.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.Failed");
	}

	[Fact]
	public async Task ListOpenAsync_ResponseNotJson_ReturnsGitHubBadResponse()
	{
		// Arrange
		Answer(new CommandResult(0, "<html>", string.Empty));

		// Act
		Outcome<IReadOnlyList<PullRequest>> outcome = await _sut.ListOpenAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.BadResponse");
	}

	[Fact]
	public async Task GetBranchHeadAsync_Response_ReturnsTheCommitTheBranchPointsAt()
	{
		// Arrange
		Answer(new CommandResult(0, """{ "ref": "refs/heads/fix/42-a#b", "object": { "sha": "abc123" } }""", string.Empty));

		// Act
		Outcome<string> outcome = await _sut.GetBranchHeadAsync("fix/42-a#b", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be("abc123");
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(BranchHeadArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ListCheckRunsAsync_GhFails_ReturnsGitHubFailed()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "gh: Not Found (HTTP 404)\n"));

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _sut.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "GitHub.Failed", Message = "gh: Not Found (HTTP 404)" });
	}

	[Fact]
	public async Task MarkReadyAsync_PullRequest_RunsGhPrReady()
	{
		// Arrange
		Answer(new CommandResult(0, string.Empty, string.Empty));

		// Act
		Outcome<bool> outcome = await _sut.MarkReadyAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ReadyArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task MarkReadyAsync_GhPrReadyFails_FallsBackToTheCloudSessionsRestRoute()
	{
		// Arrange
		Answer(ReadyArgs, new CommandResult(1, string.Empty, "HTTP 403: GitHub GraphQL is not available\n"));
		Answer(ReadyFallbackArgs, new CommandResult(0, "{ \"draft\": false }", string.Empty));

		// Act
		Outcome<bool> outcome = await _sut.MarkReadyAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
	}

	[Fact]
	public async Task MarkReadyAsync_BothRoutesFail_ReturnsGhPrReadysError()
	{
		// Arrange
		Answer(ReadyArgs, new CommandResult(1, string.Empty, "gh: Not Found\n"));
		Answer(ReadyFallbackArgs, new CommandResult(1, string.Empty, "gh: Not Found (HTTP 404)\n"));

		// Act
		Outcome<bool> outcome = await _sut.MarkReadyAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "GitHub.Failed", Message = "gh: Not Found" });
	}

	[Fact]
	public async Task SquashMergeAsync_PullRequest_SquashMergesPinnedToTheHead()
	{
		// Arrange
		Answer(new CommandResult(0, """{ "merged": true }""", string.Empty));

		// Act
		Outcome<bool> outcome = await _sut.SquashMergeAsync(42, "abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(MergeArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task SquashMergeAsync_GhFails_ReturnsGitHubFailed()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "gh: Head branch was modified (HTTP 409)\n"));

		// Act
		Outcome<bool> outcome = await _sut.SquashMergeAsync(42, "abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.Failed");
	}

	[Fact]
	public async Task ListForBranchAsync_Response_ReturnsEachPullRequestsStateAndHead()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[
			  { "number": 42, "state": "closed", "merged_at": "2026-12-07T12:00:00Z", "head": { "ref": "fix/42-a#b", "sha": "abc" } },
			  { "number": 43, "state": "closed", "merged_at": null, "head": { "ref": "fix/42-a#b", "sha": "def" } },
			  { "number": 44, "state": "open", "merged_at": null, "head": { "ref": "fix/42-a#b", "sha": "123" } }
			]
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<BranchPull>> outcome =
			await _sut.ListForBranchAsync("fix/42-a#b", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new BranchPull(42, Open: false, Merged: true, "abc"),
			new BranchPull(43, Open: false, Merged: false, "def"),
			new BranchPull(44, Open: true, Merged: false, "123"));
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(BranchPullsArgs)),
			Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(1, "", "GitHub.Failed", "HTTP 502")]
	[InlineData(0, "not json", "GitHub.BadResponse", null)]
	[InlineData(0, "null", "GitHub.BadResponse", "GitHub answered with null.")]
	public async Task ListForBranchAsync_Failure_ReturnsTheSharedErrorCode(
		int exitCode, string output, string errorCode, string? message)
	{
		// Arrange
		Answer(new CommandResult(exitCode, output, "HTTP 502\n"));

		// Act
		Outcome<IReadOnlyList<BranchPull>> outcome =
			await _sut.ListForBranchAsync("fix/42-a#b", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(errorCode);
		if (message is not null)
		{
			outcome.Message.Should().Be(message);
		}
	}

	[Fact]
	public async Task CreateDraftAsync_Created_ReturnsItsNumber()
	{
		// Arrange
		Answer(CreateArgs, new CommandResult(
			0, "HTTP/2.0 201 Created\r\nContent-Type: application/json\r\n\r\n{ \"number\": 7 }", string.Empty));

		// Act
		Outcome<int> outcome = await _sut.CreateDraftAsync(
			"fix/42-a", "fix(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(7);
	}

	[Fact]
	public async Task CreateDraftAsync_ServerErrorWithEmptyBody_IsAServerErrorNamingTheStatus()
	{
		// Arrange
		Answer(new CommandResult(
			1, "HTTP/2.0 500 Internal Server Error\r\nContent-Length: 0\r\n\r\n", "unexpected end of JSON input\n"));

		// Act
		Outcome<int> outcome = await _sut.CreateDraftAsync(
			"fix/42-a", "fix(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.ServerError");
		outcome.Message.Should().Be("GitHub answered HTTP 500 Internal Server Error: unexpected end of JSON input");
	}

	[Fact]
	public async Task CreateDraftAsync_ClientError_FailsNamingTheStatus()
	{
		// Arrange
		Answer(new CommandResult(
			1, "HTTP/1.1 422 Unprocessable Entity\nContent-Type: application/json\n\n{ \"message\": \"Validation Failed\" }",
			"gh: Validation Failed (HTTP 422)"));

		// Act
		Outcome<int> outcome = await _sut.CreateDraftAsync(
			"fix/42-a", "fix(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.Failed");
		outcome.Message.Should().Be("GitHub answered HTTP 422 Unprocessable Entity: gh: Validation Failed (HTTP 422)");
	}

	[Fact]
	public async Task CreateDraftAsync_NoAnswer_FailsWithGhsError()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "dial tcp: lookup api.github.com: no such host"));

		// Act
		Outcome<int> outcome = await _sut.CreateDraftAsync(
			"fix/42-a", "fix(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.Failed");
		outcome.Message.Should().Be("dial tcp: lookup api.github.com: no such host");
	}

	[Fact]
	public async Task CreateDraftAsync_CreatedWithoutANumber_IsABadResponse()
	{
		// Arrange
		Answer(new CommandResult(0, "HTTP/2.0 201 Created\n\nnot json", string.Empty));

		// Act
		Outcome<int> outcome = await _sut.CreateDraftAsync(
			"fix/42-a", "fix(a): B", "body", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.BadResponse");
	}

	[Fact]
	public async Task SetMilestoneAsync_Milestone_PatchesThePullRequestsIssue()
	{
		// Arrange
		Answer(new CommandResult(0, "{}", string.Empty));

		// Act
		Outcome<bool> outcome = await _sut.SetMilestoneAsync(7, 3, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeTrue();
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(MilestoneArgs)),
			Arg.Any<CancellationToken>());
	}

	// A rejected job's pull request is closed, never merged, and its branch stays for the person.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public async Task CloseAsync_PullRequest_PatchesItClosed(int exitCode)
	{
		// Arrange
		Answer(new CommandResult(exitCode, "{}", exitCode == 0 ? string.Empty : "HTTP 502\n"));
		string[] expected = ["api", "-X", "PATCH", "repos/{owner}/{repo}/pulls/7", "-f", "state=closed"];

		// Act
		Outcome<bool> outcome = await _sut.CloseAsync(7, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(exitCode == 0 ? null : "GitHub.Failed");
		outcome.Value.Should().Be(exitCode == 0);
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(expected)),
			Arg.Any<CancellationToken>());
		await _gh.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	private void Answer(string[] args, CommandResult result)
	{
		_gh.RunAsync(Arg.Is<IReadOnlyList<string>>(actual => actual.SequenceEqual(args)), Arg.Any<CancellationToken>())
			.Returns(result);
	}

	private void Answer(CommandResult result)
	{
		_gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(result);
	}
}
