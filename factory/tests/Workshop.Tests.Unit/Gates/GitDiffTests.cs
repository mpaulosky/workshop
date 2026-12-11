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
	[Fact]
	public void ParseAddedLines_NewAndChangedFiles_ReturnsEachAddedLineWithItsNumber()
	{
		// Arrange
		const string output = """
			diff --git a/src/UI/Program.cs b/src/UI/Program.cs
			index 1111111..2222222 100644
			--- a/src/UI/Program.cs
			+++ b/src/UI/Program.cs
			@@ -3 +3,2 @@ namespace UI;
			-old line
			+new line
			+another line
			@@ -10,0 +12 @@ public static class Program
			+added at twelve
			diff --git a/tests/a b.cs b/tests/a b.cs
			new file mode 100644
			index 0000000..3333333
			--- /dev/null
			+++ b/tests/a b.cs
			@@ -0,0 +1,2 @@
			+first
			+	second
			""";

		// Act
		IReadOnlyList<AddedLine> lines = GitDiff.ParseAddedLines(output);

		// Assert
		lines.Should().Equal(
			new AddedLine("src/UI/Program.cs", 3, "new line"),
			new AddedLine("src/UI/Program.cs", 4, "another line"),
			new AddedLine("src/UI/Program.cs", 12, "added at twelve"),
			new AddedLine("tests/a b.cs", 1, "first"),
			new AddedLine("tests/a b.cs", 2, "\tsecond"));
	}

	[Fact]
	public void ParseAddedLines_LinesThatLookLikeHeadersInsideAHunk_AreCountedAsLines()
	{
		// Arrange
		const string output = """
			--- a/src/A.cs
			+++ b/src/A.cs
			@@ -1,2 +1,2 @@
			--- removed comment
			-x
			+++ x
			+@@ not a hunk
			""";

		// Act
		IReadOnlyList<AddedLine> lines = GitDiff.ParseAddedLines(output);

		// Assert
		lines.Should().Equal(new AddedLine("src/A.cs", 1, "++ x"), new AddedLine("src/A.cs", 2, "@@ not a hunk"));
	}

	[Fact]
	public void ParseAddedLines_CarriageReturnsAndNoNewlineMarker_AreLeftOut()
	{
		// Arrange
		const string output = "--- a/src/A.cs\r\n+++ b/src/A.cs\r\n@@ -1 +1 @@\r\n-x\r\n+y\r\n\\ No newline at end of file\n";

		// Act
		IReadOnlyList<AddedLine> lines = GitDiff.ParseAddedLines(output);

		// Assert
		lines.Should().Equal(new AddedLine("src/A.cs", 1, "y"));
	}

	[Fact]
	public void ParseAddedLines_DeletedFileOrNoChanges_ReturnsNothing()
	{
		// Arrange
		const string output = """
			--- a/src/Gone.cs
			+++ /dev/null
			@@ -1,2 +0,0 @@
			-one
			-two
			""";

		// Act
		IReadOnlyList<AddedLine> deleted = GitDiff.ParseAddedLines(output);
		IReadOnlyList<AddedLine> none = GitDiff.ParseAddedLines(string.Empty);

		// Assert
		deleted.Should().BeEmpty();
		none.Should().BeEmpty();
	}
}
