// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FixedTime.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

namespace Workshop.Tests.Unit;

/// A clock that always reads the same instant, so recorded times are predictable.
internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
	public static readonly DateTimeOffset Noon = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

	public override DateTimeOffset GetUtcNow() => now;
}
