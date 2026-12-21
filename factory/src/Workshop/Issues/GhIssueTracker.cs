// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhIssueTracker.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

namespace Workshop.Issues;

/// <summary>
///   The issue tracker through the <c>gh</c> CLI's REST calls. <c>gh</c> fills <c>{owner}/{repo}</c> from the
///   repository it runs in, so the Workshop needs no repository setting.
/// </summary>
/// <param name="gh">Runs <c>gh</c>.</param>
public sealed class GhIssueTracker(ICommandRunner gh) : IIssueTracker
{
	// One page is enough: the queue is worked oldest first. An issue past it waits until older ones leave the queue, even
	// when all of those are blocked.
	private const string PageSize = "100";

	/// <inheritdoc />
	public async Task<Outcome<IReadOnlyList<QueuedIssue>>> ListQueuedAsync(string label, CancellationToken cancellationToken)
	{
		Outcome<List<GitHubIssue>> listed = await GhCalls.GetAsync(
			gh,
			[
				"api", "-X", "GET", "repos/{owner}/{repo}/issues", "-f", $"labels={label}", "-f", "state=open",
				"-f", "sort=created", "-f", "direction=asc", "-f", $"per_page={PageSize}",
			],
			WorkshopJson.Default.ListGitHubIssue,
			cancellationToken).ConfigureAwait(false);
		if (listed.Value is not List<GitHubIssue> issues)
		{
			return GhCalls.Carry<List<GitHubIssue>, IReadOnlyList<QueuedIssue>>(listed);
		}

		return Outcome<IReadOnlyList<QueuedIssue>>.Ok(
			[.. issues
				.Where(issue => issue.PullRequest is null)
				.Select(issue => new QueuedIssue(
					issue.Number,
					Clean(issue.Title),
					issue.Dependencies?.BlockedBy > 0,
					[.. (issue.Labels ?? []).Select(label => label.Name)],
					issue.Milestone is not null))]);
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> AddLabelAsync(int issue, string label, CancellationToken cancellationToken)
	{
		return await GhCalls.RunAsync(
			gh,
			["api", "-X", "POST", string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/issues/{issue}/labels"),
				"-f", $"labels[]={label}"],
			cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> RemoveLabelAsync(int issue, string label, CancellationToken cancellationToken)
	{
		CommandResult result = await gh.RunAsync(
			["api", "-X", "DELETE",
				string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/issues/{issue}/labels/{Uri.EscapeDataString(label)}")],
			cancellationToken).ConfigureAwait(false);

		// GitHub answers 404 when the issue doesn't carry the label, which is the state we wanted.
		bool done = result.ExitCode == 0 || result.Error.Contains("(HTTP 404)", StringComparison.Ordinal);
		return done ? Outcome<bool>.Ok(true) : GhCalls.Failed<bool>(result);
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> CommentAsync(int issue, string body, CancellationToken cancellationToken)
	{
		// -f sends its value as a plain string. -F would read a body that starts with @ as a file to upload.
		return await GhCalls.RunAsync(
			gh,
			["api", "-X", "POST",
				string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/issues/{issue}/comments"),
				"-f", $"body={body}"],
			cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public async Task<Outcome<IssueAuthor>> ReadAuthorAsync(int issue, CancellationToken cancellationToken)
	{
		CommandResult opened = await gh.RunAsync(
			["api", string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/issues/{issue}"),
				"--jq", ".user.login"],
			cancellationToken).ConfigureAwait(false);
		if (opened.ExitCode != 0)
		{
			return GhCalls.Failed<IssueAuthor>(opened);
		}

		string login = opened.Output.Trim();
		if (login.Length == 0)
		{
			return Outcome<IssueAuthor>.Fail(
				"GitHub.BadResponse", string.Create(CultureInfo.InvariantCulture, $"GitHub named no author for #{issue}."));
		}

		CommandResult permission = await gh.RunAsync(
			["api", $"repos/{{owner}}/{{repo}}/collaborators/{Uri.EscapeDataString(login)}/permission",
				"--jq", ".permission"],
			cancellationToken).ConfigureAwait(false);

		// GitHub answers 404 for someone who isn't a collaborator, who has no permission of their own.
		if (permission.ExitCode != 0)
		{
			return permission.Error.Contains("(HTTP 404)", StringComparison.Ordinal)
				? Outcome<IssueAuthor>.Ok(new IssueAuthor(login, "none"))
				: GhCalls.Failed<IssueAuthor>(permission);
		}

		string value = permission.Output.Trim();
		return value.Length == 0
			? Outcome<IssueAuthor>.Fail("GitHub.BadResponse", $"GitHub gave no permission for {login}.")
			: Outcome<IssueAuthor>.Ok(new IssueAuthor(login, value));
	}

	// A title comes from whoever opened the issue; a tab or newline in it would break job.cs's one-line-per-issue output.
	private static string Clean(string title)
	{
		return string.Create(title.Length, title, static (span, source) =>
		{
			for (int i = 0; i < source.Length; i++)
			{
				span[i] = char.IsControl(source[i]) ? ' ' : source[i];
			}
		});
	}

	/// <inheritdoc />
	public async Task<Outcome<int>> ReadMilestoneAsync(int issue, CancellationToken cancellationToken)
	{
		CommandResult read = await gh.RunAsync(
			["api", string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/issues/{issue}"),
				"--jq", ".milestone.number // 0"],
			cancellationToken).ConfigureAwait(false);
		if (read.ExitCode != 0)
		{
			return GhCalls.Failed<int>(read);
		}

		return int.TryParse(read.Output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int milestone)
			? Outcome<int>.Ok(milestone)
			: Outcome<int>.Fail(
				"GitHub.BadResponse",
				string.Create(CultureInfo.InvariantCulture, $"GitHub named no milestone number for #{issue}."));
	}
}
