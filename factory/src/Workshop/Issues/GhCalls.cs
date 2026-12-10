// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhCalls.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Workshop.Issues;

/// <summary>
///   The one mapping from a <c>gh</c> call to an <see cref="Outcome{T}" />, shared by the <c>gh</c> adapters: a non-zero
///   exit is <c>GitHub.Failed</c> with gh's error, and an answer that isn't the expected JSON is
///   <c>GitHub.BadResponse</c>.
/// </summary>
internal static class GhCalls
{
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
