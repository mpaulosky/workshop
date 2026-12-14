// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CiCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;

namespace Workshop.Ci;

/// <summary>
///   The command of <c>factory/bin/ci.cs</c>, which <c>ci.yml</c> runs before <c>Run checks</c>: reads the <c>ci</c>
///   section of <c>factory/config.json</c> (see <see cref="CiPlan" />), appends its variables to the
///   <c>--env</c> file (<c>$GITHUB_ENV</c>), writes its commands to the <c>--setup</c> script, and appends
///   <c>setup</c>, <c>images</c> and <c>pull_timeout</c> to the <c>--output</c> file (<c>$GITHUB_OUTPUT</c>) for the
///   steps after it.
/// </summary>
/// <param name="output">Where what it planned goes.</param>
/// <param name="error">Where usage and failures go.</param>
/// <param name="root">The repository's root, which holds <c>factory/config.json</c>.</param>
public sealed class CiCli(TextWriter output, TextWriter error, string root)
{
	private const int Done = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: ci --env <file> --output <file> --setup <file>";

	/// <summary>
	///   Plans the repository's CI steps and writes them out.
	/// </summary>
	/// <param name="args"><c>--env</c>, <c>--output</c> and <c>--setup</c>, each with a file, in any order.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   0 when it wrote the plan, 1 when the config or a tag couldn't be read, 2 when the arguments were wrong.
	/// </returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (Parse(args) is not { } files)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root, "factory", "config.json"));
		Outcome<CiPlan> plan = config.Value is { } loaded
			? CiPlan.For(root, loaded.Ci)
			: Outcome<CiPlan>.Fail(config.ErrorCode!, config.Message!);
		if (plan.Value is not { } steps)
		{
			await error.WriteLineAsync($"{plan.ErrorCode}: {plan.Message}".AsMemory(), cancellationToken)
				.ConfigureAwait(false);
			return Failed;
		}

		if (steps.Env.Count > 0)
		{
			string lines = string.Concat(steps.Env.Select(pair => $"{pair.Key}={pair.Value}\n"));
			await File.AppendAllTextAsync(files.Env, lines, cancellationToken).ConfigureAwait(false);
		}

		if (steps.Setup.Count > 0)
		{
			string script = "set -euo pipefail\n" + string.Concat(steps.Setup.Select(command => command + "\n"));
			await File.WriteAllTextAsync(files.Setup, script, cancellationToken).ConfigureAwait(false);
		}

		string outputs = $"setup={(steps.Setup.Count > 0 ? "true" : "false")}\n"
			+ $"images={string.Join(' ', steps.Images)}\n"
			+ $"pull_timeout={steps.PullTimeoutMinutes}\n";
		await File.AppendAllTextAsync(files.Output, outputs, cancellationToken).ConfigureAwait(false);

		string said = $"env: {(steps.Env.Count > 0 ? string.Join(", ", steps.Env.Select(pair => pair.Key)) : "none")}\n"
			+ $"setup: {steps.Setup.Count} command(s)\n"
			+ $"images: {(steps.Images.Count > 0 ? string.Join(", ", steps.Images) : "none")}\n";
		await output.WriteAsync(said.AsMemory(), cancellationToken).ConfigureAwait(false);
		return Done;
	}

	private static (string Env, string Output, string Setup)? Parse(IReadOnlyList<string> args)
	{
		Dictionary<string, string> values = [];
		for (int i = 0; i < args.Count; i += 2)
		{
			if (i + 1 >= args.Count
				|| args[i] is not ("--env" or "--output" or "--setup")
				|| !values.TryAdd(args[i], args[i + 1]))
			{
				return null;
			}
		}

		return values.Count == 3 ? (values["--env"], values["--output"], values["--setup"]) : null;
	}
}
