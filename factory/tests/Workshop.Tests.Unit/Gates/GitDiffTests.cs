// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitDiffTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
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

	// Git writes an unusual name in quotes, with C's escapes and each byte outside ASCII as three octal digits.
	[Theory]
	[InlineData("\"b/src/caf\\303\\251.cs\"", "src/café.cs")]
	[InlineData("\"b/src/\\360\\237\\230\\200.cs\"", "src/\U0001F600.cs")]
	[InlineData("\"b/\\303\\251/\\303\\257\\t.cs\"", "é/ï\t.cs")]
	[InlineData("\"b/caf\\303\\2512.cs\"", "café2.cs")]
	[InlineData("\"b/a\\\"b.cs\"", "a\"b.cs")]
	[InlineData("\"b/a\\\\303b.cs\"", "a\\303b.cs")]
	[InlineData("\"b/a\\\\tb.cs\"", "a\\tb.cs")]
	[InlineData("\"b/\\a\\b\\t\\n\\v\\f\\r.cs\"", "\a\b\t\n\v\f\r.cs")]
	[InlineData("\"b/a\\001b.cs\"", "a\u0001b.cs")]
	[InlineData("\"b/caf\\303\\251\"", "café")]
	[InlineData("\"b/é\U0001F600\\t.cs\"", "é\U0001F600\t.cs")]
	public void ParseAddedLines_QuotedPath_ReturnsTheRealName(string header, string expected)
	{
		// Arrange
		const string text = """var x = "caf\303\251";""";
		string output = $"--- /dev/null\n+++ {header}\n@@ -0,0 +1 @@\n+{text}\n";

		// Act
		IReadOnlyList<AddedLine> lines = GitDiff.ParseAddedLines(output);

		// Assert
		lines.Should().Equal(new AddedLine(expected, 1, text));
	}

	// A byte is three octal digits, 000 to 377. Git writes no other escape with digits, so one that isn't a whole byte
	// loses only its backslash.
	[Theory]
	[InlineData("\"b/a\\377b.cs\"", "a\uFFFDb.cs")]
	[InlineData("\"b/a\\400.cs\"", "a400.cs")]
	[InlineData("\"b/a\\777.cs\"", "a777.cs")]
	[InlineData("\"b/a\\25\"", "a25")]
	[InlineData("\"b/a\\3\"", "a3")]
	[InlineData("\"b/a\\187.cs\"", "a187.cs")]
	[InlineData("\"b/a\\179.cs\"", "a179.cs")]
	[InlineData("\"b/caf\\303\\251\\400.cs\"", "café400.cs")]
	[InlineData("\"b/a\\\"12.cs\"", "a\"12.cs")]
	[InlineData("\"b/a\\1.7.cs\"", "a1.7.cs")]
	public void ParseAddedLines_QuotedPathWithOctalDigits_DecodesOnlyAWholeByte(string header, string expected)
	{
		// Arrange
		string output = $"--- /dev/null\n+++ {header}\n@@ -0,0 +1 @@\n+x\n";

		// Act
		IReadOnlyList<AddedLine> lines = GitDiff.ParseAddedLines(output);

		// Assert
		lines.Should().Equal(new AddedLine(expected, 1, "x"));
	}

	// Git ends the header with a tab when the name holds a space, after the closing quote of a quoted name.
	[Theory]
	[InlineData("b/src/a b.cs\t", "src/a b.cs")]
	[InlineData("b/ a.cs\t", " a.cs")]
	[InlineData("b/a b \t", "a b ")]
	[InlineData("\"b/src/caf\\303\\251 b.cs\"\t", "src/café b.cs")]
	[InlineData("\"b/src/caf\\303\\251 b.cs\"", "src/café b.cs")]
	[InlineData("\"b/a b\\t\"\t", "a b\t")]
	[InlineData("b/src/a b.cs\t\r", "src/a b.cs")]
	public void ParseAddedLines_PathHoldsASpace_ReturnsItWithoutGitsTab(string header, string expected)
	{
		// Arrange
		string output = $"--- /dev/null\n+++ {header}\n@@ -0,0 +1 @@\n+x\t\n";

		// Act
		IReadOnlyList<AddedLine> lines = GitDiff.ParseAddedLines(output);

		// Assert
		lines.Should().Equal(new AddedLine(expected, 1, "x\t"));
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
