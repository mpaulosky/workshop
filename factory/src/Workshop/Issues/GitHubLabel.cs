// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubLabel.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   The part of an issue's label the Workshop reads.
/// </summary>
/// <param name="Name">The label's name.</param>
internal sealed record GitHubLabel(string Name);
