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

	private static readonly string[] AuthorArgs = ["api", "repos/{owner}/{repo}/issues/42", "--jq", ".user.login"];

	private static readonly string[] BotPermissionArgs =
	[
		"api", "repos/{owner}/{repo}/collaborators/dependabot%5Bbot%5D/permission", "--jq", ".permission",
	];

	private static readonly string[] MilestoneArgs =
	[
		"api", "repos/{owner}/{repo}/issues/42", "--jq", ".milestone.number // 0",
	];

	private static readonly string[] IssueArgs = ["api", "repos/{owner}/{repo}/issues/43"];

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
		outcome.Value.Should().BeEquivalentTo([new QueuedIssue(7, "Fix sign-out", Labels: [], HasMilestone: false),
			new QueuedIssue(12, "Add User search", Labels: [], HasMilestone: false)]);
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
	[InlineData(""", "milestone": { "number": 22, "title": "v0.3.13" }""", true)]
	[InlineData(""", "milestone": null""", false)]
	[InlineData("", false)]
	public async Task ListQueuedAsync_Milestone_SaysWhetherTheIssueHasOne(string milestone, bool expected)
	{
		// Arrange
		Answer(new CommandResult(0, $$"""[{ "number": 7, "title": "Fix sign-out"{{milestone}} }]""", string.Empty));

		// Act
		Outcome<IReadOnlyList<QueuedIssue>> outcome =
			await _sut.ListQueuedAsync("workshop", TestContext.Current.CancellationToken);

		// Assert
		outcome.Value!.Single().HasMilestone.Should().Be(expected);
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
		outcome.Value.Should().BeEquivalentTo([new QueuedIssue(7, "Fix sign-out", expected, [], HasMilestone: false)]);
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
		outcome.Value.Should().BeEquivalentTo([new QueuedIssue(7, "Fix sign-out now", Labels: [], HasMilestone: false)]);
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

	[Theory]
	[InlineData("Workshop: Intake → Spec, Round 0.")]
	[InlineData("@factory/config.json")]
	public async Task CommentAsync_Body_PostsItAsOneRawField(string body)
	{
		// Arrange
		Answer(new CommandResult(0, "{}", string.Empty));
		string[] expected = ["api", "-X", "POST", "repos/{owner}/{repo}/issues/42/comments", "-f", $"body={body}"];

		// Act
		Outcome<bool> outcome = await _sut.CommentAsync(42, body, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeTrue();
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(expected)),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task CommentAsync_GhFails_ReturnsGitHubFailed()
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "HTTP 502\n"));

		// Act
		Outcome<bool> outcome =
			await _sut.CommentAsync(42, "Workshop: Intake → Spec, Round 0.", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.Failed");
		outcome.Message.Should().Be("HTTP 502");
	}

	[Theory]
	[InlineData("write", true)]
	[InlineData("admin", true)]
	[InlineData("read", false)]
	[InlineData("none", false)]
	public async Task ReadAuthorAsync_Collaborator_ReadsTheirPermissionOnTheRepository(string permission, bool canWrite)
	{
		// Arrange
		Author(new CommandResult(0, "octo-cat\n", string.Empty), new CommandResult(0, permission + "\n", string.Empty));

		// Act
		Outcome<IssueAuthor> outcome = await _sut.ReadAuthorAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new IssueAuthor("octo-cat", permission));
		outcome.Value!.CanWrite.Should().Be(canWrite);
	}

	// An organisation's member who isn't the repository's collaborator gets a 404, not a permission.
	[Fact]
	public async Task ReadAuthorAsync_NotACollaborator_HasNoPermission()
	{
		// Arrange
		Author(
			new CommandResult(0, "octo-cat\n", string.Empty),
			new CommandResult(1, string.Empty, "gh: Not Found (HTTP 404)"));

		// Act
		Outcome<IssueAuthor> outcome = await _sut.ReadAuthorAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(new IssueAuthor("octo-cat", "none"));
	}

	[Theory]
	[InlineData(1, "", "gh: Bad credentials (HTTP 401)", "GitHub.Failed")]
	[InlineData(0, "\n", "", "GitHub.BadResponse")]
	public async Task ReadAuthorAsync_PermissionGitHubCantGive_Fails(
		int exitCode, string output, string error, string code)
	{
		// Arrange
		Author(new CommandResult(0, "octo-cat\n", string.Empty), new CommandResult(exitCode, output, error));

		// Act
		Outcome<IssueAuthor> outcome = await _sut.ReadAuthorAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(code);
	}

	[Theory]
	[InlineData(1, "gh: Not Found (HTTP 404)", "GitHub.Failed")]
	[InlineData(0, "", "GitHub.BadResponse")]
	public async Task ReadAuthorAsync_IssueGitHubCantRead_FailsWithoutAskingThePermission(
		int exitCode, string error, string code)
	{
		// Arrange
		Author(new CommandResult(exitCode, string.Empty, error), new CommandResult(0, "write", string.Empty));

		// Act
		Outcome<IssueAuthor> outcome = await _sut.ReadAuthorAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(code);
		await _gh.Received(1).RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
	}

	// The login comes from GitHub, but it's still escaped into the path.
	[Fact]
	public async Task ReadAuthorAsync_Login_AsksForThatCollaboratorsPermission()
	{
		// Arrange
		Author(new CommandResult(0, "dependabot[bot]\n", string.Empty), new CommandResult(0, "none", string.Empty));

		// Act
		await _sut.ReadAuthorAsync(42, TestContext.Current.CancellationToken);

		// Assert
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(BotPermissionArgs)),
			Arg.Any<CancellationToken>());
	}

	private void Author(CommandResult issue, CommandResult permission)
	{
		_gh.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(AuthorArgs)),
				Arg.Any<CancellationToken>())
			.Returns(issue);
		_gh.RunAsync(
				Arg.Is<IReadOnlyList<string>>(
					args => args.Count > 1 && args[1].EndsWith("/permission", StringComparison.Ordinal)),
				Arg.Any<CancellationToken>())
			.Returns(permission);
	}

	[Theory]
	[InlineData("3\n", 3)]
	[InlineData("0\n", 0)]
	public async Task ReadMilestoneAsync_Answer_ReturnsTheMilestonesNumberOrZero(string answer, int milestone)
	{
		// Arrange
		Answer(new CommandResult(0, answer, string.Empty));

		// Act
		Outcome<int> outcome = await _sut.ReadMilestoneAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().Be(milestone);
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(MilestoneArgs)),
			Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData(1, "", "GitHub.Failed")]
	[InlineData(0, "none\n", "GitHub.BadResponse")]
	public async Task ReadMilestoneAsync_NoNumber_Fails(int exitCode, string answer, string errorCode)
	{
		// Arrange
		Answer(new CommandResult(exitCode, answer, "HTTP 502"));

		// Act
		Outcome<int> outcome = await _sut.ReadMilestoneAsync(42, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(errorCode);
	}

	// GitHub answers the issues endpoint for a pull request's number too, marked by pull_request.
	[Theory]
	[InlineData("""{ "number": 43, "title": "Open", "state": "open" }""", true)]
	[InlineData("""{ "number": 43, "title": "Closed", "state": "closed" }""", false)]
	[InlineData("""{ "number": 43, "title": "A pull request", "state": "open", "pull_request": { "url": "x" } }""", false)]
	public async Task IsOpenIssueAsync_Answer_IsTrueOnlyForAnOpenIssue(string answer, bool open)
	{
		// Arrange
		Answer(new CommandResult(0, answer, string.Empty));

		// Act
		Outcome<bool> outcome = await _sut.IsOpenIssueAsync(43, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().Be(open);
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(IssueArgs)),
			Arg.Any<CancellationToken>());
		await _gh.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData(1, "", "gh: Not Found (HTTP 404)", "GitHub.Failed")]
	[InlineData(0, "<html>", "", "GitHub.BadResponse")]
	public async Task IsOpenIssueAsync_AnswerItCantRead_Fails(int exitCode, string answer, string error, string errorCode)
	{
		// Arrange
		Answer(new CommandResult(exitCode, answer, error));

		// Act
		Outcome<bool> outcome = await _sut.IsOpenIssueAsync(43, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(errorCode);
		outcome.Value.Should().BeFalse();
		if (exitCode != 0)
		{
			outcome.Message.Should().Be(error);
		}
	}

	// A blocker's id is GitHub's own, above int.MaxValue for a recent issue, and -F sends it as a number.
	public static TheoryData<string, string[]> DependencyCalls => new()
	{
		{
			"blockers",
			["api", "-X", "GET", "repos/{owner}/{repo}/issues/42/dependencies/blocked_by", "-f", "per_page=100"]
		},
		{
			"blocking",
			["api", "-X", "GET", "repos/{owner}/{repo}/issues/42/dependencies/blocking", "-f", "per_page=100"]
		},
		{ "id", ["api", "repos/{owner}/{repo}/issues/43", "--jq", ".id"] },
		{
			"add",
			["api", "-X", "POST", "repos/{owner}/{repo}/issues/50/dependencies/blocked_by", "-F", "issue_id=3000000001"]
		},
		{
			"remove",
			["api", "-X", "DELETE", "repos/{owner}/{repo}/issues/50/dependencies/blocked_by/3000000001"]
		},
	};

	[Theory]
	[InlineData("not_planned", "state_reason=not_planned", 0)]
	[InlineData("duplicate", "state_reason=duplicate", 0)]
	[InlineData("not_planned", "state_reason=not_planned", 1)]
	public async Task CloseAsync_Reason_PatchesTheIssueClosedWithIt(string reason, string reasonField, int exitCode)
	{
		// Arrange
		Answer(new CommandResult(exitCode, "{}", exitCode == 0 ? string.Empty : "HTTP 502\n"));
		string[] expected =
			["api", "-X", "PATCH", "repos/{owner}/{repo}/issues/42", "-f", "state=closed", "-f", reasonField];

		// Act
		Outcome<bool> outcome = await _sut.CloseAsync(42, reason, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(exitCode == 0 ? null : "GitHub.Failed");
		outcome.Value.Should().Be(exitCode == 0);
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(expected)),
			Arg.Any<CancellationToken>());
		await _gh.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[MemberData(nameof(DependencyCalls))]
	public async Task DependencyCalls_Issue_RunTheirApiCallsAndListOnlyOpenIssues(string call, string[] expected)
	{
		// Arrange
		Answer(new CommandResult(0, DependencyAnswer(call), string.Empty));

		// Act
		object? answered = await DependencyCallAsync(call);

		// Assert
		object wanted = call switch
		{
			"blockers" or "blocking" => new[] { new LinkedIssue(10, 3000000001) },
			"id" => 3000000001L,
			_ => true,
		};
		answered.Should().BeEquivalentTo(wanted);
		await _gh.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(expected)),
			Arg.Any<CancellationToken>());
		await _gh.ReceivedWithAnyArgs(1).RunAsync(default!, TestContext.Current.CancellationToken);
	}

	[Theory]
	[InlineData("blockers")]
	[InlineData("blocking")]
	[InlineData("id")]
	[InlineData("add")]
	[InlineData("remove")]
	public async Task DependencyCalls_GhFails_ReturnGitHubFailedWithItsError(string call)
	{
		// Arrange
		Answer(new CommandResult(1, string.Empty, "HTTP 502\n"));

		// Act
		(string? errorCode, string? message) = await DependencyFailureAsync(call);

		// Assert
		errorCode.Should().Be("GitHub.Failed");
		message.Should().Be("HTTP 502");
	}

	[Theory]
	[InlineData("")]
	[InlineData("null")]
	[InlineData("0")]
	[InlineData("-5")]
	public async Task ReadIdAsync_NoId_ReturnsGitHubBadResponse(string answer)
	{
		// Arrange
		Answer(new CommandResult(0, answer + "\n", string.Empty));

		// Act
		Outcome<long> outcome = await _sut.ReadIdAsync(43, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("GitHub.BadResponse");
	}

	// Each list answers one open and one closed issue: a closed blocker blocks nothing, so it isn't one to move.
	private static string DependencyAnswer(string call)
	{
		return call switch
		{
			"blockers" or "blocking" => """
				[
				  { "number": 10, "id": 3000000001, "title": "Open", "state": "open" },
				  { "number": 11, "id": 3000000002, "title": "Closed", "state": "closed" }
				]
				""",
			"id" => "3000000001\n",
			_ => "{}",
		};
	}

	private async Task<object?> DependencyCallAsync(string call)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		return call switch
		{
			"blockers" => (await _sut.ListBlockersAsync(42, cancellationToken)).Value,
			"blocking" => (await _sut.ListBlockingAsync(42, cancellationToken)).Value,
			"id" => (await _sut.ReadIdAsync(43, cancellationToken)).Value,
			"add" => (await _sut.AddBlockerAsync(50, 3000000001, cancellationToken)).Value,
			_ => (await _sut.RemoveBlockerAsync(50, 3000000001, cancellationToken)).Value,
		};
	}

	private async Task<(string? ErrorCode, string? Message)> DependencyFailureAsync(string call)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		switch (call)
		{
			case "blockers":
				Outcome<IReadOnlyList<LinkedIssue>> blockers = await _sut.ListBlockersAsync(42, cancellationToken);
				return (blockers.ErrorCode, blockers.Message);
			case "blocking":
				Outcome<IReadOnlyList<LinkedIssue>> blocking = await _sut.ListBlockingAsync(42, cancellationToken);
				return (blocking.ErrorCode, blocking.Message);
			case "id":
				Outcome<long> id = await _sut.ReadIdAsync(43, cancellationToken);
				return (id.ErrorCode, id.Message);
			case "add":
				Outcome<bool> added = await _sut.AddBlockerAsync(50, 3000000001, cancellationToken);
				return (added.ErrorCode, added.Message);
			default:
				Outcome<bool> removed = await _sut.RemoveBlockerAsync(50, 3000000001, cancellationToken);
				return (removed.ErrorCode, removed.Message);
		}
	}

	private void Answer(CommandResult result)
	{
		_gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(result);
	}
}
