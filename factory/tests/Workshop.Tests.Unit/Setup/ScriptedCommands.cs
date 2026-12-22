// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ScriptedCommands.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Issues;

namespace Workshop.Tests.Unit.Setup;

/// A git or gh that answers each scripted command line, joined by spaces, and fails any other. It logs every call.
internal sealed class ScriptedCommands : ICommandRunner
{
	private readonly Dictionary<string, CommandResult> _answers = new(StringComparer.Ordinal);

	public List<string> Calls { get; } = [];

	// What each file handed over with --input held, read while the call ran.
	public List<string> Inputs { get; } = [];

	public void Answer(string commandLine, string output)
	{
		_answers[commandLine] = new CommandResult(0, output, string.Empty);
	}

	public void Fail(string commandLine, string error)
	{
		_answers[commandLine] = new CommandResult(1, string.Empty, error);
	}

	public async Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		string line = string.Join(' ', args);
		Calls.Add(line);
		// A call that hands gh a file names a new temporary path each time, so it's matched without it.
		string key = line;
		int input = args.ToList().IndexOf("--input");
		if (input >= 0)
		{
			Inputs.Add(await File.ReadAllTextAsync(args[input + 1], cancellationToken).ConfigureAwait(false));
			key = string.Join(' ', args.Take(input));
		}

		return _answers.TryGetValue(key, out CommandResult? answer)
			? answer
			: new CommandResult(1, string.Empty, $"not scripted: {line}");
	}

	// The variables change neither the answer nor the log.
	public Task<CommandResult> RunAsync(
		IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
	{
		return RunAsync(args, cancellationToken);
	}

	public bool Ran(string start)
	{
		return Calls.Any(call => call.StartsWith(start, StringComparison.Ordinal));
	}
}
