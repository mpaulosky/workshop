// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LiveApproveProbe.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Collections.Concurrent;
using System.Globalization;

using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Asks git and GitHub about a job at Approve, for its card. Git reads the job's worktree,
///   <c>.worktrees/&lt;issue&gt;</c>, or, with none, its one branch, <c>feature/&lt;issue&gt;-*</c> or
///   <c>fix/&lt;issue&gt;-*</c>: its head, and whether that holds the local <c>origin/main</c>, which it never fetches;
///   replace refs, which a job's own commands could plant, are ignored. GitHub is asked for the check runs on that
///   head, at most once a minute for each job and head, since the served page reloads every 5 seconds; a new head is
///   asked about at once. Checks follow the local head, not the pull request's: <c>job.cs merge</c> waits until the
///   pull request shows it, so a head not pushed yet is awaiting its checks. A job with neither a worktree nor one
///   branch is asked nothing.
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
		(string at, string? sha) = Directory.Exists(worktree)
			? (worktree, await WorktreeHeadAsync(worktree, cancellationToken).ConfigureAwait(false))
			: (folders.RepositoryRoot, await BranchHeadAsync(job.Issue, cancellationToken).ConfigureAwait(false));
		if (sha is null)
		{
			return ApproveSignals.Unknown;
		}

		// merge-base --is-ancestor answers 0 for yes and 1 for no; anything else is git failing to tell.
		CommandResult ancestor = await git.RunAsync(
				["--no-replace-objects", "-C", at, "merge-base", "--is-ancestor", "origin/main", sha], cancellationToken)
			.ConfigureAwait(false);
		bool? synced = ancestor.ExitCode switch
		{
			0 => true,
			1 => false,
			_ => null,
		};
		return new ApproveSignals(synced, await ChecksAsync(job.Issue, sha, cancellationToken).ConfigureAwait(false));
	}

	private async Task<string?> WorktreeHeadAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult head = await git.RunAsync(
				["--no-replace-objects", "-C", worktree, "rev-parse", "HEAD"], cancellationToken)
			.ConfigureAwait(false);
		return head.ExitCode == 0 && head.Output.Trim() is { Length: > 0 } sha ? sha : null;
	}

	// The branch is named for the job, as job.cs merge finds it; with none, or more than one, no head is the job's.
	private async Task<string?> BranchHeadAsync(int issue, CancellationToken cancellationToken)
	{
		string number = issue.ToString(CultureInfo.InvariantCulture);
		CommandResult listed = await git.RunAsync(
				[
					"--no-replace-objects", "-C", folders.RepositoryRoot, "for-each-ref",
					"--format=%(refname:lstrip=2) %(objectname)",
					$"refs/heads/feature/{number}-*", $"refs/heads/fix/{number}-*"], cancellationToken)
			.ConfigureAwait(false);
		if (listed.ExitCode != 0)
		{
			return null;
		}

		string[] branches =
			listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return branches is [string only] && only.Split(' ') is [_, { Length: > 0 } sha] ? sha : null;
	}

	// A failed call is kept for the minute too, so GitHub refusing (as when rate-limited) isn't asked again every reload.
	private async Task<ChecksState?> ChecksAsync(int issue, string head, CancellationToken cancellationToken)
	{
		DateTimeOffset now = time.GetUtcNow();
		if (_checks.TryGetValue(issue, out CachedChecks? cached) && cached.Head == head && now - cached.At < s_checksFor)
		{
			return cached.State;
		}

		Outcome<IReadOnlyList<CheckRun>> runs =
			await pulls.ListCheckRunsAsync(head, cancellationToken).ConfigureAwait(false);
		ChecksState? state = runs.Value is IReadOnlyList<CheckRun> listed ? CheckRuns.Judge(listed).State : null;
		_checks[issue] = new CachedChecks(head, now, state);
		return state;
	}

	private sealed record CachedChecks(string Head, DateTimeOffset At, ChecksState? State);
}
