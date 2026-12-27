// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IPullRequests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   The repository's pull requests and their checks, behind an interface so tests never call GitHub.
/// </summary>
public interface IPullRequests
{
	/// <summary>
	///   Lists the open pull requests, forks' included. Each says whether its head branch is in this repository
	///   (<see cref="PullRequest.InThisRepository" />), which GitHub must name on both sides: a fork's, or one whose
	///   fork was deleted, isn't. The list is read to its last page, and never in part: one of more than a page is
	///   read again until two reads in a row hold the same pull requests.
	/// </summary>
	/// <param name="cancellationToken">Cancels the calls.</param>
	/// <returns>
	///   The pull requests, each once; <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c> when any page fails;
	///   <c>GitHub.TooManyPages</c> for more than 50 pages of them; or <c>GitHub.ListChanged</c> when the list still
	///   changes after 5 reads.
	/// </returns>
	Task<Outcome<IReadOnlyList<PullRequest>>> ListOpenAsync(CancellationToken cancellationToken);

	/// <summary>
	///   Lists the pull requests merged into <c>main</c> among the closed ones, forks' included. A pull request closed
	///   without merging is left out. Past 50 pages of closed ones, it returns the merged ones of the first 50, the
	///   most recently updated, from one read. Each says whether its head branch was in this repository
	///   (<see cref="MergedPull.InThisRepository" />), marked as <see cref="ListOpenAsync" /> marks an open one: a
	///   fork's, or one whose fork was deleted, isn't.
	/// </summary>
	/// <param name="cancellationToken">Cancels the calls.</param>
	/// <returns>
	///   The merged pull requests, each once; <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c> when any page fails;
	///   or <c>GitHub.ListChanged</c> when 50 pages of closed ones or fewer still change after 5 reads.
	/// </returns>
	Task<Outcome<IReadOnlyList<MergedPull>>> ListMergedAsync(CancellationToken cancellationToken);

	/// <summary>
	///   Lists every pull request opened from a branch, open or closed, merged or not, read to the last page.
	/// </summary>
	/// <param name="branch">The branch.</param>
	/// <param name="cancellationToken">Cancels the calls.</param>
	/// <returns>
	///   The pull requests, each once; <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c> when any page fails;
	///   <c>GitHub.TooManyPages</c> for more than 50 pages of them; or <c>GitHub.ListChanged</c> when the list still
	///   changes after 5 reads.
	/// </returns>
	Task<Outcome<IReadOnlyList<BranchPull>>> ListForBranchAsync(string branch, CancellationToken cancellationToken);

	/// <summary>
	///   Reads the commit a branch points at. A pull request's head can lag behind it for a moment after a push.
	/// </summary>
	/// <param name="branch">The branch.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>The commit, or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>.</returns>
	Task<Outcome<string>> GetBranchHeadAsync(string branch, CancellationToken cancellationToken);

	/// <summary>
	///   Lists the check runs on a commit, read to the last page, as are the workflow runs that tell them apart. Once
	///   the check runs are read, GitHub is asked once for the commit's own number of check suites, the
	///   <c>total_count</c> of <c>commits/&lt;sha&gt;/check-suites</c>: the suites of the runs read can't give it, since
	///   a suite without a run shows in none of them.
	/// </summary>
	/// <param name="sha">The commit.</param>
	/// <param name="cancellationToken">Cancels the calls.</param>
	/// <returns>
	///   The check runs, each once by its id; <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c> when any page fails
	///   or an answer lacks its list; <c>GitHub.TooManyPages</c> for more than 50 pages of check runs or of workflow
	///   runs; <c>GitHub.ListChanged</c> when either list still changes after 5 reads; or
	///   <c>GitHub.TooManyCheckSuites</c> when the commit itself has 1000 check suites or more, the most GitHub gives
	///   runs for, so that runs of older suites may be missing. A count GitHub doesn't give fails the list too, with
	///   <c>GitHub.Failed</c> when its call fails and <c>GitHub.BadResponse</c> when its answer holds no number.
	/// </returns>
	Task<Outcome<IReadOnlyList<CheckRun>>> ListCheckRunsAsync(string sha, CancellationToken cancellationToken);

	/// <summary>
	///   Marks a draft pull request ready for review.
	/// </summary>
	/// <param name="number">The pull request.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><c>true</c>, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> MarkReadyAsync(int number, CancellationToken cancellationToken);

	/// <summary>
	///   Squash-merges a pull request, but only while its head is still <paramref name="sha" />.
	/// </summary>
	/// <param name="number">The pull request.</param>
	/// <param name="sha">The head the merge was judged on.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><c>true</c>, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> SquashMergeAsync(int number, string sha, CancellationToken cancellationToken);

	/// <summary>
	///   Opens a draft pull request from <paramref name="branch" /> into <c>main</c>.
	/// </summary>
	/// <param name="branch">The branch.</param>
	/// <param name="title">Its title.</param>
	/// <param name="body">Its body.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns>
	///   The new pull request's number; <c>GitHub.ServerError</c> when GitHub answered 5xx, which may still have opened
	///   one; or <c>GitHub.Failed</c> or <c>GitHub.BadResponse</c>. A failure names GitHub's HTTP status when it
	///   answered.
	/// </returns>
	Task<Outcome<int>> CreateDraftAsync(string branch, string title, string body, CancellationToken cancellationToken);

	/// <summary>
	///   Gives a pull request a milestone.
	/// </summary>
	/// <param name="number">The pull request.</param>
	/// <param name="milestone">The milestone's number.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><c>true</c>, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> SetMilestoneAsync(int number, int milestone, CancellationToken cancellationToken);

	/// <summary>
	///   Closes a pull request without merging it. Its branch stays.
	/// </summary>
	/// <param name="number">The pull request.</param>
	/// <param name="cancellationToken">Cancels the call.</param>
	/// <returns><c>true</c>, or <c>GitHub.Failed</c>.</returns>
	Task<Outcome<bool>> CloseAsync(int number, CancellationToken cancellationToken);
}
