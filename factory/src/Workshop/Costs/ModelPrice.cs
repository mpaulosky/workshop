// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ModelPrice.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   One price tier of a model, in US dollars per million tokens.
/// </summary>
/// <param name="MaxPromptTokens">
///   The largest prompt this tier covers, or <see langword="null" /> for the last tier, which covers the rest.
/// </param>
/// <param name="Input">Input tokens read without the cache.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheWrite5m">Tokens written to the five-minute cache.</param>
/// <param name="CacheWrite1h">Tokens written to the one-hour cache.</param>
/// <param name="CacheRead">Tokens read from the cache.</param>
public sealed record ModelPrice(
	long? MaxPromptTokens, decimal Input, decimal Output, decimal CacheWrite5m, decimal CacheWrite1h, decimal CacheRead);
