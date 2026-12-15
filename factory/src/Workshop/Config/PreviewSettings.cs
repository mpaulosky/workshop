// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PreviewSettings.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   The repository's preview host, which <c>shoot.cs</c> and the UX review run: the app with made-up data, so the
///   reviews see its pages without real sign-in or a real backend. A config without one has nothing to shoot.
/// </summary>
/// <param name="Project">The preview host's project folder, relative to a job's worktree.</param>
/// <param name="PagesFolder">
///   The folder holding the app's Razor components, ending in <c>/</c>: a changed file under it can change a page.
/// </param>
/// <param name="FeaturesFolder">
///   The folder holding the feature slices, ending in <c>/</c>, under <paramref name="PagesFolder" />: another file of
///   a slice brings in that slice's pages. Left out, such a file brings in the home page.
/// </param>
/// <param name="AlertRoutes">
///   The pages whose failed-change and reload-failure alerts are clicked through to and shot, wide and narrow. Left
///   out, none.
/// </param>
/// <param name="Alerts">
///   The buttons that bring up each alert on those pages. Required with <paramref name="AlertRoutes" />.
/// </param>
/// <param name="OpenStates">
///   The states a page shows only after a click, such as an opened menu, each shot once per Theme and Palette at its
///   width. Left out, none.
/// </param>
public sealed record PreviewSettings(
	string Project,
	string PagesFolder,
	string? FeaturesFolder = null,
	IReadOnlyList<string>? AlertRoutes = null,
	AlertClicks? Alerts = null,
	IReadOnlyList<OpenState>? OpenStates = null)
{
	/// <summary>The pages with alerts to shoot: <see cref="AlertRoutes" />, or none when it's left out.</summary>
	public IReadOnlyList<string> AlertPages => AlertRoutes ?? [];

	/// <summary>The buttons that bring up the alerts: <see cref="Alerts" />, or none when it's left out.</summary>
	public AlertClicks Clicks => Alerts ?? new AlertClicks();

	/// <summary>The states a click opens: <see cref="OpenStates" />, or none when it's left out.</summary>
	public IReadOnlyList<OpenState> Opens => OpenStates ?? [];
}
