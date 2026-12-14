// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ICameraRoute.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   A request the camera's browser caught on its way to the app, which the camera either answers itself or lets
///   through. <c>shoot.cs</c> wraps Playwright's route in it, so the decision is tested without a browser.
/// </summary>
public interface ICameraRoute
{
	/// <summary>The request's address.</summary>
	Uri Url { get; }

	/// <summary>Answers the request with <paramref name="answer" /> instead of the app.</summary>
	/// <param name="answer">The status and body.</param>
	/// <returns>A task that completes once the browser has the answer.</returns>
	Task FulfillAsync(CameraAnswer answer);

	/// <summary>Lets the app answer the request.</summary>
	/// <returns>A task that completes once the request has gone on.</returns>
	Task ContinueAsync();
}
