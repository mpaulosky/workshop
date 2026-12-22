// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProcessCommandRunner.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.ComponentModel;
using System.Diagnostics;

namespace Workshop.Issues;

/// <summary>
///   Runs one program as a child process, with no shell in between, so no argument is ever split or expanded.
/// </summary>
/// <param name="program">The program's name on <c>PATH</c>, or its path.</param>
public sealed class ProcessCommandRunner(string program) : IInputCommandRunner
{
	private const int NotStarted = 127;

	/// <inheritdoc />
	public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return RunCoreAsync(args, null, null, cancellationToken);
	}

	/// <inheritdoc />
	public Task<CommandResult> RunAsync(
		IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(environment);
		return RunCoreAsync(args, null, environment, cancellationToken);
	}

	/// <inheritdoc />
	public Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(input);
		return RunCoreAsync(args, input, null, cancellationToken);
	}

	private async Task<CommandResult> RunCoreAsync(
		IReadOnlyList<string> args,
		string? input,
		IReadOnlyDictionary<string, string>? environment,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		ProcessStartInfo startInfo = new(program)
		{
			RedirectStandardInput = input is not null,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
		};
		foreach (string arg in args)
		{
			startInfo.ArgumentList.Add(arg);
		}

		if (environment is not null)
		{
			// Set by name, beside the variables the program inherits, so a value replaces an inherited one.
			foreach ((string name, string value) in environment)
			{
				startInfo.Environment[name] = value;
			}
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
			if (input is not null)
			{
				// Written while both streams are read, and closed, so the program sees the end of its input.
				await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken).ConfigureAwait(false);
				process.StandardInput.Close();
			}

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
