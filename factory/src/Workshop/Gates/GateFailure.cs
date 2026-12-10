// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateFailure.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   One reason the gate failed a job.
/// </summary>
/// <param name="Code">A stable code, such as <c>Gate.ProtectedPath</c>.</param>
/// <param name="Message">What the builder needs to fix.</param>
public sealed record GateFailure(string Code, string Message);
