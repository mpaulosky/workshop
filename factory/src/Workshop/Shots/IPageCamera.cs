// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IPageCamera.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   Takes a page's screenshot, behind an interface so tests never start a browser.
/// </summary>
public interface IPageCamera
{
	/// <summary>
	///   Opens <paramref name="page" /> in the shot's Theme and Palette and saves a full-page PNG to <paramref name="path" />.
	/// </summary>
	/// <param name="page">The page's address.</param>
	/// <param name="shot">The Theme and Palette.</param>
	/// <param name="path">Where the PNG goes.</param>
	/// <param name="cancellationToken">Stops the shot.</param>
	/// <returns><c>true</c>, or <c>Shoot.Failed</c>.</returns>
	Task<Outcome<bool>> ShootAsync(Uri page, Shot shot, string path, CancellationToken cancellationToken);
}
