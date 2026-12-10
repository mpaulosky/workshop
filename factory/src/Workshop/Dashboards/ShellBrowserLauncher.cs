// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShellBrowserLauncher.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.ComponentModel;
using System.Diagnostics;

namespace Workshop.Dashboards;

/// <summary>
///   Opens an address the way the OS opens a link: <c>open</c> on macOS, <c>xdg-open</c> on Linux and the shell on
///   Windows, which .NET picks for <see cref="ProcessStartInfo.UseShellExecute" />.
/// </summary>
public sealed class ShellBrowserLauncher : IBrowserLauncher
{
	/// <inheritdoc />
	public bool Open(Uri address)
	{
		ArgumentNullException.ThrowIfNull(address);
		try
		{
			using Process? process = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
			return true;
		}
		catch (Win32Exception)
		{
			// No opener on this machine (a container has no xdg-open): the dashboard still serves.
			return false;
		}
	}
}
