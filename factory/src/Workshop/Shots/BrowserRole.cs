// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BrowserRole.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   Who runs a job's app, each on a port of their own so jobs and roles never share a browser or a server.
/// </summary>
public enum BrowserRole
{
	/// <summary>The builder, running the app while it works.</summary>
	Builder = 0,

	/// <summary>The UX reviewer, clicking through flows.</summary>
	Ux = 1,

	/// <summary>The UI reviewer's screenshots.</summary>
	Ui = 2,
}
