// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IBuildProbe.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Finds what the dashboard can't read in a job's folder at Build: whether its branch committed the tests, and the
///   code after them.
/// </summary>
public interface IBuildProbe
{
	/// <summary>
	///   Finds a job's signals. Never throws for what it can't tell: that signal is null.
	/// </summary>
	/// <param name="job">The job, whose card shows Build.</param>
	/// <param name="cancellationToken">Stops git.</param>
	/// <returns>The signals.</returns>
	Task<BuildSignals> ReadAsync(Job job, CancellationToken cancellationToken);
}
