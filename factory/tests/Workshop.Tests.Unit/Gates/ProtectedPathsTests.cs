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
}
