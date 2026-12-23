// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     MergedPull.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   A merged pull request, as <c>job.cs sync</c> needs it.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Branch">Its head branch.</param>
/// <param name="MergedAt">When it was merged.</param>
/// <param name="InThisRepository">
///   Whether its head branch was in the repository it went into, not in a fork. Only a pull request GitHub's answer
///   vouched for is: one built without it counts as a fork's, which never ends a job.
/// </param>
public sealed record MergedPull(int Number, string Branch, DateTimeOffset MergedAt, bool InThisRepository = false);
