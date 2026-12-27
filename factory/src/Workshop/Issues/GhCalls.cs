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
///   <c>GitHub.BadResponse</c>, a list with more pages than <see cref="MaxPages" /> is <c>GitHub.TooManyPages</c>
///   unless its caller lets it end there, and one that still changes after <see cref="MaxReads" /> reads is
///   <c>GitHub.ListChanged</c>.
/// </summary>
internal static class GhCalls
{
	/// <summary>
	///   How many items a list's call asks for per page. A page with fewer is the list's last.
	/// </summary>
	public const int PageSize = 100;

	/// <summary>
	///   The most pages read of a list. One more page is asked for, and an item on it puts the list past the limit: the
	///   list fails, or ends at these pages when its caller lets it.
	/// </summary>
	public const int MaxPages = 50;

	/// <summary>
	///   The most times a list of more than one page is read before it counts as one that keeps changing.
	/// </summary>
	public const int MaxReads = 5;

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
		return await ParseAsync(
			gh,
			args,
			output => JsonSerializer.Deserialize(output, type) is T value
				? Outcome<T>.Ok(value)
				: Outcome<T>.Fail("GitHub.BadResponse", "GitHub answered with null."),
			cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///   Runs a call and hands its output to the caller's own reading of it, for an answer read without a JSON type.
	/// </summary>
	/// <typeparam name="T">The value's type.</typeparam>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="args">The arguments.</param>
	/// <param name="read">
	///   Reads the output of a call that exited with 0. A <see cref="JsonException" /> it throws is
	///   <c>GitHub.BadResponse</c> with the exception's message.
	/// </param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>What <paramref name="read" /> gave, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	public static async Task<Outcome<T>> ParseAsync<T>(
		ICommandRunner gh, IReadOnlyList<string> args, Func<string, Outcome<T>> read,
		CancellationToken cancellationToken)
	{
		CommandResult result = await gh.RunAsync(args, cancellationToken).ConfigureAwait(false);
		if (result.ExitCode != 0)
		{
			return Failed<T>(result);
		}

		try
		{
			return read(result.Output);
		}
		catch (JsonException exception)
		{
			return Outcome<T>.Fail("GitHub.BadResponse", exception.Message);
		}
	}

	/// <summary>
	///   Reads a list whole, or its first <see cref="MaxPages" /> pages when it has more and
	///   <paramref name="endsAtLimit" /> is <c>true</c>. A read asks for page after page until one holds fewer than
	///   <see cref="PageSize" /> items, counted as GitHub returned them, so before the caller leaves any out. A list
	///   that is one page is done with that one call. A longer one can change between two of its calls, which moves
	///   an item no call has read yet onto a page already read, so it's read again, from page 1, until two reads in a
	///   row hold the same items, and the later of the two is the list. A read that ends at the limit is the list as
	///   it is, with no further read to compare it with. A page that fails fails the whole list, and nothing more is
	///   asked for: a list read in part would hide what its other pages hold.
	/// </summary>
	/// <typeparam name="TPage">A page's answer.</typeparam>
	/// <typeparam name="TItem">An item of the list.</typeparam>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="args">The arguments that ask for a page, counted from 1.</param>
	/// <param name="type">A page's source-generated JSON type.</param>
	/// <param name="items">The items a page holds, or <c>null</c> when the answer lacks its list.</param>
	/// <param name="id">
	///   What tells an item from the others: two reads hold the same items when they hold the same ids, in any order
	///   and each counted once. Items without one (0) can't be told apart, so both must hold equally many of them.
	/// </param>
	/// <param name="list">What the list holds, as a refusal names it.</param>
	/// <param name="cancellationToken">Cancels the calls.</param>
	/// <param name="endsAtLimit">
	///   Whether a list with more than <see cref="MaxPages" /> pages ends at those, rather than failing.
	/// </param>
	/// <returns>
	///   The last read's items in GitHub's order, repeats included; the failed page's <c>GitHub.Failed</c> or
	///   <c>GitHub.BadResponse</c>, the latter also for an answer without its list; <c>GitHub.TooManyPages</c> when
	///   page <see cref="MaxPages" /> plus one of any read holds an item, unless <paramref name="endsAtLimit" /> is
	///   <c>true</c>; or <c>GitHub.ListChanged</c> when <see cref="MaxReads" /> reads held no two in a row with the
	///   same items.
	/// </returns>
	public static async Task<Outcome<List<TItem>>> ListAsync<TPage, TItem>(
		ICommandRunner gh, Func<int, IReadOnlyList<string>> args, JsonTypeInfo<TPage> type,
		Func<TPage, IReadOnlyList<TItem>?> items, Func<TItem, long> id, string list,
		CancellationToken cancellationToken, bool endsAtLimit = false)
		where TPage : class
	{
		List<TItem>? before = null;
		for (int read = 1; read <= MaxReads; read++)
		{
			Outcome<Pages<TItem>> outcome =
				await ReadAsync(gh, args, type, items, list, endsAtLimit, cancellationToken).ConfigureAwait(false);
			if (outcome.Value is not Pages<TItem> found)
			{
				return Carry<Pages<TItem>, List<TItem>>(outcome);
			}

			if (found.PastLimit)
			{
				return Outcome<List<TItem>>.Ok(found.Items);
			}

			// Only a first read of one page is whole by itself: no call came between two of its pages. A later read
			// of one page still has to hold what the read before it held.
			if (before is null ? found.PagesAsked == 1 : SameItems(before, found.Items, id))
			{
				return Outcome<List<TItem>>.Ok(found.Items);
			}

			before = found.Items;
		}

		return Outcome<List<TItem>>.Fail(
			"GitHub.ListChanged",
			$"GitHub's list of {list} kept changing over {MaxReads} reads, so it can't be read whole.");
	}

