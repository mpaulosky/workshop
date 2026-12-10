// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CleanCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Cleanup;

/// <summary>
///   The command of <c>factory/bin/clean.cs</c>: removes the branches and worktrees that are certainly merged. A branch
///   goes only when GitHub says a pull request merged it with the commit it points at (or a later one), and a worktree
///   only when it's under <c>.worktrees/</c> and has nothing uncommitted. Everything else is kept and said so.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="gh">Runs <c>gh</c>.</param>
/// <param name="output">Where results go.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class CleanCli(
	string repositoryRoot, ICommandRunner git, ICommandRunner gh, TextWriter output, TextWriter error)
{
	private const int Succeeded = 0;
	private const int Refused = 1;
	private const int BadArguments = 2;
	private const string Main = "main";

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
		CommandResult fetched = await GitAsync(["fetch", "--prune", "origin"], cancellationToken).ConfigureAwait(false);
		CommandResult locals = await BranchesAsync("refs/heads", 2, cancellationToken).ConfigureAwait(false);
		CommandResult remotes = await BranchesAsync("refs/remotes/origin", 3, cancellationToken).ConfigureAwait(false);
		CommandResult worktrees = await GitAsync(["worktree", "list", "--porcelain"], cancellationToken)
			.ConfigureAwait(false);
		if (new[] { fetched, locals, remotes, worktrees }.FirstOrDefault(result => result.ExitCode != 0) is { } failed)
		{
			return await RefuseAsync("Clean.GitFailed", failed.Error.Trim(), cancellationToken).ConfigureAwait(false);
		}

		Dictionary<string, string> localTips = Tips(locals.Output);
		Dictionary<string, string> remoteTips = Tips(remotes.Output);

		// Every branch is looked up before anything is deleted, so a GitHub failure leaves the repository as it was.
		Dictionary<string, List<GitHubBranchPull>> pulls = [];
		foreach (string branch in localTips.Keys.Union(remoteTips.Keys))
		{
			Outcome<List<GitHubBranchPull>> listed = await PullsAsync(branch, cancellationToken).ConfigureAwait(false);
			if (listed.Value is not List<GitHubBranchPull> found)
			{
				return await RefuseAsync(listed.ErrorCode ?? "Clean.GitHubFailed", listed.Message ?? string.Empty, cancellationToken)
					.ConfigureAwait(false);
			}

			pulls[branch] = found;
		}

		List<(string Path, string? Branch)> checkouts = Checkouts(worktrees.Output);
		foreach ((string branch, string tip) in localTips)
		{
			string? kept = await KeepAsync(tip, pulls[branch], cancellationToken).ConfigureAwait(false)
				?? await RemoveLocalAsync(branch, checkouts, dryRun, cancellationToken).ConfigureAwait(false);
			await ReportAsync("local", branch, tip, kept, dryRun, cancellationToken).ConfigureAwait(false);
		}

		foreach ((string branch, string tip) in remoteTips)
		{
			string? kept = await KeepAsync(tip, pulls[branch], cancellationToken).ConfigureAwait(false)
				?? await RemoveRemoteAsync(branch, tip, dryRun, cancellationToken).ConfigureAwait(false);
			await ReportAsync("origin", branch, tip, kept, dryRun, cancellationToken).ConfigureAwait(false);
		}

		if (!dryRun)
		{
			await GitAsync(["worktree", "prune"], cancellationToken).ConfigureAwait(false);
		}

		return Succeeded;
	}

	// Why the branch must stay, or null when a pull request merged everything on it.
	private async Task<string?> KeepAsync(string tip, List<GitHubBranchPull> pulls, CancellationToken cancellationToken)
	{
		if (pulls.FirstOrDefault(pull => pull.State == "open") is { } open)
		{
			return string.Create(CultureInfo.InvariantCulture, $"#{open.Number} is open");
		}

		List<GitHubBranchPull> merged = [.. pulls.Where(pull => pull.MergedAt is not null)];
		foreach (GitHubBranchPull pull in merged)
		{
			// A local branch may be behind the commit that merged. An unknown commit answers no, which keeps the branch.
			if (pull.Head.Sha == tip
				|| (await GitAsync(["merge-base", "--is-ancestor", tip, pull.Head.Sha], cancellationToken).ConfigureAwait(false))
					.ExitCode == 0)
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

	private async Task<string?> RemoveLocalAsync(
		string branch, List<(string Path, string? Branch)> checkouts, bool dryRun, CancellationToken cancellationToken)
	{
		string? path = checkouts.FirstOrDefault(checkout => checkout.Branch == branch).Path;
		if (path is not null)
		{
			// git lists the main checkout first.
			string mainCheckout = checkouts[0].Path;
			if (path == mainCheckout)
			{
				return "checked out in the main checkout";
			}

			if (!path.StartsWith(new JobFolders(mainCheckout).WorktreesFolder + "/", StringComparison.Ordinal))
			{
				return $"checked out at {path}, outside .worktrees/";
			}

			CommandResult status = await git.RunAsync(["-C", path, "status", "--porcelain"], cancellationToken)
				.ConfigureAwait(false);
			if (status.ExitCode != 0 || status.Output.Trim().Length > 0)
			{
				return "its worktree has uncommitted changes";
			}

			if (!dryRun)
			{
				CommandResult removed = await GitAsync(["worktree", "remove", path], cancellationToken).ConfigureAwait(false);
				if (removed.ExitCode != 0)
				{
					return removed.Error.Trim();
				}

				await output.WriteLineAsync($"REMOVED worktree {path}".AsMemory(), cancellationToken).ConfigureAwait(false);
			}
		}

		if (dryRun)
		{
			return null;
		}

		CommandResult deleted = await GitAsync(["branch", "-D", branch], cancellationToken).ConfigureAwait(false);
		return deleted.ExitCode == 0 ? null : deleted.Error.Trim();
	}

	private async Task<string?> RemoveRemoteAsync(
		string branch, string tip, bool dryRun, CancellationToken cancellationToken)
	{
		if (dryRun)
		{
			return null;
		}

		// The lease deletes only if origin still points where it was judged. The pre-push hook is skipped because a
		// deletion pushes no commit for it to check, and it would run every check first.
		CommandResult deleted = await GitAsync(
			["push", "--no-verify", $"--force-with-lease={branch}:{tip}", "origin", $":{branch}"], cancellationToken)
			.ConfigureAwait(false);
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

	private async Task<Outcome<List<GitHubBranchPull>>> PullsAsync(string branch, CancellationToken cancellationToken)
	{
		// gh fills {owner} and {repo} from the repository it runs in.
		CommandResult result = await gh.RunAsync(
			["api", $"repos/{{owner}}/{{repo}}/pulls?state=all&per_page=100&head={{owner}}:{Uri.EscapeDataString(branch)}"],
			cancellationToken).ConfigureAwait(false);
		if (result.ExitCode != 0)
		{
			return Outcome<List<GitHubBranchPull>>.Fail("Clean.GitHubFailed", result.Error.Trim());
		}

		try
		{
			return JsonSerializer.Deserialize(result.Output, WorkshopJson.Default.ListGitHubBranchPull) is { } pulls
				? Outcome<List<GitHubBranchPull>>.Ok(pulls)
				: Outcome<List<GitHubBranchPull>>.Fail("Clean.GitHubFailed", "GitHub answered with null.");
		}
		catch (JsonException exception)
		{
			return Outcome<List<GitHubBranchPull>>.Fail("Clean.GitHubFailed", exception.Message);
		}
	}

	private Task<CommandResult> BranchesAsync(string prefix, int strip, CancellationToken cancellationToken)
	{
		return GitAsync(
			["for-each-ref", string.Create(CultureInfo.InvariantCulture, $"--format=%(refname:lstrip={strip}) %(objectname)"), prefix],
			cancellationToken);
	}

	// Branch names hold no spaces. main is never a candidate, and origin/HEAD is only a pointer to it.
	private static Dictionary<string, string> Tips(string refs)
	{
		return refs.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Select(line => line.Split(' '))
			.Where(parts => parts[0] is not (Main or "HEAD"))
			.ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);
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

	private Task<CommandResult> GitAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", repositoryRoot, .. args], cancellationToken);
	}

	private async Task<int> RefuseAsync(string errorCode, string message, CancellationToken cancellationToken)
	{
		await error.WriteLineAsync($"{errorCode}: {message}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return Refused;
	}
}
