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
	// One page is enough: at concurrency 1 the Workshop has one pull request open, and a commit has a handful of checks.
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
		// REST has no endpoint for this; gh pr ready makes the GraphQL call.
		return await RunAsync(["pr", "ready", number.ToString(CultureInfo.InvariantCulture)], cancellationToken)
			.ConfigureAwait(false);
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
