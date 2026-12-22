// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LiveBuildProbe.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Collections.Concurrent;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Asks git about a job at Build, for its card: the commits its worktree, <c>.worktrees/&lt;issue&gt;</c>, made since
///   the local <c>origin/main</c>, which it never fetches, read through <see cref="IBranchChanges" />. It asks the
///   worktree's head on every read, ignoring replace refs, and reads the branch at most once a minute for each job and
///   head, since the served page reloads every 5 seconds; a new head is read at once, and a failed read is kept for the
///   minute too. A job with no worktree, or one git can't read, is told nothing.
/// </summary>
/// <param name="folders">Where the jobs' worktrees and <c>intake.json</c> are.</param>
/// <param name="git">Runs git.</param>
/// <param name="branches">Reads a worktree's commits.</param>
/// <param name="settings">The code and test folders, as the Gate's test-first rule reads them.</param>
/// <param name="time">The clock the minute is counted on.</param>
public sealed class LiveBuildProbe(
	JobFolders folders, ICommandRunner git, IBranchChanges branches, GateSettings settings, TimeProvider time)
	: IBuildProbe
{
	private static readonly TimeSpan s_branchFor = TimeSpan.FromMinutes(1);

	private readonly ConcurrentDictionary<int, CachedCommits> _commits = new();

	/// <inheritdoc />
	public async Task<BuildSignals> ReadAsync(Job job, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		JobFolder folder = folders.For(job.Issue);
		string worktree = folder.Worktree;
		if (!Directory.Exists(worktree))
		{
			return BuildSignals.Unknown;
		}

		CommandResult head = await git.RunAsync(
				["--no-replace-objects", "-C", worktree, "rev-parse", "HEAD"], cancellationToken)
			.ConfigureAwait(false);
		if (head.ExitCode != 0 || head.Output.Trim() is not { Length: > 0 } sha)
		{
			return BuildSignals.Unknown;
		}

		IReadOnlyList<BranchCommit>? commits =
			await CommitsAsync(job.Issue, worktree, sha, cancellationToken).ConfigureAwait(false);
		if (commits is null)
		{
			return BuildSignals.Unknown;
		}

		// A job of unknown kind is held to test-first, as the Gate holds it.
		bool testFirst = folder.ReadIntake().Value?.Kind is not JobKind kind || JobKinds.CommitsTestsFirst(kind);
		int firstTests = -1;
		for (int i = 0; i < commits.Count; i++)
		{
			if (TestsOnly(commits[i]))
			{
				firstTests = i;
				break;
			}
		}

		bool code = testFirst
			? firstTests >= 0 && commits.Skip(firstTests + 1).Any(ChangesCode)
			: commits.Any(ChangesCode);
		return new BuildSignals(firstTests >= 0, code);
	}

	private bool TestsOnly(BranchCommit commit)
	{
		return commit.Paths.Count > 0 && commit.Paths.All(path => GateSettings.Under(settings.Tests, path));
	}

	private bool ChangesCode(BranchCommit commit)
	{
		return commit.Paths.Any(path => GateSettings.Under(settings.Code, path));
	}

	// The branch's commits, or null when git failed to read them.
	private async Task<IReadOnlyList<BranchCommit>?> CommitsAsync(
		int issue, string worktree, string head, CancellationToken cancellationToken)
	{
		DateTimeOffset now = time.GetUtcNow();
		if (_commits.TryGetValue(issue, out CachedCommits? cached) && cached.Head == head && now - cached.At < s_branchFor)
		{
			return cached.Commits;
		}

		Outcome<BranchChanges> read =
			await branches.ReadAsync(worktree, "origin/main", cancellationToken).ConfigureAwait(false);
		IReadOnlyList<BranchCommit>? commits = read.Value?.Commits;
		_commits[issue] = new CachedCommits(head, now, commits);
		return commits;
	}

	private sealed record CachedCommits(string Head, DateTimeOffset At, IReadOnlyList<BranchCommit>? Commits);
}
