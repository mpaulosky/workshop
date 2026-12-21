// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     QueueSettings.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   How <c>job.cs next</c> picks an issue from the queue. A config without <c>queue</c> gets <see cref="Default" />.
/// </summary>
/// <param name="RequireMilestone">
///   Whether an issue waits until it has a milestone. A repository whose Releases go by milestone sets it: a job's pull
///   request takes its issue's milestone, and the <c>Milestone</c> check fails one without.
/// </param>
public sealed record QueueSettings(bool RequireMilestone = false)
{
	/// <summary>Any queued issue may start, with a milestone or without.</summary>
	public static QueueSettings Default { get; } = new();
}
