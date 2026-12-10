// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PullRequest.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   An open pull request, as <c>job.cs merge</c> needs it.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Branch">Its head branch.</param>
/// <param name="HeadSha">The commit its head branch points at.</param>
/// <param name="Draft">Whether it's still a draft.</param>
public sealed record PullRequest(int Number, string Branch, string HeadSha, bool Draft);
