// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TokenUsage.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   The tokens one model reply used, as a transcript records them.
/// </summary>
/// <param name="Model">The model ID, such as <c>claude-opus-5-5</c>.</param>
/// <param name="Input">Input tokens read without the cache.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheWrite5m">Input tokens written to the five-minute cache.</param>
/// <param name="CacheWrite1h">Input tokens written to the one-hour cache.</param>
/// <param name="CacheRead">Input tokens read from the cache.</param>
public sealed record TokenUsage(string Model, long Input, long Output, long CacheWrite5m, long CacheWrite1h, long CacheRead)
{
	/// <summary>The whole prompt: every input token, cached or not. It decides a long-prompt price tier.</summary>
	public long PromptTokens => Input + CacheWrite5m + CacheWrite1h + CacheRead;
}
