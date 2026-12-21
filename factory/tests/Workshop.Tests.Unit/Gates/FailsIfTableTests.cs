// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FailsIfTableTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

public sealed class FailsIfTableTests
{
	[Theory]
	[InlineData(
		"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n2. Two.\n   Test: B\n3. Three.\n   Test: C\n\n## Files\n",
		3)]
	[InlineData(
		"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n\n   ```text\n3. inside a fence\n   ```\n\n"
		+ "2. Two.\n   1. a step\n   Test: B\n\n## Files\n",
		2)]
	// A sub-list numbered past the criteria, so counting it would add one rather than repeat criterion 1.
	[InlineData("# Spec\n\n## Acceptance criteria\n\n1. One.\n   5. a step\n   Test: A\n2. Two.\n   Test: B\n", 2)]
	[InlineData(
		"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n2. Two.\n"
		+ "   Test: unproven by the tests this job may touch\n",
		2)]
	[InlineData("# Spec", null)]
	[InlineData("# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n\n```\n2. Two.\n", null)]
	public void CountCriteria_Spec_CountsTheCriteriaTheGateReads(string spec, int? expected)
	{
		// Arrange

		// Act
		int? count = FailsIfTable.CountCriteria(spec);

		// Assert
		count.Should().Be(expected);
	}
}
