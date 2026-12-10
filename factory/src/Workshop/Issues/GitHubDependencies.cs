// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubDependencies.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Issues;

/// <summary>
///   The part of an issue's <c>issue_dependencies_summary</c> the Workshop reads.
/// </summary>
/// <param name="BlockedBy">
///   How many open issues block it. GitHub counts closed blockers only in <c>total_blocked_by</c>.
/// </param>
internal sealed record GitHubDependencies(
	[property: JsonPropertyName("blocked_by")] int BlockedBy);
