// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CommandResult.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   What a finished command left behind.
/// </summary>
/// <param name="ExitCode">The exit code; 127 when the program couldn't be started.</param>
/// <param name="Output">Everything it wrote to standard output.</param>
/// <param name="Error">Everything it wrote to standard error.</param>
public sealed record CommandResult(int ExitCode, string Output, string Error);
