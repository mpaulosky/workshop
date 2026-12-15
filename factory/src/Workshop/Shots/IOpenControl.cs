// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IOpenControl.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   The control on a page that opens a state, such as a menu's button (<see cref="Config.OpenState" />).
///   <c>shoot.cs</c> wraps Playwright's element in it, so <see cref="StateOpener" /> is tested without a browser.
/// </summary>
public interface IOpenControl
{
	/// <summary>
	///   Waits for the control and holds on to it, so a control that renames itself once open is still it.
	/// </summary>
	/// <param name="cancellationToken">Stops the wait.</param>
	/// <returns><c>true</c> once it's on the page; <c>false</c> when it never shows.</returns>
	Task<bool> FindAsync(CancellationToken cancellationToken);

	/// <summary>Clicks the control. A click the page isn't ready for does nothing.</summary>
	/// <param name="cancellationToken">Stops the click.</param>
	/// <returns>A task that completes once the click is made or given up.</returns>
	Task ClickAsync(CancellationToken cancellationToken);

	/// <summary>
	///   Whether the control says its state is open: its <c>aria-expanded</c>, or a <c>&lt;summary&gt;</c>'s
	///   <c>&lt;details open&gt;</c>.
	/// </summary>
	/// <param name="cancellationToken">Stops the check.</param>
	/// <returns>Whether it's open, or <c>null</c> when the control says neither.</returns>
	Task<bool?> IsOpenAsync(CancellationToken cancellationToken);
}
