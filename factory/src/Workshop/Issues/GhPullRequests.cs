// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhPullRequests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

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
		Outcome<List<GitHubPullRequest>> listed = await GhCalls.GetAsync(
			gh,
			["api", "-X", "GET", "repos/{owner}/{repo}/pulls", "-f", "state=open", "-f", PageSize],
			WorkshopJson.Default.ListGitHubPullRequest,
			cancellationToken).ConfigureAwait(false);
		return listed.Value is List<GitHubPullRequest> pulls
			? Outcome<IReadOnlyList<PullRequest>>.Ok(
				[.. pulls.Select(pull => new PullRequest(pull.Number, pull.Head.Ref, pull.Head.Sha, pull.Draft))])
			: GhCalls.Carry<List<GitHubPullRequest>, IReadOnlyList<PullRequest>>(listed);
	}

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<MergedPull>>> ListMergedAsync(CancellationToken cancellationToken)
	{
		// GitHub has no "merged" state to ask for, so the closed ones are listed and the unmerged dropped. One page of
		// the most recently updated is enough: an active job's pull request is a recent one.
		Outcome<List<GitHubPullRequest>> listed = await GhCalls.GetAsync(
			gh,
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
			: GhCalls.Carry<List<GitHubPullRequest>, IReadOnlyList<MergedPull>>(listed);
	}

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<BranchPull>>> ListForBranchAsync(
		string branch, CancellationToken cancellationToken)
	{
		// gh fills {owner} only in the endpoint, not in a -f field, so the query stays in the endpoint.
		Outcome<List<GitHubBranchPull>> listed = await GhCalls.GetAsync(
			gh,
			["api", $"repos/{{owner}}/{{repo}}/pulls?state=all&per_page=100&head={{owner}}:{Uri.EscapeDataString(branch)}"],
			WorkshopJson.Default.ListGitHubBranchPull,
			cancellationToken).ConfigureAwait(false);
		return listed.Value is List<GitHubBranchPull> pulls
			? Outcome<IReadOnlyList<BranchPull>>.Ok(
				[.. pulls.Select(pull => new BranchPull(pull.Number, pull.State == "open", pull.MergedAt is not null, pull.Head.Sha))])
			: GhCalls.Carry<List<GitHubBranchPull>, IReadOnlyList<BranchPull>>(listed);
	}

	/// <inheritdoc />
	public async Task<Outcome<string>> GetBranchHeadAsync(string branch, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(branch);

		// The slashes are part of the ref's path, so each part is escaped on its own.
		string path = string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
		Outcome<GitHubRef> read = await GhCalls.GetAsync(
			gh,
			["api", "-X", "GET", $"repos/{{owner}}/{{repo}}/git/ref/heads/{path}"],
			WorkshopJson.Default.GitHubRef,
			cancellationToken).ConfigureAwait(false);
		return read.Value is GitHubRef found
			? Outcome<string>.Ok(found.Object.Sha)
			: GhCalls.Carry<GitHubRef, string>(read);
	}

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<CheckRun>>> ListCheckRunsAsync(string sha, CancellationToken cancellationToken)
	{
		Outcome<GitHubCheckRuns> listed = await GhCalls.GetAsync(
			gh,
			["api", "-X", "GET", $"repos/{{owner}}/{{repo}}/commits/{Uri.EscapeDataString(sha)}/check-runs", "-f", PageSize],
			WorkshopJson.Default.GitHubCheckRuns,
			cancellationToken).ConfigureAwait(false);
		if (listed.Value is not GitHubCheckRuns runs)
		{
			return GhCalls.Carry<GitHubCheckRuns, IReadOnlyList<CheckRun>>(listed);
		}

		// A workflow run again on the same head leaves its earlier runs listed, so a merge judges each check's newest
		// run. Only runs of one source replace each other: when a name repeats within an app, the workflow files and the
		// events that started them tell GitHub Actions' runs apart, so neither another workflow's job of the same name
		// nor a run started by hand hides a failure.
		Dictionary<long, string> workflows = [];
		bool repeats = runs.CheckRuns
			.GroupBy(run => (run.App?.Id, run.Name))
			.Any(named => named.Count() > 1);
		if (repeats)
		{
			Outcome<GitHubWorkflowRuns> read = await GhCalls.GetAsync(
				gh,
				["api", "-X", "GET", "repos/{owner}/{repo}/actions/runs", "-f", $"head_sha={sha}", "-f", PageSize],
				WorkshopJson.Default.GitHubWorkflowRuns,
				cancellationToken).ConfigureAwait(false);
			if (read.Value is not GitHubWorkflowRuns workflowRuns)
			{
				return GhCalls.Carry<GitHubWorkflowRuns, IReadOnlyList<CheckRun>>(read);
			}

			foreach (GitHubWorkflowRun run in workflowRuns.WorkflowRuns)
			{
				workflows[run.CheckSuiteId] = $"{run.Path} on {run.Event}";
			}
		}

		return Outcome<IReadOnlyList<CheckRun>>.Ok(
		[
			.. runs.CheckRuns.Select(run => new CheckRun(
				run.Name, run.Status, run.Conclusion, run.Id, SourceOf(run, workflows), run.CheckSuite?.Id ?? 0)),
		]);
	}

	private static string? SourceOf(GitHubCheckRun run, Dictionary<long, string> workflows)
	{
		if (run.App is not GitHubId app || run.CheckSuite is not GitHubId suite)
		{
			return null;
		}

		string from = app.Id.ToString(CultureInfo.InvariantCulture);
		return workflows.TryGetValue(suite.Id, out string? path)
			? $"app {from}, workflow {path}"
			: $"app {from}, suite {suite.Id.ToString(CultureInfo.InvariantCulture)}";
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> MarkReadyAsync(int number, CancellationToken cancellationToken)
	{
		// GitHub's public REST API has no endpoint for this, so gh pr ready makes the GraphQL call. A Claude Code cloud
		// session can't reach GraphQL, but offers a REST route for it; elsewhere that route doesn't exist, so it's tried
		// only after gh pr ready failed, and gh pr ready's error is the one reported.
		string pull = number.ToString(CultureInfo.InvariantCulture);
		Outcome<bool> ready = await GhCalls.RunAsync(gh, ["pr", "ready", pull], cancellationToken).ConfigureAwait(false);
		if (ready.ErrorCode is null)
		{
			return ready;
		}

		Outcome<bool> fallback = await GhCalls.RunAsync(
			gh,
			["api", "-X", "POST", $"repos/{{owner}}/{{repo}}/pulls/{pull}/ccr/ready_for_review"],
			cancellationToken).ConfigureAwait(false);
		return fallback.ErrorCode is null ? fallback : ready;
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> SquashMergeAsync(int number, string sha, CancellationToken cancellationToken)
	{
		// With sha, GitHub refuses the merge when the head moved after the checks were judged.
		return await GhCalls.RunAsync(
			gh,
			["api", "-X", "PUT", string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/pulls/{number}/merge"),
				"-f", "merge_method=squash", "-f", $"sha={sha}"],
			cancellationToken).ConfigureAwait(false);
	}
}
