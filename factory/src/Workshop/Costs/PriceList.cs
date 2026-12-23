// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PriceList.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;

namespace Workshop.Costs;

/// <summary>
///   The models' prices, from <c>factory/prices.json</c> (factory/docs/workshop.md, "Models and routing"). The Workshop
///   owns that file, so a reapply brings its prices to every repository.
/// </summary>
public sealed class PriceList
{
	private const decimal TokensPerPrice = 1_000_000m;

	private readonly IReadOnlyDictionary<string, List<ModelPrice>> _models;

	private PriceList(IReadOnlyDictionary<string, List<ModelPrice>> models)
	{
		_models = models;
	}

	/// <summary>
	///   Reads a repository's prices from its <c>factory/prices.json</c>, and only from there: a <c>prices</c> section
	///   left in its <c>factory/config.json</c> is ignored.
	/// </summary>
	/// <param name="repositoryRoot">The main checkout.</param>
	/// <returns>The prices, or <c>Config.Missing</c> or <c>Config.Invalid</c>.</returns>
	public static Outcome<PriceList> ForRepository(string repositoryRoot)
	{
		return Load(Path.Combine(repositoryRoot, "factory", "prices.json"));
	}

	/// <summary>
	///   Reads and checks the prices in <paramref name="path" />.
	/// </summary>
	/// <param name="path">The path of the price list.</param>
	/// <returns>The prices, or <c>Config.Missing</c> or <c>Config.Invalid</c>.</returns>
	public static Outcome<PriceList> Load(string path)
	{
		if (!File.Exists(path))
		{
			return Outcome<PriceList>.Fail("Config.Missing", $"There's no Workshop price list at {path}.");
		}

		PricesSection? section;
		try
		{
			section = JsonSerializer.Deserialize(File.ReadAllText(path), WorkshopJson.Default.PricesSection);
		}
		catch (JsonException exception)
		{
			return Outcome<PriceList>.Fail("Config.Invalid", $"{path} isn't valid JSON: {exception.Message}");
		}

		Dictionary<string, List<ModelPrice>>? models = section?.Prices;
		string? problem = models is null || models.Count == 0
			? "prices needs at least one model"
			: models.Select(model => FindProblem(model.Key, model.Value)).FirstOrDefault(found => found is not null);
		return problem is null && models is not null
			? Outcome<PriceList>.Ok(new PriceList(models))
			: Outcome<PriceList>.Fail("Config.Invalid", $"{path} is invalid: {problem}.");
	}

	/// <summary>
	///   The price of <paramref name="usage" />, at its model's tier for the prompt's size.
	/// </summary>
	/// <param name="usage">The tokens one reply used.</param>
	/// <returns>The cost in US dollars, or <see langword="null" /> when the model has no price.</returns>
	public decimal? CostOf(TokenUsage usage)
	{
		ArgumentNullException.ThrowIfNull(usage);

		// A transcript may name a dated snapshot of a model (claude-opus-5-5-20261101): it takes the model's price.
		List<ModelPrice>? tiers = _models
			.Where(model => usage.Model == model.Key || usage.Model.StartsWith(model.Key + "-", StringComparison.Ordinal))
			.OrderByDescending(model => model.Key.Length)
			.Select(model => model.Value)
			.FirstOrDefault();
		if (tiers is null)
		{
			return null;
		}

		ModelPrice price = tiers.First(tier => tier.MaxPromptTokens is null || usage.PromptTokens <= tier.MaxPromptTokens);
		return ((usage.Input * price.Input)
			+ (usage.Output * price.Output)
			+ (usage.CacheWrite5m * price.CacheWrite5m)
			+ (usage.CacheWrite1h * price.CacheWrite1h)
			+ (usage.CacheRead * price.CacheRead)) / TokensPerPrice;
	}

	// Tiers go from the smallest prompt up, and only the last is open-ended, so every prompt finds exactly one.
	private static string? FindProblem(string model, List<ModelPrice>? tiers)
	{
		if (tiers is null || tiers.Count == 0)
		{
			return $"prices.{model} needs at least one tier";
		}

		if (tiers.Any(tier => tier is null
			|| tier.Input < 0 || tier.Output < 0 || tier.CacheWrite5m < 0 || tier.CacheWrite1h < 0 || tier.CacheRead < 0))
		{
			return $"prices.{model} has a negative or missing price";
		}

		long previous = 0;
		for (int index = 0; index < tiers.Count; index++)
		{
			long? max = tiers[index].MaxPromptTokens;
			bool last = index == tiers.Count - 1;
			if (last != max is null || (max is long bound && bound <= previous))
			{
				return $"prices.{model} needs rising maxPromptTokens on every tier but the last, which has none";
			}

			previous = max ?? previous;
		}

		return null;
	}
}
