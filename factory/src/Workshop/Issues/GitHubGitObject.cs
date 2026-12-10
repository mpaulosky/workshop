// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubGitObject.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   What a Git ref points at, as GitHub's refs API gives it.
/// </summary>
/// <param name="Sha">The commit.</param>
internal sealed record GitHubGitObject(string Sha);
