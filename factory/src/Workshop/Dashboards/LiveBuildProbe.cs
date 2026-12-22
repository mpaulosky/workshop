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
///   the local <c>origin/main</c>, which it never fetches. It asks the worktree's head on every read, ignoring replace
///   refs, and reads the branch at most once a minute for each job and head, since the served page reloads every 5
///   seconds; a new head is read at once, and a failed read is kept for the minute too. A job with no worktree, or one
///   git can't read, is told nothing. A job's agents can write the worktree's git config, and the dashboard runs
///   outside their sandbox, so no read here runs a program that config names: it reads the commits itself, and not
///   through <see cref="IBranchChanges" />, whose <c>git status</c> can.
/// </summary>
/// <param name="folders">Where the jobs' worktrees and <c>intake.json</c> are.</param>
/// <param name="git">Runs git.</param>
/// <param name="settings">The code and test folders, as the Gate's test-first rule reads them.</param>
/// <param name="time">The clock the minute is counted on.</param>
public sealed class LiveBuildProbe(
	JobFolders folders, ICommandRunner git, GateSettings settings, TimeProvider time)
	: IBuildProbe
{
	// What every read of the commits starts with, so git reads each commit's parents from the commit itself: no replace
	// ref, commit-graph file or shallow file, and no hint about the grafts file s_objectReads names. GitBranchChanges
	// says how each one changes the parents. core.fsmonitor names a program, which diff-tree runs too. --no-lazy-fetch
	// starts no fetch of a missing object from a promisor remote, since the config names the program that fetch runs, and
	// a git too old to know the option fails the read, where it would ignore GIT_NO_LAZY_FETCH.
	private static readonly string[] s_asStored =
	[
		"--no-replace-objects", "--no-lazy-fetch", "-c", "core.commitGraph=false",
		"-c", "advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false", "--shallow-file", string.Empty,
	];

	// What every read of the commits runs with: grafts from a file that holds none, and the variable for what
	// --no-lazy-fetch says.
	private static readonly Dictionary<string, string> s_objectReads = new(StringComparer.Ordinal)
	{
		["GIT_GRAFT_FILE"] = "/dev/null",
		["GIT_NO_LAZY_FETCH"] = "1",
	};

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

		IReadOnlyList<BranchCommit>? commits = await ReadCommitsAsync(worktree, cancellationToken).ConfigureAwait(false);
		_commits[issue] = new CachedCommits(head, now, commits);
		return commits;
	}

	// Each commit since origin/main with its files, oldest first, or null when any read fails.
	private async Task<IReadOnlyList<BranchCommit>?> ReadCommitsAsync(
		string worktree, CancellationToken cancellationToken)
	{
		CommandResult listed = await ObjectsAsync(
			worktree, ["rev-list", "--reverse", "--no-merges", "origin/main..HEAD"], cancellationToken).ConfigureAwait(false);
		if (listed.ExitCode != 0)
		{
			return null;
		}

		List<BranchCommit> commits = [];
		foreach (string commit in listed.Output.Split(
			'\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			CommandResult files = await ObjectsAsync(
				worktree,
				["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "--no-textconv", commit],
				cancellationToken).ConfigureAwait(false);
			if (files.ExitCode != 0)
			{
				return null;
			}

			commits.Add(new BranchCommit(commit, files.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries)));
		}

		return commits;
	}

	private Task<CommandResult> ObjectsAsync(
		string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. s_asStored, .. args], s_objectReads, cancellationToken);
	}

	private sealed record CachedCommits(string Head, DateTimeOffset At, IReadOnlyList<BranchCommit>? Commits);
}
