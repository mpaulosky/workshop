// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobAnswer.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   One saved answer in a job's folder, as its chip on the board shows it.
/// </summary>
/// <param name="Key">The file it came from, without <c>.json</c>, such as <c>review-code</c>.</param>
/// <param name="Label">What the chip calls it, such as <c>code</c>.</param>
/// <param name="Verdict">Its verdict, or <see langword="null" /> when the file can't be read.</param>
public sealed record JobAnswer(string Key, string Label, string? Verdict);
