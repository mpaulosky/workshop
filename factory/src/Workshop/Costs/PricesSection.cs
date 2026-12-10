// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PricesSection.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   The part of <c>factory/config.json</c> that <see cref="PriceList" /> reads.
/// </summary>
/// <param name="Prices">Each model ID's price tiers.</param>
internal sealed record PricesSection(Dictionary<string, List<ModelPrice>>? Prices);
