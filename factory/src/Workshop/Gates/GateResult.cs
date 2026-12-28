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
/// <param name="HumanPaths">
///   The changed files a person decides on, from <c>humanPaths</c>, the ones that only stand for such a file
///   (<see cref="ProtectedPaths.StandingFor" />) among them on a Workshop job while <c>gate.jobsMayAddFiles</c> is on.
/// </param>
/// <param name="ProtectedChanged">
///   The protected paths a manual job changed, or the ones a Workshop job changed that intake listed or
///   <c>gate.jobsMayAddFiles</c> let it add, a path that only stands for a protected one
///   (<see cref="ProtectedPaths.StandingFor" />) among them while that setting is on: none of them fails it.
/// </param>
/// <param name="UiPaths">The changed files a person sees, from <c>uiPaths</c>.</param>
/// <param name="Main">GitHub's <c>main</c>, which the branch was compared with.</param>
/// <param name="ChecksFrom">
///   When the earlier passing run whose checks this one reused finished; <see langword="null" /> when they ran.
/// </param>
/// <param name="Tightening">
///   The tightening check's advisory verdict on each of <paramref name="ProtectedChanged" />; <see langword="null" />
///   counts as none.
/// </param>
/// <param name="AddedFiles">
///   The ones of <paramref name="ProtectedChanged" /> intake didn't list; <see langword="null" /> when there are none.
/// </param>
public sealed record GateResult(
	string Head,
	IReadOnlyList<GateFailure> Failures,
	string Log,
	int Tests,
	IReadOnlyList<string> HumanPaths,
	IReadOnlyList<string> ProtectedChanged,
	IReadOnlyList<string> UiPaths,
	string Main,
	DateTimeOffset? ChecksFrom = null,
	IReadOnlyList<TighteningVerdict>? Tightening = null,
	IReadOnlyList<string>? AddedFiles = null)
{
	/// <summary>
	///   Gets a value indicating whether every check passed.
	/// </summary>
	public bool Passed => Failures.Count == 0;
}
