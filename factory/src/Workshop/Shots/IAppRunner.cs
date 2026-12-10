// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IAppRunner.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   Starts a job's app for the browser, behind an interface so tests never start one.
/// </summary>
public interface IAppRunner
{
	/// <summary>
	///   Starts the app in <paramref name="worktree" /> on <paramref name="port" /> and waits until it answers.
	/// </summary>
	/// <param name="worktree">The job's worktree.</param>
	/// <param name="port">The port to serve on.</param>
	/// <param name="cancellationToken">Stops the wait.</param>
	/// <returns>The running app, which stops when disposed, or <c>Shoot.AppDidNotStart</c>.</returns>
	Task<Outcome<IAsyncDisposable>> StartAsync(string worktree, int port, CancellationToken cancellationToken);
}
