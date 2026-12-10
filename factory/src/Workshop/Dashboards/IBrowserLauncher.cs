// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IBrowserLauncher.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   Opens an address in the machine's default browser, behind an interface so tests never start one.
/// </summary>
public interface IBrowserLauncher
{
	/// <summary>
	///   Opens <paramref name="address" /> in the default browser.
	/// </summary>
	/// <param name="address">The page to open.</param>
	/// <returns>Whether a browser was started; <c>false</c> where the machine has none, such as a cloud container.</returns>
	bool Open(Uri address);
}
