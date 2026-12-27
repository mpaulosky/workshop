// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     OriginMain.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   <c>main</c> as GitHub has it, once the local <c>origin/main</c> was found to be the same commit: what the Gate
///   judges a job's root build files by, since objects only the checkout's <c>.git</c> holds vouch for nothing.
/// </summary>
/// <param name="Commit">GitHub's <c>main</c>, which the local <c>origin/main</c> is.</param>
/// <param name="RootBlobs">
///   The blob ids at the root of its tree, <c>.config/dotnet-tools.json</c>'s, <c>factory/checks.sh</c>'s and
///   <c>factory/config.json</c>'s, by path as GitHub lists them.
/// </param>
/// <param name="Tree">
///   The id GitHub names for that commit's tree, which is the same for two commits with the same files; none when it
///   isn't known.
/// </param>
public sealed record OriginMain(
	string Commit, IReadOnlyDictionary<string, string> RootBlobs, string? Tree = null);
