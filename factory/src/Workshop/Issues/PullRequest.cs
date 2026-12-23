// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PullRequest.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   An open pull request, as <c>job.cs merge</c>, <c>job.cs sync</c> and a move to Rejected need it.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Branch">Its head branch.</param>
/// <param name="HeadSha">The commit its head branch points at.</param>
/// <param name="Draft">Whether it's still a draft.</param>
/// <param name="InThisRepository">
///   Whether its head branch is in the repository it's into, not in a fork. Only a pull request GitHub's answer vouched
///   for is: one built without it counts as a fork's, which is never merged, counted by <c>sync</c> or closed.
/// </param>
public sealed record PullRequest(int Number, string Branch, string HeadSha, bool Draft, bool InThisRepository = false);
