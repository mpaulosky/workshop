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

	// The call for the commit's own number of check suites, which follows its check runs: no field, so no per_page.
	private static readonly string[] CountArgs =
	[
		"api", "-X", "GET", "repos/{owner}/{repo}/commits/abc123/check-suites",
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

	// The calls for a list of two pages, written out: page 1 is the call as it always was, and page 2 adds only its
	// page. A list of more than one page is read twice, so both calls come again in the same order. The count of the
	// commit's check suites follows the check runs' last read, once. The workflow runs are asked for after the check
	// runs whose repeated name makes them needed, which are one page, read once, and after that count.
	private static readonly Dictionary<string, string[]> s_twoPageCalls = new(StringComparer.Ordinal)
	{
		["open"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100|-f|page=2",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=open|-f|per_page=100|-f|page=2",
		],
		["merged"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=closed|-f|base=main|-f|sort=updated|-f|direction=desc"
				+ "|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=closed|-f|base=main|-f|sort=updated|-f|direction=desc"
				+ "|-f|per_page=100|-f|page=2",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=closed|-f|base=main|-f|sort=updated|-f|direction=desc"
				+ "|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/pulls|-f|state=closed|-f|base=main|-f|sort=updated|-f|direction=desc"
				+ "|-f|per_page=100|-f|page=2",
		],
		["branch"] =
		[
			"api|repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b",
			"api|repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b&page=2",
			"api|repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b",
			"api|repos/{owner}/{repo}/pulls?state=all&per_page=100&head={owner}:fix%2F42-a%23b&page=2",
		],
		["check runs"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100|-f|page=2",
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100|-f|page=2",
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-suites",
		],
		["workflow runs"] =
		[
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-runs|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/commits/abc123/check-suites",
			"api|-X|GET|repos/{owner}/{repo}/actions/runs|-f|head_sha=abc123|-f|per_page=100",
			"api|-X|GET|repos/{owner}/{repo}/actions/runs|-f|head_sha=abc123|-f|per_page=100|-f|page=2",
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

		// The commit has one check suite, where a test doesn't say otherwise.
		Count(1);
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

	// Each list with the read and the page that fails, and how: gh's own failure, or an answer that isn't JSON. A
	// second read follows a whole first one of two pages.
	public static TheoryData<string, int, int, string> FailedPages()
	{
		TheoryData<string, int, int, string> data = [];
		foreach (string list in PagedLists.Select(row => row.Data))
		{
			data.Add(list, 1, 2, "HTTP 502");
			data.Add(list, 1, 2, "<html>");
			data.Add(list, 2, 2, "HTTP 502");
		}

		data.Add("open", 1, 3, "HTTP 502");
		data.Add("open", 1, 51, "HTTP 502");
		data.Add("open", 2, 1, "HTTP 502");
		data.Add("merged", 1, 51, "HTTP 502");
		data.Add("merged", 1, 51, "<html>");
		return data;
	}

	// What page 51 holds after 50 full pages, the list, and how the refusal names that list. The closed pull requests
	// aren't among them: that list ends at its first 50 pages.
	public static TheoryData<string, string, string> PagesPastTheLimit => new()
	{
		{ "one item", "open", "open pull requests" },
		{ "one item", "branch", "pull requests from fix/42-a#b" },
		{ "one item", "check runs", "check runs on abc123" },
		{ "one item", "workflow runs", "workflow runs on abc123" },
		{ "a full page", "open", "open pull requests" },
		{ "a repeat on page 2", "open", "open pull requests" },
		{ "an item in the second read", "open", "open pull requests" },
	};

	// How a list keeps changing over its reads, the list, and how the refusal names that list.
	public static TheoryData<string, string, string> ListsThatKeepChanging => new()
	{
		{ "a new item each read", "open", "open pull requests" },
		{ "a new item each read", "merged", "closed pull requests into main" },
		{ "a new item each read", "branch", "pull requests from fix/42-a#b" },
		{ "a new item each read", "check runs", "check runs on abc123" },
		{ "a new item each read", "workflow runs", "workflow runs on abc123" },
		{ "two sets in turn", "open", "open pull requests" },
	};

	// Each list with what its second page holds when an unread item moved onto the first page between two calls.
	public static TheoryData<string, bool> MovedItems()
	{
		TheoryData<string, bool> data = [];
		foreach (string list in PagedLists.Select(row => row.Data))
		{
			data.Add(list, true);
			data.Add(list, false);
		}

		return data;
	}

	// The check runs or the workflow runs, and the answer that lacks their list.
	public static TheoryData<string, string> AnswersWithoutTheirList => new()
	{
		{ "check runs", "{} first" },
		{ "check runs", "null first" },
		{ "check runs", "{} second" },
		{ "workflow runs", "{} first" },
		{ "workflow runs", "null first" },
		{ "workflow runs", "{} second" },
	};

	// The count's answers that hold no usable number of check suites, each with exit code 0.
	public static TheoryData<string> AnswersWithoutTheCount =>
	[
		"{}",
		"""{ "check_suites": [] }""",
		"""{ "total_count": null }""",
		"""{ "total_count": "999" }""",
		"""{ "total_count": 1.5 }""",
		"[]",
		"null",
		"<html>",
		string.Empty,
	];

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
		_paged.Calls.Should().Equal(count == 100 ? Done(list, 2, 2) : Done(list, 1));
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
		_paged.Calls.Should().Equal(list == "merged" ? Reads(list, 2, 2) : Reads(list, 3, 3));
	}

	[Theory]
	[MemberData(nameof(FailedPages))]
	public async Task Lists_LaterPageFails_FailWithThatPagesError(string list, int read, int failedPage, string failure)
	{
		// Arrange
		Watch(list, 1, 2);
		CommandResult failed = failure == "<html>"
			? new CommandResult(0, "<html>", string.Empty)
			: new CommandResult(1, string.Empty, failure + "\n");
		if (read == 1)
		{
			// The page after the failed one would answer, if the list went on.
			FullPages(list, 1, failedPage - 1);
			_paged.Answer(PageArgs(list, failedPage), failed);
			Page(list, failedPage + 1, [(failedPage * 100) + 1]);
		}
		else
		{
			// A whole first read of two pages. The page that fails in the second read would answer once more, if the
			// list were read a third time.
			Page(list, 1, Enumerable.Range(1, 100));
			Page(list, 2, [101]);
			_paged.Then(PageArgs(list, failedPage), failed);
			ThenPage(list, failedPage, failedPage == 1 ? Enumerable.Range(1, 100) : [101]);
		}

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
		_paged.Calls.Should().Equal(read == 1 ? Reads(list, failedPage) : Reads(list, 2, failedPage));
	}

	[Theory]
	[MemberData(nameof(PagedLists))]
	public async Task Lists_ItemOnBothPages_ReturnItOnce(string list)
	{
		// Arrange: the pull requests of a case share their branch and the check runs their suite, so only the number
		// or the id tells two of them apart. The second page's copy of #50 differs from the first page's, as one
		// GitHub changed between the two calls does.
		Watch(list, 1, 50, 101);
		Page(list, 1, Enumerable.Range(1, 100));
		string[] copies = list switch
		{
			"open" => ["""{ "number": 50, "draft": true, "head": { "ref": "fix/7-a", "sha": "changed" } }"""],
			"merged" =>
			[
				"""
				{ "number": 50, "draft": false, "merged_at": "2026-12-08T09:30:00Z",
				  "head": { "ref": "fix/7-a", "sha": "changed" } }
				""",
			],
			"branch" =>
			[
				"""
				{ "number": 50, "state": "open", "merged_at": null, "head": { "ref": "fix/42-a#b", "sha": "changed" } }
				""",
			],

			// #50 keeps its name and finished failed since the first page; #60 has another name, which no run has.
			"check runs" => [CheckRunJson(50, "Check 50", 500, "failure"), CheckRunJson(60, "Renamed", 500)],

			// The run of suite 50 is the same, and the one of suite 60, which no check run is in, has another event.
			_ =>
			[
				Item(list, 50),
				"""{ "path": ".github/workflows/ci.yml", "check_suite_id": 60, "event": "workflow_dispatch" }""",
			],
		};
		if (list == "check runs")
		{
			PageOf(list, 1, Enumerable.Range(1, 100).Select(
				id => id == 50 ? CheckRunJson(50, "Check 50", 500, conclusion: null) : Item(list, id)));
		}

		PageOf(list, 2, [.. copies, Item(list, 101)]);
		int[] repeated = list == "check runs" ? [50, 60] : [50];

		// Act
		Listed listed = await ReadAsync(list);

		// Assert: which copy of a repeated item is kept is left open
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, Enumerable.Range(1, 101)));
		if (list != "workflow runs")
		{
			foreach (int id in Enumerable.Range(1, 101).Except(repeated))
			{
				listed.Whole![id - 1].Should().Be(Whole(list, id));
			}
		}

		// For the check runs these are the two pages and the count alone: the repeated run is no repeated name, so no
		// workflow runs are asked for.
		_paged.Calls.Should().Equal(Done(list, 2, 2));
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
		_paged.Calls.Should().Equal([.. Done("check runs", 2, 2), Line("workflow runs", 1)]);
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
		_paged.Calls.Should().Equal(Done(list, 51, 51));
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
			case "a repeat on page 2":
				// Page 2 repeats #1, so with page 51's item the list holds only 5000 different ones.
				Page(list, 2, [1, .. Enumerable.Range(102, 99)]);
				break;
			case "an item in the second read":
				// The first read ends within the limit, and the second finds an item past it.
				Page(list, 51, []);
				ThenPage(list, 51, [5001]);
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
		_paged.Calls.Should().Equal(
			pageFiftyOne == "an item in the second read" ? Reads(list, 51, 51) : Reads(list, 51));
	}

	[Theory]
	[InlineData("one item")]
	[InlineData("a full page")]
	[InlineData("one merged a page")]
	[InlineData("none merged")]
	[InlineData("a repeat on page 2")]
	[InlineData("past the limit in the second read")]
	public async Task ListMergedAsync_MoreThanFiftyPages_ReturnsTheMergedOnesOfTheFirstFifty(string pages)
	{
		// Arrange: page 52 would answer, if the list went on
		FullPages("merged", 1, 50);
		Page("merged", 51, [5001]);
		Page("merged", 52, [5101]);
		IEnumerable<int> expected = Enumerable.Range(1, 5000);
		switch (pages)
		{
			case "a full page":
				Page("merged", 51, Enumerable.Range(5001, 100));
				break;
			case "one merged a page":
				// Only 50 merged pull requests are kept, and page 51 adds none: the pages count, not what's kept.
				ClosedPages(id => id % 100 == 1);
				expected = Enumerable.Range(0, 50).Select(page => (page * 100) + 1);
				break;
			case "none merged":
				ClosedPages(_ => false);
				expected = [];
				break;
			case "a repeat on page 2":
				// Page 2 repeats #1 in #101's place, with a new head: a repeat is told by its number, not its contents.
				PageOf("merged", 2,
				[
					PullItem(1, merged: true).Replace("\"s1\"", "\"s1-new\"", StringComparison.Ordinal),
					.. Enumerable.Range(102, 99).Select(id => PullItem(id, merged: true)),
				]);
				expected = [.. Enumerable.Range(1, 100), .. Enumerable.Range(102, 4899)];
				break;
			case "past the limit in the second read":
				// The first read ends within the limit. The second starts with another item and goes past it.
				Page("merged", 51, []);
				ThenPage("merged", 1, [6000, .. Enumerable.Range(2, 99)]);
				ThenPage("merged", 51, [5001]);
				expected = [6000, .. Enumerable.Range(2, 4999)];
				break;
			default:
				break;
		}

		// Act
		Listed listed = await ReadAsync("merged");

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().NotBeNull().And.Equal(Expected("merged", expected));
		_paged.Calls.Should().Equal(
			pages == "past the limit in the second read" ? Reads("merged", 51, 51) : Reads("merged", 51));
	}

	[Theory]
	[MemberData(nameof(MovedItems))]
	public async Task Lists_UnreadItemMovesOntoAReadPage_ReturnIt(string list, bool itemOnPageTwo)
	{
		// Arrange: #1 left between the first read's two calls, so #101 moved onto page 1 after it was read, and no
		// page of that read holds it. Every later read gives the list as it is since.
		int[] pageTwo = itemOnPageTwo ? [102] : [];
		Watch(list, 1, 101);
		Page(list, 1, Enumerable.Range(1, 100));
		ThenPage(list, 1, Enumerable.Range(2, 100));
		Page(list, 2, pageTwo);

		// Act
		Listed listed = await ReadAsync(list);

		// Assert: only the third read agrees with the one before it
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected(list, [.. Enumerable.Range(2, 100), .. pageTwo]));
		_paged.Calls.Should().Equal(Done(list, 2, 2, 2));
	}

	[Fact]
	public async Task Lists_LastTwoReadsAgree_AreAccepted()
	{
		// Arrange: the first four reads each end with another item, and the fifth as the fourth
		Page("open", 1, Enumerable.Range(1, 100));
		Page("open", 2, [101]);
		ThenPage("open", 2, [102]);
		ThenPage("open", 2, [103]);
		ThenPage("open", 2, [104]);

		// Act
		Listed listed = await ReadAsync("open");

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected("open", [.. Enumerable.Range(1, 100), 104]));
		_paged.Calls.Should().Equal(Reads("open", 2, 2, 2, 2, 2));
	}

	[Theory]
	[MemberData(nameof(ListsThatKeepChanging))]
	public async Task Lists_ReadsNeverAgree_FailWithListChanged(string change, string list, string named)
	{
		// Arrange: no two reads in a row hold the same items. A sixth read would agree with the fifth.
		Watch(list, 1, 2);
		Page(list, 1, Enumerable.Range(1, 100));
		int[] last = change == "two sets in turn" ? [101, 102, 101, 102, 101] : [101, 102, 103, 104, 105];
		Page(list, 2, [last[0]]);
		foreach (int id in last.Skip(1))
		{
			ThenPage(list, 2, [id]);
		}

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.Should().BeEquivalentTo(new
		{
			ErrorCode = "GitHub.ListChanged",
			Message = $"GitHub's list of {named} kept changing over 5 reads, so it can't be read whole.",
		});
		listed.Items.Should().BeNull("a list that kept changing has no value");
		_paged.Calls.Should().Equal(Reads(list, 2, 2, 2, 2, 2));
	}

	[Theory]
	[InlineData("open", "another order")]
	[InlineData("open", "a repeat in the first read")]
	[InlineData("check runs", "a run that failed since")]
	public async Task Lists_ReadsWithTheSameItems_ReturnTheSecond(string list, string difference)
	{
		// Arrange: both reads hold #1 to #101, and differ in something else
		Page(list, 1, Enumerable.Range(1, 100));
		Page(list, 2, [101]);
		string[] expected = Expected(list, Enumerable.Range(1, 101));
		switch (difference)
		{
			case "another order":
				ThenPage(list, 1, Enumerable.Range(1, 100).Reverse());
				expected = Expected(list, [.. Enumerable.Range(1, 100).Reverse(), 101]);
				break;
			case "a repeat in the first read":
				Page(list, 2, [50, 101]);
				ThenPage(list, 2, [101]);
				break;
			default:
				PageOf(list, 1, Enumerable.Range(1, 100).Select(
					id => id == 1 ? CheckRunJson(1, "Check 1", 500, conclusion: null) : Item(list, id)));
				ThenPageOf(list, 1, Enumerable.Range(1, 100).Select(
					id => id == 1 ? CheckRunJson(1, "Check 1", 500, "failure") : Item(list, id)));
				break;
		}

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(expected);
		if (list == "check runs")
		{
			listed.Whole![0].Should().Be(
				new CheckRun("Check 1", "completed", "failure", 1, "app 15368, suite 500", 500));
		}

		_paged.Calls.Should().Equal(Done(list, 2, 2));
	}

	[Theory]
	[InlineData("merged")]
	[InlineData("check runs")]
	[InlineData("open")]
	public async Task Lists_ReadsThatDiffer_AreReadAgain(string list)
	{
		// Arrange: the first read differs from the second, and the third holds what the second does
		string[] expected;
		string[] calls = Done(list, 2, 2, 2);
		switch (list)
		{
			case "merged":
				// #1, closed without merging, leaves after the first read, and #101, closed the same way, takes its
				// place on the page: the merged ones are the same in every read.
				PageOf(list, 1, Enumerable.Range(1, 100).Select(id => PullItem(id, merged: id != 1)));
				ThenPageOf(list, 1, Enumerable.Range(2, 100).Select(id => PullItem(id, merged: id != 101)));
				Page(list, 2, [102]);
				expected = Expected(list, [.. Enumerable.Range(2, 99), 102]);
				break;
			case "check runs":
				// Every read holds a passed run without an id, and only the later ones a failed one without an id.
				PageOf(list, 1,
				[
					CheckRunJson(0, "Nameless and passed", 500),
					.. Enumerable.Range(2, 99).Select(id => Item(list, id)),
				]);
				Page(list, 2, [101]);
				ThenPageOf(list, 2, [Item(list, 101), CheckRunJson(0, "Nameless and failed", 500, "failure")]);
				expected = ["0", .. Expected(list, Enumerable.Range(2, 100)), "0"];
				break;
			default:
				// #1 and #101 leave after the first read, so each later read is page 1 alone, one short of full.
				Page(list, 1, Enumerable.Range(1, 100));
				ThenPage(list, 1, Enumerable.Range(2, 99));
				Page(list, 2, [101]);
				expected = Expected(list, Enumerable.Range(2, 99));
				calls = [.. Reads(list, 2), Line(list, 1), Line(list, 1)];
				break;
		}

		// Act
		Listed listed = await ReadAsync(list);

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(expected);
		if (list == "check runs")
		{
			listed.Whole![^1].Should().Be(
				new CheckRun("Nameless and failed", "completed", "failure", 0, "app 15368, suite 500", 500));
		}

		_paged.Calls.Should().Equal(calls);
	}

	// GitHub gives check runs from only the 1000 newest check suites of a commit, so the runs of a commit that has
	// that many may lack those of older suites. The number is the commit's own, which GitHub is asked for: a suite
	// without a run shows in no run that was read.
	[Theory]
	[InlineData(1000, true, "abc123", "abc123")]
	[InlineData(1001, true, "abc123", "abc123")]
	[InlineData(1000, false, "abc123", "abc123")]
	[InlineData(1000, true, "abc#123", "abc%23123")]
	public async Task ListCheckRunsAsync_CommitWithAThousandSuites_FailsWithTooManyCheckSuites(
		int suites, bool runs, string sha, string escaped)
	{
		// Arrange: the runs are all in one suite, and two share their name, which would make the workflow runs be
		// asked for, and those would answer. The count's answer lists one suite, whatever its total_count.
		string checks = $"api|-X|GET|repos/{{owner}}/{{repo}}/commits/{escaped}/check-runs|-f|per_page=100";
		string count = $"api|-X|GET|repos/{{owner}}/{{repo}}/commits/{escaped}/check-suites";
		_paged.Answer(checks.Split('|'), Body("check runs", runs ? SharedNameRuns() : []));
		_paged.Answer(count.Split('|'), new CommandResult(
			0, $$"""{ "total_count": {{suites}}, "check_suites": [ { "id": 500 } ] }""", string.Empty));
		_paged.Answer(
			["api", "-X", "GET", "repos/{owner}/{repo}/actions/runs", "-f", $"head_sha={sha}", "-f", "per_page=100"],
			Body("workflow runs", []));

		// Act
		Outcome<IReadOnlyList<CheckRun>> outcome =
			await _lists.ListCheckRunsAsync(sha, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			ErrorCode = "GitHub.TooManyCheckSuites",
			Message = $"GitHub gives check runs from only the 1000 newest check suites, and {sha} has that many or more, "
				+ "so the list of its check runs can't be read whole.",
		});
		outcome.Value.Should().BeNull("check runs that may be cut off have no value");
		_paged.Calls.Should().Equal(checks, count);
	}

	[Theory]
	[InlineData("two runs in one suite")]
	[InlineData("a suite for each run")]
	[InlineData("one run has no suite")]
	public async Task ListCheckRunsAsync_CommitWithFewerThanAThousandSuites_ReturnsTheRuns(string runs)
	{
		// Arrange: the commit has 999 check suites, whatever suites its runs name
		const string NoSuite =
			"""
			{ "id": 1000, "name": "Check 1000", "status": "completed", "conclusion": "success", "app": { "id": 15368 } }
			""";
		int[] ids = [.. Enumerable.Range(1, runs == "two runs in one suite" ? 2 : 1000)];
		Count(999);
		SuitePages(runs switch
		{
			"two runs in one suite" => ids.Select(id => Item("check runs", id)),
			"a suite for each run" => ids.Select(id => CheckRunJson(id, $"Check {id}", id)),
			_ => [.. ids.Take(999).Select(id => CheckRunJson(id, $"Check {id}", id)), NoSuite],
		});

		// Act
		Listed listed = await ReadAsync("check runs");

		// Assert
		listed.ErrorCode.Should().BeNull(listed.Message);
		listed.Items.Should().Equal(Expected("check runs", ids));
		listed.Whole![^1].Should().Be(runs switch
		{
			"two runs in one suite" => new CheckRun("Check 2", "completed", "success", 2, "app 15368, suite 500", 500),
			"a suite for each run" =>
				new CheckRun("Check 1000", "completed", "success", 1000, "app 15368, suite 1000", 1000),
			_ => new CheckRun("Check 1000", "completed", "success", 1000, null, 0),
		});
		_paged.Calls.Should().Equal(ids.Length == 2 ? Done("check runs", 1) : Done("check runs", 11, 11));
	}

	// A count GitHub doesn't give leaves it open whether the check runs were cut off, so the list fails with it.
	[Fact]
	public async Task ListCheckRunsAsync_CountFails_ReturnsGitHubFailed()
	{
		// Arrange: two runs share their name, and the workflow runs would answer if they were asked for
		PageOf("check runs", 1, SharedNameRuns());
		PageOf("workflow runs", 1, []);
		_paged.Answer(CountArgs, new CommandResult(1, string.Empty, "HTTP 502\n"));

		// Act
		Listed listed = await ReadAsync("check runs");

		// Assert
		listed.Should().BeEquivalentTo(new { ErrorCode = "GitHub.Failed", Message = "HTTP 502" });
		listed.Items.Should().BeNull("check runs that may be cut off have no value");
		_paged.Calls.Should().Equal(Done("check runs", 1));
	}

	[Theory]
	[MemberData(nameof(AnswersWithoutTheCount))]
	public async Task ListCheckRunsAsync_AnswerWithoutTheCount_ReturnsGitHubBadResponse(string answer)
	{
		// Arrange: two runs share their name, and the workflow runs would answer if they were asked for
		PageOf("check runs", 1, SharedNameRuns());
		PageOf("workflow runs", 1, []);
		_paged.Answer(CountArgs, new CommandResult(0, answer, string.Empty));

		// Act
		Func<Task<Listed>> act = () => ReadAsync("check runs");

		// Assert
		Listed listed = (await act.Should().NotThrowAsync()).Subject;
		listed.ErrorCode.Should().Be("GitHub.BadResponse");
		listed.Items.Should().BeNull("check runs that may be cut off have no value");
		_paged.Calls.Should().Equal(Done("check runs", 1));
	}

	[Theory]
	[MemberData(nameof(AnswersWithoutTheirList))]
	public async Task ListCheckRunsAsync_AnswerWithoutItsList_ReturnsGitHubBadResponse(string list, string answer)
	{
		// Arrange: the page after the one without its list would answer, if the list went on
		Watch(list, 1, 2);
		string field = list == "check runs" ? "check_runs" : "workflow_runs";
		string body = answer == "null first" ? $$"""{ "{{field}}": null }""" : "{}";
		int page = answer == "{} second" ? 2 : 1;
		FullPages(list, 1, page - 1);
		_paged.Answer(PageArgs(list, page), new CommandResult(0, body, string.Empty));
		Page(list, page + 1, [(page * 100) + 1]);

		// Act
		Func<Task<Listed>> act = () => ReadAsync(list);

		// Assert
		Listed listed = (await act.Should().NotThrowAsync()).Subject;
		listed.ErrorCode.Should().Be("GitHub.BadResponse");
		listed.Items.Should().BeNull("an answer without its list has no value");
		_paged.Calls.Should().Equal(Reads(list, page));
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
		Answer(CountArgs, new CommandResult(0, """{ "total_count": 3, "check_suites": [] }""", string.Empty));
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
		Answer(CountArgs, new CommandResult(0, """{ "total_count": 2, "check_suites": [] }""", string.Empty));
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

	// Every call a list makes over its reads, in order: each read asks for that many pages, from page 1. The workflow
	// runs follow the check runs' one page and the count of the commit's check suites, each asked for once. The
	// check runs' own count isn't among these, since a list that fails is followed by none: Done adds it.
	private static string[] Reads(string list, params int[] pages)
	{
		IEnumerable<string> lines = pages.SelectMany(
			count => Enumerable.Range(1, count).Select(page => Line(list, page)));
		return list == "workflow runs" ? [Line("check runs", 1), string.Join('|', CountArgs), .. lines] : [.. lines];
	}

	// Every call of a list that was read to its end: its reads, and for the check runs the count that follows them.
	private static string[] Done(string list, params int[] pages)
	{
		string[] reads = Reads(list, pages);
		return list == "check runs" ? [.. reads, string.Join('|', CountArgs)] : reads;
	}

	// Three check runs in one suite, two of them with the same name.
	private static string[] SharedNameRuns()
	{
		return [CheckRunJson(1, "Checks", 500), CheckRunJson(2, "Checks", 500), CheckRunJson(3, "Deploy", 500)];
	}

	// What a list returns whole for an item as Item makes it. The workflow runs show only in a check run's source.
	private static object Whole(string list, int id)
	{
		return list switch
		{
			"open" => new PullRequest(id, "fix/7-a", $"s{id}", false),
			"merged" => new MergedPull(id, "fix/7-a", new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero)),
			"branch" => new BranchPull(id, Open: false, Merged: false, $"s{id}"),
			_ => new CheckRun($"Check {id}", "completed", "success", id, "app 15368, suite 500", 500),
		};
	}

	// A pull request as the open and the merged lists give it. Every one is on the same branch.
	private static string PullItem(int id, bool merged)
	{
		string mergedAt = merged ? "\"2026-12-07T12:00:00Z\"" : "null";
		return $$"""
			{ "number": {{id}}, "draft": false, "merged_at": {{mergedAt}}, "head": { "ref": "fix/7-a", "sha": "s{{id}}" } }
			""";
	}

	// A check run that finished with that conclusion, or one still running when it has none.
	private static string CheckRunJson(int id, string name, int suite, string? conclusion = "success")
	{
		string state = conclusion is null
			? "\"status\": \"in_progress\", \"conclusion\": null"
			: $"\"status\": \"completed\", \"conclusion\": \"{conclusion}\"";
		return $$"""
			{ "id": {{id}}, "name": "{{name}}", {{state}},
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

	// How many check suites GitHub says the commit has.
	private void Count(int suites)
	{
		_paged.Answer(CountArgs, new CommandResult(
			0, $$"""{ "total_count": {{suites}}, "check_suites": [ { "id": 500 } ] }""", string.Empty));
	}

	private void Page(string list, int page, IEnumerable<int> ids)
	{
		PageOf(list, page, ids.Select(id => Item(list, id)));
	}

	private void PageOf(string list, int page, IEnumerable<string> items)
	{
		_paged.Answer(PageArgs(list, page), Body(list, items));
	}

	// What a page answers the next time it's asked for, after the answers it already has. The last one is repeated
	// from then on.
	private void ThenPage(string list, int page, IEnumerable<int> ids)
	{
		ThenPageOf(list, page, ids.Select(id => Item(list, id)));
	}

	private void ThenPageOf(string list, int page, IEnumerable<string> items)
	{
		_paged.Then(PageArgs(list, page), Body(list, items));
	}

	private static CommandResult Body(string list, IEnumerable<string> items)
	{
		string joined = string.Join(",\n", items);
		string body = list switch
		{
			"check runs" => $$"""{ "check_runs": [{{joined}}] }""",
			"workflow runs" => $$"""{ "workflow_runs": [{{joined}}] }""",
			_ => $"[{joined}]",
		};
		return new CommandResult(0, body, string.Empty);
	}

	// A commit's check runs on full pages of 100, with what is left on the last one.
	private void SuitePages(IEnumerable<string> runs)
	{
		string[][] pages = [.. runs.Chunk(100)];
		for (int page = 1; page <= pages.Length; page++)
		{
			PageOf("check runs", page, pages[page - 1]);
		}

		if (pages[^1].Length == 100)
		{
			PageOf("check runs", pages.Length + 1, []);
		}
	}

	// Full pages of 100, numbered on from each other: page 1 holds 1 to 100, page 2 holds 101 to 200.
	private void FullPages(string list, int from, int to)
	{
		for (int page = from; page <= to; page++)
		{
			Page(list, page, Enumerable.Range(((page - 1) * 100) + 1, 100));
		}
	}

	// 50 full pages of closed pull requests, #1 to #5000, of which only these merged, then #5001 closed without merging.
	private void ClosedPages(Func<int, bool> merged)
	{
		for (int page = 1; page <= 50; page++)
		{
			IEnumerable<int> ids = Enumerable.Range(((page - 1) * 100) + 1, 100);
			PageOf("merged", page, ids.Select(id => PullItem(id, merged(id))));
		}

		PageOf("merged", 51, [PullItem(5001, merged: false)]);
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
	// naming its workflow when a run for its suite is among them, and its suite when none is.
	private string[] Expected(string list, IEnumerable<int> ids)
	{
		HashSet<int> listed = [.. ids];
		return list == "workflow runs"
			? [.. _watched.Select(suite => listed.Contains(suite) ? Workflow : $"app 15368, suite {Text(suite)}")]
			: [.. ids.Select(id => Text(id))];
	}

	private async Task<Listed> ReadAsync(string list)
	{
		CancellationToken token = TestContext.Current.CancellationToken;
		switch (list)
		{
			case "open":
				Outcome<IReadOnlyList<PullRequest>> open = await _lists.ListOpenAsync(token);
				return new Listed(
					open.ErrorCode, open.Message, open.Value?.Select(pull => Text(pull.Number)).ToList(), open.Value);
			case "merged":
				Outcome<IReadOnlyList<MergedPull>> merged = await _lists.ListMergedAsync(token);
				return new Listed(
					merged.ErrorCode, merged.Message, merged.Value?.Select(pull => Text(pull.Number)).ToList(),
					merged.Value);
			case "branch":
				Outcome<IReadOnlyList<BranchPull>> branch = await _lists.ListForBranchAsync("fix/42-a#b", token);
				return new Listed(
					branch.ErrorCode, branch.Message, branch.Value?.Select(pull => Text(pull.Number)).ToList(),
					branch.Value);
			default:
				Outcome<IReadOnlyList<CheckRun>> runs = await _lists.ListCheckRunsAsync("abc123", token);
				return new Listed(
					runs.ErrorCode, runs.Message,
					runs.Value?.Select(run => list == "check runs" ? Text(run.Id) : run.Source ?? string.Empty).ToList(),
					runs.Value);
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

	// What a list answered: its error, or its items as their numbers, their ids or their sources, and whole.
	private sealed record Listed(
		string? ErrorCode, string? Message, IReadOnlyList<string>? Items, IReadOnlyList<object>? Whole);

	// A gh that answers each call by its exact arguments, page included, and any call it doesn't expect with exit
	// code 1. A call made again gets its next answer, and its last one from then on, as a list that changes between
	// two reads does. It records every call, its arguments joined with "|".
	private sealed class ScriptedGh : ICommandRunner
	{
		private readonly Dictionary<string, List<CommandResult>> _answers = new(StringComparer.Ordinal);

		public List<string> Calls { get; } = [];

		// The one answer to a call, in place of any it had.
		public void Answer(IEnumerable<string> args, CommandResult result)
		{
			_answers[string.Join('|', args)] = [result];
		}

		// The answer to a call once its earlier answers were each given once.
		public void Then(IEnumerable<string> args, CommandResult result)
		{
			_answers[string.Join('|', args)].Add(result);
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			string line = string.Join('|', args);
			int asked = Calls.Count(call => call == line);
			Calls.Add(line);
			return Task.FromResult(_answers.TryGetValue(line, out List<CommandResult>? answers)
				? answers[Math.Min(asked, answers.Count - 1)]
				: new CommandResult(1, string.Empty, "unexpected call: " + line));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return RunAsync(args, cancellationToken);
		}
	}
}
