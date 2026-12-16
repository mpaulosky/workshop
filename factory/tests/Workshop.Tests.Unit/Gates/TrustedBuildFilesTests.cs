// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TrustedBuildFilesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

public sealed class TrustedBuildFilesTests
{
	[Fact]
	public void Parse_PathsSeparatedAsInPath_KeepsEachFullPathOnce()
	{
		// Arrange
		string separator = Path.PathSeparator.ToString();
		string first = Path.Combine(Path.GetTempPath(), "a", "nuget.config");
		string second = Path.Combine(Path.GetTempPath(), "b", "..", "c", "global.json");

		// Act
		IReadOnlyList<string> trusted = TrustedBuildFiles.Parse(string.Join(separator, first, second, first));

		// Assert
		trusted.Should().Equal(first, Path.Combine(Path.GetTempPath(), "c", "global.json"));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("nuget.config")]
	[InlineData("../nuget.config")]
	public void Parse_NothingOrARelativePath_TrustsNothing(string? value)
	{
		// Arrange

		// Act
		IReadOnlyList<string> trusted = TrustedBuildFiles.Parse(value);

		// Assert
		trusted.Should().BeEmpty("a relative path would depend on where gate.cs runs");
	}
}
