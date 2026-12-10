// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProcessCommandRunner.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.ComponentModel;
using System.Diagnostics;

namespace Workshop.Issues;

/// <summary>
///   Runs one program as a child process, with no shell in between, so no argument is ever split or expanded.
/// </summary>
/// <param name="program">The program's name on <c>PATH</c>, or its path.</param>
public sealed class ProcessCommandRunner(string program) : ICommandRunner
{
	private const int NotStarted = 127;

	/// <inheritdoc />
	public async Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		ProcessStartInfo startInfo = new(program)
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
		};
		foreach (string arg in args)
		{
			startInfo.ArgumentList.Add(arg);
		}

		Process? started;
		try
		{
			started = Process.Start(startInfo);
		}
		catch (Win32Exception exception)
		{
			return new CommandResult(NotStarted, string.Empty, $"{program} couldn't be started: {exception.Message}");
		}

		if (started is null)
		{
			return new CommandResult(NotStarted, string.Empty, $"{program} couldn't be started.");
		}

		using Process process = started;
		try
		{
			// Both streams are read at once: a child that fills one pipe while we wait on the other would hang.
			Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
			await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
			return new CommandResult(
				process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
		}
		catch (OperationCanceledException)
		{
			process.Kill(entireProcessTree: true);
			throw;
		}
	}
}
