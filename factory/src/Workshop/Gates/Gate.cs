// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Gate.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.RegularExpressions;

using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Gates;

/// <summary>
///   Judges a job's commits before anything is pushed (docs/plans/workshop.md, "Gate").
/// </summary>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="checks">Runs the main checkout's <c>factory/checks.sh</c>, so a job can't weaken the checks it's held to.</param>
/// <param name="protectedPaths">The patterns no job may change.</param>
public sealed partial class Gate(ICommandRunner git, ICommandRunner checks, IReadOnlyList<string> protectedPaths)
{
	private const double MinimumLineCoverage = 0.8;
	private const string CodeFolder = "src/";
	private const string TestFolder = "tests/";

	/// <summary>
	///   Gates the committed state of <paramref name="worktree" />. Every check runs even after one fails, so a builder
	///   sees everything to fix in one round.
	/// </summary>
	/// <param name="worktree">The job's worktree.</param>
	/// <param name="baseline">The test count of <c>main</c>, or <see langword="null" /> when none was recorded.</param>
	/// <param name="job">What intake said about the job, and whether to run the slow tier.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>What the gate found, or <c>Gate.DirtyWorktree</c> or <c>Gate.GitFailed</c> when it couldn't judge.</returns>
	public async Task<Outcome<GateResult>> RunAsync(
		string worktree, TestBaseline? baseline, GateJob job, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		JobKind? kind = job.Kind;
		Outcome<bool> clean = await CheckCleanAsync(worktree, cancellationToken).ConfigureAwait(false);
		if (clean.ErrorCode is not null)
		{
			return Outcome<GateResult>.Fail(clean.ErrorCode, clean.Message ?? string.Empty);
		}

		CommandResult head = await GitAsync(worktree, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
		if (head.ExitCode != 0)
		{
			return GitFailed(head);
		}

		CommandResult diff = await GitAsync(
			worktree, ["diff", "-z", "--name-status", "--no-renames", "origin/main...HEAD"], cancellationToken)
			.ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return GitFailed(diff);
		}

		CommandResult mergeBase = await GitAsync(worktree, ["merge-base", "origin/main", "HEAD"], cancellationToken)
			.ConfigureAwait(false);
		if (mergeBase.ExitCode != 0)
		{
			return GitFailed(mergeBase);
		}

		List<GateFailure> failures = [];
		IReadOnlyList<ChangedFile> changed = GitDiff.ParseNameStatus(diff.Output);
		IReadOnlyList<string> touched = ProtectedPaths.Touched(protectedPaths, changed.Select(file => file.Path));
		if (touched.Count > 0)
		{
			failures.Add(new GateFailure(
				"Gate.ProtectedPath", $"The job changed protected paths: {string.Join(", ", touched)}."));
		}

		if (CheckKind(kind, changed) is GateFailure kindViolation)
		{
			failures.Add(kindViolation);
		}

		failures.AddRange(CheckSnapshots(changed, job.Ui));

		// A refactor adds no tests and a test-fix changes no code, so neither has a test commit to put first. A job of
		// unknown kind is held to the rule.
		if (kind is not (JobKind.Refactor or JobKind.TestFix))
		{
			Outcome<GateFailure?> order = await CheckTestFirstAsync(worktree, cancellationToken).ConfigureAwait(false);
			if (order.ErrorCode is not null)
			{
				return Outcome<GateResult>.Fail(order.ErrorCode, order.Message ?? string.Empty);
			}

			if (order.Value is GateFailure notTestFirst)
			{
				failures.Add(notTestFirst);
			}
		}

		string[] checkArgs = job.Merge ? ["--merge", "--in", worktree] : ["--in", worktree];
		CommandResult checkRun = await checks.RunAsync(checkArgs, cancellationToken).ConfigureAwait(false);
		if (checkRun.ExitCode != 0)
		{
			failures.Add(new GateFailure(
				"Gate.ChecksFailed", $"factory/checks.sh exited with {checkRun.ExitCode}; see gate.log."));
		}

		// Coverage and the test count are read only from a run that passed: a failed build or test run leaves no report
		// or count worth judging.
		int tests = CountTests(checkRun.Output);
		if (checkRun.ExitCode == 0 && CheckCoverage(worktree, changed) is GateFailure lowCoverage)
		{
			failures.Add(lowCoverage);
		}

		if (checkRun.ExitCode == 0 && CheckTestCount(tests, mergeBase.Output.Trim(), baseline) is GateFailure fewerTests)
		{
			failures.Add(fewerTests);
		}

		// The two streams can't be interleaved after the fact, so the errors follow under their own heading.
		string log = checkRun.Error.Length == 0 ? checkRun.Output : $"{checkRun.Output}\n==> standard error\n{checkRun.Error}";
		return Outcome<GateResult>.Ok(new GateResult(head.Output.Trim(), failures, log, tests));
	}

