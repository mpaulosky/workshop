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
///   One chip of the Stage a job's card shows: what intake decided, the spec, the build Round and its notes, the gate's
///   verdict, or a step of the Approve stage (the sync with <c>main</c>, the approval or the checks).
/// </summary>
/// <param name="Key">
///   Which chip: <c>intake</c>, <c>spec</c>, <c>round</c>, <c>built</c>, <c>gate</c>, <c>sync</c>, <c>approval</c> or
///   <c>checks</c>.
/// </param>
/// <param name="Text">What the chip says, such as <c>awaiting sync</c>.</param>
/// <param name="Tone">Whether it's waiting, done or failed.</param>
public sealed record JobIndicator(string Key, string Text, IndicatorTone Tone);
