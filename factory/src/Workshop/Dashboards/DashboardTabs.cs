// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardTabs.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   Whether a browser tab is showing the board, so a second <c>dashboard.cs --serve --open</c> doesn't open another: a
///   tab that loaded the page in the last 90 seconds counts as open.
/// </summary>
/// <param name="time">The clock the 90 seconds are measured on.</param>
public sealed class DashboardTabs(TimeProvider time)
{
	// The page reloads every 5 seconds, but a browser may slow a hidden tab to about once a minute.
	private static readonly TimeSpan TabWindow = TimeSpan.FromSeconds(90);

	private DateTimeOffset? _lastPageLoad;

	/// <summary>
	///   Gets a value indicating whether a tab loaded the page in the last 90 seconds.
	/// </summary>
	public bool TabOpen => time.GetUtcNow() - _lastPageLoad <= TabWindow;

	/// <summary>
	///   Decides what a run does when another program already serves its port.
	/// </summary>
	/// <param name="open">Whether the run was asked to <c>--open</c> the page.</param>
	/// <param name="ours">Whether the program on the port named this repository as its board's.</param>
	/// <param name="tabOpen">Whether the program on the port said clearly that a tab shows its page.</param>
	/// <returns>
	///   Refuse another repository's board or any other program; otherwise refuse without <c>--open</c>, and with it
	///   leave an open tab be, or open one.
	/// </returns>
	public static TakenPort WhenPortTaken(bool open, bool ours, bool tabOpen)
	{
		return !ours ? TakenPort.HeldByAnother
			: !open ? TakenPort.Refuse
			: tabOpen ? TakenPort.LeaveTab
			: TakenPort.OpenTab;
	}

	/// <summary>
	///   Records that a tab loaded the page now.
	/// </summary>
	public void PageLoaded()
	{
		_lastPageLoad = time.GetUtcNow();
	}
}
