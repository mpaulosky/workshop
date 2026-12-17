// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IndicatorTone.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Dashboards;

/// <summary>
///   How a <see cref="JobIndicator" /> reads on the card: the chip's tone.
/// </summary>
public enum IndicatorTone
{
	/// <summary>The step is still waiting: yellow.</summary>
	Waiting,

	/// <summary>The step is done: green.</summary>
	Done,

	/// <summary>The step failed: red.</summary>
	Failed,
}
