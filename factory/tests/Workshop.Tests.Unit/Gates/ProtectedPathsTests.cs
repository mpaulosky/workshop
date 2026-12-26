// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProtectedPathsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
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

	// Git allows a line break in a file name, so a path that holds one mustn't escape the pattern that protects it.
	[Theory]
	[InlineData("factory/**", "factory/a\nb.sh")]
	[InlineData("factory/**", "factory/a.sh\n")]
	[InlineData("factory/**", "factory/a\r\nb/c\nd.sh")]
	[InlineData("**/AGENTS.md", "a\nb/AGENTS.md")]
	[InlineData("**.snk", "src/a\nb.snk")]
	[InlineData("src/**/x.props", "src/a\nb/x.props")]
	[InlineData("docs/a**z.md", "docs/a/b\nc/z.md")]
	public void Touched_LineBreakWhereDoubleStarMatches_IsReturned(string pattern, string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched([pattern], [path]);

		// Assert
		touched.Should().Equal(path);
	}

	[Theory]
	[InlineData("src/*.props", "src/a\nb.props")]
	[InlineData("docs/*", "docs/a.md\n")]
	public void Touched_LineBreakWhereSingleStarMatches_IsReturned(string pattern, string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched([pattern], [path]);

		// Assert
		touched.Should().Equal(path);
	}

	[Theory]
	[InlineData("src/*.props", "src/a\nb/c.props")]
	[InlineData("src/*.props", "src/a\n/c.props")]
	[InlineData("src/*.props", "src/a/\nc.props")]
	public void Touched_LineBreakAndSlashWhereSingleStarMatches_IsNotReturned(string pattern, string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched([pattern], [path]);

		// Assert
		touched.Should().BeEmpty();
	}

	[Theory]
	[InlineData("global.json", "global.json\n")]
	[InlineData("src/*.props", "src/Directory.props\n")]
	[InlineData("global.json", "global.json\nx")]
	[InlineData("global.json", "x\nglobal.json")]
	public void Touched_OwnPathBesideALineBreak_IsNotReturned(string pattern, string path)
	{
		// Arrange

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched([pattern], [path]);

		// Assert
		touched.Should().BeEmpty();
	}
}
