// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AddedLine.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   A line a branch adds to a file, as <c>git diff -U0</c> reports it.
/// </summary>
/// <param name="Path">The repository-relative path.</param>
/// <param name="Line">The line's number in the branch's version of the file, from 1.</param>
/// <param name="Text">The line, without its line ending.</param>
public sealed record AddedLine(string Path, int Line, string Text);
