// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DoctorFinding.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Setup;

/// <summary>
///   One check of the doctor and what it found.
/// </summary>
/// <param name="Check">The check's short name, such as <c>labels</c>.</param>
/// <param name="Status">What it found.</param>
/// <param name="Detail">What it saw.</param>
/// <param name="Fix">What a person does about it, when it's missing; otherwise <see langword="null" />.</param>
public sealed record DoctorFinding(string Check, DoctorStatus Status, string Detail, string? Fix = null);
