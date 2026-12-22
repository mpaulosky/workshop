// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BuildSignals.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   What an <see cref="IBuildProbe" /> found of a job at Build outside its folder: whether its branch committed tests
///   first, and code after them. Either is null when it couldn't tell.
/// </summary>
/// <param name="Tests">
///   Whether a commit changes only test files, or null when it couldn't tell.
/// </param>
/// <param name="Code">
///   Whether a commit changes code: after the first tests-only commit, for a kind that commits tests first. Null when
///   it couldn't tell.
/// </param>
public sealed record BuildSignals(bool? Tests, bool? Code)
{
	/// <summary>
	///   Gets the signals of a job nothing was asked about.
	/// </summary>
	public static BuildSignals Unknown { get; } = new(null, null);
}
