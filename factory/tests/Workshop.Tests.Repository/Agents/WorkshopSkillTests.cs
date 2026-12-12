// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorkshopSkillTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository.Agents;

// The orchestrator merges pull requests and moves jobs, so only a person may start it: Claude must never load it on its
// own initiative.
public sealed class WorkshopSkillTests
{
	// An escalated job waits on a person, who reviews a pull request only once it's out of draft.
	[Fact]
	public void Body_EscalatingAJob_MarksThePullRequestReady()
	{
		// Arrange
		string skill = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "workshop", "SKILL.md"));
		int start = skill.IndexOf("3. `escalate`:", StringComparison.Ordinal);

		// Act
		string escalate = skill[start..skill.IndexOf("4. `approve`:", start, StringComparison.Ordinal)];

		// Assert
		escalate.Should().Contain("gh pr ready").And.Contain("ready_for_review");
	}

	[Fact]
	public void Frontmatter_WorkshopSkill_RunsOnlyWhenAPersonTypesIt()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "workshop", "SKILL.md");

		// Act
		Dictionary<string, string> frontmatter = Frontmatter.Read(path);

		// Assert
		frontmatter.Should().Contain("name", "workshop").And.Contain("disable-model-invocation", "true");
		frontmatter.Should().ContainKey("description").And.ContainKey("argument-hint");
	}

	// The person and the reviewers check a job's pull request against its spec, so the template keeps the criteria in it.
	[Fact]
	public void Body_OpeningAPullRequest_WritesThePrTemplateWithTheSpecsCriteria()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "workshop", "SKILL.md");

		// Act
		string skill = File.ReadAllText(path);

		// Assert
		skill.Should().Contain("mattpocock-skills:pr")
			.And.Contain("## Summary").And.Contain("## Evidence").And.Contain("## Merge Danger")
			.And.Contain("acceptance criterion").And.Contain("Closes #<n>");
	}
}
