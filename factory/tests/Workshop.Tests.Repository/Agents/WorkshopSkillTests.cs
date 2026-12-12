// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorkshopSkillTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Text.RegularExpressions;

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
		string skill = ReadSkill();

		// Act
		string escalate = Between(skill, "3. `escalate`:", "4. `approve`:");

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

	// main takes only up-to-date branches, so a busy main can refuse a merge again and again: the loop back must end.
	[Fact]
	public void Body_MergeRefusedAsOutOfDate_BringsTheBranchUpAtMostThreeTimesThenEscalates()
	{
		// Arrange
		string skill = ReadSkill();

		// Act
		string merge = Between(skill, "3. `job.cs merge <n>`.", "4. `MERGED`:");

		// Assert
		merge.Should().Contain("go back to step 7.4.1").And.Contain("at most 3 times")
			.And.Contain("job.cs move <n> escalated --note \"main keeps moving\"");
	}

	// A background wait that ran a script could change a job while another step runs.
	[Fact]
	public void Body_BackgroundWaits_CallOnlyGh()
	{
		// Arrange
		string skill = ReadSkill();

		// Act
		string blogWait = Between(skill, "4. `MERGED`:", "If it exits 1");

		// Assert
		skill.Should().Contain("only ever call `gh`, never a script");
		blogWait.Should().Contain("gh pr list --state merged").And.NotContain("dotnet");
	}

	private static string ReadSkill()
	{
		string text = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "workshop", "SKILL.md"));
		return Regex.Replace(text, @"\s+", " ");
	}

	// The text from the first <start> to the next <end> after it, so an assertion holds for one step, not the file.
	private static string Between(string text, string start, string end)
	{
		int from = text.IndexOf(start, StringComparison.Ordinal);
		from.Should().BeGreaterThanOrEqualTo(0, $"the skill should have {start}");
		int to = text.IndexOf(end, from, StringComparison.Ordinal);
		to.Should().BeGreaterThan(from, $"the skill should have {end} after {start}");
		return text[from..to];
	}
}
