// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SortedPairsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

namespace Workshop.Tests.Unit.Gates;

public sealed class SortedPairsTests
{
	// By ordinal order every upper-case letter comes before every lower-case one; a culture's puts a before B.
	[Fact]
	public void Join_NamesWhoseOrdinalAndCultureOrdersDiffer_SortsByOrdinal()
	{
		// Arrange
		Dictionary<string, string> variables = new() { ["a"] = "1", ["B"] = "2" };

		// Act
		string joined = SortedPairs.Join(variables);

		// Assert
		joined.Should().Be("B=2|a=1");
	}
}
