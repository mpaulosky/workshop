// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhIssueTrackerTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Issues;

namespace Workshop.Tests.Unit.Issues;

public sealed class GhIssueTrackerTests
{
	private static readonly string[] ListArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/issues", "-f", "labels=workshop", "-f", "state=open",
		"-f", "sort=created", "-f", "direction=asc", "-f", "per_page=100",
	];

	private static readonly string[] AddArgs =
	[
		"api", "-X", "POST", "repos/{owner}/{repo}/issues/42/labels", "-f", "labels[]=workshop:needs-info",
	];

	private static readonly string[] RemoveArgs =
	[
		"api", "-X", "DELETE", "repos/{owner}/{repo}/issues/42/labels/workshop%3Aneeds-info",
	];

	private readonly ICommandRunner _gh = Substitute.For<ICommandRunner>();
	private readonly GhIssueTracker _sut;

	public GhIssueTrackerTests()
	{
		_sut = new GhIssueTracker(_gh);
	}

	[Fact]
	public async Task ListQueuedAsync_OpenIssues_AsksForTheLabelOldestFirst()
	{
		// Arrange
		Answer(new CommandResult(0, "[]", string.Empty));

		// Act
		await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(ListArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ListQueuedAsync_ResponseWithAPullRequest_ReturnsOnlyTheIssues()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[
			  { "number": 7, "title": "Fix sign-out", "labels": [] },
			  { "number": 9, "title": "A PR", "pull_request": { "url": "x" } },
			  { "number": 12, "title": "Add User search" }
			]
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo([new QueuedIssue(7, "Fix sign-out", Labels: []), new QueuedIssue(12, "Add User search", Labels: [])]);
	}

	[Fact]
	public async Task ListQueuedAsync_IssueWithLabels_ReturnsTheirNames()
	{
		// Arrange
		Answer(new CommandResult(0, """
			[{ "number": 7, "title": "Fix sign-out", "labels": [{ "id": 1, "name": "workshop" }, { "id": 2, "name": "Sandcastle" }] }]
			""", string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Single().Labels.Should().Equal("workshop", "Sandcastle");
	}

	[Theory]
	[InlineData("""{ "blocked_by": 1, "total_blocked_by": 1 }""", true)]
	[InlineData("""{ "blocked_by": 0, "total_blocked_by": 1 }""", false)]
	[InlineData("null", false)]
	public async Task ListQueuedAsync_DependenciesSummary_MarksTheIssueBlockedOnlyWhileABlockerIsOpen(
		string summary, bool expected)
	{
		// Arrange
		Answer(new CommandResult(
			0, $$"""[{ "number": 7, "title": "Fix sign-out", "issue_dependencies_summary": {{summary}} }]""", string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo([new QueuedIssue(7, "Fix sign-out", expected, [])]);
	}

	[Fact]
	public async Task ListQueuedAsync_IssueWithABody_ReturnsIt()
	{
		// Arrange
		Answer(new CommandResult(0, """[{ "number": 7, "title": "Fix sign-out", "body": "Change `factory/checks.sh`." }]""",
			string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Single().Body.Should().Be("Change `factory/checks.sh`.");
	}

	[Fact]
	public async Task ListQueuedAsync_TitleWithControlCharacters_ReplacesThemWithSpaces()
	{
		// Arrange
		Answer(new CommandResult(0, """[{ "number": 7, "title": "Fix\tsign-out\nnow" }]""", string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEquivalentTo([new QueuedIssue(7, "Fix sign-out now", Labels: [])]);
	}

	[Fact]
	public async Task ListQueuedAsync_GhFails_ReturnsGitHubFailedWithItsError()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "HTTP 401: Bad credentials\n"));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "GitHub.Failed", Message = "HTTP 401: Bad credentials" });
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("{}")]
	[InlineData("null")]
	public async Task ListQueuedAsync_UnreadableResponse_ReturnsGitHubBadResponse(string body)
	{
		// Arrange
		Answer(new CommandResult(0, body, string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.BadResponse");
	}

	[Fact]
	public async Task AddLabelAsync_Issue_PostsTheLabel()
	{
		// Arrange
		Answer(new CommandResult(0, "[]", string.Empty));

		// Act
		Outcome<bool> outcome =
			await _sut.AddLabelAsync(42, "workshop:needs-info", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(AddArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RemoveLabelAsync_Issue_DeletesTheEscapedLabel()
	{
		// Arrange
		Answer(new CommandResult(0, "[]", string.Empty));

		// Act
		Outcome<bool> outcome =
			await _sut.RemoveLabelAsync(42, "workshop:needs-info", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(RemoveArgs)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RemoveLabelAsync_LabelNotOnTheIssue_Succeeds()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "gh: Label does not exist (HTTP 404)\n"));

		// Act
		Outcome<bool> outcome =
			await _sut.RemoveLabelAsync(42, "workshop:needs-info", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
	}

	[Fact]
	public async Task AddLabelAsync_GhFails_ReturnsGitHubFailed()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "gh: Not Found (HTTP 404)\n"));

		// Act
		Outcome<bool> outcome =
			await _sut.AddLabelAsync(42, "workshop:needs-info", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.Failed");
	}

	private void Answer(CommandResult result)
	{
		_gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(result);
	}
}
