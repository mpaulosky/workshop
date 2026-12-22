// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobIndicator.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   One chip of the Stage a job's card shows: what intake decided and the protected files it lists, the research
///   questions and the spec, the build Round, its commits and its notes, the gate's verdict, a reviewer's verdict, or a
///   step of the Approve stage (the sync with <c>main</c>, the approval or the checks).
/// </summary>
/// <param name="Key">
///   Which chip: <c>intake</c>, <c>protected</c>, <c>research</c>, <c>spec</c>, <c>round</c>, <c>tests</c>,
///   <c>code</c>, <c>proven</c>, <c>built</c>, <c>gate</c>, <c>review-&lt;reviewer&gt;</c>, <c>sync</c>,
///   <c>approval</c> or <c>checks</c>.
/// </param>
/// <param name="Text">What the chip says, such as <c>awaiting sync</c>.</param>
/// <param name="Tone">Whether it's waiting, done or failed.</param>
public sealed record JobIndicator(string Key, string Text, IndicatorTone Tone);
