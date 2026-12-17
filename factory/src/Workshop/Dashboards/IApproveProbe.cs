// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IApproveProbe.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Finds what the dashboard can't read in a job's folder: whether its branch is synced with <c>main</c>, and how the
///   checks on its head stand.
/// </summary>
public interface IApproveProbe
{
	/// <summary>
	///   Finds a job's signals. Never throws for what it can't tell: that signal is null.
	/// </summary>
	/// <param name="job">The job, at Approve or escalated from it.</param>
	/// <param name="cancellationToken">Stops git and the call to GitHub.</param>
	/// <returns>The signals.</returns>
	Task<ApproveSignals> ReadAsync(Job job, CancellationToken cancellationToken);
}
