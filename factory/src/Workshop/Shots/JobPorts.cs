// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobPorts.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Config;

namespace Workshop.Shots;

/// <summary>
///   The port each role uses for a job's app: <c>portBase + portStride * issue + role</c>.
/// </summary>
public static class JobPorts
{
	private const int LastPort = 65535;

	/// <summary>
	///   Gives the port <paramref name="role" /> uses for job <paramref name="issue" />.
	/// </summary>
	/// <param name="settings">The browser settings.</param>
	/// <param name="issue">The job's issue number.</param>
	/// <param name="role">Who runs the app.</param>
	/// <returns>The port, or <c>Shoot.PortOutOfRange</c>.</returns>
	public static Outcome<int> For(BrowserSettings settings, int issue, BrowserRole role)
	{
		ArgumentNullException.ThrowIfNull(settings);
		long port = settings.PortBase + ((long)settings.PortStride * issue) + (int)role;
		return port <= LastPort
			? Outcome<int>.Ok((int)port)
			: Outcome<int>.Fail(
				"Shoot.PortOutOfRange",
				string.Create(CultureInfo.InvariantCulture, $"Job {issue}'s {role} port would be {port}, past {LastPort}."));
	}
}
