// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TakenPort.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   What <c>dashboard.cs --serve</c> does when another program already serves its port.
/// </summary>
public enum TakenPort
{
	/// <summary>Fail: without <c>--open</c> the run was asked to serve, and can't.</summary>
	Refuse,

	/// <summary>Open the page there, most often an earlier run's dashboard, in a new tab.</summary>
	OpenTab,

	/// <summary>Open nothing: a tab already shows the page.</summary>
	LeaveTab,

	/// <summary>
	///   Fail and open nothing: another repository's board holds the port, or something that isn't a Workshop board.
	/// </summary>
	HeldByAnother,
}
