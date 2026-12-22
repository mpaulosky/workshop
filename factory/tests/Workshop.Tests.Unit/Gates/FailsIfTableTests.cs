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
	private const string ThreeCriteria =
		"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n2. Two.\n   Test: B\n3. Three.\n   Test: C\n";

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

	[Theory]
	[InlineData(ThreeCriteria, "| 1 | `A` | Break one | 2 |\n", 1)]
	[InlineData(
		ThreeCriteria, "| 1 | `A` | Break one | 2 |\n| 2 | `B` | Break two | 1 |\n| 3 | `C` | Break three | 4 |\n", 3)]
	[InlineData(ThreeCriteria, "| 1 | `A` | Break one | 2 |\n| 1 | `A` | Break it again | 0 |\n", 0)]
	[InlineData(ThreeCriteria, "| 1 | `A` | Break one | 2 |\n| 4 | `D` | Break four | 1 |\n", 1)]
	[InlineData(ThreeCriteria, "| 1 | `A` | Break one | 2 |\n| 1 | `A` | Break it again | 1 |\n", 1)]
	[InlineData(ThreeCriteria, null, null)]
	[InlineData("# Spec\n\n## Files\n", "| 1 | `A` | Break one | 2 |\n", null)]
	public void CountProven_NotesAndSpec_CountsTheCriteriaTheTableProves(string spec, string? rows, int? expected)
	{
		// Arrange
		string notes = rows is null
			? "# Build\n\nNo table.\n"
			: $"# Build\n\n## Fails if\n\n| Criterion | Test | Mutation | Failed |\n| --- | --- | --- | --- |\n{rows}";

		// Act
		int? proven = FailsIfTable.CountProven(notes, spec);

		// Assert
		proven.Should().Be(expected);
	}
}
