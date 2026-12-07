namespace Workshop.Issues;

/// <summary>
///   A pull request's head, as GitHub's pulls API gives it.
/// </summary>
/// <param name="Ref">The branch name.</param>
/// <param name="Sha">The commit.</param>
internal sealed record GitHubBranchHead(string Ref, string Sha);
