// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ICommandRunner.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   Runs an outside program, such as <c>gh</c>. The boundary tests substitute, so no test reaches GitHub.
/// </summary>
public interface ICommandRunner
{
	/// <summary>
	///   Runs the program with <paramref name="args" />, each passed as one argument, and waits for it to finish.
	/// </summary>
	/// <param name="args">The arguments.</param>
	/// <param name="cancellationToken">Stops the program when cancelled.</param>
	/// <returns>Its exit code and output.</returns>
	Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken);

	/// <summary>
	///   Runs the program with <paramref name="args" />, each passed as one argument, and with
	///   <paramref name="environment" /> beside the environment variables it inherits, and waits for it to finish.
	/// </summary>
	/// <param name="args">The arguments.</param>
	/// <param name="environment">
	///   The variables to set, by name. A value replaces an inherited one of the same name, and the program keeps
	///   every other variable it inherits.
	/// </param>
	/// <param name="cancellationToken">Stops the program when cancelled.</param>
	/// <returns>Its exit code and output.</returns>
	Task<CommandResult> RunAsync(
		IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken);
}
