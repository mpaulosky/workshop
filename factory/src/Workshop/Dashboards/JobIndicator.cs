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
///   One step of the Approve stage a job's card shows: the sync with <c>main</c>, the approval or the checks.
/// </summary>
/// <param name="Key">Which step: <c>sync</c>, <c>approval</c> or <c>checks</c>.</param>
/// <param name="Text">What the chip says, such as <c>awaiting sync</c>.</param>
/// <param name="Tone">Whether it's waiting, done or failed.</param>
public sealed record JobIndicator(string Key, string Text, IndicatorTone Tone);
