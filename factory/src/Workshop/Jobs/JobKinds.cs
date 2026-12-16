// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobKinds.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   The names intake writes for each <see cref="JobKind" />, and what the gate refuses for each.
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

	/// <summary>
	///   A kind's name as intake writes it, the one <see cref="Parse" /> reads.
	/// </summary>
	/// <param name="kind">The kind.</param>
	/// <returns>The name.</returns>
	public static string Name(JobKind kind)
	{
		return kind switch
		{
			JobKind.Feature => "feature",
			JobKind.Change => "change",
			JobKind.Fix => "fix",
			JobKind.Refactor => "refactor",
			JobKind.TestFix => "test-fix",
			_ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a job kind."),
		};
	}

	/// <summary>
	///   Whether the gate refuses a job of this kind that changes a test file: a refactor keeps behavior, so its tests.
	/// </summary>
	/// <param name="kind">The kind.</param>
	/// <returns><see langword="true" /> for a refactor.</returns>
	public static bool ChangesNoTests(JobKind kind)
	{
		return kind is JobKind.Refactor;
	}

	/// <summary>
	///   Whether the gate refuses a job of this kind that changes app code: a test-fix corrects a test to the code.
	/// </summary>
	/// <param name="kind">The kind.</param>
	/// <returns><see langword="true" /> for a test-fix.</returns>
	public static bool ChangesNoCode(JobKind kind)
	{
		return kind is JobKind.TestFix;
	}

	/// <summary>
	///   Whether the gate refuses a job of this kind whose first app-code change has no test commit before it. A
	///   refactor adds no tests and a test-fix changes no code, so neither has a test commit to put first.
	/// </summary>
	/// <param name="kind">The kind.</param>
	/// <returns><see langword="false" /> for a refactor or a test-fix.</returns>
	public static bool CommitsTestsFirst(JobKind kind)
	{
		return !ChangesNoTests(kind) && !ChangesNoCode(kind);
	}
}
