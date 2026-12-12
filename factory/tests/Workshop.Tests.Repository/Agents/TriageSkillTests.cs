// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TriageSkillTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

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

	// The queue honors only the relationship, so "needs #12" in an issue's text blocks nothing.
	[Fact]
	public void Rules_FilingAnIssue_RecordABlockerAsGitHubsRelationship()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "triage.md");

		// Act
		string rules = File.ReadAllText(path);

		// Assert
		rules.Should().Contain("dependencies/blocked_by").And.Contain("protectedPaths").And.Contain("manual-run");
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
