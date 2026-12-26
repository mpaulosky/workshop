// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestBaseline.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Gates;

/// <summary>
///   <c>factory/jobs/main-tests.json</c>: how many tests <c>checks.sh</c> ran on <c>main</c> at one commit. A job's
///   branch must run at least as many.
/// </summary>
/// <param name="Head">The <c>main</c> commit that was counted.</param>
/// <param name="Tests">The tests that ran there.</param>
/// <param name="Reused">
///   Whether the count is one a merge gate recorded for the same files (<see cref="TestedTree" />) rather than a run on
///   <c>main</c>. It's only for the answer: the file never holds it.
/// </param>
public sealed record TestBaseline(string Head, int Tests, [property: JsonIgnore] bool Reused = false);
