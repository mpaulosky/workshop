// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     QualityReviewSkillTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Text.RegularExpressions;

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

	// The approver judges a leftover by what the issue asks for, and takes the issue only with the line that says who
	// opened it, so a replay without either escalates where the real run didn't. The real run's step is read too: the
	// replay follows its rule, so the two have to say the same.
	[Fact]
	public void Body_ReplayingAnApprover_GivesItTheIssuesTextAndTheOpenedByLine()
	{
		// Arrange
		string replaySkill = Regex.Replace(File.ReadAllText(SkillPath), @"\s+", " ");
		string workshopPath = Path.Combine(RepositoryRoot.Find(), ".claude", "skills", "workshop", "SKILL.md");
		string workshop = Regex.Replace(File.ReadAllText(workshopPath), @"\s+", " ");

		// Act
		string replay = SkillText.Between(
			SkillText.Between(replaySkill, "## 3. Prove the fix on past jobs", "## 4. Report and ask"),
			"3. Spawn one agent per job and version.",
			"4. Compare each pair");
		string realRun = SkillText.Between(
			workshop,
			"Ask for the permission of the issue's author afresh too",
			"Right before each spawn of the approver, write the open follow-ups");

		// Assert
		replay.Should().Contain(
			"Give a replayed approver the issue too, as step 7.1 of `/workshop` does: the line `Opened by <login>, "
			+ "permission <value>` before `<issue>`, then the issue's number, title, body and trusted comments between "
			+ "`<issue>` and `</issue>`, leaving out the comments the Workshop posted itself, by that step's rule. Without "
			+ "them it can't tell what the issue asks for, and may escalate where the real run wouldn't.");
		realRun.Should()
			.Contain("put the line `Opened by <login>, permission <value>` before `<issue>`")
			.And.Contain(
				"Leave out the trusted comments the Workshop posted itself too, since they're the job's own account and "
				+ "not what the issue asks for: one whose first line is exactly `Workshop: a comment from the run.`, and "
				+ "one that is a single line starting with `Workshop: <Stage> (Round` or `Workshop: <Stage> →`, `<Stage>` "
				+ "being a Stage's name.");
	}
}
