// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CostCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Costs;

namespace Workshop.Tests.Unit.Costs;

public sealed class CostCliTests : IDisposable
{
	private const string Config = """
		{
			"prices": {
				"claude-opus-5-5": [ { "input": 4, "output": 20, "cacheWrite5m": 5, "cacheWrite1h": 8, "cacheRead": 0.2 } ],
				"claude-haiku-5-5": [ { "input": 0.1, "output": 0.5, "cacheWrite5m": 0.125, "cacheWrite1h": 0.2, "cacheRead": 0.01 } ]
			}
		}
		""";

	private const string Incomplete =
		"INCOMPLETE 42: a link to an agent record leads to nothing, so the total may be too low";

	private readonly TempDirectory _root = new();
	private readonly TempDirectory _projects = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly CostCli _cli;

	public CostCliTests()
	{
		string config = Path.Combine(_root.Path, "config.json");
		File.WriteAllText(config, Config);
		_cli = new CostCli(_root.Path, _projects.Path, PriceList.Load(config).Value!, _output, _error);
	}

	private const string SessionId = "0f8e2c55-6c1b-4a8e-9a43-0a7b3c2d1e9f";

	private string CostPath => Path.Combine(_root.Path, "factory", "jobs", "42", "cost.json");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
		_projects.Dispose();
	}

	[Fact]
	public async Task RunAsync_JobsAgents_AddsUpOnlyThoseRuns()
	{
		// Arrange
		Run("session-1", "a1", "workshop-builder", "#42 builder round 1", Reply("claude-opus-5-5", 1_000_000, 0));
		Run("session-2", "a2", "workshop-reviewer-code", "#42 reviewer-code", Reply("claude-haiku-5-5", 0, 1_000_000));
		Run("session-2", "a3", "workshop-builder", "#4 builder round 1", Reply("claude-opus-5-5", 1_000_000, 0));
		Run("session-2", "a4", "Explore", "#42 look around", Reply("claude-opus-5-5", 1_000_000, 0));

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		JobCost cost = ReadCost();
		cost.TotalUsd.Should().Be(4.5m);
		cost.Runs.Select(run => (run.Agent, run.Description, run.Usd)).Should().BeEquivalentTo(
			[("workshop-builder", "#42 builder round 1", 4m), ("workshop-reviewer-code", "#42 reviewer-code", 0.5m)]);
		_output.ToString().Should().Contain("TOTAL 42 $4.5000 (2 agent runs)");
	}

	[Fact]
	public async Task RunAsync_ModelWithNoPrice_CountsZeroAndIsReported()
	{
		// Arrange
		Run("session-1", "a1", "workshop-builder", "#42 builder", Reply("claude-mystery-9", 1_000_000, 0));

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		JobCost cost = ReadCost();
		cost.TotalUsd.Should().Be(0m);
		cost.Unpriced.Should().Equal("claude-mystery-9");
		_output.ToString().Split(Environment.NewLine).Should().Contain(
			"UNPRICED claude-mystery-9: counted as $0; add it to prices in factory/prices.json");
	}

	[Fact]
	public async Task RunAsync_NoRuns_WritesAZeroCostAndSaysSo()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		ReadCost().Should().BeEquivalentTo(new { Issue = 42, TotalUsd = 0m, Runs = Array.Empty<AgentRunCost>() });
		_output.ToString().Should().Contain("NONE 42");
	}

	// With no model the job has no runs. {projects} stands for the projects folder.
	[Theory]
	[InlineData("claude-opus-5-5", 1, Incomplete, "TOTAL 42 $4.0000 (1 agent runs)")]
	[InlineData("claude-opus-5-5", 2, Incomplete, "TOTAL 42 $4.0000 (1 agent runs)")]
	[InlineData(null, 1, Incomplete, "NONE 42: no agent runs named #42 in {projects}")]
	[InlineData(
		"claude-mystery-9",
		1,
		"UNPRICED claude-mystery-9: counted as $0; add it to prices in factory/prices.json",
		Incomplete,
		"TOTAL 42 $0.0000 (1 agent runs)")]
	[InlineData("claude-opus-5-5", 0, "TOTAL 42 $4.0000 (1 agent runs)")]
	[InlineData(null, 0, "NONE 42: no agent runs named #42 in {projects}")]
	public async Task RunAsync_JobsCost_SaysWhenADanglingLinkMayMakeItTooLow(
		string? model, int danglingLinks, params string[] summary)
	{
		// Arrange
		if (model is not null)
		{
			Run("session-1", "a1", "workshop-builder", "#42 builder round 1", Reply(model, 1_000_000, 0));
		}

		string linking = Path.Combine(_projects.Path, "session-2", "subagents");
		Directory.CreateDirectory(linking);
		for (int link = 1; link <= danglingLinks; link++)
		{
			File.CreateSymbolicLink(
				Path.Combine(linking, $"agent-gone{link}.meta.json"), Path.Combine(_root.Path, "gone.json"));
		}

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		_error.ToString().Should().BeEmpty();
		exitCode.Should().Be(0);
		string[] starts = ["UNPRICED ", "INCOMPLETE ", "TOTAL ", "NONE "];
		_output.ToString().TrimEnd().Split(Environment.NewLine)
			.SkipWhile(line => !starts.Any(start => line.StartsWith(start, StringComparison.Ordinal)))
			.Should().Equal(
				summary.Select(line => line.Replace("{projects}", _projects.Path, StringComparison.Ordinal)));
	}

	[Fact]
	public async Task RunAsync_RunWithSubagentRuns_PricesOnlyTheOrchestratorsTranscript()
	{
		// Arrange
		Orchestrator(SessionId, Reply("claude-opus-5-5", 1_000_000, 0));
		Run(SessionId, "a1", "workshop-builder", "#42 builder round 1", Reply("claude-opus-5-5", 1_000_000, 0));

		// Act
		int exitCode = await _cli.RunAsync(["--run", SessionId], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().TrimEnd().Should().Be($"ORCHESTRATOR {SessionId} $4.0000 (1 replies)");
	}

	[Fact]
	public async Task RunAsync_RunWithoutSubagentRuns_PricesTheTranscript()
	{
		// Arrange
		Orchestrator(SessionId, Reply("claude-haiku-5-5", 0, 1_000_000));

		// Act
		int exitCode = await _cli.RunAsync(["--run", SessionId], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().TrimEnd().Should().Be($"ORCHESTRATOR {SessionId} $0.5000 (1 replies)");
	}

	[Fact]
	public async Task RunAsync_RunTranscriptWithSidechainReplies_LeavesThemOut()
	{
		// Arrange
		string sidechain = Reply("claude-opus-5-5", 1_000_000, 0).Replace(
			"{\"type\":\"assistant\"", "{\"isSidechain\":true,\"type\":\"assistant\"", StringComparison.Ordinal)
			.Replace("\"id\":\"m\"", "\"id\":\"side\"", StringComparison.Ordinal);
		Orchestrator(SessionId, Reply("claude-haiku-5-5", 0, 1_000_000) + sidechain);

		// Act
		int exitCode = await _cli.RunAsync(["--run", SessionId], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().TrimEnd().Should().Be($"ORCHESTRATOR {SessionId} $0.5000 (1 replies)");
	}

	[Fact]
	public async Task RunAsync_RunWithAnUnpricedModel_CountsZeroAndIsReported()
	{
		// Arrange
		Orchestrator(SessionId, Reply("claude-mystery-9", 1_000_000, 0));

		// Act
		int exitCode = await _cli.RunAsync(["--run", SessionId], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Contain("UNPRICED claude-mystery-9")
			.And.Contain($"ORCHESTRATOR {SessionId} $0.0000 (1 replies)");
	}

	[Fact]
	public async Task RunAsync_RunWithNoTranscript_SaysSoAndExitsOne()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["--run", SessionId], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith($"NONE {SessionId}: no transcript");
	}

	[Theory]
	[InlineData()]
	[InlineData("--run")]
	[InlineData("--run", "../../etc/passwd")]
	[InlineData("--run", "0f8e2c55-6c1b-4a8e-9a43-0a7b3c2d1e9f", "extra")]
	[InlineData("x")]
	[InlineData("0")]
	[InlineData("42", "extra")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: cost");
	}

	[Theory]
	[InlineData("/home/teqs/github/Auth0-Management", "-home-teqs-github-Auth0-Management")]
	[InlineData("/home/user/my.repo_1", "-home-user-my-repo-1")]
	public void ProjectsFolder_Repository_IsNamedLikeClaudeCodeNamesIt(string repository, string folder)
	{
		// Arrange

		// Act
		string path = CostCli.ProjectsFolder("/cfg", repository);

		// Assert
		path.Should().Be(Path.Combine("/cfg", "projects", folder));
	}

	[Theory]
	[InlineData("/cfg", "/cfg")]
	[InlineData("", null)]
	[InlineData(null, null)]
	public void ClaudeFolder_ConfigDir_IsItWhenSetElseTheHomeFolders(string? configured, string? expected)
	{
		// Arrange
		string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

		// Act
		string folder = CostCli.ClaudeFolder(configured);

		// Assert
		folder.Should().Be(expected ?? home);
	}

	[Fact]
	public async Task RunAsync_IssueWhoseCostCantBeWritten_FailsNamingWhy()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, "factory", "jobs"));
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "factory", "jobs", "42"), "not a folder", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_output.ToString().Should().BeEmpty();
		_error.ToString().Should().StartWith("Cost.Unreadable: ");
	}

	private JobCost ReadCost()
	{
		return JsonSerializer.Deserialize(File.ReadAllText(CostPath), WorkshopJson.Default.JobCost)!;
	}

	private void Run(string session, string agentId, string agentType, string description, string transcript)
	{
		string folder = Path.Combine(_projects.Path, session, "subagents");
		Directory.CreateDirectory(folder);
		File.WriteAllText(
			Path.Combine(folder, $"agent-{agentId}.meta.json"),
			$$"""{"agentType":"{{agentType}}","description":"{{description}}","toolUseId":"toolu_1"}""");
		File.WriteAllText(Path.Combine(folder, $"agent-{agentId}.jsonl"), transcript);
	}

	private void Orchestrator(string session, string transcript)
	{
		File.WriteAllText(Path.Combine(_projects.Path, $"{session}.jsonl"), transcript);
	}

	private static string Reply(string model, long input, long output)
	{
		string usage = $$"""{"input_tokens":{{input}},"output_tokens":{{output}}}""";
		return $$"""{"type":"assistant","message":{"id":"m","model":"{{model}}","usage":{{usage}}""" + "}}\n";
	}
}
