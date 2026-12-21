// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IIssueTracker.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   The Workshop's view of the repository's GitHub issues: the queue, the labels that tell people a job waits on
///   them, and the comments that say where a job went.
/// </summary>
public interface IIssueTracker
{
	/// <summary>
	///   Lists the open issues carrying <paramref name="label" />, oldest first. Pull requests are left out.
	/// </summary>
	/// <param name="label">The queue's label.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The issues, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	Task<Outcome<IReadOnlyList<QueuedIssue>>> ListQueuedAsync(string label, CancellationToken cancellationToken);

	/// <summary>
	///   Adds <paramref name="label" /> to the issue. Adding a label it already has succeeds.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="label">The label.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><see langword="true" />, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> AddLabelAsync(int issue, string label, CancellationToken cancellationToken);

	/// <summary>
	///   Removes <paramref name="label" /> from the issue. Removing a label it doesn't have succeeds.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="label">The label.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><see langword="true" />, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> RemoveLabelAsync(int issue, string label, CancellationToken cancellationToken);

	/// <summary>
	///   Posts a comment on the issue, with <paramref name="body" /> as its text, unchanged.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="body">The comment's text.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><see langword="true" />, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> CommentAsync(int issue, string body, CancellationToken cancellationToken);

	/// <summary>
	///   Reads who opened the issue and their permission on the repository, which only the repository's own settings
	///   give, unlike an organisation membership.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The author, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	Task<Outcome<IssueAuthor>> ReadAuthorAsync(int issue, CancellationToken cancellationToken);

	/// <summary>
	///   Reads the milestone an issue is in.
	/// </summary>
	/// <param name="issue">The issue.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>
	///   The milestone's number, 0 when it has none, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.
	/// </returns>
	Task<Outcome<int>> ReadMilestoneAsync(int issue, CancellationToken cancellationToken);
}
