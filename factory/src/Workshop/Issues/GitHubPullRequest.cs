namespace Workshop.Issues;

/// <summary>
///   The fields the Workshop reads from GitHub's pulls API.
/// </summary>
/// <param name="Number">The pull request number.</param>
/// <param name="Draft">Whether it's a draft.</param>
/// <param name="Head">Its head branch and commit.</param>
internal sealed record GitHubPullRequest(int Number, bool Draft, GitHubBranchHead Head);
