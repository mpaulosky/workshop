// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GhIssueTracker.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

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
		CommandResult result = await gh.RunAsync(
			[
				"api", "-X", "GET", "repos/{owner}/{repo}/issues", "-f", $"labels={label}", "-f", "state=open",
				"-f", "sort=created", "-f", "direction=asc", "-f", $"per_page={PageSize}",
			],
			cancellationToken).ConfigureAwait(false);
		if (result.ExitCode != 0)
		{
			return Outcome<IReadOnlyList<QueuedIssue>>.Fail("GitHub.Failed", result.Error.Trim());
		}

		List<GitHubIssue>? issues;
		try
		{
			issues = JsonSerializer.Deserialize(result.Output, WorkshopJson.Default.ListGitHubIssue);
		}
		catch (JsonException exception)
		{
			return BadResponse(exception.Message);
		}

		if (issues is null)
		{
			return BadResponse("GitHub answered with null.");
		}

		return Outcome<IReadOnlyList<QueuedIssue>>.Ok(
			[.. issues
				.Where(issue => issue.PullRequest is null)
				.Select(issue => new QueuedIssue(issue.Number, Clean(issue.Title), issue.Dependencies?.BlockedBy > 0))]);
	}

	/// <inheritdoc />
	public async Task<Outcome<bool>> AddLabelAsync(int issue, string label, CancellationToken cancellationToken)
	{
		CommandResult result = await gh.RunAsync(
			["api", "-X", "POST", string.Create(CultureInfo.InvariantCulture, $"repos/{{owner}}/{{repo}}/issues/{issue}/labels"),
				"-f", $"labels[]={label}"],
			cancellationToken).ConfigureAwait(false);
		return result.ExitCode == 0 ? Outcome<bool>.Ok(true) : Outcome<bool>.Fail("GitHub.Failed", result.Error.Trim());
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
		return done ? Outcome<bool>.Ok(true) : Outcome<bool>.Fail("GitHub.Failed", result.Error.Trim());
	}

	private static Outcome<IReadOnlyList<QueuedIssue>> BadResponse(string message)
	{
		return Outcome<IReadOnlyList<QueuedIssue>>.Fail("GitHub.BadResponse", message);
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
}
