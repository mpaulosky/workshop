// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobKindsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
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

	[Theory]
	[InlineData(JobKind.Feature, "feature")]
	[InlineData(JobKind.Change, "change")]
	[InlineData(JobKind.Fix, "fix")]
	[InlineData(JobKind.Refactor, "refactor")]
	[InlineData(JobKind.TestFix, "test-fix")]
	public void Name_Kind_IsTheNameParseReads(JobKind kind, string expected)
	{
		// Arrange

		// Act
		string name = JobKinds.Name(kind);

		// Assert
		name.Should().Be(expected);
		JobKinds.Parse(name).Should().Be(kind);
	}

	[Theory]
	[InlineData(JobKind.Feature, false, false, true)]
	[InlineData(JobKind.Change, false, false, true)]
	[InlineData(JobKind.Fix, false, false, true)]
	[InlineData(JobKind.Refactor, true, false, false)]
	[InlineData(JobKind.TestFix, false, true, false)]
	public void Rules_Kind_AreWhatTheGateRefusesForIt(JobKind kind, bool noTests, bool noCode, bool testsFirst)
	{
		// Arrange

		// Act
		(bool, bool, bool) rules = (JobKinds.ChangesNoTests(kind), JobKinds.ChangesNoCode(kind),
			JobKinds.CommitsTestsFirst(kind));

		// Assert
		rules.Should().Be((noTests, noCode, testsFirst));
	}
}
