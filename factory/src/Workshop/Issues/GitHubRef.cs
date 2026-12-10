// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubRef.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   GitHub's refs API answer for one branch.
/// </summary>
/// <param name="Object">What the branch points at.</param>
internal sealed record GitHubRef(GitHubGitObject Object);
