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
///   The requests a page makes only because its app runs in Development, which the camera answers itself so a page
///   reaches network idle.
/// </summary>
public static class DevelopmentRequests
{
	/// <summary>
	///   The glob the camera routes: Blazor's hot-reload settings, which the .NET 11 SDK's hot-reload module fetches in
	///   Development and the browser never finishes.
	/// </summary>
	public const string HotReloadSettings = "**/_framework/dotnet-browser-tools/hot-reload-settings.json";

	private const string HotReloadSettingsPath = "/_framework/dotnet-browser-tools/hot-reload-settings.json";

	/// <summary>
	///   Tells whether the camera answers <paramref name="request" /> with an empty 404 instead of the app.
	/// </summary>
	/// <param name="request">The request's address.</param>
	/// <returns><c>true</c> for the hot-reload settings, under any base path.</returns>
	public static bool IsAnsweredByTheCamera(Uri request)
	{
		ArgumentNullException.ThrowIfNull(request);
		return request.AbsolutePath.EndsWith(HotReloadSettingsPath, StringComparison.Ordinal);
	}
}
