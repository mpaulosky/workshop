// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     QueuedIssue.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   An open issue labelled for the Workshop.
/// </summary>
/// <param name="Number">The issue number.</param>
/// <param name="Title">The issue's title, with any control characters replaced by spaces.</param>
/// <param name="IsBlocked">Whether an open issue blocks this one, by GitHub's "blocked by" relationship.</param>
public sealed record QueuedIssue(int Number, string Title, bool IsBlocked = false);