	/// <summary>
	///   Counts the tests <c>checks.sh</c> runs on <paramref name="checkout" />, which must be clean and at
	///   <c>origin/main</c>, for the test-count check of later jobs.
	/// </summary>
	/// <param name="checkout">The main checkout.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   The count, or <c>Gate.DirtyWorktree</c>, <c>Gate.NotOnMain</c>, <c>Gate.ChecksFailed</c> or <c>Gate.GitFailed</c>.
	/// </returns>
	public async Task<Outcome<TestBaseline>> BaselineAsync(string checkout, CancellationToken cancellationToken)
	{
		Outcome<bool> clean = await CheckCleanAsync(checkout, cancellationToken).ConfigureAwait(false);
		if (clean.ErrorCode is not null)
		{
			return Outcome<TestBaseline>.Fail(clean.ErrorCode, clean.Message ?? string.Empty);
		}

		CommandResult heads = await GitAsync(checkout, ["rev-parse", "HEAD", "origin/main"], cancellationToken)
			.ConfigureAwait(false);
		if (heads.ExitCode != 0)
		{
			return Outcome<TestBaseline>.Fail("Gate.GitFailed", heads.Error.Trim());
		}

		string[] commits = heads.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (commits is not [string head, string main] || head != main)
		{
			return Outcome<TestBaseline>.Fail(
				"Gate.NotOnMain", "The checkout isn't at origin/main; check out main and pull before counting its tests.");
		}

		CommandResult checkRun = await checks.RunAsync(["--in", checkout], cancellationToken).ConfigureAwait(false);
		return checkRun.ExitCode == 0
			? Outcome<TestBaseline>.Ok(new TestBaseline(head, CountTests(checkRun.Output)))
			: Outcome<TestBaseline>.Fail(
				"Gate.ChecksFailed", $"factory/checks.sh exited with {checkRun.ExitCode} on main; fix main first.");
	}

