// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     UpdateBranchesWorkflowTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Workshop.Tests.Repository.Ci;

// .github/workflows/update-branches.yml: its one step's script, run under `bash -e` with a stand-in gh, and its text.
public sealed partial class UpdateBranchesWorkflowTests
{
	private const string Dependabot = "app/dependabot";

	private const string Owner = "owner";

	// The account the token belongs to, which isn't the repository's owner.
	private const string TokenLogin = "pat-user";

	private const string FirstHead = "1f0c5e7ab2943d6880b1c7d2e94f35a6078bd1c4";

	// FirstHead but for its last character.
	private const string EarlierHead = "1f0c5e7ab2943d6880b1c7d2e94f35a6078bd1c5";

	private const string SecondHead = "9a47d3b60e12f8c5517ea09bd4c6238f71b05e2d";

	private const string MainHead = "c3d9408e6b7f1a25d0e8937146fbc25a80d17e93";

	private const string FirstBody =
		"@dependabot rebase\n\n<!-- update-branches: " + FirstHead + " -->";

	private const string SecondBody =
		"@dependabot rebase\n\n<!-- update-branches: " + SecondHead + " -->";

	private const string EarlierBody =
		"@dependabot rebase\n\n<!-- update-branches: " + EarlierHead + " -->";

	private const string Notice =
		"::notice::RELEASE_PR_PAT is not set, so no branch is updated: one updated with GITHUB_TOKEN starts no CI. "
		+ "Give the release environment RELEASE_PR_PAT to keep auto-merge pull requests up to date.";

