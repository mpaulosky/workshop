// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PriceListTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;

using Workshop.Costs;

namespace Workshop.Tests.Unit.Costs;

public sealed class PriceListTests : IDisposable
{
	private const string Prices = """
		{
			"concurrency": 1,
			"prices": {
				"claude-opus-5-5": [
					{ "input": 4, "output": 20, "cacheWrite5m": 5, "cacheWrite1h": 8, "cacheRead": 0.2 }
				],
				"claude-haiku-5-5": [
					{ "maxPromptTokens": 100000, "input": 0.1, "output": 0.5, "cacheWrite5m": 0.125, "cacheWrite1h": 0.2, "cacheRead": 0.01 },
					{ "input": 0.5, "output": 2.5, "cacheWrite5m": 0.625, "cacheWrite1h": 1, "cacheRead": 0.05 }
				]
			}
		}
		""";

	private readonly TempDirectory _folder = new();

	// Each row of factory/docs/workshop.md's prices: the model, the size of its prompt, and its five rates in USD per
	// million tokens. Haiku's two rows are at the edge of its tiers.
	public static TheoryData<string, long, decimal, decimal, decimal, decimal, decimal> Rates => new()
	{
		{ "claude-fable-5-2", 1_000_000, 8m, 40m, 10m, 16m, 0.20m },
		{ "claude-opus-5-5", 1_000_000, 4m, 20m, 5m, 8m, 0.20m },
		{ "claude-opus-5-6", 1_000_000, 4m, 20m, 5m, 8m, 0.20m },
		{ "claude-sonnet-5-5", 1_000_000, 2m, 10m, 2.50m, 4m, 0.10m },
		{ "claude-sonnet-5-6", 1_000_000, 2m, 10m, 2.50m, 4m, 0.10m },
		{ "claude-haiku-5-5", 100_000, 0.10m, 0.50m, 0.125m, 0.20m, 0.01m },
		{ "claude-haiku-5-5", 100_001, 0.50m, 2.50m, 0.625m, 1m, 0.05m },
	};

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Theory]
	[InlineData("claude-opus-5-5")]
	[InlineData("claude-opus-5-5-20261101")]
	public void CostOf_PricedModel_AddsEachKindOfTokenAtItsPrice(string model)
	{
		// Arrange
		PriceList prices = Load(Prices);
		TokenUsage usage = new(model, Input: 1_000_000, Output: 100_000, CacheWrite5m: 200_000, CacheWrite1h: 100_000,
			CacheRead: 2_000_000);

		// Act
		decimal? cost = prices.CostOf(usage);

		// Assert
		cost.Should().Be(4m + 2m + 1m + 0.8m + 0.4m);
	}

	[Theory]
	[InlineData(60_000, 40_000, "0.0064")] // 0.10 * 0.06 + 0.01 * 0.04
	[InlineData(60_001, 40_000, "0.0320005")] // 0.50 * 0.060001 + 0.05 * 0.04
	public void CostOf_Haiku_PricesAPromptOver100KTokensAtTheLongTier(long input, long cacheRead, string expected)
	{
		// Arrange
		PriceList prices = Load(Prices);
		TokenUsage usage = new("claude-haiku-5-5", input, Output: 0, CacheWrite5m: 0, CacheWrite1h: 0, cacheRead);

		// Act
		decimal? cost = prices.CostOf(usage);

		// Assert
		cost.Should().Be(decimal.Parse(expected, CultureInfo.InvariantCulture));
	}

	[Theory]
	[InlineData("claude-sonnet-5-5")]
	[InlineData("claude-opus-5-55")]
	public void CostOf_ModelWithNoPrice_IsUnknown(string model)
	{
		// Arrange
		PriceList prices = Load(Prices);

		// Act
		decimal? cost = prices.CostOf(new TokenUsage(model, 1, 1, 0, 0, 0));

		// Assert
		cost.Should().BeNull();
	}

	[Theory]
	[InlineData("""{ "concurrency": 1 }""")]
	[InlineData("""{ "prices": {} }""")]
	[InlineData("""{ "prices": { "m": [] } }""")]
	[InlineData("""{ "prices": { "m": [ { "input": -1, "output": 1, "cacheWrite5m": 1, "cacheWrite1h": 1, "cacheRead": 1 } ] } }""")]
	[InlineData("""{ "prices": { "m": [ { "maxPromptTokens": 10, "input": 1, "output": 1, "cacheWrite5m": 1, "cacheWrite1h": 1, "cacheRead": 1 } ] } }""")]
	[InlineData("""{ "prices": { "m": [ { "input": 1, "output": 1, "cacheWrite5m": 1, "cacheWrite1h": 1, "cacheRead": 1 }, { "input": 1, "output": 1, "cacheWrite5m": 1, "cacheWrite1h": 1, "cacheRead": 1 } ] } }""")]
	[InlineData("not json")]
	public void Load_BadPrices_IsRefusedAsInvalid(string json)
	{
		// Arrange
		string path = Write(json);

		// Act
		Outcome<PriceList> outcome = PriceList.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
	}

	[Theory]
	[MemberData(nameof(Rates))]
	public void Load_TheWorkshopsPricesFile_PricesEachModelAtItsRates(
		string model, long prompt, decimal input, decimal output, decimal write5m, decimal write1h, decimal read)
	{
		// Arrange
		string path = Path.Combine(FindCopy(), "factory", "prices.json");
		TokenUsage none = new(model, Input: 0, Output: 0, CacheWrite5m: 0, CacheWrite1h: 0, CacheRead: 0);
		decimal millions = prompt / 1_000_000m;

		// Act
		Outcome<PriceList> outcome = PriceList.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		PriceList prices = outcome.Value!;
		prices.CostOf(none with { Input = prompt }).Should().Be(input * millions, "that's the input's rate");
		prices.CostOf(none with { CacheWrite5m = prompt }).Should().Be(write5m * millions, "that's the 5m write's rate");
		prices.CostOf(none with { CacheWrite1h = prompt }).Should().Be(write1h * millions, "that's the 1h write's rate");
		prices.CostOf(none with { CacheRead = prompt }).Should().Be(read * millions, "that's the cache read's rate");
		// Output doesn't count toward the prompt's size, so its rate is what it adds to a prompt of that size.
		decimal? withOutput = prices.CostOf(none with { Input = prompt, Output = 1_000_000 });
		(withOutput - prices.CostOf(none with { Input = prompt })).Should().Be(output, "that's the output's rate");
	}

	// The repository's root, from the test's output.
	private static string FindCopy()
	{
		DirectoryInfo? folder = new(AppContext.BaseDirectory);
		while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "factory", "checks.sh")))
		{
			folder = folder.Parent;
		}

		return folder?.FullName ?? throw new InvalidOperationException("No factory/checks.sh above the test's output.");
	}

	private PriceList Load(string json)
	{
		return PriceList.Load(Write(json)).Value!;
	}

	private string Write(string json)
	{
		string path = Path.Combine(_folder.Path, "config.json");
		File.WriteAllText(path, json);
		return path;
	}
}
