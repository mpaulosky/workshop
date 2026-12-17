// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ApproveSignals.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Issues;

namespace Workshop.Dashboards;

/// <summary>
///   What an <see cref="IApproveProbe" /> found of a job at Approve outside its folder: whether its branch holds
///   <c>origin/main</c>, and how the checks on its head stand. Either is null when it couldn't tell.
/// </summary>
/// <param name="Synced">Whether the branch's head holds <c>origin/main</c>, or null when it couldn't tell.</param>
/// <param name="Checks">How the checks on the branch's head stand, or null when it couldn't tell.</param>
public sealed record ApproveSignals(bool? Synced, ChecksState? Checks)
{
	/// <summary>
	///   Gets the signals of a job nothing was asked about.
	/// </summary>
	public static ApproveSignals Unknown { get; } = new(null, null);
}
