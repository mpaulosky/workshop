// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RepositoryName.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using Workshop.Issues;

namespace Workshop.Dashboards;

/// <summary>
///   The name the dashboard shows for its repository, so two repositories' boards can be told apart: the last part of
///   the <c>origin</c> remote's address without <c>.git</c>, or the checkout's folder name when there's no remote.
/// </summary>
public static class RepositoryName
{
	/// <summary>
	///   Asks git for the checkout's <c>origin</c> and names the repository from it.
	/// </summary>
	/// <param name="git">Runs git.</param>
	/// <param name="checkout">The repository's root folder.</param>
	/// <param name="cancellationToken">Stops git.</param>
	/// <returns>The repository's name.</returns>
	public static async Task<string> ReadAsync(ICommandRunner git, string checkout, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(git);
		CommandResult origin = await git.RunAsync(["-C", checkout, "remote", "get-url", "origin"], cancellationToken)
			.ConfigureAwait(false);
		return From(origin.ExitCode == 0 ? origin.Output : null, checkout);
	}

	/// <summary>
	///   Names the repository from its <c>origin</c> address, or from its folder when that names none.
	/// </summary>
	/// <param name="origin">
	///   The <c>origin</c> remote's address, such as <c>git@github.com:owner/name.git</c>; null without one.
	/// </param>
	/// <param name="checkout">The repository's root folder.</param>
	/// <returns>The repository's name.</returns>
	public static string From(string? origin, string checkout)
	{
		ArgumentNullException.ThrowIfNull(checkout);
		string address = origin?.Trim() ?? string.Empty;
		// A URL's host isn't part of the name: https://github.com/ names no repository.
		if (address.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(address, UriKind.Absolute, out Uri? url))
		{
			address = url.AbsolutePath;
		}

		string last = LastSegment(address);
		if (last.EndsWith(".git", StringComparison.Ordinal))
		{
			last = last[..^".git".Length];
		}

		return last.Length == 0 ? LastSegment(checkout) : last;
	}

	private static string LastSegment(string path)
	{
		string trimmed = path.TrimEnd('/', '\\');
		int slash = trimmed.LastIndexOfAny(['/', '\\', ':']);
		return trimmed[(slash + 1)..];
	}
}
