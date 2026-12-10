// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Jobs;

namespace Workshop.Gates;

/// <summary>
///   The command of <c>factory/bin/gate.cs</c>: gates the job's worktree at <c>.worktrees/&lt;issue&gt;</c> and records
///   the result in <c>factory/jobs/&lt;issue&gt;/</c>. It never moves the job; <c>job.cs</c> does that.
/// </summary>
/// <param name="gate">The checks.</param>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="time">The clock for the report.</param>
/// <param name="output">Where the verdict goes.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class GateCli(Gate gate, string repositoryRoot, TimeProvider time, TextWriter output, TextWriter error)
{
	private const int Passed = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;
	private const string Usage = """
		usage: gate <issue> [--merge] [--push]
		       gate --baseline
		""";

	/// <summary>
	///   Runs the gate.
	/// </summary>
	/// <param name="args">
	///   The issue number, then <c>--merge</c> to run the slow tier and <c>--push</c> to push on a pass; or <c>--baseline</c>.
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

		(string? text, bool merge, bool push) = args switch
		{
			[string only] => (only, false, false),
			[string first, "--push"] => (first, false, true),
			[string first, "--merge"] => (first, true, false),
			[string first, "--merge", "--push"] => (first, true, true),
			_ => ((string?)null, false, false),
		};
		if (text is null
			|| !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue)
			|| issue <= 0)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		string jobFolder = Path.Combine(repositoryRoot, "factory", "jobs", text);
		string reportPath = Path.Combine(jobFolder, "gate.json");

		// A report from an earlier run must never outlive a run that couldn't judge the job.
		string summaryPath = Path.Combine(jobFolder, "gate.md");
		foreach (string earlier in (string[])[reportPath, summaryPath])
		{
			if (File.Exists(earlier))
			{
				File.Delete(earlier);
			}
		}

		string worktree = Path.Combine(repositoryRoot, ".worktrees", text);
		if (!Directory.Exists(worktree))
		{
			return await RefuseAsync("Gate.NoWorktree", $"There's no worktree at {worktree}.", cancellationToken)
				.ConfigureAwait(false);
		}

		TestBaseline? baseline = await ReadBaselineAsync(cancellationToken).ConfigureAwait(false);
		GateIntake? intake = await ReadIntakeAsync(jobFolder, cancellationToken).ConfigureAwait(false);
		GateJob job = new(
			JobKinds.Parse(intake?.Kind), intake?.Surfaces?.Contains("ui", StringComparer.Ordinal) == true, merge);
		Outcome<GateResult> outcome = await gate.RunAsync(worktree, baseline, job, cancellationToken).ConfigureAwait(false);
		if (outcome.Value is not GateResult result)
		{
			return await RefuseAsync(outcome.ErrorCode ?? "Gate.Unknown", outcome.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		GateReport report = new(issue, result.Head, result.Passed, time.GetUtcNow(), result.Failures);
		Directory.CreateDirectory(jobFolder);
		await File.WriteAllTextAsync(Path.Combine(jobFolder, "gate.log"), result.Log, cancellationToken).ConfigureAwait(false);

		// checks.sh's own summary of the run (each step, each test project, the failed tests), pass or fail.
		string summary = Path.Combine(worktree, "TestResults", "summary.md");
		if (File.Exists(summary))
		{
			File.Copy(summary, summaryPath, overwrite: true);
		}
		await File.WriteAllTextAsync(
			reportPath, JsonSerializer.Serialize(report, WorkshopJson.Default.GateReport), cancellationToken)
			.ConfigureAwait(false);

		string verdict = result.Passed ? "PASS" : "FAIL";
		await WriteAsync(output, $"{verdict} {issue} at {result.Head}", cancellationToken).ConfigureAwait(false);
		foreach (GateFailure failure in result.Failures)
		{
			await WriteAsync(output, $"{failure.Code}: {failure.Message}", cancellationToken).ConfigureAwait(false);
		}

		if (!result.Passed)
		{
			return Failed;
		}

		if (push)
		{
			Outcome<bool> pushed = await gate.PushAsync(worktree, cancellationToken).ConfigureAwait(false);
			if (pushed.ErrorCode is not null)
			{
				return await RefuseAsync(pushed.ErrorCode, pushed.Message ?? string.Empty, cancellationToken).ConfigureAwait(false);
			}

			await WriteAsync(output, $"PUSHED {issue}", cancellationToken).ConfigureAwait(false);
		}

		return Passed;
	}

	private string BaselinePath => Path.Combine(repositoryRoot, "factory", "jobs", "main-tests.json");

	private async Task<int> BaselineAsync(CancellationToken cancellationToken)
	{
		Outcome<TestBaseline> outcome = await gate.BaselineAsync(repositoryRoot, cancellationToken).ConfigureAwait(false);
		if (outcome.Value is not TestBaseline baseline)
		{
			return await RefuseAsync(outcome.ErrorCode ?? "Gate.Unknown", outcome.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		Directory.CreateDirectory(Path.GetDirectoryName(BaselinePath)!);
		await File.WriteAllTextAsync(
			BaselinePath, JsonSerializer.Serialize(baseline, WorkshopJson.Default.TestBaseline), cancellationToken)
			.ConfigureAwait(false);
		await WriteAsync(
			output,
			string.Create(CultureInfo.InvariantCulture, $"BASELINE {baseline.Tests} tests at {baseline.Head}"),
			cancellationToken).ConfigureAwait(false);
		return Passed;
	}

	// No intake, or one the gate can't read, leaves the kind unknown and no surfaces flagged: the gate then holds the job
	// to test-first and to the snapshot baselines.
	private static async Task<GateIntake?> ReadIntakeAsync(string jobFolder, CancellationToken cancellationToken)
	{
		string path = Path.Combine(jobFolder, "intake.json");
		if (!File.Exists(path))
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize(
				await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), WorkshopJson.Default.GateIntake);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	// A missing or unreadable baseline is the same as none: the gate then fails the job with Gate.NoBaseline.
	private async Task<TestBaseline?> ReadBaselineAsync(CancellationToken cancellationToken)
	{
		if (!File.Exists(BaselinePath))
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize(
				await File.ReadAllTextAsync(BaselinePath, cancellationToken).ConfigureAwait(false),
				WorkshopJson.Default.TestBaseline);
		}
		catch (JsonException)
		{
			return null;
		}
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