	// The stand-in gh. It reads world.json beside it, and appends each call to calls.log and each write to writes.jsonl,
	// a write it then fails too. Like gh, it runs the --jq filter on each page, prints a null as an empty line, and
	// prints a refused call's answer on its output, unfiltered. A lookup of the comments fails as a lost connection does,
	// with nothing on its output. It fails any call, option or field it doesn't know.
	private const string StandInGh = """
		#!/usr/bin/env bash
		set -euo pipefail
		here="$(dirname "$0")"
		world="$here/world.json"
		{
			printf '%s\037' "$@"
			echo
		} >>"$here/calls.log"

		silent=false paginate=false filter="" method="" path="" body="" expected=""

		fail() {
			echo "stand-in gh: $1" >&2
			exit 1
		}
		refuse() {
			[[ "$silent" == true ]] || echo '{"message":"Refused","status":"403"}'
			echo "gh: Refused (HTTP 403)" >&2
			exit 1
		}
		disconnect() {
			echo "error connecting to api.github.com" >&2
			exit 1
		}
		ask() { jq -rc "$@" "$world"; }
		answer() {
			if [[ "$silent" == true ]]; then
				cat >/dev/null
			elif [[ -n "$filter" ]]; then
				jq -rc "($filter) | if . == null then \"\" else . end"
			else
				cat
			fi
		}
		record() {
			jq -cn --arg kind "$1" --argjson number "$2" --arg text "$3" --argjson failed "$4" \
				'{$kind, $number, $text, $failed}' >>"$here/writes.jsonl"
		}

		repo="$(ask .repo)"

		if [[ "${1:-} ${2:-}" == "pr list" ]]; then
			shift 2
			asked="" state=open base="" limit=30 fields=""
			while (($# > 0)); do
				(($# > 1)) || fail "pr list $1 needs a value"
				case "$1" in
					--repo) asked="$2" ;;
					--state) state="$2" ;;
					--base) base="$2" ;;
					--limit) limit="$2" ;;
					--json) fields="$2" ;;
					--jq) filter="$2" ;;
					*) fail "unknown option of pr list: $1" ;;
				esac
				shift 2
			done
			[[ "$asked" == "$repo" ]] || fail "pr list asks for the repository '$asked'"
			[[ -n "$fields" ]] || fail "pr list without --json"
			ask --arg state "$state" --arg base "$base" --argjson limit "$limit" --arg fields "$fields" '
				($fields | split(",")) as $names
				| [.pulls[].shown
					| select($state == "all" or (.state | ascii_downcase) == $state)
					| select($base == "" or .baseRefName == $base)][:$limit]
				| map(. as $pull | reduce $names[] as $name ({};
					if ($pull | has($name)) then .[$name] = $pull[$name] else error("unknown field: \($name)") end))' |
				answer
			exit
		fi

		[[ "${1:-}" == api ]] || fail "unknown call: $*"
		shift
		while (($# > 0)); do
			case "$1" in
				--silent) silent=true ;;
				--paginate) paginate=true ;;
				-X | --method | --jq | -f | --raw-field | -F | --field)
					(($# > 1)) || fail "api $1 needs a value"
					case "$1" in
						-X | --method) method="$2" ;;
						--jq) filter="$2" ;;
						*)
							value="${2#*=}"
							if [[ "$1" == -F || "$1" == --field ]] && [[ "$value" == @* ]]; then
								value="$(cat -- "${value#@}")" || fail "$1 can't read the file '${value#@}'"
							fi
							case "${2%%=*}" in
								body) body="$value" ;;
								expected_head_sha) expected="$value" ;;
								*) fail "unknown field of api: $2" ;;
							esac
							;;
					esac
					shift
					;;
				-*) fail "unknown option of api: $1" ;;
				*)
					[[ -z "$path" ]] || fail "api has two endpoints: $path and $1"
					path="$1"
					;;
			esac
			shift
		done
		if [[ -z "$method" ]]; then
			if [[ -n "$body$expected" ]]; then method=POST; else method=GET; fi
		fi
		[[ "$method" != GET || -z "$body$expected" ]] || fail "a GET with fields: $path"
		[[ "$path" != *\?* || "$path" =~ ^[^?]*\?per_page=[0-9]+$ ]] || fail "unknown query: $path"
		route="$method ${path%%\?*}"

		if [[ "$route" == "GET user" ]]; then
			lookup="$(ask .loginLookup)"
			[[ "$lookup" != Fails ]] || refuse
			[[ "$lookup" != PrintsNothing ]] || exit 0
			ask '{login, id: 7}' | answer
		elif [[ "$route" == "GET repos/$repo/compare/"* ]]; then
			comparison="$(ask --arg range "${route#"GET repos/$repo/compare/"}" '
				.main as $main | .pulls[] | select("\(.shown.headRefOid)...\($main)" == $range)
				| {ahead_by: .behind, behind_by: 7}')"
			[[ -n "$comparison" ]] || fail "unknown comparison: $route"
			answer <<<"$comparison"
		elif [[ "$route" =~ ^(GET|POST)\ repos/"$repo"/issues/([0-9]+)/comments$ ]]; then
			number="${BASH_REMATCH[2]}"
			pull="$(ask --argjson number "$number" '.pulls[] | select(.shown.number == $number)')"
			[[ -n "$pull" ]] || fail "unknown pull request: $route"
			if [[ "$method" == GET ]]; then
				reading="$(jq -r .reading <<<"$pull")"
				[[ "$reading" != Fails ]] || disconnect
				pages="$(jq '.comments | length' <<<"$pull")"
				for ((page = 0; page < pages; page++)); do
					jq -c --argjson page "$page" '.comments[$page]' <<<"$pull" | answer
					[[ "$reading" != FailsAfterFirstPage ]] || disconnect
					[[ "$paginate" == true ]] || break
				done
			else
				failed="$(jq .commentFails <<<"$pull")"
				record comment "$number" "$body" "$failed"
				[[ "$failed" != true ]] || refuse
				posted="$(ask --argjson number "$number" --arg body "$body" '
					{id: 900, user: {login}, body: $body} as $comment
					| (.pulls[] | select(.shown.number == $number) | .comments[-1]) += [$comment]')"
				printf '%s\n' "$posted" >"$world"
				jq -c '{id: 900, body: $body}' -n --arg body "$body" | answer
			fi
		elif [[ "$route" =~ ^PUT\ repos/"$repo"/pulls/([0-9]+)/update-branch$ ]]; then
			number="${BASH_REMATCH[1]}"
			failed="$(ask --argjson number "$number" '.pulls[] | select(.shown.number == $number) | .updateFails')"
			[[ -n "$failed" ]] || fail "unknown pull request: $route"
			record update "$number" "$expected" "$failed"
			[[ "$failed" != true ]] || refuse
			echo '{"message":"Updating pull request branch."}' | answer
		else
			fail "unknown call: api $route"
		fi
		""";

