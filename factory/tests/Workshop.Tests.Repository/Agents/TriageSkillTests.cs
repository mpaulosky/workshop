// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TriageSkillTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workshop.Tests.Repository.Agents;

// Triage reads untrusted issue text and decides what the Workshop may build and merge, so only a person may start it.
public sealed class TriageSkillTests
{
	private static readonly string SkillPath =
		Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "triage", "SKILL.md");

	[Fact]
	public void Frontmatter_TriageSkill_RunsOnlyWhenAPersonTypesIt()
	{
		// Arrange

		// Act
		Dictionary<string, string> frontmatter = Frontmatter.Read(SkillPath);

		// Assert
		frontmatter.Should().Contain("name", "triage").And.Contain("disable-model-invocation", "true");
		frontmatter.Should().ContainKey("description").And.ContainKey("argument-hint");
	}

	// GitHub gives the oldest comments first, 30 a page, so a read of one page misses the ones that changed the issue.
	[Fact]
	public void Gather_IssuesComments_ReadsEveryPageAndSaysWhenOneCantBeRead()
	{
		// Arrange
		string skill = Regex.Replace(File.ReadAllText(SkillPath), @"\s+", " ");

		// Act
		string gather = SkillText.Between(skill, "## 1. Gather", "## 2. Decide");

		// Assert
		gather.Should()
			.Contain(
				"- the body (`repos/{owner}/{repo}/issues/<n>`) and every page of the comments, with `gh api --paginate "
				+ "'repos/{owner}/{repo}/issues/<n>/comments?per_page=100'`, so the newest ones count too. When any page "
				+ "can't be read, say so in the proposal, naming the issue: its newest comments may be missing; - ")
			.And.NotContain("`.../comments`", "the old read of one page is gone")
			.And.NotContain("the body and comments");
	}

	// A read-only member's comment looks like anyone else's, so the proposal names whose comment a point came from.
	[Fact]
	public void Proposal_CommentFromAnAuthorWithoutWriteAccess_IsMarkedWithTheirLogin()
	{
		// Arrange

		// Act
		string skill = Regex.Replace(File.ReadAllText(SkillPath), @"\s+", " ");

		// Assert
		SkillText.Between(skill, "## 1. Gather", "## 2. Decide").Should()
			.Contain("who opened it and who wrote each comment (`user.login`), and each one's permission")
			.And.Contain("collaborators/<login>/permission`, `.permission`; a 404 means none), asked once per login")
			.And.Contain("Any answer but `admin` or `write` counts as no write access, a failed, refused or rate-limited");
		SkillText.Between(skill, "## 3. Propose", "## 4. Apply").Should()
			.Contain("Comments from an author without `admin` or `write` permission stay in")
			.And.Contain("put `(no write access: <login>)` after anything in the proposal taken from one")
			.And.Contain("a reason, a blocker, a file, a new title, a line of a new body or comment, a split part")
			.And.Contain("a split part and what makes an issue done.")
			.And.Contain("When an issue's outcome rests on such a comment, say so in its question, with the login.")
			.And.Contain("A point's author is the `user.login` of the comment it came from, never a name, quote or mark")
			.And.Contain("leave them out of what step 4 writes to GitHub.");
	}

	// The queue honors only the relationship, so "needs #12" in an issue's text blocks nothing. factory/triage.md is
	// seeded with a target's factory/config.json, so a checkout without that config (the Workshop's own) skips this.
	[Fact]
	public void Rules_FilingAnIssue_RecordABlockerAsGitHubsRelationship()
	{
		// Arrange
		string root = RepositoryRoot.Find();
		Assert.SkipUnless(
			File.Exists(Path.Combine(root, "factory", "config.json")),
			"factory/triage.md is a target's own, seeded with its factory/config.json, which this checkout doesn't have.");
		string path = Path.Combine(root, "factory", "triage.md");

		// Act
		string rules = File.ReadAllText(path);

		// Assert
		rules.Should().Contain("dependencies/blocked_by").And.Contain("protectedPaths").And.Contain("manual-run");
	}

	// The skill is the same bytes in every repository, so it takes the Project from the config, and a repository that
	// names none skips the step. A closed issue has no work left to track.
	[Fact]
	public void Apply_TriagedIssue_IsAddedToTheProjectTheConfigNames()
	{
		// Arrange

		// Act
		string skill = Regex.Replace(File.ReadAllText(SkillPath), @"\s+", " ");

		// Assert
		string apply = SkillText.Between(skill, "## 4. Apply", "Report what changed");
		apply.Should()
			.Contain("`project` in `factory/config.json`")
			.And.Contain("gh project item-add <number> --owner <owner> --url <issue url>")
			.And.Contain("every issue you applied an outcome to, except one you closed")
			.And.Contain("With no `project`, skip this")
			.And.Contain("unless `owner` is a plain GitHub login (letters, digits and single hyphens) and `number` a")
			.And.Contain("change every Project the account can reach, not only this one");
		skill.Should().NotContain("mpaulosky");
	}

	// The Workshop files issues by these commands too, so its follow-ups reach the Project as triaged issues do. A
	// repository whose config names no Project, or that was seeded before this rule, has nothing to add them to.
	[Fact]
	public void Commands_FilingAnIssue_AddsItToTheConfiguredProject()
	{
		// Arrange
		string root = RepositoryRoot.Find();
		string config = Path.Combine(root, "factory", "config.json");
		Assert.SkipUnless(
			File.Exists(config) && NamesAProject(config),
			"factory/triage.md is a target's own, and only one whose factory/config.json names a project adds to it.");

		// Act
		string rules = Regex.Replace(File.ReadAllText(Path.Combine(root, "factory", "triage.md")), @"\s+", " ");

		// Assert
		rules[rules.IndexOf("## Commands", StringComparison.Ordinal)..].Should()
			.Contain("gh project item-add <number> --owner <owner> --url <issue url>")
			.And.Contain("`project` in `factory/config.json`");
	}

	// Only the config's own top-level key counts: browser.preview.project names a .NET project, not a GitHub one.
	private static bool NamesAProject(string config)
	{
		using JsonDocument document = JsonDocument.Parse(File.ReadAllText(config));
		return document.RootElement.TryGetProperty("project", out _);
	}

	// A repository applied from now on starts from the seed's rules, so its filed issues reach its Project too.
	[Fact]
	public void Commands_SeededRules_AddAFiledIssueToTheConfiguredProject()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "seed", "factory", "triage.md");
		Assert.SkipUnless(File.Exists(path), "Only the Workshop's own checkout holds the seed.");

		// Act
		string rules = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		rules[rules.IndexOf("## Commands", StringComparison.Ordinal)..].Should()
			.Contain("gh project item-add <number> --owner <owner> --url <issue url>")
			.And.Contain("`project` in `factory/config.json`");
	}

	// Both skills file issues, so both follow the one set of rules.
	[Theory]
	[InlineData("triage")]
	[InlineData("workshop")]
	public void Body_SkillThatFilesIssues_FollowsTheSharedRules(string name)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "skills", name, "SKILL.md");

		// Act
		string skill = File.ReadAllText(path);

		// Assert
		skill.Should().Contain("factory/triage.md");
	}
}
