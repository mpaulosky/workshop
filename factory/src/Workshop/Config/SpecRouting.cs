// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SpecRouting.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   <c>routing.spec</c> in <c>factory/config.json</c>: which model the spec-writer runs on for a job.
/// </summary>
/// <param name="Default">The model for a job no override matches.</param>
/// <param name="Overrides">The models for particular kinds and risks; the first that matches a job wins.</param>
public sealed record SpecRouting(string Default, IReadOnlyList<SpecOverride> Overrides);