	// What the pull request's comments are in each row of the tests that name one, by page.
	private static readonly Dictionary<string, Comment[][]> EarlierComments = new(StringComparer.Ordinal)
	{
		["marker by a stranger"] = [[new("stranger", FirstBody)]],
		["marker by the repository's owner"] = [[new(Owner, FirstBody)]],
		["marker by a login that starts with the token's"] = [[new("pat-user-x", FirstBody)]],
		["marker by a login that ends with the token's"] = [[new("x-pat-user", FirstBody)]],
		["marker of an earlier head"] = [[new(TokenLogin, EarlierBody)]],
		["command with no marker"] = [[new(TokenLogin, "@dependabot rebase")]],
		["marker between two others"] =
			[[new("stranger", "First."), new(TokenLogin, FirstBody), new(TokenLogin, "Last.")]],
		["marker on the second page only"] = [[new("stranger", "First.")], [new(TokenLogin, FirstBody)]],
		["marker on the first of two pages"] = [[new(TokenLogin, FirstBody)], [new("stranger", "Last.")]],
	};

	private enum Lookup
	{
		Works,
		Fails,
		FailsAfterFirstPage,
		PrintsNothing,
	}

	[Theory]
	[InlineData(Dependabot, false)]
	[InlineData("dependabot[bot]", false)]
	[InlineData(Dependabot, true)]
	public async Task UpdateStep_BehindDependabotPullRequest_CommentsRebaseOnceAndNeverUpdatesIt(
		string author,
		bool withSecond)
	{
		// Arrange
		Pull first = new(11, FirstHead, author);
		Pull second = new(12, SecondHead, author) { Behind = 4 };
		using Scratch scratch = await StepAsync(withSecond ? [first, second] : [first]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		Write[] expected = [Commented(11, FirstBody), Commented(12, SecondBody)];
		run.ExitCode.Should().Be(0, run.All);
		scratch.Writes().Should().Equal(expected.Take(withSecond ? 2 : 1), run.All);
	}

	[Fact]
	public async Task UpdateStep_SecondRunOnTheSameHead_AddsNoComment()
	{
		// Arrange
		using Scratch scratch = await StepAsync([new(11, FirstHead, Dependabot)]);

		// Act
		Run first = await scratch.RunAsync();
		Write[] afterFirst = scratch.Writes();
		Run second = await scratch.RunAsync();

		// Assert
		first.ExitCode.Should().Be(0, first.All);
		afterFirst.Should().Equal([Commented(11, FirstBody)], first.All);
		second.ExitCode.Should().Be(0, second.All);
		scratch.Writes().Should().Equal([Commented(11, FirstBody)], second.All);
	}

	[Theory]
	[InlineData("marker by a stranger", true)]
	[InlineData("marker by the repository's owner", true)]
	[InlineData("marker by a login that starts with the token's", true)]
	[InlineData("marker by a login that ends with the token's", true)]
	[InlineData("marker of an earlier head", true)]
	[InlineData("command with no marker", true)]
	[InlineData("marker between two others", false)]
	[InlineData("marker on the second page only", false)]
	[InlineData("marker on the first of two pages", false)]
	public async Task UpdateStep_EarlierComments_SkipsOnlyAHeadMarkedByTheTokensOwnLogin(string row, bool comments)
	{
		// Arrange
		using Scratch scratch =
			await StepAsync([new(11, FirstHead, Dependabot) { Comments = EarlierComments[row] }]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		Write[] expected = comments ? [Commented(11, FirstBody)] : [];
		run.ExitCode.Should().Be(0, run.All);
		scratch.Writes().Should().Equal(expected, run.All);
	}

	[Theory]
	[InlineData("0 behind")]
	[InlineData("no auto-merge")]
	[InlineData("from a fork")]
	[InlineData("into release")]
	[InlineData("into main-next")]
	[InlineData("closed")]
	[InlineData("no pull request")]
	public async Task UpdateStep_DependabotPullRequestThatDoesNotQualify_IsLeftAlone(string row)
	{
		// Arrange
		Pull pull = new(11, FirstHead, Dependabot);
		Pull[] pulls = row switch
		{
			"0 behind" => [pull with { Behind = 0 }],
			"no auto-merge" => [pull with { AutoMerge = false }],
			"from a fork" => [pull with { FromFork = true }],
			"into release" => [pull with { Base = "release" }],
			"into main-next" => [pull with { Base = "main-next" }],
			"closed" => [pull with { State = "CLOSED" }],
			"no pull request" => [],
			_ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
		};
		using Scratch scratch = await StepAsync(pulls);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		run.ExitCode.Should().Be(0, run.All);
		scratch.Writes().Should().BeEmpty(run.All);
	}

	[Theory]
	[InlineData(true, "::warning::#11 is 2 behind main and Dependabot couldn't be asked to rebase it.")]
	[InlineData(false, "::warning::#12 is 5 behind main and Dependabot couldn't be asked to rebase it.")]
	public async Task UpdateStep_CommentFails_WarnsAndGoesOnToTheNextPullRequest(bool firstFails, string warning)
	{
		// Arrange
		using Scratch scratch = await StepAsync(
		[
			new(11, FirstHead, Dependabot) { Behind = 2, CommentFails = firstFails },
			new(12, SecondHead, Dependabot) { Behind = 5, CommentFails = !firstFails },
		]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		run.ExitCode.Should().Be(0, run.All);
		run.Warnings.Should().Equal(warning);
		scratch.Writes().Should().Equal(
			[Commented(11, FirstBody, failed: firstFails), Commented(12, SecondBody, failed: !firstFails)],
			run.All);
	}

	// Each head already has its marked comment. How the run ends isn't settled, so nothing here asserts it.
	[Theory]
	[InlineData("comments fail at once")]
	[InlineData("comments fail after the first page")]
	[InlineData("login fails")]
	[InlineData("login prints nothing")]
	public async Task UpdateStep_EarlierCommentsCannotBeRead_PostsNoComment(string row)
	{
		// Arrange
		Pull pull = new(11, FirstHead, Dependabot) { Comments = EarlierComments["marker on the second page only"] };
		(Lookup reading, Lookup login) = row switch
		{
			"comments fail at once" => (Lookup.Fails, Lookup.Works),
			"comments fail after the first page" => (Lookup.FailsAfterFirstPage, Lookup.Works),
			"login fails" => (Lookup.Works, Lookup.Fails),
			"login prints nothing" => (Lookup.Works, Lookup.PrintsNothing),
			_ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
		};
		string failing = login == Lookup.Works ? "repos/owner/app/issues/11/comments" : "user";
		using Scratch scratch = await StepAsync([pull with { Reading = reading }], login);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		scratch.Calls().Should().Contain(
			call => call.Split('\u001f').Any(argument => argument.Split('?')[0] == failing),
			"the run gets as far as the lookup that fails");
		scratch.Writes().Should().BeEmpty(run.All);
	}

	[Theory]
	[InlineData("false")]
	[InlineData("")]
	public async Task UpdateStep_WithoutThePat_CallsNothingAndLogsTheNotice(string hasPat)
	{
		// Arrange
		using Scratch scratch =
			await StepAsync([new(11, FirstHead, Dependabot), new(12, SecondHead, Owner)]);

		// Act
		Run run = await scratch.RunAsync(hasPat);

		// Assert
		run.ExitCode.Should().Be(0, run.All);
		run.All.Should().Be(Notice + "\n");
		scratch.Calls().Should().BeEmpty();
	}

	[Fact]
	public void Workflow_Token_IsThePatAndTheJobsOwnStaysReadOnly()
	{
		// Arrange
		// Neither a comment nor a blank line ends a block in YAML, so neither may end one here.
		string[] lines = [.. Workflow().Where(line =>
			!string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#', StringComparison.Ordinal))];

		// Act
		string[] secrets = Holding("secrets");
		string[] variables = [.. Holding("GH_TOKEN").Concat(Holding("HAS_PAT:")).Distinct()];
		string[] permissions = Holding("permissions");
		string[] granted = [.. lines.SkipWhile(line => line != "    permissions:").Skip(1)
			.TakeWhile(line => line.StartsWith("      ", StringComparison.Ordinal))];

		// Assert
		secrets.Should().Equal(
			"          HAS_PAT: ${{ secrets.RELEASE_PR_PAT != '' }}",
			"          GH_TOKEN: ${{ secrets.RELEASE_PR_PAT || secrets.GITHUB_TOKEN }}");
		variables.Should().BeEquivalentTo(secrets);
		permissions.Should().Equal("permissions: {}", "    permissions:");
		granted.Should().BeEquivalentTo("      pull-requests: read", "      contents: read");

		string[] Holding(string text) => [.. lines.Where(line => line.Contains(text, StringComparison.Ordinal))];
	}

	[Theory]
	[InlineData(Owner, "main", false)]
	[InlineData("dependabot-fan", "main", false)]
	[InlineData(Owner, "release", false)]
	[InlineData(Owner, "main", true)]
	public async Task UpdateStep_BehindPullRequestByAnotherAuthor_IsUpdatedWithoutAComment(
		string author,
		string into,
		bool besideDependabots)
	{
		// Arrange
		Pull another = new(11, FirstHead, author) { Base = into };
		Pull dependabots = new(12, SecondHead, Dependabot);
		using Scratch scratch = await StepAsync(besideDependabots ? [another, dependabots] : [another]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		Write[] expected = [Updated(11, FirstHead), Commented(12, SecondBody)];
		run.ExitCode.Should().Be(0, run.All);
		scratch.Writes().Should().Equal(expected.Take(besideDependabots ? 2 : 1), run.All);
	}

	[Theory]
	[InlineData("factory/docs/workshop.md")]
	[InlineData(".github/workflows/update-branches.yml")]
	public void Documents_DependabotsPullRequests_SayTheyAreAskedToRebase(string file)
	{
		ArgumentNullException.ThrowIfNull(file);

		// Arrange
		const string Paragraph = """
			`update-branches.yml` reads `RELEASE_PR_PAT` too. `main` takes only up-to-date branches, and every merge leaves
			the other open pull requests behind, so on each push to `main` it goes through every open pull request that has
			auto-merge armed and is behind. It updates the branch, pinned to its head, except on Dependabot's: on those into
			`main` it comments `@dependabot rebase`, once per head, so Dependabot keeps managing them. Arming auto-merge on a
			pull request a person merges, such as a manual job's, then means "keep this current and merge it". It leaves
			forks' pull requests alone, and without the PAT it only logs a notice, since a branch updated with `GITHUB_TOKEN`
			starts no CI and Dependabot takes commands from a person, not from `GITHUB_TOKEN`.
			""";
		const string HeaderEnd = """
			Dependabot's pull requests are never updated here: on one into main this comments "@dependabot rebase", once per
			head, so Dependabot keeps managing it. Pull requests from forks are left alone.
			""";
		string text = Read(file);

		// Act
		string whole = Flat(text.Replace("#", "", StringComparison.Ordinal));
		string[] paragraphs = [.. text.Split("\n\n").Select(Flat)
			.Where(paragraph => paragraph.Contains("`update-branches.yml`", StringComparison.Ordinal))];
		string header = Flat(text.Split("\n\"on\":\n")[0].Replace("#", "", StringComparison.Ordinal));

		// Assert
		if (file.EndsWith(".md", StringComparison.Ordinal))
		{
			paragraphs.Should().Equal(Flat(Paragraph));
			whole.Should().NotContain("It leaves Dependabot's pull requests and forks' alone");
		}
		else
		{
			header.Should().EndWith(Flat(HeaderEnd));
			header[..^Flat(HeaderEnd).Length].Should().NotContain("Dependabot", "nothing before it says otherwise");
			whole.Should().NotContain("Dependabot's pull requests are left alone: Dependabot rebases its own.");
		}
	}

	[Theory]
	[InlineData("no auto-merge")]
	[InlineData("from a fork")]
	[InlineData("0 behind")]
	public async Task UpdateStep_PullRequestByAnotherAuthorThatDoesNotQualify_IsLeftAlone(string row)
	{
		// Arrange
		Pull pull = new(11, FirstHead, Owner);
		pull = row switch
		{
			"no auto-merge" => pull with { AutoMerge = false },
			"from a fork" => pull with { FromFork = true },
			"0 behind" => pull with { Behind = 0 },
			_ => throw new ArgumentOutOfRangeException(nameof(row), row, "No such row."),
		};
		using Scratch scratch = await StepAsync([pull]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		run.ExitCode.Should().Be(0, run.All);
		scratch.Writes().Should().BeEmpty(run.All);
	}

	[Theory]
	[InlineData(
		true,
		"::warning::#11 is 2 behind main and couldn't be updated (a conflict, or its head moved).")]
	[InlineData(
		false,
		"::warning::#12 is 5 behind main and couldn't be updated (a conflict, or its head moved).")]
	public async Task UpdateStep_UpdateFails_WarnsAndGoesOnToTheNextPullRequest(bool failsFirst, string warning)
	{
		// Arrange
		Pull first = new(11, FirstHead, failsFirst ? Owner : Dependabot) { Behind = 2, UpdateFails = true };
		Pull second = new(12, SecondHead, failsFirst ? Dependabot : Owner) { Behind = 5, UpdateFails = true };
		using Scratch scratch = await StepAsync([first, second]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		Write[] expected = failsFirst
			? [Updated(11, FirstHead, failed: true), Commented(12, SecondBody)]
			: [Commented(11, FirstBody), Updated(12, SecondHead, failed: true)];
		run.ExitCode.Should().Be(0, run.All);
		run.Warnings.Should().Equal(warning);
		scratch.Writes().Should().Equal(expected, run.All);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task UpdateStep_OneOfTwoHeadsAlreadyAsked_CommentsOnlyOnTheOther(bool firstAsked)
	{
		// Arrange
		using Scratch scratch = await StepAsync(
		[
			new(11, FirstHead, Dependabot) { Comments = firstAsked ? [[new(TokenLogin, FirstBody)]] : [[]] },
			new(12, SecondHead, Dependabot) { Comments = firstAsked ? [[]] : [[new(TokenLogin, SecondBody)]] },
		]);

		// Act
		Run run = await scratch.RunAsync();

		// Assert
		run.ExitCode.Should().Be(0, run.All);
		scratch.Writes().Should().Equal(
			[firstAsked ? Commented(12, SecondBody) : Commented(11, FirstBody)],
			run.All);
	}

	private static Write Commented(int number, string body, bool failed = false) => new("comment", number, body, failed);

	private static Write Updated(int number, string head, bool failed = false) => new("update", number, head, failed);

	private static string Read(string file) =>
		File.ReadAllText(Path.Combine(RepositoryRoot.Find(), file)).ReplaceLineEndings("\n");

	private static string Flat(string text) => Spaces().Replace(text, " ").Trim();

	private static string[] Workflow() => Read(".github/workflows/update-branches.yml").Split('\n');

	// The step's script as the runner hands it to bash: the lines under its "run: |" without the block's indent.
	private static string Script()
	{
		string[] step = [.. Workflow()
			.SkipWhile(line => line != "      - name: Update each behind pull request with auto-merge armed").Skip(1)
			.TakeWhile(line => !line.StartsWith("      - ", StringComparison.Ordinal))];
		string[] script = [.. step.SkipWhile(line => line != "        run: |").Skip(1)
			.TakeWhile(line => line.Length == 0 || line.StartsWith("          ", StringComparison.Ordinal))
			.Select(line => line.Length == 0 ? "" : line[10..])];
		script.Should().NotBeEmpty("the workflow should have the step with its script");
		return string.Join('\n', script);
	}

	// A scratch folder with the step's script and the stand-in gh, which knows these pull requests.
	private static async Task<Scratch> StepAsync(Pull[] pulls, Lookup login = Lookup.Works)
	{
		JsonObject world = new()
		{
			["repo"] = "owner/app",
			["main"] = MainHead,
			["login"] = TokenLogin,
			["loginLookup"] = login.ToString(),
			["pulls"] = new JsonArray([.. pulls.Select(pull => pull.ToJson())]),
		};
		Scratch scratch = new();
		await scratch.WriteAsync("step.sh", Script());
		await scratch.WriteAsync("bin/gh", StandInGh + "\n");
		await scratch.WriteAsync("bin/world.json", world.ToJsonString());
		return scratch;
	}

	private sealed record Comment(string Author, string Body);

	private sealed record Write(string Kind, int Number, string Text, bool Failed);

	// A pull request that qualifies, 1 commit behind, unless a test says otherwise.
	private sealed record Pull(int Number, string Head, string Author)
	{
		public int Behind { get; init; } = 1;

		public string Base { get; init; } = "main";

		public string State { get; init; } = "OPEN";

		public bool AutoMerge { get; init; } = true;

		public bool FromFork { get; init; }

		public Comment[][] Comments { get; init; } = [[]];

		public Lookup Reading { get; init; }

		public bool CommentFails { get; init; }

		public bool UpdateFails { get; init; }

		// "shown" holds the fields `gh pr list --json` may name.
		public JsonObject ToJson() => new JsonObject
		{
			["shown"] = new JsonObject
			{
				["number"] = Number,
				["headRefOid"] = Head,
				["baseRefName"] = Base,
				["state"] = State,
				["isCrossRepository"] = FromFork,
				["autoMergeRequest"] = AutoMerge ? new JsonObject { ["mergeMethod"] = "SQUASH" } : null,
				["author"] = new JsonObject { ["login"] = Author },
			},
			["behind"] = Behind,
			["comments"] = new JsonArray([.. Comments.Select(page => new JsonArray([.. page.Select(ToJson)]))]),
			["reading"] = Reading.ToString(),
			["commentFails"] = CommentFails,
			["updateFails"] = UpdateFails,
		};

		private static JsonObject ToJson(Comment comment) => new JsonObject
		{
			["id"] = 1,
			["user"] = new JsonObject { ["login"] = comment.Author },
			["body"] = comment.Body,
		};
	}

	private sealed record Run(int ExitCode, string Output, string Errors)
	{
		public string All => Output + Errors;

		public string[] Warnings =>
			[.. All.Split('\n').Where(line => line.Contains("::warning::", StringComparison.Ordinal))];
	}

	// A folder of its own for one test, removed with it: the script, and the stand-in gh in bin, first on PATH.
	private sealed class Scratch : IDisposable
	{
		private readonly string _root = Directory.CreateTempSubdirectory("update-branches-test-").FullName;

		public async Task WriteAsync(string path, string text)
		{
			string file = Path.Combine(_root, path);
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllTextAsync(file, text, TestContext.Current.CancellationToken);
		}

		public string[] Calls() => Recorded("calls.log");

		// Every comment and update asked for so far, in order, those that failed too.
		public Write[] Writes() => [.. Recorded("writes.jsonl").Select(line => JsonNode.Parse(line)!).Select(write =>
			new Write(
				write["kind"]!.GetValue<string>(),
				write["number"]!.GetValue<int>(),
				write["text"]!.GetValue<string>(),
				write["failed"]!.GetValue<bool>()))];

		public async Task<Run> RunAsync(string hasPat = "true")
		{
			CancellationToken cancellationToken = TestContext.Current.CancellationToken;
			ProcessStartInfo start = new("bash", ["-c", "chmod +x bin/gh && exec bash -e step.sh"])
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				WorkingDirectory = _root,
			};
			start.Environment["PATH"] =
				Path.Combine(_root, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
			start.Environment["HAS_PAT"] = hasPat;
			start.Environment["GH_TOKEN"] = "stand-in";
			start.Environment["REPO"] = "owner/app";
			start.Environment["MAIN_SHA"] = MainHead;
			using Process process =
				Process.Start(start) ?? throw new InvalidOperationException("bash didn't start.");
			Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			Task<string> errors = process.StandardError.ReadToEndAsync(cancellationToken);
			await process.WaitForExitAsync(cancellationToken);
			return new Run(process.ExitCode, await output, await errors);
		}

		public void Dispose() => Directory.Delete(_root, recursive: true);

		private string[] Recorded(string file)
		{
			string path = Path.Combine(_root, "bin", file);
			return File.Exists(path) ? File.ReadAllLines(path) : [];
		}
	}

	[GeneratedRegex(@"\s+")]
	private static partial Regex Spaces();
}
