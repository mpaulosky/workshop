using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Judges a job's commits before anything is pushed (docs/plans/workshop.md, "Gate").
/// </summary>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="checks">Runs the main checkout's <c>factory/checks.sh</c>, so a job can't weaken the checks it's held to.</param>
/// <param name="protectedPaths">The patterns no job may change.</param>
public sealed class Gate(ICommandRunner git, ICommandRunner checks, IReadOnlyList<string> protectedPaths)
{
	/// <summary>
	///   Gates the committed state of <paramref name="worktree" />. Every check runs even after one fails, so a builder
	///   sees everything to fix in one round.
	/// </summary>
	/// <param name="worktree">The job's worktree.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>What the gate found, or <c>Gate.DirtyWorktree</c> or <c>Gate.GitFailed</c> when it couldn't judge.</returns>
	public async Task<Outcome<GateResult>> RunAsync(string worktree, CancellationToken cancellationToken)
	{
		CommandResult status = await GitAsync(worktree, ["status", "--porcelain"], cancellationToken).ConfigureAwait(false);
		if (status.ExitCode != 0)
		{
			return GitFailed(status);
		}

		if (status.Output.Length > 0)
		{
			return Outcome<GateResult>.Fail(
				"Gate.DirtyWorktree", "The worktree has uncommitted or untracked files; the gate judges commits only.");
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

		List<GateFailure> failures = [];
		IReadOnlyList<string> touched =
			ProtectedPaths.Touched(protectedPaths, GitDiff.ParseNameStatus(diff.Output).Select(file => file.Path));
		if (touched.Count > 0)
		{
			failures.Add(new GateFailure(
				"Gate.ProtectedPath", $"The job changed protected paths: {string.Join(", ", touched)}."));
		}

		CommandResult checkRun = await checks.RunAsync(["--in", worktree], cancellationToken).ConfigureAwait(false);
		if (checkRun.ExitCode != 0)
		{
			failures.Add(new GateFailure(
				"Gate.ChecksFailed", $"factory/checks.sh exited with {checkRun.ExitCode}; see gate.log."));
		}

		// The two streams can't be interleaved after the fact, so the errors follow under their own heading.
		string log = checkRun.Error.Length == 0 ? checkRun.Output : $"{checkRun.Output}\n==> standard error\n{checkRun.Error}";
		return Outcome<GateResult>.Ok(new GateResult(head.Output.Trim(), failures, log));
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