	// One read: every page from the first to the last, or to the limit when the list ends there.
	private static async Task<Outcome<Pages<TItem>>> ReadAsync<TPage, TItem>(
		ICommandRunner gh, Func<int, IReadOnlyList<string>> args, JsonTypeInfo<TPage> type,
		Func<TPage, IReadOnlyList<TItem>?> items, string list, bool endsAtLimit,
		CancellationToken cancellationToken)
		where TPage : class
	{
		List<TItem> all = [];
		for (int page = 1; ; page++)
		{
			Outcome<TPage> read = await GetAsync(gh, args(page), type, cancellationToken).ConfigureAwait(false);
			if (read.Value is not TPage answer)
			{
				return Carry<TPage, Pages<TItem>>(read);
			}

			// An object without its list, such as {}, is no empty page: taking it for one would end the list early.
			if (items(answer) is not IReadOnlyList<TItem> found)
			{
				return Outcome<Pages<TItem>>.Fail("GitHub.BadResponse", $"GitHub answered without the list of {list}.");
			}

			if (page > MaxPages)
			{
				// The pages before it were all full, so only an empty one ends the list within the limit.
				bool pastLimit = found.Count > 0;
				return !pastLimit || endsAtLimit
					? Outcome<Pages<TItem>>.Ok(new Pages<TItem>(all, page, pastLimit))
					: Outcome<Pages<TItem>>.Fail(
						"GitHub.TooManyPages",
						$"GitHub lists more than {MaxPages} pages of {list}, so the list can't be read whole.");
			}

			all.AddRange(found);
			if (found.Count < PageSize)
			{
				return Outcome<Pages<TItem>>.Ok(new Pages<TItem>(all, page, PastLimit: false));
			}
		}
	}

	private static bool SameItems<TItem>(List<TItem> one, List<TItem> other, Func<TItem, long> id)
	{
		HashSet<long> ids = [.. one.Select(id)];
		return ids.SetEquals(other.Select(id))
			&& one.Count(item => id(item) == 0) == other.Count(item => id(item) == 0);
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

	// What one read of a list gave: its items as GitHub returned them, how many pages it asked for, which is no
	// count of the items, and whether the list goes on past the limit, so that these are only its first pages.
	private sealed record Pages<TItem>(List<TItem> Items, int PagesAsked, bool PastLimit);
}
