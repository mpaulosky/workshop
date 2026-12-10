// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ReviewAnswer.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   One <c>review-&lt;reviewer&gt;.json</c>, read.
/// </summary>
/// <param name="Reviewer">The reviewer the file is named for, such as <c>code</c>.</param>
/// <param name="Review">Its answer, or <c>JobFile.Unreadable</c>.</param>
public sealed record ReviewAnswer(string Reviewer, Outcome<Review> Review);
