// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksVerdict.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   How a commit's checks stand, and which checks say so.
/// </summary>
/// <param name="State">Where they stand.</param>
/// <param name="Names">
///   The checks still running when <see cref="ChecksState.Pending" />, or the failed ones with their conclusions, as
///   <c>Name (conclusion)</c>, when <see cref="ChecksState.Failed" />; otherwise none.
/// </param>
public sealed record ChecksVerdict(ChecksState State, IReadOnlyList<string> Names);
