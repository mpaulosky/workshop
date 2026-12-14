// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DevelopmentRequests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   What the camera answers itself instead of the app: a status and a body.
/// </summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Body">The body.</param>
public sealed record CameraAnswer(int Status, string Body);

/// <summary>
///   The requests a page makes only because its app runs in Development, which the camera answers itself so a page
///   reaches network idle. Today that's Blazor's hot-reload settings, which the .NET 11 SDK's hot-reload module fetches
///   and the browser never finishes (#138).
/// </summary>
public static class DevelopmentRequests
{
	private const string HotReloadSettingsPath = "/_framework/dotnet-browser-tools/hot-reload-settings.json";

	/// <summary>
	///   Says what the camera answers <paramref name="request" /> with, or <c>null</c> to let the app answer it.
	/// </summary>
	/// <param name="request">The request's address.</param>
	/// <returns>An empty 404 for the hot-reload settings, under any base path or query; otherwise <c>null</c>.</returns>
	public static CameraAnswer? AnswerFor(Uri request)
	{
		ArgumentNullException.ThrowIfNull(request);
		return request.AbsolutePath.EndsWith(HotReloadSettingsPath, StringComparison.Ordinal)
			? new CameraAnswer(404, string.Empty)
			: null;
	}

	/// <summary>
	///   Tells whether the camera catches <paramref name="url" />: the filter <c>shoot.cs</c> routes with.
	/// </summary>
	/// <param name="url">The request's address.</param>
	/// <returns><c>true</c> when <see cref="AnswerFor" /> has an answer for it.</returns>
	public static bool Routes(Uri url) => AnswerFor(url) is not null;

	/// <summary>
	///   Answers a caught request with what <see cref="AnswerFor" /> says, or lets the app answer it.
	/// </summary>
	/// <param name="route">The caught request.</param>
	/// <returns>A task that completes once the request is answered or has gone on.</returns>
	public static Task HandleAsync(ICameraRoute route)
	{
		ArgumentNullException.ThrowIfNull(route);
		return AnswerFor(route.Url) is { } answer ? route.FulfillAsync(answer) : route.ContinueAsync();
	}
}
