using System.Text.Json.Serialization;

namespace Workshop.Issues;

// One pull request of a branch, as far as cleanup needs it: whether it merged, and with which commit.
internal sealed record GitHubBranchPull(
	int Number,
	string State,
	[property: JsonPropertyName("merged_at")] string? MergedAt,
	GitHubBranchHead Head);
