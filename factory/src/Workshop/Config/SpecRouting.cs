// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SpecRouting.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   <c>routing.spec</c> in <c>factory/config.json</c>: which model the spec-writer runs on for a job.
/// </summary>
/// <param name="Default">The model for a job no override matches.</param>
/// <param name="Overrides">The models for particular kinds and risks; the first that matches a job wins.</param>
public sealed record SpecRouting(string Default, IReadOnlyList<SpecOverride> Overrides);

/// <summary>
///   <c>routing.specReview</c> in <c>factory/config.json</c>: which model reviews a job's spec for missing
///   criteria. The two differ, so one of them is never the spec-writer's.
/// </summary>
/// <param name="Model">The model for a job whose spec-writer runs on another one.</param>
/// <param name="Alternate">The model for a job whose spec-writer runs on <paramref name="Model" />.</param>
public sealed record SpecReviewRouting(string Model, string Alternate)
{
	/// <summary>Gets the models used when <c>routing.specReview</c> is left out.</summary>
	public static SpecReviewRouting Default { get; } = new("sonnet", "opus");
}
