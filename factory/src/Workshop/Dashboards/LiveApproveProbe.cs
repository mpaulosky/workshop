// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LiveApproveProbe.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Collections.Concurrent;

using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Asks git and GitHub about a job at Approve, for its card. Git reads the job's worktree, <c>.worktrees/&lt;issue&gt;</c>:
///   its head, and whether that holds the local <c>origin/main</c>, which it never fetches. GitHub is asked for the check
///   runs on that head, at most once a minute for each job and head, since the served page reloads every 5 seconds; a
///   new head is asked about at once. A job without a worktree is asked nothing.
/// </summary>
/// <param name="folders">Where the jobs' worktrees are.</param>
/// <param name="git">Runs git.</param>
/// <param name="pulls">Lists the check runs on a commit.</param>
/// <param name="time">The clock the minute is counted on.</param>
public sealed class LiveApproveProbe(JobFolders folders, ICommandRunner git, IPullRequests pulls, TimeProvider time)
	: IApproveProbe
{
	private static readonly TimeSpan s_checksFor = TimeSpan.FromMinutes(1);

	private readonly ConcurrentDictionary<int, CachedChecks> _checks = new();

	/// <inheritdoc />
	public async Task<ApproveSignals> ReadAsync(Job job, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		string worktree = folders.For(job.Issue).Worktree;
		if (!Directory.Exists(worktree))
		{
			return ApproveSignals.Unknown;
		}

		CommandResult head = await git.RunAsync(["-C", worktree, "rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
		if (head.ExitCode != 0 || head.Output.Trim() is not { Length: > 0 } sha)
		{
			return ApproveSignals.Unknown;
		}

		// merge-base --is-ancestor answers 0 for yes and 1 for no; anything else is git failing to tell.
		CommandResult ancestor = await git.RunAsync(
				["-C", worktree, "merge-base", "--is-ancestor", "origin/main", "HEAD"], cancellationToken)
			.ConfigureAwait(false);
		bool? synced = ancestor.ExitCode switch
		{
			0 => true,
			1 => false,
			_ => null,
		};
		return new ApproveSignals(synced, await ChecksAsync(job.Issue, sha, cancellationToken).ConfigureAwait(false));
	}

	// A failed call is kept for the minute too, so GitHub refusing (as when rate-limited) isn't asked again every reload.
	private async Task<ChecksState?> ChecksAsync(int issue, string head, CancellationToken cancellationToken)
	{
		DateTimeOffset now = time.GetUtcNow();
		if (_checks.TryGetValue(issue, out CachedChecks? cached) && cached.Head == head && now - cached.At < s_checksFor)
		{
			return cached.State;
		}

		Outcome<IReadOnlyList<CheckRun>> runs = await pulls.ListCheckRunsAsync(head, cancellationToken).ConfigureAwait(false);
		ChecksState? state = runs.Value is IReadOnlyList<CheckRun> listed ? CheckRuns.Judge(listed).State : null;
		_checks[issue] = new CachedChecks(head, now, state);
		return state;
	}

	private sealed record CachedChecks(string Head, DateTimeOffset At, ChecksState? State);
}
