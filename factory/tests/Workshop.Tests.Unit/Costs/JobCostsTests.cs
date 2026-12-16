// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCostsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Costs;

namespace Workshop.Tests.Unit.Costs;

public sealed class JobCostsTests : IDisposable
{
	private const string Config = """
		{
			"prices": {
				"claude-opus-5-5": [ { "input": 4, "output": 20, "cacheWrite5m": 5, "cacheWrite1h": 8, "cacheRead": 0.2 } ]
			}
		}
		""";

	private readonly TempDirectory _root = new();
	private readonly TempDirectory _projects = new();
	private readonly JobCosts _costs;

	public JobCostsTests()
	{
		string config = Path.Combine(_root.Path, "config.json");
		File.WriteAllText(config, Config);
		_costs = new JobCosts(_root.Path, _projects.Path, PriceList.Load(config).Value!);
	}

	private string CostPath => Path.Combine(_root.Path, "factory", "jobs", "42", "cost.json");

	public void Dispose()
	{
		_root.Dispose();
		_projects.Dispose();
	}

	[Fact]
	public async Task WriteAsync_JobsRuns_WritesCostJsonAndReturnsIt()
	{
		// Arrange
		string transcript = Run("a1", "#42 builder round 1");
		File.WriteAllText(transcript, Reply("claude-opus-5-5", 1_000_000, 0));

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.TotalUsd.Should().Be(4m);
		JsonSerializer.Deserialize(File.ReadAllText(CostPath), WorkshopJson.Default.JobCost)!.TotalUsd.Should().Be(4m);
	}

	[Fact]
	public async Task WriteAsync_WhenATranscriptCantBeRead_FailsWithCostUnreadableAndWritesNothing()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes make the transcript unreadable.");
		string transcript = Run("a1", "#42 builder round 1");
		File.WriteAllText(transcript, Reply("claude-opus-5-5", 1_000_000, 0));
		File.SetUnixFileMode(transcript, UnixFileMode.None);
		Assert.SkipWhen(CanRead(transcript), "The test runs as a user who reads any file.");

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Cost.Unreadable");
		written.Message.Should().Contain(transcript);
		File.Exists(CostPath).Should().BeFalse();
	}

	private static bool CanRead(string path)
	{
		try
		{
			File.ReadAllBytes(path);
			return true;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
	}

	private string Run(string agentId, string description)
	{
		string folder = Path.Combine(_projects.Path, "session-1", "subagents");
		Directory.CreateDirectory(folder);
		File.WriteAllText(
			Path.Combine(folder, $"agent-{agentId}.meta.json"),
			$$"""{"agentType":"workshop-builder","description":"{{description}}","toolUseId":"toolu_1"}""");
		return Path.Combine(folder, $"agent-{agentId}.jsonl");
	}

	private static string Reply(string model, long input, long output)
	{
		string usage = $$"""{"input_tokens":{{input}},"output_tokens":{{output}}}""";
		return $$"""{"type":"assistant","message":{"id":"m","model":"{{model}}","usage":{{usage}}""" + "}}\n";
	}
}
