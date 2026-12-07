namespace Workshop.Tests.Unit.Agents;

// The orchestrator merges pull requests and moves jobs, so only a person may start it: Claude must never load it on its
// own initiative.
public sealed class WorkshopSkillTests
{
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
}
