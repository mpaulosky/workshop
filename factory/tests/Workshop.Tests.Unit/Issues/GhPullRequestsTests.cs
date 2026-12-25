// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhPullRequestsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;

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

	// What a check run says of its source once the workflow runs name its suite.
	private const string Workflow = "app 15368, workflow .github/workflows/ci.yml on pull_request";

	// The calls for a list's first two pages, written out: page 1 is the call as it always was, and page 2 adds only
	// its page. The workflow runs are asked for after the check runs whose repeated name makes them needed.
	private static readonly Dictionary<string, string[]> s_twoPageCalls = new(StringComparer.Ordinal)
	{
		["open"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100|-f|page=2",
		],
		["merged"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=closed|-f|base=main|-f|sort=updated|-f|direction=desc"
				+ "|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=closed|-f|base=main|-f|sort=updated|-f|direction=desc"
				+ "|-f|per_page=100|-f|page=2",
		],
		["branch"] =
		[
			"api|repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b",
			"api|repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b&page=2",
		],
		["check runs"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100|-f|page=2",
		],
		["workflow runs"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/actions/runs|-f|head_sha=abc123|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/actions/runs|-f|head_sha=abc123|-f|per_page=100|-f|page=2",
		],
	};

	private readonly ICommandRunner _gh = Substitute.For<ICommandRunner>();
	private readonly GhPullRequests _sut;

	// The paging tests' gh, which answers a call only by its exact arguments, and the adapter over it.
	private readonly ScriptedGh _paged = new();
	private readonly GhPullRequests _lists;

	// The check suites the workflow runs' cases look at, each through a check run of its own.
	private int[] _watched = [];

	public GhPullRequestsTests()
	{
		_sut = new GhPullRequests(_gh);
		_lists = new GhPullRequests(_paged);
	}

	// The five lists GhPullRequests reads page by page.
	public static TheoryData<string> PagedLists => ["open", "merged", "branch", "check runs", "workflow runs"];

	// Each list with a first page one short of full, and with a full one.
	public static TheoryData<string, int> LastPages()
	{
		TheoryData<string, int> data = [];
		foreach (string list in PagedLists.Select(row => row.Data))
		{
			data.Add(list, 99);
			data.Add(list, 100);
		}

		return data;
	}

	// Each list with the page that fails and how: gh's own failure, or an answer that isn't JSON.
	public static TheoryData<string, int, string> FailedPages()
	{
		TheoryData<string, int, string> data = [];
		foreach (string list in PagedLists.Select(row => row.Data))
		{
			data.Add(list, 2, "HTTP 502");
			data.Add(list, 2, "<html>");
		}

		data.Add("open", 3, "HTTP 502");
		data.Add("open", 51, "HTTP 502");
		return data;
	}

	// What page 51 holds after 50 full pages, the list, and how the refusal names that list.
	public static TheoryData<string, string, string> PagesPastTheLimit => new()
	{
		{ "one item", "open", "open pull requests" },
		{ "one item", "merged", "closed pull requests into main" },
		{ "one item", "branch", "pull requests from fix/42-a#b" },
		{ "one item", "check runs", "check runs on abc123" },
		{ "one item", "workflow runs", "workflow runs on abc123" },
		{ "a full page", "open", "open pull requests" },
		{ "one merged a page", "merged", "closed pull requests into main" },
		{ "a repeat on page 2", "open", "open pull requests" },
	};

	[Theory]
	[MemberData(nameof(PagedLists))]
	public async Task Lists_ItemOnTheSecondPage_ReturnIt(string list)
	{
		// Arrange
		Watch(list, 1, 101);
		Page(list, 1, Enumerable.Range(1, 100));
		Page(list, 2, [101]);

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, Enumerable.Range(1, 101)));
		_paged.Calls.Should().Equal(s_twoPageCalls[list]);
	}

	[Theory]
	[MemberData(nameof(LastPages))]
	public async Task Lists_LastPage_EndsTheReading(string list, int count)
	{
		// Arrange: no page is scripted past the last one the list may ask for, so one call more fails
		Watch(list, 1, count);
		Page(list, 1, Enumerable.Range(1, count));
		if (count == 100)
		{
			Page(list, 2, []);
		}

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, Enumerable.Range(1, count)));
		_paged.Calls.Should().Equal(CallsFor(list, count == 100 ? 2 : 1));
	}

	[Theory]
	[InlineData("merged")]
	[InlineData("open")]
	public async Task Lists_FullPageWithItemsLeftOut_StillAskForTheNext(string list)
	{
		// Arrange
		int[] expected;
		if (list == "merged")
		{
			// 100 closed pull requests, of which only #50 merged, then one more merged.
			PageOf(list, 1, Enumerable.Range(1, 100).Select(id => PullItem(id, merged: id == 50)));
			Page(list, 2, [101]);
			expected = [50, 101];
		}
		else
		{
			// A full second page that repeats #7, so the list grows by 99, then a third page.
			Page(list, 1, Enumerable.Range(1, 100));
			Page(list, 2, [7, .. Enumerable.Range(101, 99)]);
			Page(list, 3, [300]);
			expected = [.. Enumerable.Range(1, 199), 300];
		}

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, expected));
		_paged.Calls.Should().Equal(CallsFor(list, list == "merged" ? 2 : 3));
	}

	[Theory]
	[MemberData(nameof(FailedPages))]
	public async Task Lists_LaterPageFails_FailWithThatPagesError(string list, int failedPage, string failure)
	{
		// Arrange: the page after the failed one would answer, if the list went on
		Watch(list, 1, 2);
		FullPages(list, 1, failedPage - 1);
		_paged.Answer(
			PageArgs(list, failedPage),
			failure == "<html>"
				? new CommandResult(0, "<html>", string.Empty)
				: new CommandResult(1, string.Empty, failure + "\n"));
		Page(list, failedPage + 1, [(failedPage * 100) + 1]);

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		if (failure == "<html>")
		{
			listed.ErrorCode.Should().Be("GitHub.BadResponse");
		}
		else
		{
			listed.Should().BeEquivalentTo(new { ErrorCode = "GitHub.Failed", Message = failure });
		}

		listed.Items.Should().BeNull("a list with a failed page has no value");
		_paged.Calls.Should().Equal(CallsFor(list, failedPage));
		_paged.Calls.Should().NotContain(Line(list, failedPage + 1));
	}

	[Theory]
	[MemberData(nameof(PagedLists))]
	public async Task Lists_ItemOnBothPages_ReturnItOnce(string list)
	{
		// Arrange: the pull requests of a case share their branch and the check runs their suite, so only the number
		// or the id tells two of them apart
		Watch(list, 1, 50, 101);
		Page(list, 1, Enumerable.Range(1, 100));
		Page(list, 2, [50, 101]);

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, Enumerable.Range(1, 101)));

		// For the check runs these are the two pages alone: the repeated run is no repeated name, so no workflow
		// runs are asked for.
		_paged.Calls.Should().Equal(CallsFor(list, 2));
	}

	// A failed run and a passed one that GitHub gave no id aren't known to be the same run: dropping one as a repeat
	// could hide the failure from a merge.
	[Fact]
	public async Task ListCheckRunsAsync_RunsWithoutAnId_KeepsEachOne()
	{
		// Arrange
		PageOf("check runs", 1,
		[
			CheckRunJson(0, "Checks", 500, "failure"),
			.. Enumerable.Range(2, 99).Select(id => Item("check runs", id)),
		]);
		PageOf("check runs", 2, [CheckRunJson(0, "Checks", 500)]);
		PageOf("workflow runs", 1, []);

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _lists.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().HaveCount(101);
		outcome.Value![0].Should().Be(new CheckRun("Checks", "completed", "failure", 0, "app 15368, suite 500", 500));
		outcome.Value[100].Should().Be(new CheckRun("Checks", "completed", "success", 0, "app 15368, suite 500", 500));
	}

	[Fact]
	public async Task ListCheckRunsAsync_NameRepeatedOnlyAcrossPages_NamesEachRunsWorkflow()
	{
		// Arrange: "Checks" is once on each page, and no other name repeats
		PageOf("check runs", 1,
		[
			CheckRunJson(1, "Checks", 601),
			.. Enumerable.Range(2, 99).Select(id => Item("check runs", id)),
		]);
		PageOf("check runs", 2, [CheckRunJson(101, "Checks", 602)]);
		PageOf("workflow runs", 1,
		[
			"""{ "path": ".github/workflows/ci.yml", "check_suite_id": 601, "event": "pull_request" }""",
			"""{ "path": ".github/workflows/other.yml", "check_suite_id": 602, "event": "workflow_dispatch" }""",
		]);

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _lists.ListCheckRunsAsync("abc123", TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().HaveCount(101);
		outcome.Value![0].Should().Be(new CheckRun("Checks", "completed", "success", 1, Workflow, 601));
		outcome.Value[100].Should().Be(new CheckRun(
			"Checks", "completed", "success", 101, "app 15368, workflow .github/workflows/other.yml on workflow_dispatch",
			602));
		_paged.Calls.Should().Equal([.. CallsFor("check runs", 2), Line("workflow runs", 1)]);
	}

	[Theory]
	[MemberData(nameof(PagedLists))]
	public async Task Lists_FiftyFullPagesThenAnEmptyOne_AreAccepted(string list)
	{
		// Arrange: page 52 would answer, if the list went on
		Watch(list, 1, 4901, 5000);
		FullPages(list, 1, 50);
		Page(list, 51, []);
		Page(list, 52, [5101]);

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, Enumerable.Range(1, 5000)));
		_paged.Calls.Should().Equal(CallsFor(list, 51));
	}

	[Theory]
	[MemberData(nameof(PagesPastTheLimit))]
	public async Task Lists_ItemOnPageFiftyOne_FailWithTooManyPages(string pageFiftyOne, string list, string named)
	{
		// Arrange: page 52 would answer, if the list went on
		Watch(list, 1, 5001);
		FullPages(list, 1, 50);
		Page(list, 51, [5001]);
		Page(list, 52, [5101]);
		switch (pageFiftyOne)
		{
			case "a full page":
				Page(list, 51, Enumerable.Range(5001, 100));
				break;
			case "one merged a page":
				// Only 50 merged pull requests are kept, and page 51 adds none: the pages count, not what's kept.
				for (int page = 1; page <= 50; page++)
				{
					int first = ((page - 1) * 100) + 1;
					PageOf(list, page, Enumerable.Range(first, 100).Select(id => PullItem(id, merged: id == first)));
				}

				PageOf(list, 51, [PullItem(5001, merged: false)]);
				break;
			case "a repeat on page 2":
				// Page 2 repeats #1, so with page 51's item the list holds only 5000 different ones.
				Page(list, 2, [1, .. Enumerable.Range(102, 99)]);
				break;
			default:
				break;
		}

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.Should().BeEquivalentTo(new
		{
			ErrorCode = "GitHub.TooManyPages",
			Message = $"GitHub lists more than 50 pages of {named}, so the list can't be read whole.",
		});
		listed.Items.Should().BeNull("a list that can't be read whole has no value");
		_paged.Calls.Should().Equal(CallsFor(list, 51));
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

	// A list's call for a page: the first as it always was, a later one with its page added.
	private static string[] PageArgs(string list, int page)
	{
		string[] first = list switch
		{
			"open" => ListArgs,
			"merged" => ListMergedArgs,
			"branch" => BranchPullsArgs,
			"check runs" => ChecksArgs,
			_ => WorkflowRunsArgs,
		};
		string number = page.ToString(CultureInfo.InvariantCulture);
		return page == 1 ? first
			: list == "branch" ? ["api", first[1] + "&page=" + number]
			: [.. first, "-f", "page=" + number];
	}

	private static string Line(string list, int page)
	{
		return string.Join('|', PageArgs(list, page));
	}

	// Every call a list makes to read that many pages, in order: the workflow runs follow the check runs' one page.
	private static string[] CallsFor(string list, int pages)
	{
		IEnumerable<string> lines = Enumerable.Range(1, pages).Select(page => Line(list, page));
		return list == "workflow runs" ? [Line("check runs", 1), .. lines] : [.. lines];
	}

	// A pull request as the open and the merged lists give it. Every one is on the same branch.
	private static string PullItem(int id, bool merged)
	{
		string mergedAt = merged ? "\"2026-12-07T12:00:00Z\"" : "null";
		return $$"""
			{ "number": {{id}}, "draft": false, "merged_at": {{mergedAt}}, "head": { "ref": "fix/7-a", "sha": "s{{id}}" } }
			""";
	}

	private static string CheckRunJson(int id, string name, int suite, string conclusion = "success")
	{
		return $$"""
			{ "id": {{id}}, "name": "{{name}}", "status": "completed", "conclusion": "{{conclusion}}",
			  "app": { "id": 15368 }, "check_suite": { "id": {{suite}} } }
			""";
	}

	// A list's item by its number or id. The check runs share a suite and differ in name, so no name repeats; each
	// workflow run is the same workflow's, for the check suite of its id.
	private static string Item(string list, int id)
	{
		return list switch
		{
			"open" or "merged" => PullItem(id, merged: true),
			"branch" => $$"""
				{ "number": {{id}}, "state": "closed", "merged_at": null, "head": { "ref": "fix/42-a#b", "sha": "s{{id}}" } }
				""",
			"check runs" => CheckRunJson(id, $"Check {id}", 500),
			_ => $$"""{ "path": ".github/workflows/ci.yml", "check_suite_id": {{id}}, "event": "pull_request" }""",
		};
	}

	private void Page(string list, int page, IEnumerable<int> ids)
	{
		PageOf(list, page, ids.Select(id => Item(list, id)));
	}

	private void PageOf(string list, int page, IEnumerable<string> items)
	{
		string joined = string.Join(",\n", items);
		string body = list switch
		{
			"check runs" => $$"""{ "check_runs": [{{joined}}] }""",
			"workflow runs" => $$"""{ "workflow_runs": [{{joined}}] }""",
			_ => $"[{joined}]",
		};
		_paged.Answer(PageArgs(list, page), new CommandResult(0, body, string.Empty));
	}

	// Full pages of 100, numbered on from each other: page 1 holds 1 to 100, page 2 holds 101 to 200.
	private void FullPages(string list, int from, int to)
	{
		for (int page = from; page <= to; page++)
		{
			Page(list, page, Enumerable.Range(((page - 1) * 100) + 1, 100));
		}
	}

	// The workflow runs are asked for only when a check's name repeats, and show only in a check run's source: for
	// that list, the commit gets one check run named "Checks" for each of these suites. Any other list needs none.
	private void Watch(string list, params int[] suites)
	{
		if (list != "workflow runs")
		{
			return;
		}

		_watched = suites;
		PageOf("check runs", 1, suites.Select((suite, at) => CheckRunJson(at + 1, "Checks", suite)));
	}

	// What a list returns for these items: their numbers or ids, or, for the workflow runs, each watched check run
	// naming its workflow.
	private string[] Expected(string list, IEnumerable<int> ids)
	{
		return list == "workflow runs"
			? [.. _watched.Select(_ => Workflow)]
			: [.. ids.Select(id => id.ToString(CultureInfo.InvariantCulture))];
	}

	private async Task<Listed> ReadAsync(string list)
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		switch (list)
		{
			case "open":
				Outcome<IReadOnlyList<PullRequest>> open = await _lists.ListOpenAsync(token);
				return new Listed(open.ErrorCode, open.Message, open.Value?.Select(pull => Text(pull.Number)).ToList());
			case "merged":
				Outcome<IReadOnlyList<MergedPull>> merged = await _lists.ListMergedAsync(token);
				return new Listed(
					merged.ErrorCode, merged.Message, merged.Value?.Select(pull => Text(pull.Number)).ToList());
			case "branch":
				Outcome<IReadOnlyList<BranchPull>> branch = await _lists.ListForBranchAsync("fix/42-a#b", token);
				return new Listed(
					branch.ErrorCode, branch.Message, branch.Value?.Select(pull => Text(pull.Number)).ToList());
			default:
				Outcome<IReadOnlyList<CheckRun>> runs = await _lists.ListCheckRunsAsync("abc123", token);
				return new Listed(
					runs.ErrorCode, runs.Message,
					runs.Value?.Select(run => list == "check runs" ? Text(run.Id) : run.Source ?? string.Empty).ToList());
		}
	}

	private static string Text(long number)
	{
		return number.ToString(CultureInfo.InvariantCulture);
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

	// What a list answered: its error, or its items as their numbers, their ids or their sources.
	private sealed record Listed(string? ErrorCode, string? Message, IReadOnlyList<string>? Items);

	// A gh that answers each call by its exact arguments, page included, and any call it doesn't expect with exit
	// code 1. It records every call, its arguments joined with "|".
	private sealed class ScriptedGh : ICommandRunner
	{
		private readonly Dictionary<string, CommandResult> _answers = new(StringComparer.Ordinal);

		public List<string> Calls { get; } = [];

		public void Answer(IEnumerable<string> args, CommandResult result)
		{
			_answers[string.Join('|', args)] = result;
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			string line = string.Join('|', args);
			Calls.Add(line);
			return Task.FromResult(_answers.TryGetValue(line, out CommandResult? answer)
				? answer
				: new CommandResult(1, string.Empty, "unexpected call: " + line));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return RunAsync(args, cancellationToken);
		}
	}
}
