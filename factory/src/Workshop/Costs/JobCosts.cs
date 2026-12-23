// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCosts.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Jobs;

namespace Workshop.Costs;

/// <summary>
///   Adds up what a job's agent runs cost, from their Claude Code transcripts, and writes it to the job's
///   <c>cost.json</c>. The orchestrator names each run it starts <c>#&lt;issue&gt; &lt;role&gt;</c>, which is how a run
///   is tied to its job. <c>cost.cs</c> and a merge in <c>job.cs</c> both use it.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="projectsFolder">
///   Claude Code's folder of this repository's sessions (see <see cref="CostCli.ProjectsFolder" />).
/// </param>
/// <param name="prices">The models' prices.</param>
public sealed class JobCosts(string repositoryRoot, string projectsFolder, PriceList prices) : IJobCosts
{
	private const string AgentPrefix = "workshop-";

	/// <summary>
	///   The costs of a repository's jobs, priced with the <c>prices</c> in its <c>factory/config.json</c>, from the
	///   sessions Claude Code keeps under <paramref name="claudeFolder" />. When the prices won't load, every write fails
	///   with the config's error, so a merge only warns that the cost is missing.
	/// </summary>
	/// <param name="repositoryRoot">The main checkout.</param>
	/// <param name="claudeFolder">Claude Code's folder: <c>CLAUDE_CONFIG_DIR</c>, or <c>~/.claude</c>.</param>
	/// <returns>What writes each job's <c>cost.json</c>.</returns>
	public static IJobCosts For(string repositoryRoot, string claudeFolder)
	{
		Outcome<PriceList> prices = PriceList.Load(Path.Combine(repositoryRoot, "factory", "config.json"));
		return prices.Value is PriceList list
			? new JobCosts(repositoryRoot, CostCli.ProjectsFolder(claudeFolder, repositoryRoot), list)
			: new Unpriced(prices.ErrorCode!, prices.Message!);
	}

	/// <inheritdoc />
	public async Task<Outcome<JobCost>> WriteAsync(int issue, CancellationToken cancellationToken)
	{
		string? reading = null;
		try
		{
			List<AgentRunCost> runs = [];
			SortedSet<string> unpriced = new(StringComparer.Ordinal);
			foreach ((string agent, string description, string transcript) in FindRuns(issue))
			{
				reading = transcript;
				IReadOnlyList<TokenUsage> replies = Transcript.ReadUsage(
					await File.ReadAllLinesAsync(transcript, cancellationToken).ConfigureAwait(false));
				decimal usd = Price(replies, unpriced);
				runs.Add(new AgentRunCost(
					agent, description, replies.Sum(reply => reply.PromptTokens), replies.Sum(reply => reply.Output), usd));
			}

			reading = null;
			JobCost job = new(issue, runs.Sum(run => run.Usd), runs, [.. unpriced]);
			new JobFolders(repositoryRoot).For(issue).WriteCost(job);
			return Outcome<JobCost>.Ok(job);
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			// The job is merged by now whatever this throws, so every failure is only a reason the cost is missing.
			return Outcome<JobCost>.Fail(
				"Cost.Unreadable",
				reading is null ? exception.Message : $"{reading}: {exception.Message}");
		}
	}

	/// <summary>
	///   Prices replies, adding each model with no price to <paramref name="unpriced" />, which count as $0.
	/// </summary>
	/// <param name="replies">The replies.</param>
	/// <param name="unpriced">Collects the models with no price.</param>
	/// <returns>Their cost in USD.</returns>
	internal decimal Price(IEnumerable<TokenUsage> replies, SortedSet<string> unpriced)
	{
		decimal usd = 0;
		foreach (TokenUsage reply in replies)
		{
			decimal? cost = prices.CostOf(reply);
			usd += cost ?? 0;
			if (cost is null)
			{
				unpriced.Add(reply.Model);
			}
		}

		return usd;
	}

	// Each run's transcript sits beside a meta file naming its agent type and description:
	// <session>/subagents/agent-<id>.jsonl and agent-<id>.meta.json. A session's folder can link another session's
	// transcripts, so each agent id is yielded once, from its first copy whose transcript exists. Links aren't skipped:
	// one may be a run's only copy.
	private IEnumerable<(string Agent, string Description, string Transcript)> FindRuns(int issue)
	{
		if (!Directory.Exists(projectsFolder))
		{
			yield break;
		}

		string prefix = string.Create(CultureInfo.InvariantCulture, $"#{issue} ");
		IEnumerable<string> metas = Directory
			.EnumerateFiles(projectsFolder, "agent-*.meta.json", SearchOption.AllDirectories)
			.Order(StringComparer.Ordinal);
		HashSet<string> found = new(StringComparer.Ordinal);
		foreach (string meta in metas)
		{
			if (ReadMeta(meta) is not (string agent, string description)
				|| !agent.StartsWith(AgentPrefix, StringComparison.Ordinal)
				|| !description.StartsWith(prefix, StringComparison.Ordinal))
			{
				continue;
			}

			string transcript = meta[..^".meta.json".Length] + ".jsonl";
			if (TranscriptExists(transcript) && found.Add(Path.GetFileName(transcript)))
			{
				yield return (agent, description, transcript);
			}
		}
	}

	// On Unix File.Exists is true for a link whose target is gone, so the file is opened, which follows a link as the
	// read does. File.ResolveLinkTarget doesn't: it takes a relative target's ".." from the path's text, which is wrong
	// in a linked folder. A transcript that is there but can't be opened exists, so the read reports it.
	private static bool TranscriptExists(string path)
	{
		if (!File.Exists(path))
		{
			return false;
		}

		try
		{
			using FileStream transcript = File.OpenRead(path);
			return true;
		}
		catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
		{
			return false;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return true;
		}
	}

	private static (string Agent, string Description)? ReadMeta(string path)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
			JsonElement root = document.RootElement;
			return root.ValueKind == JsonValueKind.Object
				&& root.TryGetProperty("agentType", out JsonElement agent) && agent.ValueKind == JsonValueKind.String
				&& agent.GetString() is string agentType
				&& root.TryGetProperty("description", out JsonElement text) && text.ValueKind == JsonValueKind.String
				&& text.GetString() is string description
				? (agentType, description)
				: null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private sealed class Unpriced(string errorCode, string message) : IJobCosts
	{
		public Task<Outcome<JobCost>> WriteAsync(int issue, CancellationToken cancellationToken)
		{
			return Task.FromResult(Outcome<JobCost>.Fail(errorCode, message));
		}
	}
}
