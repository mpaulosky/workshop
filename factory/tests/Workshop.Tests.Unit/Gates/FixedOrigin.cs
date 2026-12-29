// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FixedOrigin.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

/// An origin check that gives the answer a test sets: GitHub's main at a commit, or a failure.
internal sealed class FixedOrigin(Outcome<OriginMain> answer) : IOriginCheck
{
	public Outcome<OriginMain> Answer { get; set; } = answer;

	public int Reads => Calls.Count;

	/// What each read was asked with, in order: the repository's root and the token that cancels it.
	public List<(string RepositoryRoot, CancellationToken CancellationToken)> Calls { get; } = [];

	public static FixedOrigin At(string commit, IReadOnlyDictionary<string, string>? rootBlobs = null)
	{
		return new FixedOrigin(
			Outcome<OriginMain>.Ok(new OriginMain(commit, rootBlobs ?? new Dictionary<string, string>())));
	}

	public Task<Outcome<OriginMain>> ReadAsync(string repositoryRoot, CancellationToken cancellationToken)
	{
		Calls.Add((repositoryRoot, cancellationToken));
		return Task.FromResult(Answer);
	}
}
