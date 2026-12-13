// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BuilderModels.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   <c>routing.builder</c> in <c>factory/config.json</c>: the builder's model for each risk intake can give a job.
///   Left out, the builder runs on the model its agent file names.
/// </summary>
/// <param name="Low">For low risk.</param>
/// <param name="Medium">For medium risk.</param>
/// <param name="High">For high risk.</param>
public sealed record BuilderModels(string Low, string Medium, string High);
