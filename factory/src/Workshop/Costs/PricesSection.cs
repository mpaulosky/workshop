// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PricesSection.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   <c>factory/prices.json</c>, as <see cref="PriceList" /> reads it.
/// </summary>
/// <param name="Prices">Each model ID's price tiers.</param>
internal sealed record PricesSection(Dictionary<string, List<ModelPrice>>? Prices);
