// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksState.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   Where a commit's checks on GitHub stand, judged by <see cref="CheckRuns.Judge" />.
/// </summary>
public enum ChecksState
{
	/// <summary>No check has run on the commit yet.</summary>
	None,

	/// <summary>A check is still running.</summary>
	Pending,

	/// <summary>Every check finished, and one didn't pass.</summary>
	Failed,

	/// <summary>Every check finished green.</summary>
	Passed,
}
