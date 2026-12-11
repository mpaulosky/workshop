// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SpecOverride.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   The spec-writer's model for jobs of one kind at one risk.
/// </summary>
/// <param name="Kind">The kind, as intake writes it: <c>feature</c>, <c>change</c>, <c>fix</c>, <c>refactor</c> or <c>test-fix</c>.</param>
/// <param name="Risk">The risk: <c>low</c>, <c>medium</c> or <c>high</c>.</param>
/// <param name="Model">The model alias.</param>
public sealed record SpecOverride(string Kind, string Risk, string Model);
