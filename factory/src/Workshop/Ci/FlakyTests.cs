// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FlakyTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Jobs;

namespace Workshop.Ci;

/// <summary>
///   A test that failed, then passed when <c>checks.sh</c> reran it.
/// </summary>
/// <param name="Project">The test project.</param>
/// <param name="Method">The test's class and method, as <see cref="FailedTests" /> names it.</param>
public sealed record FlakyTest(string Project, string Method);

/// <summary>
///   <c>flaky.tsv</c> in a <c>checks.sh</c> run's results folder: one line per flaky test, its project and method
///   tab-separated.
/// </summary>
public static class FlakyTests
{
	/// <summary>
	///   Reads the run's flaky tests.
	/// </summary>
	/// <param name="resultsFolder">The run's <c>TestResults</c> folder.</param>
	/// <returns>
	///   Each flaky test, or none when the run had none, or when the list is a link or isn't a plain file: a named pipe in
	///   its place is never waited on.
	/// </returns>
	public static IReadOnlyList<FlakyTest> Read(string resultsFolder)
	{
		string file = Path.Combine(resultsFolder, "flaky.tsv");
		string? text = JobJson.IsLink(file) ? null : JobJson.ReadTextIfPlain(file);
		return (text ?? string.Empty).Split('\n')
			.Select(line => line.TrimEnd('\r').Split('\t', 2))
			.Where(fields => fields.Length == 2 && fields[0].Length > 0 && fields[1].Length > 0)
			.Select(fields => new FlakyTest(fields[0], fields[1]))
			.ToList();
	}
}
