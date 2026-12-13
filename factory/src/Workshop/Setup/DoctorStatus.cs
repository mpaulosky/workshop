// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DoctorStatus.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Setup;

/// <summary>
///   What the doctor found for one check.
/// </summary>
public enum DoctorStatus
{
	/// <summary>It's in place.</summary>
	Ok,

	/// <summary>It wasn't in place, and <c>--fix</c> put it there.</summary>
	Fixed,

	/// <summary>It isn't in place: the finding says what to do.</summary>
	Missing,

	/// <summary>It couldn't be checked, such as when the token may not read the setting.</summary>
	Unknown,

	/// <summary>It doesn't apply here, such as a clone's hook on CI or GitHub's settings without a GitHub origin.</summary>
	Skipped,
}
