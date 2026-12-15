// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CheckRun.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   One check run on a commit.
/// </summary>
/// <param name="Name">The check's name, such as <c>Checks</c>.</param>
/// <param name="Status">GitHub's status: <c>queued</c>, <c>in_progress</c>, <c>completed</c> and so on.</param>
/// <param name="Conclusion">GitHub's conclusion once completed, such as <c>success</c> or <c>failure</c>.</param>
/// <param name="Id">GitHub's id for the run, larger for a later one.</param>
public sealed record CheckRun(string Name, string Status, string? Conclusion, long Id = 0);
