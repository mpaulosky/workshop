// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     MergedPull.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   A merged pull request, as <c>job.cs sync</c> needs it.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Branch">Its head branch.</param>
/// <param name="MergedAt">When it was merged.</param>
public sealed record MergedPull(int Number, string Branch, DateTimeOffset MergedAt);