	/// <summary>
	///   Pushes the worktree's branch to <c>origin</c>. Call it only after <see cref="RunAsync" /> passed at the same head.
	/// </summary>
	/// <param name="worktree">The job's worktree.</param>
	/// <param name="cancellationToken">Stops the push.</param>
	/// <returns><see langword="true" />, or <c>Gate.PushFailed</c> with git's error.</returns>
	public async Task<Outcome<bool>> PushAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult push = await GitAsync(worktree, ["push", "-u", "origin", "HEAD"], cancellationToken).ConfigureAwait(false);
		return push.ExitCode == 0 ? Outcome<bool>.Ok(true) : Outcome<bool>.Fail("Gate.PushFailed", push.Error.Trim());
	}

	// Microsoft.Testing.Platform ends each test project's run with a summary holding "total: <n>".
	[GeneratedRegex(@"^\s*total:\s*(\d+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex TestTotal();

	private static int CountTests(string output)
	{
		return TestTotal().Matches(output).Sum(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
	}

	// The count is compared with main where the branch starts, so a main that moved on since doesn't fail the job.
	private static GateFailure? CheckTestCount(int tests, string branchBase, TestBaseline? baseline)
	{
		if (baseline is null || baseline.Head != branchBase)
		{
			return new GateFailure(
				"Gate.NoBaseline",
				$"No test count for main at {branchBase}, where the branch starts; run gate.cs --baseline on main there.");
		}

		return tests < baseline.Tests
			? new GateFailure(
				"Gate.FewerTests",
				string.Create(
					CultureInfo.InvariantCulture,
					$"{tests} tests ran, but main ran {baseline.Tests} at {baseline.Head}; a job never removes tests."))
			: null;
	}

	private async Task<Outcome<bool>> CheckCleanAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult status = await GitAsync(worktree, ["status", "--porcelain"], cancellationToken).ConfigureAwait(false);
		if (status.ExitCode != 0)
		{
			return Outcome<bool>.Fail("Gate.GitFailed", status.Error.Trim());
		}

		return status.Output.Length > 0
			? Outcome<bool>.Fail(
				"Gate.DirtyWorktree", "The worktree has uncommitted or untracked files; the gate judges commits only.")
			: Outcome<bool>.Ok(true);
	}

	private static GateFailure? CheckKind(JobKind? kind, IReadOnlyList<ChangedFile> changed)
	{
		(string Folder, string Rule)? forbidden = kind switch
		{
			JobKind.Refactor => (TestFolder, "A refactor job changes no tests"),
			JobKind.TestFix => (CodeFolder, "A test-fix job changes no app code"),
			_ => null,
		};
		if (forbidden is not (string folder, string rule))
		{
			return null;
		}

		string[] paths = [.. changed.Select(file => file.Path).Where(path => path.StartsWith(folder, StringComparison.Ordinal))];
		return paths.Length == 0
			? null
			: new GateFailure("Gate.KindViolation", $"{rule}, but this one changed: {string.Join(", ", paths)}.");
	}

	// Verify writes a .received. file where a snapshot differs and never accepts it in checks.sh, so one in the diff was
	// committed by hand. A .verified. baseline may change only on a job intake flagged ui, where the UI reviewer sees it.
	private static IEnumerable<GateFailure> CheckSnapshots(IReadOnlyList<ChangedFile> changed, bool ui)
	{
		string[] received = [.. changed.Where(file => file.Status != "D" && IsSnapshot(file.Path, ".received."))
			.Select(file => file.Path)];
		if (received.Length > 0)
		{
			yield return new GateFailure(
				"Gate.ReceivedSnapshot",
				$"The job committed snapshots that were never accepted: {string.Join(", ", received)}.");
		}

		string[] baselines = [.. changed.Where(file => IsSnapshot(file.Path, ".verified.")).Select(file => file.Path)];
		if (!ui && baselines.Length > 0)
		{
			yield return new GateFailure(
				"Gate.SnapshotChanged",
				$"Intake didn't flag ui, but the job changed snapshot baselines: {string.Join(", ", baselines)}.");
		}
	}

	private static bool IsSnapshot(string path, string marker)
	{
		return Path.GetFileName(path).Contains(marker, StringComparison.Ordinal);
	}

	private static GateFailure? CheckCoverage(string worktree, IReadOnlyList<ChangedFile> changed)
	{
		string[] code = [.. changed.Where(file => file.Status != "D" && file.Path.StartsWith(CodeFolder, StringComparison.Ordinal))
			.Select(file => file.Path)];
		if (code.Length == 0)
		{
			return null;
		}

		string report = Path.Combine(worktree, "TestResults", "coverage", "Cobertura.xml");
		if (!File.Exists(report))
		{
			return new GateFailure("Gate.NoCoverage", "checks.sh passed but wrote no TestResults/coverage/Cobertura.xml.");
		}

		// A changed file missing from the report has no executable lines (an interface or a record, say), so there's
		// nothing to cover.
		Dictionary<string, (int Covered, int Total)> coverage = LineCoverage.Read(report, worktree);
		string[] low =
		[
			.. code
				.Where(path => coverage.TryGetValue(path, out (int Covered, int Total) lines)
					&& lines.Total > 0
					&& (double)lines.Covered / lines.Total < MinimumLineCoverage)
				.Select(path => string.Create(CultureInfo.InvariantCulture, $"{path} ({FlooredPercent(coverage[path])}%)")),
		];
		return low.Length == 0
			? null
			: new GateFailure("Gate.LowCoverage", $"Line coverage of these changed files is under 80%: {string.Join(", ", low)}.");
	}

	// Rounded down, so a file at 79.6% never reads as 80% in a failure.
	private static int FlooredPercent((int Covered, int Total) lines)
	{
		return (int)Math.Floor(100.0 * lines.Covered / lines.Total);
	}

	// The first commit that changes src/ must come after one that changes tests/ alone or with other files, but not in
	// the same commit: the tests are committed, and seen to fail, before the code that makes them pass.
	private async Task<Outcome<GateFailure?>> CheckTestFirstAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult commits = await GitAsync(
			worktree, ["rev-list", "--reverse", "--no-merges", "origin/main..HEAD"], cancellationToken).ConfigureAwait(false);
		if (commits.ExitCode != 0)
		{
			return Outcome<GateFailure?>.Fail("Gate.GitFailed", commits.Error.Trim());
		}

		bool testsCommitted = false;
		foreach (string commit in commits.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			CommandResult files = await GitAsync(
				worktree, ["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", commit], cancellationToken)
				.ConfigureAwait(false);
			if (files.ExitCode != 0)
			{
				return Outcome<GateFailure?>.Fail("Gate.GitFailed", files.Error.Trim());
			}

			string[] paths = files.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
			if (paths.Any(path => path.StartsWith(CodeFolder, StringComparison.Ordinal)))
			{
				return Outcome<GateFailure?>.Ok(testsCommitted
					? null
					: new GateFailure(
						"Gate.NotTestFirst",
						$"Commit {commit} changes src/ before any commit changes tests/; commit the tests first."));
			}

			testsCommitted |= paths.Any(path => path.StartsWith(TestFolder, StringComparison.Ordinal));
		}

		return Outcome<GateFailure?>.Ok(null);
	}

	private static Outcome<GateResult> GitFailed(CommandResult result)
	{
		return Outcome<GateResult>.Fail("Gate.GitFailed", result.Error.Trim());
	}

	private Task<CommandResult> GitAsync(string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. args], cancellationToken);
	}
}
