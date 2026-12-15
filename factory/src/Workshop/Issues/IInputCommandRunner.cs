// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IInputCommandRunner.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   Runs an outside program that also reads its standard input, such as <c>git patch-id</c>.
/// </summary>
public interface IInputCommandRunner : ICommandRunner
{
	/// <summary>
	///   Runs the program with <paramref name="args" />, each passed as one argument, hands it <paramref name="input" />
	///   on its standard input, and waits for it to finish.
	/// </summary>
	/// <param name="args">The arguments.</param>
	/// <param name="input">What the program reads, after which its input ends.</param>
	/// <param name="cancellationToken">Stops the program when cancelled.</param>
	/// <returns>Its exit code and output.</returns>
	Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken);
}
