// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CostCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.RegularExpressions;

namespace Workshop.Costs;

/// <summary>
///   The command of <c>factory/bin/cost.cs</c>: adds up what a job's agent runs cost, from their Claude Code
///   transcripts, and writes it to <c>factory/jobs/&lt;issue&gt;/cost.json</c>. The orchestrator names each run it
///   starts <c>#&lt;issue&gt; &lt;role&gt;</c>, which is how a run is tied to its job. The orchestrator's own session
///   spans jobs, so <c>cost --run &lt;session id&gt;</c> prices it on its own, from the session's transcript.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="projectsFolder">Claude Code's folder of this repository's sessions (see <see cref="ProjectsFolder" />).</param>
/// <param name="prices">The models' prices.</param>
/// <param name="output">Where the summary goes.</param>
/// <param name="error">Where usage goes, and why a job's cost wasn't written.</param>
public sealed partial class CostCli(
	string repositoryRoot, string projectsFolder, PriceList prices, TextWriter output, TextWriter error)
{
	private const int Done = 0;
	private const int NotFound = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: cost <issue> | cost --run <session id>";

	private readonly JobCosts _costs = new(repositoryRoot, projectsFolder, prices);

	/// <summary>
	///   Where Claude Code keeps the sessions it ran in <paramref name="repository" />: a folder under
	///   <c>projects/</c> named after the path, with every character but a letter or digit turned into <c>-</c>.
	/// </summary>
	/// <param name="claudeFolder">Claude Code's own folder: <c>CLAUDE_CONFIG_DIR</c>, or <c>~/.claude</c>.</param>
	/// <param name="repository">The repository's full path.</param>
	/// <returns>The folder's path.</returns>
	public static string ProjectsFolder(string claudeFolder, string repository)
	{
		return Path.Combine(claudeFolder, "projects", NotLetterOrDigit().Replace(repository, "-"));
	}

	/// <summary>
	///   Claude Code's own folder, where it keeps its sessions: <c>CLAUDE_CONFIG_DIR</c> when it's set, else
	///   <c>~/.claude</c>. <c>cost.cs</c> and a merge in <c>job.cs</c> both price from it.
	/// </summary>
	/// <param name="configured">The value of <c>CLAUDE_CONFIG_DIR</c>, if any.</param>
	/// <returns>The folder's path.</returns>
	public static string ClaudeFolder(string? configured)
	{
		return configured is { Length: > 0 }
			? configured
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
	}

	/// <summary>
	///   Adds up the job's runs and writes <c>cost.json</c>; or, with <c>--run &lt;session id&gt;</c>, prices that
	///   session's own replies (a <c>/workshop run</c>'s orchestrator) and prints them, leaving out its subagents' runs.
	/// </summary>
	/// <param name="args">The issue number, or <c>--run</c> and a session ID.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   0 when it priced the cost, 1 when the session has no transcript or the job's cost couldn't be written, 2
	///   when the arguments were wrong.
	/// </returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is ["--run", string session] && Guid.TryParse(session, out Guid sessionId))
		{
			return await PriceSessionAsync(sessionId.ToString("D"), cancellationToken).ConfigureAwait(false);
		}

		if (args is not [string text]
			|| !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue)
			|| issue <= 0)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		Outcome<JobCost> written = await _costs.WriteAsync(issue, cancellationToken).ConfigureAwait(false);
		if (written.Value is not JobCost job)
		{
			await error.WriteLineAsync($"{written.ErrorCode}: {written.Message}".AsMemory(), cancellationToken)
				.ConfigureAwait(false);
			return NotFound;
		}

		await PrintAsync(job, cancellationToken).ConfigureAwait(false);
		return Done;
	}

	// The session's own transcript is <projects>/<session>.jsonl; its subagents' runs are in <session>/subagents/, which
	// this never reads, and any reply marked as a subagent's is left out, so no run is counted twice.
	private async Task<int> PriceSessionAsync(string session, CancellationToken cancellationToken)
	{
		string transcript = Path.Combine(projectsFolder, session + ".jsonl");
		if (!File.Exists(transcript))
		{
			await error.WriteLineAsync(
				$"NONE {session}: no transcript at {transcript}".AsMemory(), cancellationToken).ConfigureAwait(false);
			return NotFound;
		}

		IReadOnlyList<TokenUsage> replies = Transcript.ReadUsage(
			await File.ReadAllLinesAsync(transcript, cancellationToken).ConfigureAwait(false), mainThreadOnly: true);
		SortedSet<string> unpriced = new(StringComparer.Ordinal);
		decimal usd = _costs.Price(replies, unpriced);
		await PrintUnpricedAsync(unpriced, cancellationToken).ConfigureAwait(false);
		await WriteAsync(
			string.Create(CultureInfo.InvariantCulture, $"ORCHESTRATOR {session} ${usd:0.0000} ({replies.Count} replies)"),
			cancellationToken).ConfigureAwait(false);
		return Done;
	}

	[GeneratedRegex("[^A-Za-z0-9]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex NotLetterOrDigit();

	private async Task PrintAsync(JobCost job, CancellationToken cancellationToken)
	{
		if (job.Runs.Count == 0)
		{
			await PrintIncompleteAsync(job, cancellationToken).ConfigureAwait(false);
			await WriteAsync($"NONE {job.Issue}: no agent runs named #{job.Issue} in {projectsFolder}", cancellationToken)
				.ConfigureAwait(false);
			return;
		}

		foreach (AgentRunCost run in job.Runs)
		{
			await WriteAsync(
				string.Create(
					CultureInfo.InvariantCulture,
					$"{run.Agent}\t{run.Description}\t{run.PromptTokens} in\t{run.OutputTokens} out\t${run.Usd:0.0000}"),
				cancellationToken).ConfigureAwait(false);
		}

		await PrintUnpricedAsync(job.Unpriced, cancellationToken).ConfigureAwait(false);
		await PrintIncompleteAsync(job, cancellationToken).ConfigureAwait(false);
		await WriteAsync(
			string.Create(
				CultureInfo.InvariantCulture, $"TOTAL {job.Issue} ${job.TotalUsd:0.0000} ({job.Runs.Count} agent runs)"),
			cancellationToken).ConfigureAwait(false);
	}

	private async Task PrintIncompleteAsync(JobCost job, CancellationToken cancellationToken)
	{
		if (job.MayBeTooLow)
		{
			await WriteAsync(
				$"INCOMPLETE {job.Issue}: a link to an agent record leads to nothing, so the total may be too low",
				cancellationToken).ConfigureAwait(false);
		}
	}

	private async Task PrintUnpricedAsync(IEnumerable<string> models, CancellationToken cancellationToken)
	{
		foreach (string model in models)
		{
			await WriteAsync($"UNPRICED {model}: counted as $0; add it to prices in factory/prices.json", cancellationToken)
				.ConfigureAwait(false);
		}
	}

	private Task WriteAsync(string line, CancellationToken cancellationToken)
	{
		return output.WriteLineAsync(line.AsMemory(), cancellationToken);
	}
}
