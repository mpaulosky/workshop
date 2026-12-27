// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Jobs;


namespace Workshop.Gates;

/// <summary>
///   The command of <c>factory/bin/gate.cs</c>: gates the job's worktree at <c>.worktrees/&lt;issue&gt;</c> and records
///   the result in <c>factory/jobs/&lt;issue&gt;/</c>. It never moves the job; <c>job.cs</c> does that.
/// </summary>
/// <param name="gate">Gates the job and counts <c>main</c>'s tests; this command only parses the arguments and prints.</param>
/// <param name="output">Where the verdict goes.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class GateCli(Gate gate, TextWriter output, TextWriter error)
{
	private const int Passed = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;
	private const string Usage = """
		usage: gate <issue> [--merge | --push]
		       gate <issue> --merge --push --head <commit>
		       gate <issue> --release
		       gate --baseline
		       gate --long-lines <tree>
		""";

	/// <summary>
	///   Runs the gate.
	/// </summary>
	/// <param name="args">
	///   The issue number, then <c>--merge</c> to run the slow tier or <c>--push</c> to push on a pass, or both with
	///   <c>--head</c> and the full commit the reviewers saw, the only one the merge gate judges and pushes, or
	///   <c>--release</c> to push a held job a person gave the go-ahead; or <c>--baseline</c>; or <c>--long-lines</c> and
	///   a tree, whose added lines alone are judged against the line width.
	/// </param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>0 when the job passed, 1 when it failed or couldn't be gated, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is ["--baseline"])
		{
			return await BaselineAsync(cancellationToken).ConfigureAwait(false);
		}

		if (args is ["--long-lines", string tree])
		{
			return await LongLinesAsync(tree, cancellationToken).ConfigureAwait(false);
		}

		if (args is [string held, "--release"])
		{
			return await ReleaseAsync(held, cancellationToken).ConfigureAwait(false);
		}

		(string? text, bool merge, bool push, string? head) = args switch
		{
			[string only] => (only, false, false, null),
			[string first, "--push"] => (first, false, true, null),
			[string first, "--merge"] => (first, true, false, null),
			[string first, "--merge", "--push", "--head", string commit] when Job.IsCommit(commit) =>
				(first, true, true, commit),
			_ => ((string?)null, false, false, (string?)null),
		};
		if (ParseIssue(text) is not int issue)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		Outcome<GateRun> outcome = await gate
			.GateJobAsync(issue, merge, push, cancellationToken, head).ConfigureAwait(false);
		if (outcome.Value is not GateRun run)
		{
			return await RefuseAsync(outcome.ErrorCode ?? "Gate.Unknown", outcome.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		string verdict = run.Passed ? "PASS" : "FAIL";
		await WriteAsync(output, $"{verdict} {issue} at {run.Head}", cancellationToken).ConfigureAwait(false);
		foreach (GateFailure failure in run.Failures)
		{
			await WriteAsync(output, $"{failure.Code}: {failure.Message}", cancellationToken).ConfigureAwait(false);
		}

		if (run.ReusedFrom is DateTimeOffset reused)
		{
			string at = reused.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
			await WriteAsync(output, $"REUSED {issue} checks from {at}: same head and main", cancellationToken)
				.ConfigureAwait(false);
		}

		// Before a refused push's early return: the run passed either way, and /workshop goes by this line alone.
		if (run.NoPersonReview)
		{
			await WriteAsync(output, $"NO PERSON REVIEW {issue}", cancellationToken).ConfigureAwait(false);
		}

		if (run.ErrorCode is not null)
		{
			return await RefuseAsync(run.ErrorCode, run.Message ?? string.Empty, cancellationToken).ConfigureAwait(false);
		}

		if (run.Pushed)
		{
			await WriteAsync(output, $"PUSHED {issue}", cancellationToken).ConfigureAwait(false);
		}

		// A held pass is still a pass: the job goes on to Review, and a person decides on the push.
		if (run.Held)
		{
			await WriteAsync(output, $"HELD {issue}", cancellationToken).ConfigureAwait(false);
		}

		return run.Passed ? Passed : Failed;
	}

	private static int? ParseIssue(string? text)
	{
		return text is not null
			&& int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue)
			&& issue > 0
				? issue
				: null;
	}

	private async Task<int> ReleaseAsync(string text, CancellationToken cancellationToken)
	{
		if (ParseIssue(text) is not int issue)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		Outcome<GateRun> outcome = await gate.ReleaseAsync(issue, cancellationToken).ConfigureAwait(false);
		if (outcome.Value is not GateRun run)
		{
			return await RefuseAsync(outcome.ErrorCode ?? "Gate.Unknown", outcome.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		await WriteAsync(output, $"PUSHED {issue} at {run.Head}", cancellationToken).ConfigureAwait(false);
		return Passed;
	}

	private async Task<int> BaselineAsync(CancellationToken cancellationToken)
	{
		Outcome<TestBaseline> outcome = await gate.BaselineAsync(cancellationToken).ConfigureAwait(false);
		if (outcome.Value is not TestBaseline baseline)
		{
			return await RefuseAsync(outcome.ErrorCode ?? "Gate.Unknown", outcome.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		await WriteAsync(
			output,
			string.Create(CultureInfo.InvariantCulture, $"BASELINE {baseline.Tests} tests at {baseline.Head}"),
			cancellationToken).ConfigureAwait(false);
		if (baseline.Reused)
		{
			await WriteAsync(output, "REUSED the count a merge gate recorded for the same files", cancellationToken)
				.ConfigureAwait(false);
		}

		return Passed;
	}

	private async Task<int> LongLinesAsync(string tree, CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<GateFailure>> outcome =
			await gate.LongLinesAsync(tree, cancellationToken).ConfigureAwait(false);
		if (outcome.Value is not IReadOnlyList<GateFailure> failures)
		{
			return await RefuseAsync(outcome.ErrorCode ?? "Gate.Unknown", outcome.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		foreach (GateFailure failure in failures)
		{
			await WriteAsync(output, $"{failure.Code}: {failure.Message}", cancellationToken).ConfigureAwait(false);
		}

		return failures.Count == 0 ? Passed : Failed;
	}

	private static Task WriteAsync(TextWriter writer, string line, CancellationToken cancellationToken)
	{
		return writer.WriteLineAsync(line.AsMemory(), cancellationToken);
	}

	private async Task<int> RefuseAsync(string code, string message, CancellationToken cancellationToken)
	{
		await WriteAsync(error, $"{code}: {message}", cancellationToken).ConfigureAwait(false);
		return Failed;
	}
}
