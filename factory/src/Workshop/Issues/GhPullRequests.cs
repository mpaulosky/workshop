// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhPullRequests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Workshop.Issues;

/// <summary>
///   The repository's pull requests through the <c>gh</c> CLI. <c>gh</c> fills <c>{owner}/{repo}</c> from the repository
///   it runs in.
/// </summary>
/// <param name="gh">Runs <c>gh</c>.</param>
public sealed class GhPullRequests(ICommandRunner gh) : IPullRequests
{
	// One page is enough: the Workshop has only a few pull requests open, and a commit has a handful of checks.
	private const string PageSize = "per_page=100";

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<PullRequest>>> ListOpenAsync(CancellationToken cancellationToken)
	{
		Outcome<List<GitHubPullRequest>> listed = await GetAsync(
			["api", "-X", "GET", "repos/{owner}/{repo}/pulls", "-f", "state=open", "-f", PageSize],
			WorkshopJson.Default.ListGitHubPullRequest,
			cancellationToken).ConfigureAwait(false);
		return listed.Value is List<GitHubPullRequest> pulls
			? Outcome<IReadOnlyList<PullRequest>>.Ok(
				[.. pulls.Select(pull => new PullRequest(pull.Number, pull.Head.Ref, pull.Head.Sha, pull.Draft))])
			: Outcome<IReadOnlyList<PullRequest>>.Fail(listed.ErrorCode ?? "GitHub.Failed", listed.Message ?? string.Empty);
	}

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<MergedPull>>> ListMergedAsync(CancellationToken cancellationToken)
	{
		// GitHub has no "merged" state to ask for, so the closed ones are listed and the unmerged dropped. One page of
		// the most recently updated is enough: a job's slot is held by a recent pull request.
		Outcome<List<GitHubPullRequest>> listed = await GetAsync(
			["api", "-X", "GET", "repos/{owner}/{repo}/pulls", "-f", "state=closed", "-f", "base=main", "-f", "sort=updated",
				"-f", "direction=desc", "-f", PageSize],
			WorkshopJson.Default.ListGitHubPullRequest,
			cancellationToken).ConfigureAwait(false);
		return listed.Value is List<GitHubPullRequest> pulls
			? Outcome<IReadOnlyList<MergedPull>>.Ok(
				[
					.. pulls.Where(pull => pull.MergedAt is not null)
						.Select(pull => new MergedPull(pull.Number, pull.Head.Ref, pull.MergedAt!.Value)),
				])
			: Outcome<IReadOnlyList<MergedPull>>.Fail(listed.ErrorCode ?? "GitHub.Failed", listed.Message ?? string.Empty);
	}

	/// <inheritdoc />
	public async Task<Outcome<string>> GetBranchHeadAsync(string branch, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(branch);

		// The slashes are part of the ref's path, so each part is escaped on its own.
		string path = string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
		Outcome<GitHubRef> read = await GetAsync(
			["api", "-X", "GET", $"repos/{{owner}}/{{repo}}/git/ref/heads/{path}"],
			WorkshopJson.Default.GitHubRef,
			cancellationToken).ConfigureAwait(false);
		return read.Value is GitHubRef found
			? Outcome<string>.Ok(found.Object.Sha)
			: Outcome<string>.Fail(read.ErrorCode ?? "GitHub.Failed", read.Message ?? string.Empty);
	}

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<CheckRun>>> ListCheckRunsAsync(string sha, CancellationToken cancellationToken)
	{
		Outcome<GitHubCheckRuns> listed = await GetAsync(
			["api", "-X", "GET", $"repos/{{owner}}/{{repo}}/commits/{Uri.EscapeDataString(sha)}/check-runs", "-f", PageSize],
			WorkshopJson.Default.GitHubCheckRuns,
			cancellationToken).ConfigureAwait(false);
		return listed.Value is GitHubCheckRuns runs
			? Outcome<IReadOnlyList<CheckRun>>.Ok(runs.CheckRuns)
			: Outcome<IReadOnlyList<CheckRun>>.Fail(listed.ErrorCode ?? "GitHub.Failed", listed.Message ?? string.Empty);
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> MarkReadyAsync(int number, CancellationToken cancellationToken)
	{
		// GitHub's public REST API has no endpoint for this, so gh pr ready makes the GraphQL call. A Claude Code cloud
		// session can't reach GraphQL, but offers a REST route for it; elsewhere that route doesn't exist, so it's tried
		// only after gh pr ready failed, and gh pr ready's error is the one reported.
		string pull = number.ToString(CultureInfo.InvariantCulture);
		Outcome<bool> ready = await RunAsync(["pr", "ready", pull], cancellationToken).ConfigureAwait(false);
		if (ready.ErrorCode is null)
		{
			return ready;
		}

		Outcome<bool> fallback = await RunAsync(
			["api", "-X", "POST", $"repos/{{owner}}/{{repo}}/pulls/{pull}/ccr/ready_for_review"],
			cancellationToken).ConfigureAwait(false);
		return fallback.ErrorCode is null ? fallback : ready;
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> SquashMergeAsync(int number, string sha, CancellationToken cancellationToken)
	{
		// With sha, GitHub refuses the merge when the head moved after the checks were judged.
		return await RunAsync(
			["api", "-X", "PUT", string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/pulls/{number}/merge"),
				"-f", "merge_method=squash", "-f", $"sha={sha}"],
			cancellationToken).ConfigureAwait(false);
	}

	private async Task<Outcome<bool>> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		CommandResult result = await gh.RunAsync(args, cancellationToken).ConfigureAwait(false);
		return result.ExitCode == 0 ? Outcome<bool>.Ok(true) : Outcome<bool>.Fail("GitHub.Failed", result.Error.Trim());
	}

	private async Task<Outcome<T>> GetAsync<T>(
		IReadOnlyList<string> args, JsonTypeInfo<T> type, CancellationToken cancellationToken)
		where T : class
	{
		CommandResult result = await gh.RunAsync(args, cancellationToken).ConfigureAwait(false);
		if (result.ExitCode != 0)
		{
			return Outcome<T>.Fail("GitHub.Failed", result.Error.Trim());
		}

		try
		{
			return JsonSerializer.Deserialize(result.Output, type) is T value
				? Outcome<T>.Ok(value)
				: Outcome<T>.Fail("GitHub.BadResponse", "GitHub answered with null.");
		}
		catch (JsonException exception)
		{
			return Outcome<T>.Fail("GitHub.BadResponse", exception.Message);
		}
	}
}
