namespace Workshop.Tests.Unit.Agents;

// The agents are prompts, so their wording isn't tested; their privileges are. Intake reads untrusted issue text, and the
// reviewers and approver read a diff built from it, so none of them may gain a shell or a way to write files.
public sealed class AgentFilesTests
{
	[Theory]
	[InlineData("workshop-intake", "fable", "Read, Grep, Glob")]
	[InlineData("workshop-spec-writer", "opus", "Read, Grep, Glob, Write")]
	[InlineData("workshop-builder", "opus", "Read, Grep, Glob, Edit, Write, Bash")]
	[InlineData("workshop-reviewer-code", "sonnet", "Read, Grep, Glob")]
	[InlineData("workshop-reviewer-security", "opus", "Read, Grep, Glob")]
	[InlineData("workshop-approver", "opus", "Read, Grep, Glob")]
	public void Frontmatter_Agent_HasItsModelAndOnlyItsTools(string name, string model, string tools)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", $"{name}.md");

		// Act
		Dictionary<string, string> frontmatter = Frontmatter.Read(path);

		// Assert
		frontmatter.Should().Contain("name", name).And.Contain("model", model).And.Contain("tools", tools);
		frontmatter.Should().ContainKey("description").And.NotContainKey("disallowedTools").And.NotContainKey("mcpServers");
	}
}
