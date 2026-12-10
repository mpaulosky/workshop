// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Risk.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Routing;

/// <summary>
///   How much harm intake thinks a job's change could do.
/// </summary>
public enum Risk
{
	/// <summary>A small, contained change.</summary>
	Low,

	/// <summary>A change with some reach.</summary>
	Medium,

	/// <summary>A change that could break much or expose data.</summary>
	High,
}
