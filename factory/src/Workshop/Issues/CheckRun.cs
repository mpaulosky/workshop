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
/// <param name="Id">GitHub's id for the run, larger for a later one; 0 when GitHub gave none.</param>
/// <param name="Source">
///   What made the run: its app, workflow file and event, such as
///   <c>app 15368, workflow .github/workflows/ci.yml on pull_request</c>, or its app and check suite when no workflow
///   is known; <see langword="null" /> when GitHub gave no app.
/// </param>
/// <param name="Suite">Its check suite, one per workflow run; 0 when GitHub gave none.</param>
public sealed record CheckRun(
	string Name, string Status, string? Conclusion, long Id = 0, string? Source = null, long Suite = 0);
