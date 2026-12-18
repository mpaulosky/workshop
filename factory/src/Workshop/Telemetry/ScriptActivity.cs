// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ScriptActivity.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Telemetry;

/// <summary>
///   One call of a <c>factory/bin</c> script that named a job's issue, from Claude Code's telemetry.
/// </summary>
/// <param name="Script">The script's name, such as <c>gate</c> or <c>job</c>.</param>
/// <param name="Call">The call, such as <c>gate.cs -- 42 --push</c>.</param>
/// <param name="Start">When it started.</param>
/// <param name="Took">How long it ran.</param>
/// <param name="Succeeded">Whether it exited cleanly; <see langword="null" /> when it isn't known.</param>
public sealed record ScriptActivity(string Script, string Call, DateTimeOffset Start, TimeSpan Took, bool? Succeeded);
