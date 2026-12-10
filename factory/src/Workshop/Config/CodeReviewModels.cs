// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CodeReviewModels.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   The code reviewer's model for each risk intake can give a job.
/// </summary>
/// <param name="Low">For low risk.</param>
/// <param name="Medium">For medium risk.</param>
/// <param name="High">For high risk.</param>
public sealed record CodeReviewModels(string Low, string Medium, string High);
