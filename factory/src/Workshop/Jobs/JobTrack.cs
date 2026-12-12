// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobTrack.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   Who builds a job: the Workshop's builder agent, or a person.
/// </summary>
public enum JobTrack
{
	/// <summary>The builder agent builds it, held to the Gate. Every job before tracks existed is one.</summary>
	Workshop,

	/// <summary>
	///   A person builds it, for work the builder may not do, such as a change to protected paths. It parks at Build while
	///   they work, and is held to the Manual Gate.
	/// </summary>
	Manual,
}
