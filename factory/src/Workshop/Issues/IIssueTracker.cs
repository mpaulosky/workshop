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
///   An issue at one end of GitHub's "blocked by" relationship.
/// </summary>
/// <param name="Number">The issue number, which names it in a path.</param>
/// <param name="Id">GitHub's own id for it, which names it as a blocker. It can be over an <see cref="int" />.</param>
public sealed record LinkedIssue(int Number, long Id);

/// <summary>
///   The Workshop's view of the repository's GitHub issues: the queue, the labels that tell people a job waits on
///   them, the comments that say where a job went, the close of an issue whose job was rejected, whether the issue
///   replacing it is open and the "blocked by" links that move to that issue.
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

	/// <summary>
	///   Says whether <paramref name="issue" /> is an open issue. A closed issue isn't, and neither is a pull request's
	///   number, open or not.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>
	///   Whether it's an open issue, or <c>GitHub.Failed</c>, as for a number GitHub has no issue for, or
	///   <c>GitHub.BadResponse</c>.
	/// </returns>
	Task<Outcome<bool>> IsOpenIssueAsync(int issue, CancellationToken cancellationToken);

	/// <summary>
	///   Closes the issue, with <paramref name="stateReason" /> as GitHub's reason for it.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="stateReason">GitHub's <c>state_reason</c>, such as <c>not_planned</c> or <c>duplicate</c>.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><see langword="true" />, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> CloseAsync(int issue, string stateReason, CancellationToken cancellationToken);

	/// <summary>
	///   Lists the open issues that block <paramref name="issue" />: up to 100 of its blockers are read. A closed one
	///   blocks nothing, so it's left out.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The open blockers, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	Task<Outcome<IReadOnlyList<LinkedIssue>>> ListBlockersAsync(int issue, CancellationToken cancellationToken);

	/// <summary>
	///   Lists the open issues that <paramref name="issue" /> blocks: up to 100 of them are read. A closed one waits on
	///   nothing, so it's left out.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The open issues it blocks, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	Task<Outcome<IReadOnlyList<LinkedIssue>>> ListBlockingAsync(int issue, CancellationToken cancellationToken);

	/// <summary>
	///   Reads GitHub's own id for the issue, which names it as a blocker.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The id, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	Task<Outcome<long>> ReadIdAsync(int issue, CancellationToken cancellationToken);

	/// <summary>
	///   Marks <paramref name="issue" /> as blocked by the issue whose id is <paramref name="blockerId" />.
	/// </summary>
	/// <param name="issue">The number of the issue that waits.</param>
	/// <param name="blockerId">GitHub's id of the issue it waits on, not its number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><see langword="true" />, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> AddBlockerAsync(int issue, long blockerId, CancellationToken cancellationToken);

	/// <summary>
	///   Removes the mark that <paramref name="issue" /> is blocked by the issue whose id is
	///   <paramref name="blockerId" />.
	/// </summary>
	/// <param name="issue">The number of the issue that waited.</param>
	/// <param name="blockerId">GitHub's id of the issue it waited on, not its number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><see langword="true" />, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> RemoveBlockerAsync(int issue, long blockerId, CancellationToken cancellationToken);
}
