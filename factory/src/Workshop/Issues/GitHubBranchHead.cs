// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubBranchHead.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   A pull request's head, as GitHub's pulls API gives it.
/// </summary>
/// <param name="Ref">The branch name.</param>
/// <param name="Sha">The commit.</param>
internal sealed record GitHubBranchHead(string Ref, string Sha);
