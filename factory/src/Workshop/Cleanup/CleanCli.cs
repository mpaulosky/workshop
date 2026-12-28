// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CleanCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Cleanup;

/// <summary>
///   The command of <c>factory/bin/clean.cs</c>: removes the branches and worktrees that are certainly merged. A branch
///   goes only when GitHub says a pull request merged it with the commit it points at (or a later one), and a worktree
///   only when it's under <c>.worktrees/</c> and has nothing uncommitted. Everything else is kept and said so. It runs
///   outside the sandbox, and sandboxed commands can write the checkout's git config and objects, so it never reads or
///   deletes a remote branch through the checkout: it lists, fetches and pushes at
///   <c>https://github.com/&lt;repository&gt;.git</c> from a bare repository of its own, and only when the person's
///   <c>WORKSHOP_TRUSTED_REPOSITORIES</c> lists the repository <c>factory/config.json</c> names. With none it touches
///   no remote, keeps every local branch and says so. Every command in the checkout runs through
///   <see cref="WorktreeGit" />, the two that list its branches and worktrees included, and the ones that change it
///   with every hook off. A branch git deleted with an error, as when a sandboxed command's lock keeps the branch's
///   section in the config, gets a <c>WARNING local</c> line with that error under its <c>DELETED local</c> line.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="pullRequests">The repository's pull requests, from <see cref="PullRequests" />.</param>
/// <param name="output">Where results go.</param>
/// <param name="error">Where refusals and usage go.</param>
/// <param name="repository">The repository <c>factory/config.json</c> names, as <c>owner/name</c>, or none.</param>
/// <param name="trustedRepositories">The repositories the person vouches for.</param>
/// <param name="scratchFolder">
///   Where a run makes its own repository: <see cref="GateFolder.Cache" />, or a test's own. Never the system's
///   temporary folder, which sandboxed commands can write.
/// </param>
public sealed class CleanCli(
	string repositoryRoot, ICommandRunner git, IPullRequests pullRequests, TextWriter output, TextWriter error,
	string? repository, IReadOnlyCollection<string> trustedRepositories, string scratchFolder)
{
	private const int Succeeded = 0;
	private const int Refused = 1;
	private const int BadArguments = 2;
	private const string Main = "main";
	private const string Heads = "refs/heads/";

	// The merged heads the run fetched into its own repository, each with whether the fetch took it.
	private readonly Dictionary<string, bool> _fetched = new(StringComparer.Ordinal);

	/// <summary>
	///   The pull requests <c>clean.cs</c> asks GitHub for, through <see cref="Gh" />: for a trusted repository each
	///   call names it, and <c>gh</c> is left nothing to fill from the checkout's <c>origin</c>. A run with no trusted
	///   repository asks for none, and each call made anyway is refused with <c>GitHub.Failed</c> without running
	///   <c>gh</c>.
	/// </summary>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="repository">The repository <c>factory/config.json</c> names, as <c>owner/name</c>, or none.</param>
	/// <param name="trustedRepositories">The repositories the person vouches for.</param>
	/// <returns>The pull requests.</returns>
	public static IPullRequests PullRequests(
		ICommandRunner gh, string? repository, IReadOnlyCollection<string> trustedRepositories)
	{
		return new GhPullRequests(Gh(gh, repository, trustedRepositories));
	}

	/// <summary>
	///   The <c>gh</c> the scripts call GitHub with. <c>gh</c> fills <c>{owner}</c> and <c>{repo}</c> in an
	///   endpoint from the checkout's <c>origin</c>, which sandboxed commands can change, so for a trusted repository
	///   the runner fills them in with its name first, in the endpoint only, and tells <c>gh pr ready</c> the
	///   repository with <c>--repo</c>. A title, a body or a comment that holds the placeholders stays as written.
	///   With no trusted repository the runner never runs <c>gh</c>, which would ask the repository <c>origin</c>
	///   names: it refuses each call with exit code 1 and an error that says why, which an adapter turns into
	///   <c>GitHub.Failed</c>. Sandboxed commands can write <c>factory/config.json</c> too, so the person's variable
	///   decides. It refuses the call and not the script, so a command that calls no GitHub still works.
	/// </summary>
	/// <param name="gh">Runs <c>gh</c>.</param>
	/// <param name="repository">The repository <c>factory/config.json</c> names, as <c>owner/name</c>, or none.</param>
	/// <param name="trustedRepositories">The repositories the person vouches for.</param>
	/// <returns>
	///   The runner that names the repository, or one that refuses each call when none is trusted; never
	///   <paramref name="gh" /> itself.
	/// </returns>
	public static ICommandRunner Gh(
		ICommandRunner gh, string? repository, IReadOnlyCollection<string> trustedRepositories)
	{
		ArgumentNullException.ThrowIfNull(gh);

		// A name that is no owner/name names no repository on GitHub, whatever the list holds.
		if (repository?.Split('/') is not [string owner, string name])
		{
			return new NoRepository(
				"factory/config.json names no repository on GitHub, so GitHub isn't asked. Add \"repository\": "
				+ "\"<owner>/<name>\" to it.");
		}

		return TrustedRepositories.Contains(trustedRepositories, repository)
			? new NamedRepository(gh, owner, name)
			: new NoRepository(
				$"factory/config.json names {repository}, which {TrustedRepositories.Variable} doesn't list, so GitHub "
				+ $"isn't asked. If that's this repository, add it to {TrustedRepositories.Variable} in your shell.");
	}

	/// <summary>
	///   Cleans up, or only reports what it would with <c>--dry-run</c>.
	/// </summary>
	/// <param name="args">Nothing, or <c>--dry-run</c>.</param>
	/// <param name="cancellationToken">Cancels a call to git or GitHub.</param>
	/// <returns>0 when it succeeded, 1 when it was refused, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is not ([] or ["--dry-run"]))
		{
			await error.WriteLineAsync("usage: clean [--dry-run]".AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		bool dryRun = args.Count > 0;

		// Sandboxed commands can write the checkout's git config, so these two reads carry what every other command
		// here does, whatever git would run for them today.
		CommandResult locals = await WorktreeGit.ReadAsync(
			git, repositoryRoot, ["for-each-ref", "--format=%(refname:lstrip=2) %(objectname)", "refs/heads"],
			cancellationToken).ConfigureAwait(false);
		CommandResult worktrees = await WorktreeGit
			.ReadAsync(git, repositoryRoot, ["worktree", "list", "--porcelain"], cancellationToken).ConfigureAwait(false);
		if (new[] { locals, worktrees }.FirstOrDefault(result => result.ExitCode != 0) is { } failed)
		{
			return await RefuseAsync("Clean.GitFailed", failed.Error.Trim(), cancellationToken).ConfigureAwait(false);
		}

		Dictionary<string, string> localTips = Tips(locals.Output);
		List<(string Path, string? Branch)> checkouts = Checkouts(worktrees.Output);

		// The config can be changed by sandboxed commands, the person's variable can't: no remote is touched for a
		// repository the variable doesn't list, and the checkout's origin is never a fallback.
		if (repository is null || !TrustedRepositories.Contains(trustedRepositories, repository))
		{
			string why = repository is null
				? "names no repository"
				: $"names {repository}, which {TrustedRepositories.Variable} doesn't list";
			await output.WriteLineAsync(
				$"SKIPPED origin: factory/config.json {why}, so no remote branch is read or deleted.".AsMemory(),
				cancellationToken).ConfigureAwait(false);

			// Only the repository gh would read from the checkout's origin could say what merged, and that name is as
			// writable as the config: no pull request is asked for, and every local branch and worktree stays. The
			// tips never hold main.
			foreach (string branch in localTips.Keys)
			{
				await output.WriteLineAsync(
					$"KEPT local {branch}: no trusted repository can say whether it merged".AsMemory(), cancellationToken)
					.ConfigureAwait(false);
			}

			await PruneAsync(dryRun, cancellationToken).ConfigureAwait(false);
			return Succeeded;
		}

		Outcome<string> made = GateFolder.Create(scratchFolder, "workshop-clean-");
		if (made.Value is not { } folder)
		{
			return await RefuseAsync(
				"Clean.GitFailed",
				"The temporary folder for the trusted repository's branches couldn't be made: " + made.Message,
				cancellationToken).ConfigureAwait(false);
		}

		try
		{
			Trusted trusted = new(folder, GateFolder.Address(repository));
			CommandResult listed = await git.RunAsync(GateFolder.InitBare(folder), cancellationToken).ConfigureAwait(false);
			if (listed.ExitCode == 0)
			{
				// To the address itself, from a repository whose config only this run and the person wrote.
				listed = await git.RunAsync(
					[.. GateFolder.On(folder), "ls-remote", trusted.Address, Heads + "*"], cancellationToken)
					.ConfigureAwait(false);
			}

			// A remote that can't be read isn't one with no branches: nothing is cleaned, local or remote.
			return listed.ExitCode == 0
				? await CleanAsync(localTips, RemoteTips(listed.Output), checkouts, trusted, dryRun, cancellationToken)
					.ConfigureAwait(false)
				: await RefuseAsync("Clean.GitFailed", listed.Error.Trim(), cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			// Removed however the run ends; a killed process leaves its folder.
			GateFolder.Remove(folder);
		}
	}

	private async Task<int> CleanAsync(
		Dictionary<string, string> localTips, Dictionary<string, string> remoteTips,
		List<(string Path, string? Branch)> checkouts, Trusted trusted, bool dryRun, CancellationToken cancellationToken)
	{
		// Every branch is looked up before anything is deleted, so a GitHub failure leaves the repository as it was.
		Dictionary<string, IReadOnlyList<BranchPull>> pulls = [];
		foreach (string branch in localTips.Keys.Union(remoteTips.Keys))
		{
			Outcome<IReadOnlyList<BranchPull>> listed =
				await pullRequests.ListForBranchAsync(branch, cancellationToken).ConfigureAwait(false);
			if (listed.Value is not IReadOnlyList<BranchPull> found)
			{
				// clean.cs has always refused any GitHub failure under its own code, and its output stays the same.
				return await RefuseAsync("Clean.GitHubFailed", listed.Message ?? string.Empty, cancellationToken)
					.ConfigureAwait(false);
			}

			pulls[branch] = found;
		}

		foreach ((string branch, string tip) in localTips)
		{
			string warning = string.Empty;
			string? kept = await KeepAsync(tip, pulls[branch], local: true, trusted, cancellationToken).ConfigureAwait(false);
			if (kept is null)
			{
				(kept, warning) = await RemoveLocalAsync(branch, checkouts, dryRun, cancellationToken).ConfigureAwait(false);
			}

			await ReportAsync("local", branch, tip, kept, dryRun, cancellationToken).ConfigureAwait(false);
			if (warning.Length > 0)
			{
				await output.WriteLineAsync($"WARNING local {branch}: {warning}".AsMemory(), cancellationToken)
					.ConfigureAwait(false);
			}
		}

		foreach ((string branch, string tip) in remoteTips)
		{
			string? kept = await KeepAsync(tip, pulls[branch], local: false, trusted, cancellationToken).ConfigureAwait(false)
				?? await RemoveRemoteAsync(branch, tip, trusted, dryRun, cancellationToken).ConfigureAwait(false);
			await ReportAsync("origin", branch, tip, kept, dryRun, cancellationToken).ConfigureAwait(false);
		}

		await PruneAsync(dryRun, cancellationToken).ConfigureAwait(false);
		return Succeeded;
	}

	// Drops git's records of the worktrees whose folder is already gone, with no hook; a dry run changes nothing. No
	// record is dropped while a worktree's folder is still there without its .git: its branch is kept for it, and
	// without the record a later run would delete that branch.
	private async Task PruneAsync(bool dryRun, CancellationToken cancellationToken)
	{
		if (!dryRun)
		{
			await WorktreeGit.PruneAsync(git, repositoryRoot, cancellationToken).ConfigureAwait(false);
		}
	}

	// Why the branch must stay, or null when a pull request merged everything on it.
	private async Task<string?> KeepAsync(
		string tip, IReadOnlyList<BranchPull> pulls, bool local, Trusted trusted, CancellationToken cancellationToken)
	{
		if (pulls.FirstOrDefault(pull => pull.Open) is { } open)
		{
			return string.Create(CultureInfo.InvariantCulture, $"#{open.Number} is open");
		}

		List<BranchPull> merged = [.. pulls.Where(pull => pull.Merged)];
		foreach (BranchPull pull in merged)
		{
			if (pull.Head == tip
				|| await BehindAsync(tip, pull.Head, local, trusted, cancellationToken).ConfigureAwait(false))
			{
				return null;
			}
		}

		if (merged.Count > 0)
		{
			return string.Create(CultureInfo.InvariantCulture, $"has commits that #{merged[0].Number} didn't merge");
		}

		return pulls.Count > 0
			? string.Create(CultureInfo.InvariantCulture, $"#{pulls[0].Number} was closed without merging")
			: "no pull request";
	}

	// Whether a branch is behind the commit that merged. A local branch is asked in the checkout first, and an
	// unknown tip answers no, which keeps the branch. A pull request's head is pushed from somewhere else, so the
	// checkout may lack it: then, and for every remote branch, the head is fetched by its id from the trusted
	// repository into the run's own repository and asked there. Sandboxed commands can write the checkout's objects,
	// so the checkout never answers for a remote branch. A head the trusted repository doesn't hand over proves
	// nothing: the branch is kept.
	private async Task<bool> BehindAsync(
		string tip, string head, bool local, Trusted trusted, CancellationToken cancellationToken)
	{
		string[] behind = ["merge-base", "--is-ancestor", tip, head];
		if (local)
		{
			CommandResult asked = await WorktreeGit.ReadAsync(git, repositoryRoot, behind, cancellationToken)
				.ConfigureAwait(false);

			// 0 is yes and 1 is no; any other code is a commit the checkout lacks.
			if (asked.ExitCode is 0 or 1)
			{
				return asked.ExitCode == 0;
			}
		}

		if (!_fetched.TryGetValue(head, out bool fetched))
		{
			// As the Gate's push fetches: no tags, no maintenance afterwards, and protocol version 2, since before it
			// git hands over only what a ref points at, which a merged head no longer is once its branch is gone.
			fetched = (await git.RunAsync(
				[.. GateFolder.On(trusted.Folder), "-c", "maintenance.auto=false", "-c", "protocol.version=2", "fetch",
					"--no-tags", "--quiet", "--", trusted.Address, head],
				cancellationToken).ConfigureAwait(false)).ExitCode == 0;
			_fetched[head] = fetched;
		}

		return fetched
			&& (await git.RunAsync([.. GateFolder.On(trusted.Folder), .. behind], cancellationToken).ConfigureAwait(false))
			.ExitCode == 0;
	}

	// Why the branch stayed, or null when it's gone, and then what git still wrote as an error, or nothing.
	private async Task<(string? Kept, string Warning)> RemoveLocalAsync(
		string branch, List<(string Path, string? Branch)> checkouts, bool dryRun, CancellationToken cancellationToken)
	{
		string? path = checkouts.FirstOrDefault(checkout => checkout.Branch == branch).Path;
		if (path is not null)
		{
			// git lists the main checkout first.
			string mainCheckout = checkouts[0].Path;
			if (path == mainCheckout)
			{
				return ("checked out in the main checkout", string.Empty);
			}

			if (!path.StartsWith(new JobFolders(mainCheckout).WorktreesFolder + "/", StringComparison.Ordinal))
			{
				return ($"checked out at {WorktreeGit.Shown(path)}, outside .worktrees/", string.Empty);
			}

			// clean.cs runs outside the sandbox, and a job's commands can write the git config its worktree uses: the
			// status, and the check git makes before it removes the worktree, run no program that config names, with
			// every filter and hook off. A status git can't give keeps the worktree, and so does work those commands
			// can hide from git's own status, which this one reports: a file a git setting, info/exclude or an
			// uncommitted .gitignore hides, and a file with an index mark. Only a committed .gitignore hides a file.
			// A worktree whose own .git is gone is refused by that status before git is asked, since git there would
			// answer for this checkout, which ignores the folder: it's kept as well.
			// The removal asks the same status again, right before it lists the filters and hooks to turn off and git
			// removes the worktree, and its error is the reason the worktree is kept.
			CommandResult status = await WorktreeGit.StatusAsync(git, path, cancellationToken).ConfigureAwait(false);
			if (status.ExitCode != 0 || status.Output.Trim().Length > 0)
			{
				return ("its worktree has uncommitted changes", string.Empty);
			}

			if (!dryRun)
			{
				CommandResult removed = await WorktreeGit
					.RemoveUnchangedAsync(git, repositoryRoot, path, cancellationToken).ConfigureAwait(false);
				if (removed.ExitCode != 0)
				{
					return (removed.Error.Trim(), string.Empty);
				}

				await output.WriteLineAsync($"REMOVED worktree {WorktreeGit.Shown(path)}".AsMemory(), cancellationToken)
					.ConfigureAwait(false);
			}
		}

		if (dryRun)
		{
			return (null, string.Empty);
		}

		// git deletes the branch before it removes the branch's section from the config, and exits 0 when it can't write
		// the config, as while a sandboxed command's placeholder locks it: its error is the only sign. Deleting a
		// branch runs the reference-transaction hook, which the checkout's config can name.
		CommandResult deleted = await WorktreeGit
			.ChangeAsync(git, repositoryRoot, ["branch", "-D", branch], cancellationToken).ConfigureAwait(false);
		string error = deleted.Error.Trim();
		return deleted.ExitCode == 0 ? (null, error) : (error, string.Empty);
	}

	private async Task<string?> RemoveRemoteAsync(
		string branch, string tip, Trusted trusted, bool dryRun, CancellationToken cancellationToken)
	{
		if (dryRun)
		{
			return null;
		}

		// To the address itself and the branch's full ref, from the run's own repository. The lease names the commit
		// the branch was at when it was listed, so the trusted repository itself refuses the delete once someone
		// pushed to the branch. The pre-push hook is skipped because a deletion pushes no commit for it to check.
		CommandResult deleted = await git.RunAsync(
			[.. GateFolder.On(trusted.Folder), "push", "--no-verify", $"--force-with-lease={Heads}{branch}:{tip}",
				trusted.Address, $":{Heads}{branch}"],
			cancellationToken).ConfigureAwait(false);
		return deleted.ExitCode == 0 ? null : deleted.Error.Trim();
	}

	private Task ReportAsync(
		string where, string branch, string tip, string? kept, bool dryRun, CancellationToken cancellationToken)
	{
		string line = kept is not null
			? $"KEPT {where} {branch}: {kept}"
			: $"{(dryRun ? "WOULD DELETE" : "DELETED")} {where} {branch} (was {tip})";
		return output.WriteLineAsync(line.AsMemory(), cancellationToken);
	}

	// Branch names hold no spaces. main is never a candidate.
	private static Dictionary<string, string> Tips(string refs)
	{
		return refs.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(line => line.Split(' '))
			.Where(parts => parts[0] is not (Main or "HEAD"))
			.ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
	}

	// The branches of a listing of the trusted repository, "<commit>\t<ref>" a line: only full branch refs, since a
	// pattern matches a ref by its end, and never main.
	private static Dictionary<string, string> RemoteTips(string listing)
	{
		return listing.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(line => line.Split('\t'))
			.Where(parts => parts.Length == 2 && parts[1].StartsWith(Heads, StringComparison.Ordinal)
				&& parts[1][Heads.Length..] != Main)
			.ToDictionary(parts => parts[1][Heads.Length..], parts => parts[0], StringComparer.Ordinal);
	}

	private static List<(string Path, string? Branch)> Checkouts(string porcelain)
	{
		List<(string Path, string? Branch)> checkouts = [];
		foreach (string line in porcelain.Split('\n', StringSplitOptions.RemoveEmptyEntries))
		{
			if (line.StartsWith("worktree ", StringComparison.Ordinal))
			{
				checkouts.Add((line["worktree ".Length..], null));
			}
			else if (line.StartsWith("branch refs/heads/", StringComparison.Ordinal))
			{
				checkouts[^1] = (checkouts[^1].Path, line["branch refs/heads/".Length..]);
			}
		}

		return checkouts;
	}

	private async Task<int> RefuseAsync(string errorCode, string message, CancellationToken cancellationToken)
	{
		await error.WriteLineAsync($"{errorCode}: {message}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return Refused;
	}

	// The run's own repository and the address of the trusted one.
	private sealed record Trusted(string Folder, string Address);

	// The gh of a run with no trusted repository: it answers each call itself, as a gh that failed, and runs nothing.
	// The error holds no "(HTTP 404)", which an adapter reads as GitHub saying the thing is already gone.
	private sealed class NoRepository(string why) : ICommandRunner
	{
		private readonly CommandResult _refused = new(Refused, string.Empty, why + "\n");

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return Task.FromResult(_refused);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return Task.FromResult(_refused);
		}
	}

	// A gh that is asked for one repository by its name: the placeholders gh would fill from the checkout's origin
	// are filled in before it sees them. The adapters run only gh api, whose endpoint is the one argument gh fills
	// them in, and gh pr ready, which reads the repository from the checkout unless it's told one.
	private sealed class NamedRepository(ICommandRunner gh, string owner, string name) : ICommandRunner
	{
		private const string Endpoint = "repos/";

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return gh.RunAsync(Named(args), cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return gh.RunAsync(Named(args), environment, cancellationToken);
		}

		private string[] Named(IReadOnlyList<string> args)
		{
			if (args is ["pr", "ready", ..])
			{
				return [.. args, "--repo", $"{owner}/{name}"];
			}

			// The endpoint is the first argument that starts as one: a field after it is "<name>=<value>".
			int endpoint = args.ToList().FindIndex(arg => arg.StartsWith(Endpoint, StringComparison.Ordinal));
			return [.. args.Select((arg, place) => place == endpoint
				? arg.Replace("{owner}", owner, StringComparison.Ordinal).Replace("{repo}", name, StringComparison.Ordinal)
				: arg)];
		}
	}
}
