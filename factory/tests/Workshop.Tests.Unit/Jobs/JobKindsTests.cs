// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobKindsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobKindsTests
{
	[Theory]
	[InlineData("feature", JobKind.Feature)]
	[InlineData("change", JobKind.Change)]
	[InlineData("fix", JobKind.Fix)]
	[InlineData("refactor", JobKind.Refactor)]
	[InlineData("test-fix", JobKind.TestFix)]
	[InlineData("Feature", null)]
	[InlineData("testfix", null)]
	[InlineData("1", null)]
	[InlineData(null, null)]
	public void Parse_Name_ReturnsOnlyIntakesExactNames(string? name, JobKind? expected)
	{
		// Arrange

		// Act
		JobKind? kind = JobKinds.Parse(name);

		// Assert
		kind.Should().Be(expected);
	}
}
