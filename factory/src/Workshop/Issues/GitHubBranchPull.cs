// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubBranchPull.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Issues;

// One pull request of a branch, as far as cleanup needs it: whether it merged, and with which commit.
internal sealed record GitHubBranchPull(
	int Number,
	string State,
	[property: JsonPropertyName("merged_at")] string? MergedAt,
	GitHubBranchHead Head);
