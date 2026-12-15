// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateResult.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   What one gate run found.
/// </summary>
/// <param name="Head">The commit the gate judged.</param>
/// <param name="Failures">Every failed check; none means the job passed.</param>
/// <param name="Log">The checks' output.</param>
/// <param name="Tests">The tests that ran, summed over every test project.</param>
/// <param name="HumanPaths">The changed files a person decides on, from <c>humanPaths</c>.</param>
/// <param name="ProtectedChanged">
///   The protected paths a manual job changed, or the ones a Workshop job changed that intake listed: neither fails it.
/// </param>
/// <param name="UiPaths">The changed files a person sees, from <c>uiPaths</c>.</param>
public sealed record GateResult(
	string Head,
	IReadOnlyList<GateFailure> Failures,
	string Log,
	int Tests,
	IReadOnlyList<string> HumanPaths,
	IReadOnlyList<string> ProtectedChanged,
	IReadOnlyList<string> UiPaths)
{
	/// <summary>
	///   Gets a value indicating whether every check passed.
	/// </summary>
	public bool Passed => Failures.Count == 0;
}
