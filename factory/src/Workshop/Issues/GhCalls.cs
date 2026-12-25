// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhCalls.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Workshop.Issues;

/// <summary>
///   The one mapping from a <c>gh</c> call to an <see cref="Outcome{T}" />, shared by the <c>gh</c> adapters: a non-zero
///   exit is <c>GitHub.Failed</c> with gh's error, an answer that isn't the expected JSON is
///   <c>GitHub.BadResponse</c>, and a list with more pages than <see cref="MaxPages" /> is
///   <c>GitHub.TooManyPages</c>.
/// </summary>
internal static class GhCalls
{
	/// <summary>
	///   How many items a list's call asks for per page. A page with fewer is the list's last.
	/// </summary>
	public const int PageSize = 100;

	/// <summary>
	///   The most pages a list may have. One more page is asked for, and must be empty.
	/// </summary>
	public const int MaxPages = 50;

	/// <summary>
	///   Runs a call whose answer the caller doesn't read.
	/// </summary>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="args">The arguments.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><c>true</c>, or <c>GitHub.Failed</c>.</returns>
	public static async Task<Outcome<bool>> RunAsync(
		ICommandRunner gh, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		CommandResult result = await gh.RunAsync(args, cancellationToken).ConfigureAwait(false);
		return result.ExitCode == 0 ? Outcome<bool>.Ok(true) : Failed<bool>(result);
	}

	/// <summary>
	///   Runs a call and reads its JSON answer.
	/// </summary>
	/// <typeparam name="T">The answer's type.</typeparam>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="args">The arguments.</param>
	/// <param name="type">The answer's source-generated JSON type.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The answer, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	public static async Task<Outcome<T>> GetAsync<T>(
		ICommandRunner gh, IReadOnlyList<string> args, JsonTypeInfo<T> type, CancellationToken cancellationToken)
		where T : class
	{
		CommandResult result = await gh.RunAsync(args, cancellationToken).ConfigureAwait(false);
		if (result.ExitCode != 0)
		{
			return Failed<T>(result);
		}

		try
		{
			return JsonSerializer.Deserialize(result.Output, type) is T value
				? Outcome<T>.Ok(value)
				: Outcome<T>.Fail("GitHub.BadResponse", "GitHub answered with null.");
		}
		catch (JsonException exception)
		{
			return Outcome<T>.Fail("GitHub.BadResponse", exception.Message);
		}
	}

	/// <summary>
	///   Reads a list page by page to its end: until a page holds fewer than <see cref="PageSize" /> items, counted
	///   as GitHub returned them, so before the caller leaves any out. A page that fails fails the whole list, and
	///   no further page is asked for: a list read in part would hide what its other pages hold.
	/// </summary>
	/// <typeparam name="TPage">A page's answer.</typeparam>
	/// <typeparam name="TItem">An item of the list.</typeparam>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="args">The arguments that ask for a page, counted from 1.</param>
	/// <param name="type">A page's source-generated JSON type.</param>
	/// <param name="items">The items a page holds.</param>
	/// <param name="list">What the list holds, as the refusal of one that is too long names it.</param>
	/// <param name="cancellationToken">Cancels the calls.</param>
	/// <returns>
	///   Every page's items in GitHub's order, repeats included; the failed page's <c>GitHub.Failed</c> or
	///   <c>GitHub.BadResponse</c>; or <c>GitHub.TooManyPages</c> when page <see cref="MaxPages" /> plus one holds
	///   any item.
	/// </returns>
	public static async Task<Outcome<List<TItem>>> ListAsync<TPage, TItem>(
		ICommandRunner gh, Func<int, IReadOnlyList<string>> args, JsonTypeInfo<TPage> type,
		Func<TPage, IReadOnlyList<TItem>> items, string list, CancellationToken cancellationToken)
		where TPage : class
	{
		List<TItem> all = [];
		for (int page = 1; ; page++)
		{
			Outcome<TPage> read = await GetAsync(gh, args(page), type, cancellationToken).ConfigureAwait(false);
			if (read.Value is not TPage answer)
			{
				return Carry<TPage, List<TItem>>(read);
			}

			IReadOnlyList<TItem> found = items(answer);
			if (page > MaxPages)
			{
				// The pages before it were all full, so only an empty one ends the list within the limit.
				return found.Count == 0
					? Outcome<List<TItem>>.Ok(all)
					: Outcome<List<TItem>>.Fail(
						"GitHub.TooManyPages",
						$"GitHub lists more than {MaxPages} pages of {list}, so the list can't be read whole.");
			}

			all.AddRange(found);
			if (found.Count < PageSize)
			{
				return Outcome<List<TItem>>.Ok(all);
			}
		}
	}

	/// <summary>
	///   Turns a failed call's exit into <c>GitHub.Failed</c> with gh's error.
	/// </summary>
	/// <typeparam name="T">The outcome's value type.</typeparam>
	/// <param name="result">The failed call.</param>
	/// <returns>The failure.</returns>
	public static Outcome<T> Failed<T>(CommandResult result)
	{
		return Outcome<T>.Fail("GitHub.Failed", result.Error.Trim());
	}

	/// <summary>
	///   Carries a failure over to an outcome of another type, as an adapter does when it reshapes GitHub's answer.
	/// </summary>
	/// <typeparam name="TFrom">The failed outcome's value type.</typeparam>
	/// <typeparam name="T">The new outcome's value type.</typeparam>
	/// <param name="failed">The failed outcome.</param>
	/// <returns>The same failure.</returns>
	public static Outcome<T> Carry<TFrom, T>(Outcome<TFrom> failed)
	{
		return Outcome<T>.Fail(failed.ErrorCode ?? "GitHub.Failed", failed.Message ?? string.Empty);
	}
}
