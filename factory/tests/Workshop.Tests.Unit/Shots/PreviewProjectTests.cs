// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PreviewProjectTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public class PreviewProjectTests
{
	[Fact]
	public void AppProject_ThisRepository_NamesAProjectTheSkillStartsToo()
	{
		// Arrange
		string root = RepositoryRoot.Find();

		// Act
		string skill = File.ReadAllText(Path.Combine(root, ".claude", "skills", "workshop", "SKILL.md"));

		// Assert
		File.Exists(Path.Combine(root, ShootCli.AppProject, "UI.Preview.csproj")).Should().BeTrue();
		skill.Should().Contain($".worktrees/<n>/{ShootCli.AppProject}", "the UX reviewer looks at the same app as shoot.cs");
	}
}
