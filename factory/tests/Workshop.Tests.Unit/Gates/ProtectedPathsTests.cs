// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProtectedPathsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

public sealed class ProtectedPathsTests
{
	private static readonly string[] Patterns = ["factory/**", ".github/**", "global.json", "src/*.props"];

	[Theory]
	[InlineData("factory/checks.sh")]
	[InlineData("factory/src/Workshop/Jobs/Job.cs")]
	[InlineData(".github/workflows/ci.yml")]
	[InlineData("global.json")]
	[InlineData("src/Directory.props")]
	public void Touched_ProtectedPath_IsReturned(string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched(Patterns, [path]);

		// Assert
		touched.Should().Equal(path);
	}

	[Theory]
	[InlineData("src/UI/Program.cs")]
	[InlineData("tests/global.json")]
	[InlineData("factoryx/notes.md")]
	[InlineData("src/UI/Directory.props")]
	[InlineData("Global.json")]
	public void Touched_OtherPath_IsNotReturned(string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched(Patterns, [path]);

		// Assert
		touched.Should().BeEmpty();
	}

	// A leading **/ is any number of folders, none included, as in a .gitignore: a file in the repository's root is as
	// much a build setting as one in a project's folder.
	[Theory]
	[InlineData("Directory.Packages.props")]
	[InlineData("src/Web/Directory.Build.props")]
	[InlineData(".npmrc")]
	[InlineData("src/Web/.npmrc")]
	public void Touched_LeadingDoubleStar_MatchesTheRootAndAnyFolder(string path)
	{
		// Arrange
		string[] patterns = ["**/Directory.*.props", "**/.npmrc"];

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched(patterns, [path]);

		// Assert
		touched.Should().Equal(path);
	}

	[Theory]
	[InlineData("Directory.Packages.props.bak")]
	[InlineData("src/Web/MyDirectory.Build.props")]
	[InlineData("src/Web/x.npmrc")]
	public void Touched_LeadingDoubleStar_MatchesOnlyAWholeFileName(string path)
	{
		// Arrange
		string[] patterns = ["**/Directory.*.props", "**/.npmrc"];

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched(patterns, [path]);

		// Assert
		touched.Should().BeEmpty();
	}
}
