// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BranchCommit.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   One of a branch's own commits and the files it touched.
/// </summary>
/// <param name="Sha">The commit.</param>
/// <param name="Paths">The repository-relative paths it touched.</param>
public sealed record BranchCommit(string Sha, IReadOnlyList<string> Paths);
