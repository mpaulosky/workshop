// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Config;
using Workshop.Issues;

namespace Workshop.Jobs;

/// <summary>
///   The commands of <c>factory/bin/job.cs</c>, the only writer of <c>job.json</c>.
/// </summary>
/// <param name="folders">Where the jobs are kept.</param>
/// <param name="config">The Workshop's settings.</param>
/// <param name="issues">The repository's issues: the queue and the jobs' labels.</param>
/// <param name="pulls">The repository's pull requests, for <c>merge</c> and <c>sync</c>.</param>
/// <param name="time">The clock for the history.</param>
/// <param name="output">Where results go.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class JobCli(
	JobFolders folders,
	WorkshopConfig config,
	IIssueTracker issues,
	IPullRequests pulls,
	TimeProvider time,
	TextWriter output,
	TextWriter error)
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
		       job merge <issue>
		       job sync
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
			["merge", string issue] when TryParseIssue(issue, out int number) =>
				await MergeAsync(number, cancellationToken).ConfigureAwait(false),
			["sync"] => await SyncAsync(cancellationToken).ConfigureAwait(false),
			_ => PrintUsage(),
		};
	}

	private static bool TryParseIssue(string text, out int issue)
	{
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out issue) && issue > 0;
	}

	private int New(int issue, string title)
	{
		if (folders.For(issue).ReadJob().ErrorCode != "Job.NotFound")
		{
			return Refuse("Job.AlreadyExists", $"There's already a job for issue {issue}.");
		}

		Save(Job.Start(issue, title));
		return Succeeded;
	}

	private async Task<int> MoveAsync(int issue, string stageName, string? note, CancellationToken cancellationToken)
	{
		// Enum.TryParse also accepts numbers, which would let "3" name a stage.
		if (!Enum.TryParse(stageName, ignoreCase: true, out JobStage stage) || char.IsDigit(stageName[0]))
		{
			return Refuse("Job.UnknownStage", $"There's no stage called '{stageName}'.");
		}

		Outcome<Job> loaded = folders.For(issue).ReadJob();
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
		Outcome<bool> labelled = await SyncLabelAsync(job.Stage, next.Stage, issue, cancellationToken)
			.ConfigureAwait(false);
		if (labelled.ErrorCode is not null)
		{
			return Refuse(labelled.ErrorCode, labelled.Message ?? string.Empty);
		}

		Save(next);
		return Succeeded;
	}

	private async Task<Outcome<bool>> SyncLabelAsync(
		JobStage from, JobStage to, int issue, CancellationToken cancellationToken)
	{
		string? leaving = StageLabel(from);
		string? entering = StageLabel(to);
		if (leaving == entering)
		{
			return Outcome<bool>.Ok(true);
		}

		if (leaving is not null)
		{
			Outcome<bool> removed = await issues.RemoveLabelAsync(issue, leaving, cancellationToken).ConfigureAwait(false);
			if (removed.ErrorCode is not null)
			{
				return removed;
			}
		}

		return entering is null
			? Outcome<bool>.Ok(true)
			: await issues.AddLabelAsync(issue, entering, cancellationToken).ConfigureAwait(false);
	}

	// The label that tells people who has the issue: the Workshop, its author or a person. A finished job has none.
	private string? StageLabel(JobStage stage)
	{
		return stage switch
		{
			JobStage.NeedsInfo => config.Labels.NeedsInfo,
			JobStage.Escalated => config.Labels.NeedsHuman,
			JobStage.Rejected or JobStage.Merged => null,
			_ => config.Labels.InProgress,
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

		Dictionary<int, Job> jobs = folders.ListJobs().ToDictionary(job => job.Issue);
		foreach (QueuedIssue issue in queue)
		{
			string status = jobs.TryGetValue(issue.Number, out Job? job) ? job.Stage.ToString()
				: issue.IsBlocked ? "blocked"
				: "waiting";
			await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{issue.Number}\t{status}\t{issue.Title}").AsMemory(), cancellationToken)
				.ConfigureAwait(false);
		}

		return Succeeded;
	}

	private async Task<int> NextAsync(CancellationToken cancellationToken)
	{
		IReadOnlyList<Job> jobs = folders.ListJobs();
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

		Dictionary<int, Job> started = jobs.ToDictionary(job => job.Issue);
		List<QueuedIssue> unstarted = [.. queue.Where(issue => !started.ContainsKey(issue.Number))];
		if (unstarted.FirstOrDefault(issue => !issue.IsBlocked) is not QueuedIssue oldest)
		{
			// An issue gets one job, ever, so a queued issue that already has one is never picked up; say so, or a person
			// who labels a rejected issue again sees an empty queue and no reason.
			List<Job> withJob = [.. queue.Where(issue => started.ContainsKey(issue.Number)).Select(issue => started[issue.Number])];
			string message = string.Create(
				CultureInfo.InvariantCulture,
				$"No open issue labelled {config.Labels.Queue} is ready for a job; {unstarted.Count} blocked");
			if (withJob.Count > 0)
			{
				string named = string.Join(
					", ",
					withJob.Select(job => string.Create(CultureInfo.InvariantCulture, $"#{job.Issue} {job.Stage}")));
				string verb = withJob.Count == 1 ? "has" : "have";
				message += string.Create(CultureInfo.InvariantCulture, $"; {withJob.Count} already {verb} a job ({named})");
				if (withJob.Any(job => job.Stage is JobStage.Rejected or JobStage.Merged))
				{
					message += ": an issue gets one job, so once its job has ended, file it again as a new issue";
				}
			}

			return Refuse("Queue.Empty", message + ".");
		}

		// Added before the queue label is removed, so a failure between the two never leaves the issue with neither. No
		// job is saved until both succeed, so `next` can simply be run again.
		Outcome<bool> claimed = await issues.AddLabelAsync(oldest.Number, config.Labels.InProgress, cancellationToken)
			.ConfigureAwait(false);
		if (claimed.ErrorCode is null)
		{
			claimed = await issues.RemoveLabelAsync(oldest.Number, config.Labels.Queue, cancellationToken)
				.ConfigureAwait(false);
		}

		if (claimed.ErrorCode is not null)
		{
			return Refuse(claimed.ErrorCode, claimed.Message ?? string.Empty);
		}

		Save(Job.Start(oldest.Number, oldest.Title));
		await output.WriteLineAsync(oldest.Number.ToString(CultureInfo.InvariantCulture).AsMemory(), cancellationToken)
			.ConfigureAwait(false);
		return Succeeded;
	}

	private async Task<int> MergeAsync(int issue, CancellationToken cancellationToken)
	{
		Outcome<Job> loaded = folders.For(issue).ReadJob();
		if (loaded.Value is not Job job)
		{
			return Refuse(loaded);
		}

		// Only an approved job may merge; checking the move first keeps every other job away from GitHub.
		if (job.MoveTo(JobStage.Merged, config.MaxBuildRounds, time.GetUtcNow(), null).Value is null)
		{
			return Refuse("Job.IllegalMove", $"Job {issue} is at {job.Stage}; only an approved job merges.");
		}

		Outcome<IReadOnlyList<PullRequest>> listed = await pulls.ListOpenAsync(cancellationToken).ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<PullRequest> open)
		{
			return Refuse(listed.ErrorCode ?? "GitHub.Failed", listed.Message ?? string.Empty);
		}

		List<PullRequest> mine = [.. open.Where(pull => IsJobBranch(pull.Branch, issue))];
		if (mine is not [PullRequest pull])
		{
			return mine.Count == 0
				? Refuse("Merge.NoPullRequest", $"No open pull request is on a branch of job {issue}.")
				: Refuse("Merge.AmbiguousPullRequest", $"{mine.Count} open pull requests are on branches of job {issue}.");
		}

		// Just after a push GitHub can still show the pull request's old head, whose checks are green.
		Outcome<string> head = await pulls.GetBranchHeadAsync(pull.Branch, cancellationToken).ConfigureAwait(false);
		if (head.Value is not string branchHead)
		{
			return Refuse(head.ErrorCode ?? "GitHub.Failed", head.Message ?? string.Empty);
		}

		if (branchHead != pull.HeadSha)
		{
			return Refuse(
				"Merge.HeadNotCurrent",
				$"PR {pull.Number} still shows {pull.HeadSha}, but {pull.Branch} is at {branchHead}.");
		}

		Outcome<IReadOnlyList<CheckRun>> checks =
			await pulls.ListCheckRunsAsync(pull.HeadSha, cancellationToken).ConfigureAwait(false);
		if (checks.Value is not IReadOnlyList<CheckRun> runs)
		{
			return Refuse(checks.ErrorCode ?? "GitHub.Failed", checks.Message ?? string.Empty);
		}

		if (JudgeChecks(runs, pull) is (string code, string message))
		{
			return Refuse(code, message);
		}

		if (pull.Draft)
		{
			Outcome<bool> ready = await pulls.MarkReadyAsync(pull.Number, cancellationToken).ConfigureAwait(false);
			if (ready.ErrorCode is not null)
			{
				return Refuse(ready.ErrorCode, ready.Message ?? string.Empty);
			}
		}

		Outcome<bool> merged = await pulls.SquashMergeAsync(pull.Number, pull.HeadSha, cancellationToken).ConfigureAwait(false);
		if (merged.ErrorCode is not null)
		{
			return Refuse(merged.ErrorCode, merged.Message ?? string.Empty);
		}

		string note = string.Create(CultureInfo.InvariantCulture, $"Squash-merged PR #{pull.Number}");
		Outcome<Job> moved = job.MoveTo(JobStage.Merged, config.MaxBuildRounds, time.GetUtcNow(), note);

		// The move was checked above, before anything reached GitHub.
		Save(moved.Value!);

		// The pull request is merged whatever happens to the label, so a failure here is only reported.
		Outcome<bool> cleared = await issues.RemoveLabelAsync(issue, config.Labels.InProgress, cancellationToken)
			.ConfigureAwait(false);
		if (cleared.ErrorCode is not null)
		{
			await error.WriteLineAsync(
				$"Merged, but {config.Labels.InProgress} is still on the issue: {cleared.Message}".AsMemory(),
				cancellationToken).ConfigureAwait(false);
		}

		await output.WriteLineAsync(
			string.Create(CultureInfo.InvariantCulture, $"MERGED {issue} PR {pull.Number} at {pull.HeadSha}").AsMemory(),
			cancellationToken).ConfigureAwait(false);
		return Succeeded;
	}

	// A person can merge a job's pull request on GitHub, which job.cs merge never hears about. A job ends here only when
	// a pull request on its branch merged after the job started and none is still open on it.
	private async Task<int> SyncAsync(CancellationToken cancellationToken)
	{
		// A job with no history is still at intake and has no branch.
		List<Job> waiting = [.. folders.ListJobs().Where(job => job.IsActive && job.History.Count > 0)];
		if (waiting.Count == 0)
		{
			return Succeeded;
		}

		Outcome<IReadOnlyList<PullRequest>> listedOpen = await pulls.ListOpenAsync(cancellationToken).ConfigureAwait(false);
		if (listedOpen.Value is not IReadOnlyList<PullRequest> open)
		{
			return Refuse(listedOpen.ErrorCode ?? "GitHub.Failed", listedOpen.Message ?? string.Empty);
		}

		Outcome<IReadOnlyList<MergedPull>> listedMerged =
			await pulls.ListMergedAsync(cancellationToken).ConfigureAwait(false);
		if (listedMerged.Value is not IReadOnlyList<MergedPull> merged)
		{
			return Refuse(listedMerged.ErrorCode ?? "GitHub.Failed", listedMerged.Message ?? string.Empty);
		}

		foreach (Job job in waiting)
		{
			if (open.Any(pull => IsJobBranch(pull.Branch, job.Issue))
				|| merged.FirstOrDefault(pull => IsJobBranch(pull.Branch, job.Issue) && pull.MergedAt > job.History[0].At)
					is not MergedPull done)
			{
				continue;
			}

			// The label goes before the job is saved, so a failed GitHub call leaves the job for the next run.
			Outcome<bool> cleared = await SyncLabelAsync(job.Stage, JobStage.Merged, job.Issue, cancellationToken)
				.ConfigureAwait(false);
			if (cleared.ErrorCode is not null)
			{
				return Refuse(cleared.ErrorCode, cleared.Message ?? string.Empty);
			}

			string note = string.Create(CultureInfo.InvariantCulture, $"PR #{done.Number} was merged outside job.cs");
			Save(job.RecordMerge(time.GetUtcNow(), note));
			await output.WriteLineAsync(
				string.Create(CultureInfo.InvariantCulture, $"MERGED {job.Issue} PR {done.Number}").AsMemory(),
				cancellationToken).ConfigureAwait(false);
		}

		return Succeeded;
	}

	private static bool IsJobBranch(string branch, int issue)
	{
		string number = issue.ToString(CultureInfo.InvariantCulture);
		return branch.StartsWith($"feature/{number}-", StringComparison.Ordinal)
			|| branch.StartsWith($"fix/{number}-", StringComparison.Ordinal);
	}

	// A merge rests on GitHub's checks as well as the local gate, so every run must have finished green. Skipped and
	// neutral runs count as green: GitHub's own required-check rule treats them so.
	private static (string Code, string Message)? JudgeChecks(IReadOnlyList<CheckRun> runs, PullRequest pull)
	{
		if (runs.Count == 0)
		{
			return ("Merge.NoChecks", $"No check has run on {pull.HeadSha} (PR #{pull.Number}) yet.");
		}

		if (runs.Where(run => run.Status != "completed").Select(run => run.Name).ToList() is [_, ..] pending)
		{
			return ("Merge.ChecksPending", $"Still running on PR #{pull.Number}: {string.Join(", ", pending)}.");
		}

		List<string> failed =
		[
			.. runs.Where(run => run.Conclusion is not ("success" or "neutral" or "skipped")).Select(run => $"{run.Name} ({run.Conclusion})"),
		];
		return failed.Count > 0
			? ("Merge.ChecksFailed", $"Failed on PR #{pull.Number}: {string.Join(", ", failed)}.")
			: null;
	}

	private int Show(int issue)
	{
		Outcome<Job> loaded = folders.For(issue).ReadJob();
		if (loaded.Value is not Job job)
		{
			return Refuse(loaded);
		}

		output.WriteLine(JsonSerializer.Serialize(job, WorkshopJson.Default.Job));
		return Succeeded;
	}

	private int List()
	{
		foreach (Job job in folders.ListJobs())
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

	private void Save(Job job)
	{
		folders.For(job.Issue).WriteJob(job);
	}
}
