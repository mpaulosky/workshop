// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BranchPull.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   A pull request opened from a branch, as <c>clean.cs</c> needs it to judge whether the branch is merged.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Open">Whether it's still open.</param>
/// <param name="Merged">Whether it was merged.</param>
/// <param name="Head">The commit its head pointed at, which is the one merged when it was.</param>
public sealed record BranchPull(int Number, bool Open, bool Merged, string Head);
