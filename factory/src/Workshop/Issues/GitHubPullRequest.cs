// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubPullRequest.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Issues;

/// <summary>
///   The fields the Workshop reads from GitHub's pulls API.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Draft">Whether it's a draft.</param>
/// <param name="Head">Its head branch and commit.</param>
/// <param name="MergedAt">When it was merged, or null when it wasn't.</param>
/// <param name="Base">The branch it's into, with the repository that holds it.</param>
internal sealed record GitHubPullRequest(
	int Number,
	bool Draft,
	GitHubBranchHead Head,
	[property: JsonPropertyName("merged_at")] DateTimeOffset? MergedAt = null,
	GitHubBranchHead? Base = null);
