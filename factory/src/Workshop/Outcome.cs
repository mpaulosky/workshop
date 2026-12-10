// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Outcome.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop;

/// <summary>
///   The outcome of a Workshop operation that can fail in an expected way: a value, or a stable error code such as
///   <c>"Job.IllegalMove"</c> and a readable message.
/// </summary>
/// <typeparam name="T">The value's type.</typeparam>
/// <remarks>
///   The Workshop keeps its own small type rather than the app's <c>Result</c>, so <c>factory/</c> never depends on
///   <c>src/</c>.
/// </remarks>
public sealed record Outcome<T>
{
	private Outcome(T? value, string? errorCode, string? message)
	{
		Value = value;
		ErrorCode = errorCode;
		Message = message;
	}

	/// <summary>
	///   Gets the value, or <see langword="null" /> when the operation failed.
	/// </summary>
	public T? Value { get; }

	/// <summary>
	///   Gets the stable error code, or <see langword="null" /> when the operation succeeded.
	/// </summary>
	public string? ErrorCode { get; }

	/// <summary>
	///   Gets the readable message, or <see langword="null" /> when the operation succeeded.
	/// </summary>
	public string? Message { get; }

	/// <summary>
	///   Creates a successful outcome.
	/// </summary>
	/// <param name="value">The value.</param>
	/// <returns>The outcome.</returns>
#pragma warning disable CA1000 // A factory on the generic type reads as Outcome<Job>.Ok(job), which is the point.
	public static Outcome<T> Ok(T value)
	{
		return new Outcome<T>(value, null, null);
	}

	/// <summary>
	///   Creates a failed outcome.
	/// </summary>
	/// <param name="errorCode">The stable error code.</param>
	/// <param name="message">The readable message.</param>
	/// <returns>The outcome.</returns>
	public static Outcome<T> Fail(string errorCode, string message)
	{
		return new Outcome<T>(default, errorCode, message);
	}
#pragma warning restore CA1000
}
