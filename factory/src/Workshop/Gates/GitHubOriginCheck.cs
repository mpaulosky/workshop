// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitHubOriginCheck.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;
using Workshop.Issues;

namespace Workshop.Gates;

/// <summary>
///   Checks the local <c>origin/main</c> against <c>main</c> on GitHub, through <c>gh api</c> and the repository
///   <c>factory/config.json</c> names, once the person has vouched for it in <see cref="TrustedRepositories" />: never
///   <c>.git/config</c>'s remote, and never the config alone, which sandboxed commands can point elsewhere. A launch
///   profile in <c>factory/bin</c>, which could set the person's variables for the gate, refuses every job.
/// </summary>
/// <param name="git">Runs <c>git</c> in the main checkout, for the local <c>origin/main</c>.</param>
/// <param name="gh">Runs <c>gh</c>, for GitHub's <c>main</c> and its tree.</param>
/// <param name="repository">The repository's <c>owner/name</c> on GitHub; none refuses every job.</param>
/// <param name="trustedRepositories">
///   The repositories the person names in <see cref="TrustedRepositories.Variable" />; one not among them refuses every
///   job.
/// </param>
public sealed class GitHubOriginCheck(
	ICommandRunner git, ICommandRunner gh, string? repository, IReadOnlyCollection<string> trustedRepositories)
	: IOriginCheck
{
	private const string CommitQuery = ".commit.sha + \" \" + .commit.commit.tree.sha";
	private const string TreeQuery = ".tree[] | .type + \" \" + .sha + \" \" + .path";

	// The files read from each of these folders at the root.
	private static readonly Dictionary<string, string[]> SubtreeFiles = new(StringComparer.Ordinal)
	{
		[".config"] = ["dotnet-tools.json"],
		["factory"] = ["checks.sh", "config.json"],
	};

	/// <inheritdoc />
	public async Task<Outcome<OriginMain>> ReadAsync(string repositoryRoot, CancellationToken cancellationToken)
	{
		if (FindLaunchProfiles(repositoryRoot) is [_, ..] profiles)
		{
			string shown = string.Join(", ", profiles.Select(WorktreeGit.Shown));
			return Unverified(
				$"{shown} can set the gate's environment, {TrustedRepositories.Variable} and "
				+ $"{TrustedBuildFiles.Variable} included, and sandboxed commands can write it, so no job is judged. Delete "
				+ "it, run the gate with dotnet run --no-launch-profile, and gate again.");
		}

		if (repository is null || !WorkshopConfig.IsRepositoryName(repository))
		{
			return Unverified(
				"factory/config.json names no repository on GitHub to check origin/main against, so no job is judged. Add "
				+ "\"repository\": \"<owner>/<name>\" to it (applying the Workshop again writes it from the origin).");
		}

		if (!TrustedRepositories.Contains(trustedRepositories, repository))
		{
			return Unverified(
				$"factory/config.json names {repository}, which {TrustedRepositories.Variable} doesn't list, so no job is "
				+ "judged: the config can be changed by sandboxed commands, the variable can't, with no launch profile "
				+ $"beside the gate. If {repository} is this repository, add it to {TrustedRepositories.Variable} in your "
				+ "shell (owner/name, separated by spaces) and gate again.");
		}

		CommandResult main = await gh.RunAsync(["api", $"repos/{repository}/branches/main", "--jq", CommitQuery],
			cancellationToken).ConfigureAwait(false);
		if (main.ExitCode != 0)
		{
			return Unreachable(main);
		}

		if (main.Output.Trim().Split(' ') is not [string commit, string tree] || !IsObjectId(commit) || !IsObjectId(tree))
		{
			return Unverified($"GitHub's answer for {repository}'s main wasn't a commit and its tree: {main.Output.Trim()}");
		}

		// Sandboxed commands can write the checkout's git config, so the read goes through WorktreeGit: a commit the
		// checkout lacks isn't fetched, and reads as a different origin/main.
		CommandResult local = await WorktreeGit.ReadAsync(
				git, repositoryRoot, ["rev-parse", "--verify", "--quiet", "origin/main^{commit}"], cancellationToken)
			.ConfigureAwait(false);
		string localCommit = local.ExitCode == 0 ? local.Output.Trim() : string.Empty;
		if (!string.Equals(localCommit, commit, StringComparison.OrdinalIgnoreCase))
		{
			return Outcome<OriginMain>.Fail(
				"Gate.OriginMismatch",
				$"The local origin/main is {(localCommit.Length == 0 ? "missing" : localCommit)}, but {repository}'s main "
					+ $"on GitHub is {commit}. Fetch it (git fetch origin main) and gate again. If they still differ, "
					+ "something changed the checkout's .git: look before going on.");
		}

		Dictionary<string, string> blobs = new(StringComparer.Ordinal);
		Outcome<List<string[]>> root = await TreeAsync(tree, cancellationToken).ConfigureAwait(false);
		if (root.Value is not List<string[]> entries)
		{
			return Outcome<OriginMain>.Fail(root.ErrorCode!, root.Message!);
		}

		foreach (string[] entry in entries)
		{
			if (entry[0] == "blob")
			{
				blobs[entry[2]] = entry[1];
				continue;
			}

			// dotnet tool restore reads the tool manifest in a folder's .config too, the baseline runs checks.sh, and the
			// Gate takes personReviewsProtected only from a factory/config.json that is GitHub's.
			if (entry[0] != "tree" || SubtreeFiles.GetValueOrDefault(entry[2]) is not string[] wanted)
			{
				continue;
			}

			Outcome<List<string[]>> subtree = await TreeAsync(entry[1], cancellationToken).ConfigureAwait(false);
			if (subtree.Value is not List<string[]> inSubtree)
			{
				return Outcome<OriginMain>.Fail(subtree.ErrorCode!, subtree.Message!);
			}

			foreach (string[] file in inSubtree.Where(file => file[0] == "blob" && wanted.Contains(file[2])))
			{
				blobs[$"{entry[2]}/{file[2]}"] = file[1];
			}
		}

		return Outcome<OriginMain>.Ok(new OriginMain(commit, blobs, tree));
	}

	// Each entry of the tree as its type, id and path.
	private async Task<Outcome<List<string[]>>> TreeAsync(string tree, CancellationToken cancellationToken)
	{
		CommandResult listed = await gh.RunAsync(
			["api", $"repos/{repository}/git/trees/{tree}", "--jq", TreeQuery], cancellationToken).ConfigureAwait(false);
		if (listed.ExitCode != 0)
		{
			return Outcome<List<string[]>>.Fail("Gate.OriginUnverified", Unreachable(listed).Message!);
		}

		List<string[]> entries = [];
		foreach (string line in listed.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
		{
			string[] entry = line.Split(' ', 3);
			if (entry.Length != 3 || !IsObjectId(entry[1]))
			{
				return Outcome<List<string[]>>.Fail(
					"Gate.OriginUnverified",
					$"GitHub's tree {tree} of {repository} has an entry the gate can't read: {WorktreeGit.Shown(line)}");
			}

			entries.Add(entry);
		}

		return Outcome<List<string[]>>.Ok(entries);
	}

	private Outcome<OriginMain> Unreachable(CommandResult failed)
	{
		return Unverified(
			$"The gate couldn't reach GitHub to check origin/main against {repository}'s main, so it judges no job until it "
				+ $"can: {failed.Error.Trim()}. Gate again once GitHub can be reached.");
	}

	// dotnet run gives a file-based app in factory/bin the environment variables of a launch profile beside it: its own
	// <name>.run.json, or Properties/launchSettings.json. Each is named from the repository's root.
	private static List<string> FindLaunchProfiles(string repositoryRoot)
	{
		string bin = Path.Combine(repositoryRoot, "factory", "bin");
		List<string> found = [];
		if (Directory.Exists(bin))
		{
			found.AddRange(Directory.EnumerateFiles(bin, "*.run.json")
				.Select(path => "factory/bin/" + Path.GetFileName(path))
				.Order(StringComparer.Ordinal));
		}

		if (File.Exists(Path.Combine(bin, "Properties", "launchSettings.json")))
		{
			found.Add("factory/bin/Properties/launchSettings.json");
		}

		return found;
	}

	private static Outcome<OriginMain> Unverified(string message)
	{
		return Outcome<OriginMain>.Fail("Gate.OriginUnverified", message);
	}

	// A SHA-1 or SHA-256 object id in hex.
	private static bool IsObjectId(string id)
	{
		return id.Length is 40 or 64 && id.All(char.IsAsciiHexDigit);
	}
}
