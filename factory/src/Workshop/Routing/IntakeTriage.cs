// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IntakeTriage.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Routing;

/// <summary>
///   The fields of <c>intake.json</c> that routing reads, as written. They're read as text and parsed by name, so a
///   number never stands in for a risk and a missing field is never taken as low risk.
/// </summary>
/// <param name="Risk">The risk's name.</param>
/// <param name="Surfaces">The surfaces' names.</param>
internal sealed record IntakeTriage(string? Risk, IReadOnlyList<string>? Surfaces);
