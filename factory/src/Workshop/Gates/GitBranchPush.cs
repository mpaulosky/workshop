// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitBranchPush.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Pushes a judged commit to a job's branch on GitHub without running a program the job's worktree or its checkout
///   names. The Gate pushes outside the sandbox, and sandboxed commands can write that git config: an SSH command, a
///   credential helper, a remote's address, a hooks folder. So the push never runs there. It goes from a new bare
///   repository in a folder only its user can open (<see cref="GateFolder" />), made where sandboxed commands can't
///   write, which gets the commit by a fetch from the worktree and is removed afterwards, to
///   <c>https://github.com/&lt;repository&gt;.git</c>: the repository
///   <c>factory/config.json</c> names, and only when the person's <c>WORKSHOP_TRUSTED_REPOSITORIES</c> lists it
///   (<see cref="TrustedRepositories" />). The checkout's <c>origin</c> is never read. The person's own git config
///   still counts, so their credential helper and their SSH command work. No hook from a hooks folder runs; one the
///   person's own config names by itself (<c>hook.&lt;name&gt;.command</c>) still does, outside a job's reach.
/// </summary>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="repository">The repository <c>factory/config.json</c> names, as <c>owner/name</c>, or none.</param>
/// <param name="trustedRepositories">The repositories the person vouches for.</param>
/// <param name="scratchFolder">
///   Where each push makes its temporary folder: <see cref="GateFolder.Cache" />, or a test's own. Never the
///   system's temporary folder, which sandboxed commands can write.
/// </param>
public sealed class GitBranchPush(
	ICommandRunner git, string? repository, IReadOnlyCollection<string> trustedRepositories, string scratchFolder)
{
	/// <summary>
	///   Pushes the commit, by its id, to the full ref of the branch in the trusted repository, and to no other. git
	///   takes a bare id as a ref's name before it reads it as an object's, so the source is <c>&lt;id&gt;^{commit}</c>,
	///   which no ref can be named; the fresh repository holds no ref of the worktree's anyway.
	/// </summary>
	/// <param name="worktree">The job's worktree, which holds the commit.</param>
	/// <param name="commit">The judged commit's full id.</param>
	/// <param name="branch">The job's branch, without <c>refs/heads/</c>.</param>
	/// <param name="beforePush">
	///   Asked after the last other git command and right before <c>git push</c>: a refusal is the answer, and nothing
	///   is pushed.
	/// </param>
	/// <param name="cancellationToken">Stops the push.</param>
	/// <returns>
	///   Success, or <c>Gate.OriginUnverified</c> when no repository is trusted, before any git command runs and with no
	///   folder made; <c>Gate.GitFailed</c> when the temporary folder can't be made, before any git command runs, with
	///   <c>The temporary folder for the push couldn't be made: </c> and the error's own message;
	///   <c>Gate.GitFailed</c> with git's error when the fresh repository can't be made or the fetch fails, as for a
	///   commit or an object the worktree lacks, which isn't fetched from a promisor remote; the refusal of
	///   <paramref name="beforePush" />; or <c>Gate.PushFailed</c> with git's error when git refuses the push.
	/// </returns>
	public async Task<Outcome<bool>> PushAsync(
		string worktree, string commit, string branch, Func<Outcome<bool>> beforePush,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(beforePush);
		if (repository is null)
		{
			return Outcome<bool>.Fail(
				"Gate.OriginUnverified",
				"factory/config.json names no repository on GitHub to push to, so nothing is pushed. Add "
				+ "\"repository\": \"<owner>/<name>\" to it (applying the Workshop again writes it from the origin).");
		}

		if (!TrustedRepositories.Contains(trustedRepositories, repository))
		{
			return Outcome<bool>.Fail(
				"Gate.OriginUnverified",
				$"factory/config.json names {repository}, which {TrustedRepositories.Variable} doesn't list, so nothing is "
				+ "pushed: the config can be changed by sandboxed commands, the variable can't. If "
				+ $"{repository} is this repository, add it to {TrustedRepositories.Variable} in your shell (owner/name, "
				+ "separated by spaces) and gate again.");
		}

		// A scratch folder that is blank, that is a file or that its user may not write: an answer, as for a
		// repository git can't make. init runs with core.sharedRepository=false, so the folder keeps its mode whatever
		// the person's config says.
		Outcome<string> made = GateFolder.Create(scratchFolder, "workshop-branch-push-");
		if (made.Value is not { } folder)
		{
			return Outcome<bool>.Fail(
				"Gate.GitFailed", "The temporary folder for the push couldn't be made: " + made.Message);
		}

		try
		{
			return await PushFromAsync(
					folder, GateFolder.Address(repository), worktree, commit, branch, beforePush, cancellationToken)
				.ConfigureAwait(false);
		}
		finally
		{
			// Removed when the push fails or is stopped too; a killed process leaves its temporary folder. One that can't
			// be removed never replaces what the push answered or the exception that stopped it.
			GateFolder.Remove(folder);
		}
	}

	private async Task<Outcome<bool>> PushFromAsync(
		string folder, string address, string worktree, string commit, string branch, Func<Outcome<bool>> beforePush,
		CancellationToken cancellationToken)
	{
		CommandResult made = await git.RunAsync(GateFolder.InitBare(folder), cancellationToken).ConfigureAwait(false);
		if (made.ExitCode != 0)
		{
			return Outcome<bool>.Fail("Gate.GitFailed", made.Error.Trim());
		}

		// The judged commit by its id, never the branch or HEAD, which can move after it was judged, and none of the
		// worktree's refs or tags. The fetch runs in the fresh repository, so it reads no config of the worktree's; the
		// upload-pack git starts in the worktree to send the objects reads that config, and git lets it name no program
		// there. It starts with WorktreeGit.Options and runs with WorktreeGit.Variables, as every read of a worktree
		// does: an object the worktree lacks fails the fetch, and no promisor remote's program is run for it. No
		// maintenance is started after it. The fetch is the Gate's own, so two settings of the person's that would refuse
		// it are pinned on it, and on it alone, since the push is theirs to steer: protocol.version, because before
		// version 2 git hands over only what a ref points at, and the judged commit is no ref's tip once the branch
		// moved; and protocol.file.allow, because the worktree is a folder on disk.
		CommandResult fetched = await git.RunAsync(
			[.. WorktreeGit.Options, .. GateFolder.On(folder), "-c", "maintenance.auto=false", "-c", "protocol.version=2",
				"-c", "protocol.file.allow=always", "fetch", "--no-tags", "--quiet", "--", Path.GetFullPath(worktree), commit],
			WorktreeGit.Variables, cancellationToken).ConfigureAwait(false);
		if (fetched.ExitCode != 0)
		{
			return Outcome<bool>.Fail("Gate.GitFailed", fetched.Error.Trim());
		}

		// After the last other git command, so nothing the caller rules out here can come about during one.
		Outcome<bool> allowed = beforePush();
		if (allowed.ErrorCode is not null)
		{
			return allowed;
		}

		// To the address itself, which no config of the worktree's or the checkout's can lead elsewhere from here.
		CommandResult pushed = await git.RunAsync(
			[.. GateFolder.On(folder), "push", address, $"{commit}^{{commit}}:refs/heads/{branch}"], cancellationToken)
			.ConfigureAwait(false);
		return pushed.ExitCode == 0
			? Outcome<bool>.Ok(true)
			: Outcome<bool>.Fail("Gate.PushFailed", pushed.Error.Trim());
	}
}
