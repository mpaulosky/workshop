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
///   <c>factory/config.json</c> names: never <c>.git/config</c>'s remote, which sandboxed commands can point elsewhere.
/// </summary>
/// <param name="git">Runs <c>git</c> in the main checkout, for the local <c>origin/main</c>.</param>
/// <param name="gh">Runs <c>gh</c>, for GitHub's <c>main</c> and its tree.</param>
/// <param name="repository">The repository's <c>owner/name</c> on GitHub; none refuses every job.</param>
public sealed class GitHubOriginCheck(ICommandRunner git, ICommandRunner gh, string? repository) : IOriginCheck
{
	private const string CommitQuery = ".sha + \" \" + .commit.tree.sha";
	private const string TreeQuery = ".tree[] | .type + \" \" + .sha + \" \" + .path";

	/// <inheritdoc />
	public async Task<Outcome<OriginMain>> ReadAsync(string repositoryRoot, CancellationToken cancellationToken)
	{
		if (repository is null || !WorkshopConfig.IsRepositoryName(repository))
		{
			return Unverified(
				"factory/config.json names no repository on GitHub to check origin/main against, so no job is judged. Add "
				+ "\"repository\": \"<owner>/<name>\" to it (applying the Workshop again writes it from the origin).");
		}

		CommandResult main = await gh.RunAsync(["api", $"repos/{repository}/commits/main", "--jq", CommitQuery],
			cancellationToken).ConfigureAwait(false);
		if (main.ExitCode != 0)
		{
			return Unreachable(main);
		}

		if (main.Output.Trim().Split(' ') is not [string commit, string tree] || !IsObjectId(commit) || !IsObjectId(tree))
		{
			return Unverified($"GitHub's answer for {repository}'s main wasn't a commit and its tree: {main.Output.Trim()}");
		}

		CommandResult local = await git.RunAsync(
				["-C", repositoryRoot, "rev-parse", "--verify", "--quiet", "origin/main^{commit}"], cancellationToken)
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

			if (entry[0] != "tree" || entry[2] != ".config")
			{
				continue;
			}

			// dotnet tool restore reads the tool manifest in a folder's .config too.
			Outcome<List<string[]>> config = await TreeAsync(entry[1], cancellationToken).ConfigureAwait(false);
			if (config.Value is not List<string[]> inConfig)
			{
				return Outcome<OriginMain>.Fail(config.ErrorCode!, config.Message!);
			}

			foreach (string[] tool in inConfig.Where(tool => tool[0] == "blob" && tool[2] == "dotnet-tools.json"))
			{
				blobs[".config/dotnet-tools.json"] = tool[1];
			}
		}

		return Outcome<OriginMain>.Ok(new OriginMain(commit, blobs));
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
					"Gate.OriginUnverified", $"GitHub's tree {tree} of {repository} has an entry the gate can't read: {line}");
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
