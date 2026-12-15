// Tests the blog post release.yml's docs job writes for a Release of the milestone cadence, whose body names its
// pull requests on an "Included PRs:" line, on made-up pull requests. tests/release.test.sh runs it, and it exits 1
// on a failure.
#:include ../.github/scripts/Gh.cs
#:include ../.github/scripts/HtmlEntities.cs
#:include ../.github/scripts/ReleasePost.cs
#:property PublishAot=false
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Baseline;

var failures = 0;
void Check(string name, bool passed)
{
	if (!passed)
	{
		failures++;
		Console.Error.WriteLine($"FAIL: {name}");
	}
}

var root = Directory.CreateTempSubdirectory("release-post-test").FullName;
try
{
	var gh = new FakeGitHub();
	var log = TextWriter.Null;
	var blogs = Path.Combine(root, "docs", "blogs");

	// A Release of three PRs, as a milestone's close publishes.
	ReleasePost.WritePost(gh, 12, "v0.3.0", root, log: log);
	var post = File.ReadAllText(
			Path.Combine(blogs, "2026-12-12-pr-12-release-v0-3-0-first-milestone.md"));
	Check("the post lists every PR", ReleasePost.Section(post, "Pull requests") is var listed
			&& listed.Contains("#10") && listed.Contains("#11") && listed.Contains("#12"));
	var danger = ReleasePost.Section(post, "Before you reapply");
	Check("Before you reapply gives each PR's Merge Danger",
			danger.Contains("Set `browser.preview` before reapplying.") && danger.Contains("Detail"));
	Check("Before you reapply leaves out a PR without one", !danger.Contains("#11"));
	Check("a Merge Danger stops at the next section", !danger.Contains("ignored"));
	Check("a file several PRs changed is listed once, its lines summed",
			post.Split("src/shared.cs").Length == 2 && post.Contains("`src/shared.cs` (+3 / -1)"));
	var summary = "v0.3.0 releases #10, #11, #12.";
	Check("the front matter's summary names the PRs", post.Contains($"summary: \"{summary}\""));
	Check("a card without an AI summary still has an excerpt", ReleasePost.PostExcerpt(post, summary).Length > 0);

	// A milestone with one PR still gets the release post.
	ReleasePost.WritePost(gh, 13, "v0.3.1", root, log: log);
	var single = File.ReadAllText(Directory.GetFiles(blogs, "*-pr-13-*.md").Single());
	Check("a Release of one included PR has Before you reapply", single.Contains("## Before you reapply"));

	// A Release of the merge cadence names no PRs, so its post is the PR's own.
	ReleasePost.WritePost(gh, 9, "v0.2.66", root, log: log);
	var own = File.ReadAllText(Directory.GetFiles(blogs, "*-pr-9-*.md").Single());
	Check("a merge Release's post is its PR's",
			!own.Contains("## Before you reapply") && own.Contains("## PR description"));

	// With an API key, the summary's prompt has every PR's changes, and the summary leads the post.
	var prompts = new List<string>();
	byte[] Answer(SummaryRequest request, int timeout)
	{
		prompts.Add(JsonNode.Parse(request.Data)!["messages"]![0]!["content"]!.GetValue<string>());
		return """{"content": [{"type": "text", "text": "The milestone in brief."}]}"""u8.ToArray();
	}
	var summed = Path.Combine(root, "summed");
	ReleasePost.WritePost(gh, 12, "v0.3.0", summed, apiKey: "key", urlopen: Answer, log: log);
	Check("the summary's prompt has every PR's changes", prompts.Count == 1
			&& prompts[0].Contains("+patch of 10") && prompts[0].Contains("+patch of 11")
			&& prompts[0].Contains("+patch of 12"));
	Check("the post has the AI summary", File.ReadAllText(Directory.GetFiles(Path.Combine(summed, "docs", "blogs"),
			"*-pr-12-*.md").Single()).Contains("The milestone in brief."));

	// The Releases table names a milestone's Release by its title.
	ReleasePost.UpdateTables("o/r", gh, root, log: log);
	Check("the Releases table titles a milestone's Release with it",
			File.ReadAllText(Path.Combine(root, "README.md")).Contains("Release v0.3.0: First milestone"));

	Check("IncludedPrsOf reads the line",
			string.Join(",", ReleasePost.IncludedPrsOf(gh.Releases()[0])) == "10,11,12");
	Check("IncludedPrsOf is empty without one", ReleasePost.IncludedPrsOf(gh.Releases()[2]).Count == 0);
	Check("MergeDangerOf skips a heading in code",
			ReleasePost.MergeDangerOf("## A\n```\n## Merge Danger\nx\n```\n") == "");
}
finally
{
	Directory.Delete(root, recursive: true);
}

Console.WriteLine(failures == 0 ? "release_post.test.cs passed" : $"release_post.test.cs: {failures} failed");
return failures == 0 ? 0 : 1;

sealed class FakeGitHub : IReleaseGitHub
{
	static JsonNode Pr(long number, string title, string body) => new JsonObject
	{
		["number"] = number,
		["title"] = title,
		["html_url"] = $"https://github.com/o/r/pull/{number}",
		["merged_at"] = $"2026-12-{number:00}T00:00:00Z",
		["user"] = new JsonObject { ["login"] = "someone" },
		["body"] = body,
	};

	public JsonNode? Pull(long number) => number switch
	{
		10 => Pr(10, "feat(a): Add A", "## Summary\n\nA.\n\n## Merge Danger\n\n**Door:** two-way\n\n"
				+ "Set `browser.preview` before reapplying.\n"),
		11 => Pr(11, "fix(b): Fix B", "## Summary\n\nB only.\n"),
		12 => Pr(12, "docs: C", "## Summary\n\nC\n\n## Merge Danger\n\n**Door:** two-way\n\n### Detail\n\nnone\n"
				+ "## Other\nignored\n"),
		13 => Pr(13, "fix(d): Fix D", "## Merge Danger\n\n**Door:** two-way\n"),
		_ => Pr(number, "fix(e): Fix E", "Fix E's body."),
	};

	public string PullTitle(BigInteger number) => Pull((long)number)!["title"]!.GetValue<string>();

	public List<JsonNode?> Commits(long number) =>
			[new JsonObject { ["commit"] = new JsonObject { ["message"] = $"Commit of {number}" } }];

	public List<JsonNode?> Files(long number) =>
	[
		new JsonObject
		{
			["filename"] = "src/shared.cs", ["status"] = "modified", ["additions"] = 1, ["deletions"] = number == 11 ? 1 : 0,
		},
		new JsonObject
		{
			["filename"] = $"src/only{number}.cs", ["status"] = "added", ["additions"] = 1, ["deletions"] = 0,
			["patch"] = $"+patch of {number}",
		},
	];

	public List<JsonNode?> Releases() =>
	[
		Release("v0.3.0", "Release v0.3.0: First milestone",
				"Source PR: #12\nIncluded PRs: #10, #11, #12\n\n* feat(a) by @someone"),
		Release("v0.3.1", "Release v0.3.1: Second milestone", "Source PR: #13\nIncluded PRs: #13\n"),
		Release("v0.2.66", "Release v0.2.66", "Source PR: #9\n"),
	];

	static JsonNode Release(string tag, string name, string body) =>
			JsonNode.Parse(JsonSerializer.Serialize(new Dictionary<string, object>
			{
				["tag_name"] = tag,
				["name"] = name,
				["published_at"] = "2026-12-14T00:00:00Z",
				["draft"] = false,
				["body"] = body,
			}))!;
}
