// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IssueAuthor.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   Who opened an issue, and their permission on the repository.
/// </summary>
/// <param name="Login">Their GitHub login.</param>
/// <param name="Permission">
///   GitHub's <c>permission</c> for them: <c>admin</c>, <c>write</c> (which a maintainer has too), <c>read</c> (which
///   triage gives) or <c>none</c>, which is also what someone who isn't a collaborator reads as here.
/// </param>
public sealed record IssueAuthor(string Login, string Permission)
{
	/// <summary>Gets a value indicating whether they can push to the repository.</summary>
	public bool CanWrite => Permission is "admin" or "write";
}
