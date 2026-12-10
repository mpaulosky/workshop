// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitDiffTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

public sealed class GitDiffTests
{
	[Fact]
	public void ParseNameStatus_NulSeparatedOutput_ReturnsEachFile()
	{
		// Arrange
		const string output = "M\0src/UI/Program.cs\0A\0tests/a b.cs\0D\0global.json\0";

		// Act
		IReadOnlyList<ChangedFile> files = GitDiff.ParseNameStatus(output);

		// Assert
		files.Should().Equal(
			new ChangedFile("M", "src/UI/Program.cs"),
			new ChangedFile("A", "tests/a b.cs"),
			new ChangedFile("D", "global.json"));
	}

	[Fact]
	public void ParseNameStatus_NoChanges_ReturnsNothing()
	{
		// Arrange

		// Act
		IReadOnlyList<ChangedFile> files = GitDiff.ParseNameStatus(string.Empty);

		// Assert
		files.Should().BeEmpty();
	}
}
