// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubBranchHead.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Issues;

/// <summary>
///   A pull request's head or base, as GitHub's pulls API gives it.
/// </summary>
/// <param name="Ref">The branch name.</param>
/// <param name="Sha">The commit.</param>
/// <param name="Repo">
///   The repository the branch is in, or <see langword="null" /> when GitHub names none, as for a deleted fork.
/// </param>
internal sealed record GitHubBranchHead(string Ref, string Sha, GitHubBranchRepository? Repo = null);

/// <summary>
///   The repository a pull request's branch is in: only its full name is read.
/// </summary>
/// <param name="FullName">Its owner and name, as <c>owner/name</c>.</param>
internal sealed record GitHubBranchRepository([property: JsonPropertyName("full_name")] string? FullName = null);
