// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Intake.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Routing;

namespace Workshop.Jobs;

/// <summary>
///   What intake decided about a job, from its <c>intake.json</c>.
/// </summary>
/// <param name="Kind">The job's kind, or <see langword="null" /> when intake named none it knows.</param>
/// <param name="Risk">The job's risk, or <see langword="null" /> when intake named none it knows.</param>
/// <param name="Surfaces">
///   The surfaces it touches, or <see langword="null" /> when intake listed none or listed one it doesn't know.
/// </param>
/// <param name="ProtectedFiles">
///   The protected files the issue's body names as exact paths, which a Workshop job's builder may change and no other;
///   none when intake listed none.
/// </param>
public sealed record Intake(
	JobKind? Kind, Risk? Risk, IReadOnlyList<Surface>? Surfaces, IReadOnlyList<string>? ProtectedFiles = null);
