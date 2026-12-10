// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhPullRequestsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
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

	private static readonly string[] BranchHeadArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/git/ref/heads/fix/42-a%23b",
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

	[Fact]
	public async Task ListCheckRunsAsync_Response_ReturnsEachRunsStatusAndConclusion()
	{
		// Arrange
		Answer(new CommandResult(0, """
			{
			  "total_count": 2,
			  "check_runs": [
			    { "name": "Checks", "status": "completed", "conclusion": "success" },
			    { "name": "CodeQL", "status": "in_progress", "conclusion": null }
			  ]
			}
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _sut.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Equal(
			new CheckRun("Checks", "completed", "success"),
			new CheckRun("CodeQL", "in_progress", null));
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ChecksArgs)),
			Arg.Any<CancellationToken>());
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
