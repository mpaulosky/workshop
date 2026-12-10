// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChangedFile.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   A file a branch changed, as <c>git diff --name-status</c> reports it.
/// </summary>
/// <param name="Status">Git's status letter: <c>A</c>, <c>M</c>, <c>D</c> and so on.</param>
/// <param name="Path">The repository-relative path.</param>
public sealed record ChangedFile(string Status, string Path);
