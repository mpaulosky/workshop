namespace Workshop.Issues;

/// <summary>
///   What a Git ref points at, as GitHub's refs API gives it.
/// </summary>
/// <param name="Sha">The commit.</param>
internal sealed record GitHubGitObject(string Sha);
