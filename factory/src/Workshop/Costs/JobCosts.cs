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

using Microsoft.Win32.SafeHandles;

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
	///   The costs of a repository's jobs, priced with its <c>factory/prices.json</c>, from the sessions Claude Code
	///   keeps under <paramref name="claudeFolder" />. When the prices won't load, every write fails with the price
	///   list's error, so a merge only warns that the cost is missing.
	/// </summary>
	/// <param name="repositoryRoot">The main checkout.</param>
	/// <param name="claudeFolder">Claude Code's folder: <c>CLAUDE_CONFIG_DIR</c>, or <c>~/.claude</c>.</param>
	/// <returns>What writes each job's <c>cost.json</c>.</returns>
	public static IJobCosts For(string repositoryRoot, string claudeFolder)
	{
		Outcome<PriceList> prices = PriceList.ForRepository(repositoryRoot);
		return prices.Value is PriceList list
			? new JobCosts(repositoryRoot, CostCli.ProjectsFolder(claudeFolder, repositoryRoot), list)
			: new Unpriced(prices.ErrorCode!, prices.Message!);
	}

	/// <inheritdoc />
	public async Task<Outcome<JobCost>> WriteAsync(int issue, CancellationToken cancellationToken)
	{
		JobFolders folders = new(repositoryRoot);
		JobFolder folder = folders.For(issue);
		if (folders.Refusal<JobCost>(folder.Path) is Outcome<JobCost> linked)
		{
			return linked;
		}

		string? reading = null;
		try
		{
			List<AgentRunCost> runs = [];
			SortedSet<string> unpriced = new(StringComparer.Ordinal);
			(IReadOnlyList<Run> found, bool mayBeTooLow) = FindRuns(issue);
			foreach ((string agent, string description, string transcript) in found)
			{
				reading = transcript;
				IReadOnlyList<TokenUsage> replies = Transcript.ReadUsage(
					await File.ReadAllLinesAsync(transcript, cancellationToken).ConfigureAwait(false));
				decimal usd = Price(replies, unpriced);
				runs.Add(new AgentRunCost(
					agent, description, replies.Sum(reply => reply.PromptTokens), replies.Sum(reply => reply.Output), usd));
			}

			reading = null;
			JobCost job = new(issue, runs.Sum(run => run.Usd), runs, [.. unpriced], mayBeTooLow);
			folder.WriteCost(job);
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
	// records, so each agent id is counted once, from its first copy whose transcript exists. Links aren't skipped: one
	// may be a run's only copy. A lost record can't say whose run it was, so without a complete copy of that agent's
	// record it may be a run missing from any job's total.
	private (IReadOnlyList<Run> Runs, bool MayBeTooLow) FindRuns(int issue)
	{
		if (!Directory.Exists(projectsFolder))
		{
			return ([], false);
		}

		string prefix = string.Create(CultureInfo.InvariantCulture, $"#{issue} ");
		List<Run> runs = [];
		// Each set holds transcript names, agent-<id>.jsonl, which stand for the agent.
		HashSet<string> found = new(StringComparer.Ordinal);
		HashSet<string> complete = new(StringComparer.Ordinal);
		HashSet<string> lost = new(
			FilesNamed("agent-*.jsonl").Where(IsLost).Select(path => Path.GetFileName(path)),
			StringComparer.Ordinal);
		foreach (string meta in FilesNamed("agent-*.meta.json").Order(StringComparer.Ordinal))
		{
			string transcript = meta[..^".meta.json".Length] + ".jsonl";
			string name = Path.GetFileName(transcript);
			if (IsLost(meta))
			{
				lost.Add(name);
				continue;
			}

			if (ReadMeta(meta) is not (string agent, string description) || !TranscriptExists(transcript))
			{
				continue;
			}

			complete.Add(name);
			if (agent.StartsWith(AgentPrefix, StringComparison.Ordinal)
				&& description.StartsWith(prefix, StringComparison.Ordinal)
				&& found.Add(name))
			{
				runs.Add(new Run(agent, description, transcript));
			}
		}

		return (runs, !lost.IsSubsetOf(complete));
	}

	private IEnumerable<string> FilesNamed(string pattern)
	{
		return Directory.EnumerateFiles(projectsFolder, pattern, SearchOption.AllDirectories);
	}

	private static bool TranscriptExists(string path)
	{
		return File.Exists(path) && !IsLost(path);
	}

	// Whether nothing can be read in the record's place: a link whose target is gone, as when its session was deleted,
	// or a named pipe. It looks for a pipe first, since IsGone opens the file.
	private static bool IsLost(string path)
	{
		return IsPipe(path) || (new FileInfo(path).LinkTarget is not null && IsGone(path));
	}

	// Whether it's a named pipe, or a link to one, found without waiting: opening a pipe only to read it waits for a
	// writer, and opening it for reading and writing doesn't. A pipe's length is 0, so a file with content is never
	// opened here unless its length can't be found. Then, or when it's empty, a file that this user may not write can't
	// be told from a pipe, and counts as one.
	private static bool IsPipe(string path)
	{
		try
		{
			// A link's Length is its own, not its target's.
			if (new FileInfo(RealPath(path)).Length > 0)
			{
				return false;
			}
		}
		catch (UnauthorizedAccessException)
		{
			// Its folder can't be searched, so the read is refused too, and reports it.
			return false;
		}
		catch (IOException)
		{
			// Nothing is there, or RealPath can't say where it is: opening the path itself does.
		}

		try
		{
			using SafeFileHandle handle = File.OpenHandle(
				path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
			return handle.Type == FileHandleType.Pipe;
		}
		catch (UnauthorizedAccessException)
		{
			return true;
		}
		catch (IOException)
		{
			return false;
		}
	}

	// Where the link at this path leads, with every symbolic link on the way followed, each from its folder's real place,
	// as opening it does; the path itself when it's no link. A loop of links throws IOException, and so does a link whose
	// target's name isn't UTF-8: .NET reads U+FFFD in it, which names another file or none.
	internal static string RealPath(string path)
	{
		return new FileInfo(path).LinkTarget is null ? path : RealPlace(path, at => new FileInfo(at).LinkTarget);
	}

	// The real place of anything at this path, or of nothing there: the links in the folders above it are followed too,
	// the same way. linkTarget gives where the link at a path leads as written, or null where none stands.
	internal static string RealPlace(string path, Func<string, string?> linkTarget)
	{
		int links = 0;
		return Follow(Path.GetFullPath(path));

		string Follow(string current)
		{
			if (Path.GetDirectoryName(current) is not string parent)
			{
				return current;
			}

			string folder = Follow(parent);
			string name = Path.GetFileName(current);
			if (name is "" or ".")
			{
				return folder;
			}

			if (name == "..")
			{
				return Path.GetDirectoryName(folder) ?? folder;
			}

			string real = Path.Combine(folder, name);
			if (linkTarget(real) is not string target)
			{
				return real;
			}

			return ++links > 40 || target.Contains('\uFFFD', StringComparison.Ordinal)
				? throw new IOException($"The links in {path} can't be followed.")
				: Follow(Path.Combine(folder, target));
		}
	}

	// On Unix File.Exists is true for a link whose target is gone, so the file is opened, which follows a link as the
	// read does. File.ResolveLinkTarget doesn't: it takes a relative target's ".." from the path's text, which is wrong
	// in a linked folder. A named pipe would make the open wait, so IsPipe has ruled one out by now. A file that is
	// there but can't be opened isn't gone, so the read reports it.
	private static bool IsGone(string path)
	{
		try
		{
			using FileStream file = File.OpenRead(path);
			return false;
		}
		catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
		{
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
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

	private sealed record Run(string Agent, string Description, string Transcript);

	private sealed class Unpriced(string errorCode, string message) : IJobCosts
	{
		public Task<Outcome<JobCost>> WriteAsync(int issue, CancellationToken cancellationToken)
		{
			return Task.FromResult(Outcome<JobCost>.Fail(errorCode, message));
		}
	}
}
