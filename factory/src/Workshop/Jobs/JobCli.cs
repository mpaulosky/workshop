using System.Globalization;
using System.Text.Json;

using Workshop.Config;
using Workshop.Issues;

namespace Workshop.Jobs;

/// <summary>
///   The commands of <c>factory/bin/job.cs</c>, the only writer of <c>job.json</c>.
/// </summary>
/// <param name="store">Where the jobs are kept.</param>
/// <param name="config">The Workshop's settings.</param>
/// <param name="issues">The repository's issues: the queue and the waiting labels.</param>
/// <param name="time">The clock for the history.</param>
/// <param name="output">Where results go.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class JobCli(
	JobStore store, WorkshopConfig config, IIssueTracker issues, TimeProvider time, TextWriter output, TextWriter error)
{
	private const int Succeeded = 0;
	private const int Refused = 1;
	private const int BadArguments = 2;

	private const string Usage = """
		usage: job new <issue> <title>
		       job move <issue> <stage> [--note <text>]
		       job show <issue>
		       job list
		       job queue
		       job next
		""";

	/// <summary>
	///   Runs one command.
	/// </summary>
	/// <param name="args">The command and its arguments.</param>
	/// <param name="cancellationToken">Cancels a call to GitHub.</param>
	/// <returns>0 when it succeeded, 1 when it was refused, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		return args switch
		{
			["new", string issue, string title] when TryParseIssue(issue, out int number) => New(number, title),
			["move", string issue, string stage] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, stage, null, cancellationToken).ConfigureAwait(false),
			["move", string issue, string stage, "--note", string note] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, stage, note, cancellationToken).ConfigureAwait(false),
			["show", string issue] when TryParseIssue(issue, out int number) => Show(number),
			["list"] => List(),
			["queue"] => await QueueAsync(cancellationToken).ConfigureAwait(false),
			["next"] => await NextAsync(cancellationToken).ConfigureAwait(false),
			_ => PrintUsage(),
		};
	}

	private static bool TryParseIssue(string text, out int issue)
	{
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out issue) && issue > 0;
	}

	private int New(int issue, string title)
	{
		if (store.Load(issue).Value is not null)
		{
			return Refuse("Job.AlreadyExists", $"There's already a job for issue {issue}.");
		}

		store.Save(Job.Start(issue, title));
		return Succeeded;
	}

	private async Task<int> MoveAsync(int issue, string stageName, string? note, CancellationToken cancellationToken)
	{
		// Enum.TryParse also accepts numbers, which would let "3" name a stage.
		if (!Enum.TryParse(stageName, ignoreCase: true, out JobStage stage) || char.IsDigit(stageName[0]))
		{
			return Refuse("Job.UnknownStage", $"There's no stage called '{stageName}'.");
		}

		Outcome<Job> loaded = store.Load(issue);
		if (loaded.Value is not Job job)
		{
			return Refuse(loaded);
		}

		Outcome<Job> moved = job.MoveTo(stage, config.MaxBuildRounds, time.GetUtcNow(), note);
		if (moved.Value is not Job next)
		{
			return Refuse(moved);
		}

		// The labels change before the job is saved, so a failed GitHub call leaves the job where it was and the move
		// can simply be run again.
		Outcome<bool> labelled = await SyncWaitingLabelAsync(job.Stage, next.Stage, issue, cancellationToken)
			.ConfigureAwait(false);
		if (labelled.ErrorCode is not null)
		{
			return Refuse(labelled.ErrorCode, labelled.Message ?? string.Empty);
		}

		store.Save(next);
		return Succeeded;
	}

	private async Task<Outcome<bool>> SyncWaitingLabelAsync(
		JobStage from, JobStage to, int issue, CancellationToken cancellationToken)
	{
		if (WaitingLabel(from) is string leaving)
		{
			return await issues.RemoveLabelAsync(issue, leaving, cancellationToken).ConfigureAwait(false);
		}

		if (WaitingLabel(to) is string entering)
		{
			return await issues.AddLabelAsync(issue, entering, cancellationToken).ConfigureAwait(false);
		}

		return Outcome<bool>.Ok(true);
	}

	// The label that tells people a job waits on them. No legal move goes from one waiting stage to another, so a move
	// removes one label or adds one, never both.
	private string? WaitingLabel(JobStage stage)
	{
		return stage switch
		{
			JobStage.NeedsInfo => config.Labels.NeedsInfo,
			JobStage.Escalated => config.Labels.NeedsHuman,
			_ => null,
		};
	}

	private async Task<int> QueueAsync(CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<QueuedIssue>> queued =
			await issues.ListQueuedAsync(config.Labels.Queue, cancellationToken).ConfigureAwait(false);
		if (queued.Value is not IReadOnlyList<QueuedIssue> queue)
		{
			return Refuse(queued.ErrorCode ?? "GitHub.Failed", queued.Message ?? string.Empty);
		}

		Dictionary<int, Job> jobs = store.List().ToDictionary(job => job.Issue);
		foreach (QueuedIssue issue in queue)
		{
			string status = jobs.TryGetValue(issue.Number, out Job? job) ? job.Stage.ToString() : "waiting";
			await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{issue.Number}\t{status}\t{issue.Title}").AsMemory(), cancellationToken)
				.ConfigureAwait(false);
		}

		return Succeeded;
	}

	private async Task<int> NextAsync(CancellationToken cancellationToken)
	{
		IReadOnlyList<Job> jobs = store.List();
		int active = jobs.Count(job => job.IsActive);
		if (active >= config.Concurrency)
		{
			return Refuse(
				"Queue.Full",
				string.Create(CultureInfo.InvariantCulture, $"{active} job(s) active; concurrency is {config.Concurrency}."));
		}

		Outcome<IReadOnlyList<QueuedIssue>> queued =
			await issues.ListQueuedAsync(config.Labels.Queue, cancellationToken).ConfigureAwait(false);
		if (queued.Value is not IReadOnlyList<QueuedIssue> queue)
		{
			return Refuse(queued.ErrorCode ?? "GitHub.Failed", queued.Message ?? string.Empty);
		}

		HashSet<int> started = [.. jobs.Select(job => job.Issue)];
		if (queue.FirstOrDefault(issue => !started.Contains(issue.Number)) is not QueuedIssue oldest)
		{
			return Refuse("Queue.Empty", $"No open issue labelled {config.Labels.Queue} is waiting for a job.");
		}

		store.Save(Job.Start(oldest.Number, oldest.Title));
		await output.WriteLineAsync(oldest.Number.ToString(CultureInfo.InvariantCulture).AsMemory(), cancellationToken)
			.ConfigureAwait(false);
		return Succeeded;
	}

	private int Show(int issue)
	{
		Outcome<Job> loaded = store.Load(issue);
		if (loaded.Value is not Job job)
		{
			return Refuse(loaded);
		}

		output.WriteLine(JsonSerializer.Serialize(job, WorkshopJson.Default.Job));
		return Succeeded;
	}

	private int List()
	{
		foreach (Job job in store.List())
		{
			output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{job.Issue}\t{job.Stage}\t{job.Round}\t{job.Title}"));
		}

		return Succeeded;
	}

	private int Refuse(Outcome<Job> outcome)
	{
		return Refuse(outcome.ErrorCode ?? "Job.Unknown", outcome.Message ?? string.Empty);
	}

	private int Refuse(string errorCode, string message)
	{
		error.WriteLine($"{errorCode}: {message}");
		return Refused;
	}

	private int PrintUsage()
	{
		error.WriteLine(Usage);
		return BadArguments;
	}
}
