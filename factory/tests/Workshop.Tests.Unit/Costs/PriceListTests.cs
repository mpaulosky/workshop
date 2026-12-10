// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PriceListTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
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

	[Fact]
	public void Load_TheRepositorysConfig_HasAPriceForEveryModelTheAgentsUse()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		PriceList prices = PriceList.Load(path).Value!;

		// Assert
		string[] models = ["claude-fable-5-2", "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"];
		models.Should().AllSatisfy(model => prices.CostOf(new TokenUsage(model, 1, 1, 1, 1, 1)).Should().BePositive());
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
