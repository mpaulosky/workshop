// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PreviewProjectTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using Workshop.Config;

namespace Workshop.Tests.Repository.Shots;

public sealed class PreviewProjectTests
{
	// The engine is the same in every repository, so this checks this repository's own config: a repository with no
	// preview host has nothing for it to name.
	[Fact]
	public void Preview_ThisRepository_NamesAProjectThatExists()
	{
		// Arrange
		string root = RepositoryRoot.Find();

		// Act
		PreviewSettings? preview = WorkshopConfig.Load(Path.Combine(root, "factory", "config.json")).Value!.Browser.Preview;

		// Assert
		if (preview is not null)
		{
			Directory.EnumerateFiles(Path.Combine(root, preview.Project), "*.csproj").Should().ContainSingle();
		}
	}

	[Fact]
	public void Skill_UxStep_StartsTheConfiguredPreviewHost()
	{
		// Arrange
		string root = RepositoryRoot.Find();

		// Act
		string skill = File.ReadAllText(Path.Combine(root, ".claude", "skills", "workshop", "SKILL.md"));

		// Assert
		skill.Should().Contain(".worktrees/<n>/<browser.preview.project>", "the UX reviewer looks at the same app as shoot.cs");
	}
}
