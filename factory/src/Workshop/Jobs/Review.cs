// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Review.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   A reviewer's saved answer, as the scripts read it back.
/// </summary>
/// <param name="Verdict">Its verdict, such as <c>pass</c> or <c>changes</c>.</param>
public sealed record Review(string Verdict);
