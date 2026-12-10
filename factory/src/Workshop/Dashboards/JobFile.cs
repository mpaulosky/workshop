// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFile.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   One of a job's files in <c>factory/jobs/&lt;issue&gt;/</c>, as the dashboard shows it.
/// </summary>
/// <param name="Name">The file's name, such as <c>spec.md</c> or <c>review-code.json</c>.</param>
/// <param name="Text">What it holds.</param>
public sealed record JobFile(string Name, string Text);
