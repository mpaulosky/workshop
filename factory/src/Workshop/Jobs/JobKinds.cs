// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobKinds.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   The names intake writes for each <see cref="JobKind" />.
/// </summary>
public static class JobKinds
{
	/// <summary>
	///   Reads a kind's name as intake writes it: <c>feature</c>, <c>change</c>, <c>fix</c>, <c>refactor</c> or
	///   <c>test-fix</c>.
	/// </summary>
	/// <param name="name">The name.</param>
	/// <returns>The kind, or <see langword="null" /> for any other text.</returns>
	public static JobKind? Parse(string? name)
	{
		return name switch
		{
			"feature" => JobKind.Feature,
			"change" => JobKind.Change,
			"fix" => JobKind.Fix,
			"refactor" => JobKind.Refactor,
			"test-fix" => JobKind.TestFix,
			_ => null,
		};
	}
}
