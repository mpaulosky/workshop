// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     QualityReviewSkillTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository.Agents;

// A quality review spawns agents and opens pull requests, so only a person may start it.
public sealed class QualityReviewSkillTests
{
	private static readonly string SkillPath =
		Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "quality-review", "SKILL.md");

	[Fact]
	public void Frontmatter_QualityReviewSkill_RunsOnlyWhenAPersonTypesIt()
	{
		// Arrange

		// Act
		Dictionary<string, string> frontmatter = Frontmatter.Read(SkillPath);

		// Assert
		frontmatter.Should().Contain("name", "quality-review").And.Contain("disable-model-invocation", "true");
		frontmatter.Should().ContainKey("description").And.ContainKey("argument-hint");
	}

	// A replay that can read what came after its step has the answer in front of it, and proves nothing.
	[Fact]
	public void Body_ReplayingAPastJob_HidesTheFilesWrittenAfterTheStep()
	{
		// Arrange

		// Act
		string skill = File.ReadAllText(SkillPath);

		// Assert
		skill.Should().Contain("which files it may not read").And.Contain("`approval.json`").And.Contain("`rounds/`");
	}
}
