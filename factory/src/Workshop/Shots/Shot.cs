// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Shot.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   One screenshot: a page in one Theme and one Palette.
/// </summary>
/// <param name="Route">The page's route, such as <c>/admin/users</c>.</param>
/// <param name="Theme">The Theme's cookie value: <c>light</c> or <c>dark</c>.</param>
/// <param name="Palette">The Palette's cookie value, such as <c>blue</c>.</param>
/// <param name="File">The PNG's name in the job's <c>shots</c> folder.</param>
/// <param name="Width">The viewport's width in pixels.</param>
/// <param name="State">
///   What the camera does to the page before the shot, such as <see cref="ReloadFailed" />, or <c>null</c> for the page as
///   it loads.
/// </param>
/// <param name="Click">
///   The accessible name, as a regular expression, of the button the camera clicks to bring <paramref name="State" />
///   up (<see cref="Config.AlertClicks" />), or <c>null</c> for the page as it loads.
/// </param>
public sealed record Shot(
	string Route,
	string Theme,
	string Palette,
	string File,
	int Width = Shot.Wide,
	string? State = null,
	string? Click = null)
{
	/// <summary>
	///   A desktop screen's width.
	/// </summary>
	public const int Wide = 1280;

	/// <summary>
	///   A phone's width, where a table scrolls sideways.
	/// </summary>
	public const int Narrow = 390;

	/// <summary>
	///   A page after a change that failed, so nothing changed.
	/// </summary>
	public const string ChangeFailed = "change-failed";

	/// <summary>
	///   A page after a change that saved and then failed to reload the page's data.
	/// </summary>
	public const string ReloadFailed = "reload-failed";
}
