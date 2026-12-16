// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IOriginCheck.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   Checks the checkout's <c>origin/main</c> against the repository's <c>main</c> on GitHub, which sandboxed commands
///   can't change as they can the checkout's <c>.git</c>.
/// </summary>
public interface IOriginCheck
{
	/// <summary>Reads GitHub's <c>main</c> and checks the local <c>origin/main</c> is that commit.</summary>
	/// <param name="repositoryRoot">The main checkout, whose <c>origin/main</c> is checked.</param>
	/// <param name="cancellationToken">Stops the check.</param>
	/// <returns>
	///   GitHub's <c>main</c>, or <c>Gate.OriginMismatch</c> when the local <c>origin/main</c> is another commit or
	///   none, or <c>Gate.OriginUnverified</c> when GitHub couldn't be asked or no repository is named.
	/// </returns>
	Task<Outcome<OriginMain>> ReadAsync(string repositoryRoot, CancellationToken cancellationToken);
}
