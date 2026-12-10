// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubCheckRuns.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Issues;

/// <summary>
///   GitHub's check-runs answer for one commit.
/// </summary>
/// <param name="CheckRuns">The runs.</param>
internal sealed record GitHubCheckRuns([property: JsonPropertyName("check_runs")] IReadOnlyList<CheckRun> CheckRuns);
