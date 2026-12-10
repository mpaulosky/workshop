// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotReport.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   <c>shots.json</c>: what <c>shoot.cs</c> captured for a job, for the UI reviewer.
/// </summary>
/// <param name="Issue">The job's issue number.</param>
/// <param name="Shots">The screenshots, each a file beside this one.</param>
/// <param name="Skipped">Changed routes with parameters, which weren't shot.</param>
public sealed record ShotReport(int Issue, IReadOnlyList<Shot> Shots, IReadOnlyList<string> Skipped);
