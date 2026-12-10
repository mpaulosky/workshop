// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Surface.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Routing;

/// <summary>
///   A part of the app a job touches that brings in its own reviewer.
/// </summary>
public enum Surface
{
	/// <summary>Pages and components a person sees: brings in the UX and UI reviewers.</summary>
	Ui,

	/// <summary>Sign-in, authorization, tokens or secrets: brings in the security reviewer.</summary>
	Security,
}
