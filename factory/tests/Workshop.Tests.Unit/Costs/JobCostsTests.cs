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
	public async Task WriteAsync_WhenATranscriptCantBeRead_FailsWithCostUnreadableAndWritesNothing()
	{
		// Arrange
		string transcript = Run("a1", "#42 builder round 1");
		await File.WriteAllTextAsync(
			transcript, Reply("claude-opus-5-5", 1_000_000, 0), TestContext.Current.CancellationToken);
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(transcript, UnixFileMode.None);
		}

		Assert.SkipWhen(
			CanRead(transcript), "Unix file modes make the transcript unreadable, unless the user reads any file.");

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Cost.Unreadable");
		written.Message.Should().Contain(transcript);
		File.Exists(CostPath).Should().BeFalse();
	}

	[Fact]
	public async Task WriteAsync_FieldsOfTheWrongType_SkipsThemAndStillWrites()
	{
		// Arrange
		string transcript = Run("a1", "#42 builder round 1");
		string nullCount = """{"type":"assistant","message":{"id":"n","model":"claude-opus-5-5","usage":"""
			+ """{"input_tokens":1000000,"output_tokens":0,"cache_creation_input_tokens":null}}}""";
		string numberModel = """{"type":"assistant","message":{"id":"x","model":5,"usage":{"input_tokens":9}}}""";
		string numberType = """{"type":7,"message":{"id":"t","model":"claude-opus-5-5","usage":{"input_tokens":9}}}""";
		string numberId = """{"type":"assistant","message":{"id":3,"model":"claude-opus-5-5","usage":"""
			+ """{"input_tokens":1000000,"output_tokens":0}}}""";
		await File.WriteAllTextAsync(
			transcript,
			string.Join("\n", nullCount, numberModel, numberType, numberId) + "\n",
			TestContext.Current.CancellationToken);
		string folder = Path.GetDirectoryName(transcript)!;
		await File.WriteAllTextAsync(
			Path.Combine(folder, "agent-a2.meta.json"),
			"""{"agentType":"workshop-builder","description":42}""",
			TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "agent-a3.meta.json"),
			"""{"agentType":9,"description":"#42 builder round 2"}""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.TotalUsd.Should().Be(8m);
		written.Value.Runs.Should().ContainSingle();
		File.Exists(CostPath).Should().BeTrue();
	}

	[Fact]
	public async Task WriteAsync_TokenCountsThatOverflow_FailsWithCostUnreadableInsteadOfThrowing()
	{
		// Arrange
		string transcript = Run("a1", "#42 builder round 1");
		string huge = $$"""{"input_tokens":{{long.MaxValue}},"output_tokens":0}""";
		await File.WriteAllTextAsync(
			transcript,
			$$"""{"type":"assistant","message":{"id":"a","model":"claude-opus-5-5","usage":{{huge}}""" + "}}" + "\n"
			+ $$"""{"type":"assistant","message":{"id":"b","model":"claude-opus-5-5","usage":{{huge}}""" + "}}" + "\n",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Cost.Unreadable");
		File.Exists(CostPath).Should().BeFalse();
	}

	[Fact]
	public async Task WriteAsync_WhenCostJsonCantBeWritten_FailsWithCostUnreadable()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, "factory", "jobs"));
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "factory", "jobs", "42"), "not a folder", TestContext.Current.CancellationToken);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Cost.Unreadable");
	}

	[Fact]
	public async Task For_RepositoryWithPrices_WritesTheJobsCost()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, "factory"));
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "factory", "config.json"), Config, TestContext.Current.CancellationToken);
		using TempDirectory claude = new();
		string folder = Path.Combine(CostCli.ProjectsFolder(claude.Path, _root.Path), "session-1", "subagents");
		Directory.CreateDirectory(folder);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "agent-a1.meta.json"),
			"""{"agentType":"workshop-builder","description":"#42 builder round 1"}""",
			TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "agent-a1.jsonl"),
			Reply("claude-opus-5-5", 1_000_000, 0),
			TestContext.Current.CancellationToken);
		IJobCosts costs = JobCosts.For(_root.Path, claude.Path);

		// Act
		Outcome<JobCost> written = await costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.TotalUsd.Should().Be(4m);
		File.Exists(CostPath).Should().BeTrue();
	}

	[Fact]
	public async Task For_RepositoryWhosePricesWontLoad_FailsEveryWriteWithTheConfigsError()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, "factory"));
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "factory", "config.json"), "{}", TestContext.Current.CancellationToken);
		IJobCosts costs = JobCosts.For(_root.Path, _projects.Path);

		// Act
		Outcome<JobCost> written = await costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Config.Invalid");
		written.Message.Should().Contain("prices needs at least one model");
		File.Exists(CostPath).Should().BeFalse();
	}

	private static bool CanRead(string path)
	{
		try
		{
			using FileStream stream = File.OpenRead(path);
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
