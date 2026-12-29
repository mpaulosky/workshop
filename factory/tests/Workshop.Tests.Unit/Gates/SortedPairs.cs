// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SortedPairs.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

namespace Workshop.Tests.Unit.Gates;

// A set of variables as text, for a test to compare whole.
internal static class SortedPairs
{
	// The variables as name=value pairs, sorted by name in ordinal order and joined by "|".
	public static string Join(IReadOnlyDictionary<string, string> variables)
	{
		return string.Join('|', variables.OrderBy(variable => variable.Key, StringComparer.Ordinal)
			.Select(variable => $"{variable.Key}={variable.Value}"));
	}
}
