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
///   <c>factory/jobs/main-tests.json</c>: how many tests <c>main</c> has at one commit, from a run of <c>checks.sh</c>
///   on <c>main</c>, or from a merge gate's run on the same tree. A job's branch must run at least as many.
/// </summary>
/// <param name="Head">The <c>main</c> commit the count is for.</param>
/// <param name="Tests">The tests that ran on its files.</param>
/// <param name="Reused">
///   Whether the count is one a merge gate recorded for the same files (<see cref="TestedTree" />) rather than a run on
///   <c>main</c>. It's only for the answer: the file never holds it.
/// </param>
public sealed record TestBaseline(string Head, int Tests, [property: JsonIgnore] bool Reused = false);
