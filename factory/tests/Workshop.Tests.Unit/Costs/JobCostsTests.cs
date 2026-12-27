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
using Workshop.Jobs;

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

	// A config.json from before factory/prices.json, which prices the same model at another rate.
	private const string OlderConfig = """
		{
			"prices": {
				"claude-opus-5-5": [ { "input": 40, "output": 20, "cacheWrite5m": 5, "cacheWrite1h": 8, "cacheRead": 0.2 } ]
			}
		}
		""";

	private const string BuilderOf42 = """{"agentType":"workshop-builder","description":"#42 builder round 1"}""";
	private const string BuilderOf7 = """{"agentType":"workshop-builder","description":"#7 builder round 1"}""";
	private const string ExploreOf42 = """{"agentType":"Explore","description":"#42 look around"}""";

	private static readonly string s_fourDollars = Reply("claude-opus-5-5", 1_000_000, 0);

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
		await WriteFactoryFile("prices.json", Config);
		await WriteFactoryFile("config.json", OlderConfig);
		using TempDirectory claude = new();
		await RunUnder(claude.Path);
		IJobCosts costs = JobCosts.For(_root.Path, claude.Path);

		// Act
		Outcome<JobCost> written = await costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.TotalUsd.Should().Be(4m);
		File.Exists(CostPath).Should().BeTrue();
	}

	[Fact]
	public async Task For_RepositoryWhosePricesWontLoad_FailsEveryWriteWithThePriceListsError()
	{
		// Arrange
		await WriteFactoryFile("prices.json", "{}");
		IJobCosts costs = JobCosts.For(_root.Path, _projects.Path);

		// Act
		Outcome<JobCost> written = await costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Config.Invalid");
		written.Message.Should().Contain("prices needs at least one model");
		File.Exists(CostPath).Should().BeFalse();
	}

	[Fact]
	public async Task For_RepositoryWithPricesOnlyInItsConfig_FailsEveryWriteWithConfigMissing()
	{
		// Arrange
		await WriteFactoryFile("config.json", OlderConfig);
		using TempDirectory claude = new();
		await RunUnder(claude.Path);
		IJobCosts costs = JobCosts.For(_root.Path, claude.Path);

		// Act
		Outcome<JobCost> written = await costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		string prices = Path.Combine(_root.Path, "factory", "prices.json");
		written.ErrorCode.Should().Be("Config.Missing");
		written.Message.Should().Be($"There's no Workshop price list at {prices}.");
		File.Exists(CostPath).Should().BeFalse();
	}

	[Theory]
	[InlineData("session-1", "session-2")]
	[InlineData("session-2", "session-1")]
	public async Task WriteAsync_RunLinkedFromAnotherSessionsFolder_CountsItOnce(string original, string linking)
	{
		// Arrange
		string transcript = Run("a1", "#42 builder round 1", original);
		await File.WriteAllTextAsync(
			transcript, Reply("claude-opus-5-5", 1_000_000, 0), TestContext.Current.CancellationToken);
		LinkRun(Path.GetDirectoryName(transcript)!, linking);
		AgentRunCost run = new("workshop-builder", "#42 builder round 1", 1_000_000, 0, 4m);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.Runs.Should().Equal(run);
		written.Value.TotalUsd.Should().Be(4m);
		JobCost saved = new JobFolders(_root.Path).For(42).ReadCost().Value!;
		saved.Runs.Should().Equal(run);
		saved.TotalUsd.Should().Be(4m);
	}

	[Fact]
	public async Task WriteAsync_RunWhoseOnlyCopyIsALink_StillCountsIt()
	{
		// Arrange
		using TempDirectory elsewhere = new();
		await File.WriteAllTextAsync(
			Path.Combine(elsewhere.Path, "agent-a1.meta.json"),
			"""{"agentType":"workshop-builder","description":"#42 builder round 1"}""",
			TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(elsewhere.Path, "agent-a1.jsonl"),
			Reply("claude-opus-5-5", 1_000_000, 0),
			TestContext.Current.CancellationToken);
		LinkRun(elsewhere.Path, "session-1");

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.Runs.Should().ContainSingle().Which.Usd.Should().Be(4m);
		written.Value.TotalUsd.Should().Be(4m);
	}

	[Fact]
	public async Task WriteAsync_RelativeTranscriptLinkInALinkedFolder_StillCountsIt()
	{
		// Arrange
		// The link's ".." climbs from the folder's real place, not from the session that links the folder.
		using TempDirectory elsewhere = new();
		string subagents = Path.Combine(elsewhere.Path, "subagents");
		string transcripts = Path.Combine(elsewhere.Path, "transcripts");
		string session = Path.Combine(_projects.Path, "session-1");
		Directory.CreateDirectory(subagents);
		Directory.CreateDirectory(transcripts);
		Directory.CreateDirectory(session);
		await File.WriteAllTextAsync(
			Path.Combine(subagents, "agent-a1.meta.json"),
			"""{"agentType":"workshop-builder","description":"#42 builder round 1"}""",
			TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(transcripts, "agent-a1.jsonl"),
			Reply("claude-opus-5-5", 1_000_000, 0),
			TestContext.Current.CancellationToken);
		File.CreateSymbolicLink(
			Path.Combine(subagents, "agent-a1.jsonl"), Path.Combine("..", "transcripts", "agent-a1.jsonl"));
		Directory.CreateSymbolicLink(Path.Combine(session, "subagents"), subagents);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().BeNull(written.Message);
		written.Value!.Runs.Should().ContainSingle().Which.Usd.Should().Be(4m);
		written.Value.TotalUsd.Should().Be(4m);
	}

	[Fact]
	public async Task WriteAsync_DifferentAgentIdsWithTheSameDescription_CountsEach()
	{
		// Arrange
		string reply = Reply("claude-opus-5-5", 1_000_000, 0);
		await File.WriteAllTextAsync(
			Run("a1", "#42 builder round 1"), reply, TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Run("a2", "#42 builder round 1", "session-2"), reply, TestContext.Current.CancellationToken);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.Value!.Runs.Select(run => run.Usd).Should().Equal(4m, 4m);
		written.Value.TotalUsd.Should().Be(8m);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task WriteAsync_FirstCopyHasNoTranscript_CountsTheCopyThatHasOne(bool danglingLink)
	{
		// Arrange
		string missing = Run("a1", "#42 builder round 1");
		if (danglingLink)
		{
			File.CreateSymbolicLink(missing, Path.Combine(_root.Path, "gone.jsonl"));
		}

		await File.WriteAllTextAsync(
			Run("a1", "#42 builder round 1", "session-2"),
			Reply("claude-opus-5-5", 1_000_000, 0),
			TestContext.Current.CancellationToken);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().BeNull(written.Message);
		written.Value!.Runs.Should().ContainSingle().Which.Usd.Should().Be(4m);
		written.Value.TotalUsd.Should().Be(4m);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task WriteAsync_MetaLinkWhoseTargetIsGone_SkipsItAndMarksTheCost(bool folderIsGone)
	{
		// Arrange
		LinkToNothing("session-1", "agent-a1.meta.json", folderIsGone);
		Record("session-2", "a2", BuilderOf42);
		AgentRunCost run = new("workshop-builder", "#42 builder round 1", 1_000_000, 0, 4m);

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().BeNull(written.Message);
		written.Value!.Runs.Should().Equal(run);
		written.Value.TotalUsd.Should().Be(4m);
		written.Value.MayBeTooLow.Should().BeTrue();
		JobCost saved = new JobFolders(_root.Path).For(42).ReadCost().Value!;
		saved.Runs.Should().Equal(run);
		saved.TotalUsd.Should().Be(4m);
		saved.MayBeTooLow.Should().BeTrue();
	}

	// The meta is a link to nothing, a real file with this text, or not there at all (null).
	[Theory]
	[InlineData("link", false, false)]
	[InlineData("link", true, false)]
	[InlineData(BuilderOf42, true, false)]
	[InlineData(BuilderOf7, true, false)]
	[InlineData(ExploreOf42, true, false)]
	[InlineData(null, true, false)]
	[InlineData(null, true, true)]
	[InlineData("link", true, true)]
	public async Task WriteAsync_DanglingLinkWithNoReadableCopy_MarksEveryJobPricedFromTheFolder(
		string? meta, bool linkedTranscript, bool folderIsGone)
	{
		// Arrange
		if (meta == "link")
		{
			LinkToNothing("session-1", "agent-a1.meta.json", folderIsGone);
		}
		else if (meta is not null)
		{
			Place("session-1", "agent-a1.meta.json", meta);
		}

		if (linkedTranscript)
		{
			LinkToNothing("session-1", "agent-a1.jsonl", folderIsGone);
		}
		else
		{
			Place("session-1", "agent-a1.jsonl", s_fourDollars);
		}

		Record("session-2", "a2", BuilderOf42);

		// Act
		Outcome<JobCost> withARun = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);
		Outcome<JobCost> withNone = await _costs.WriteAsync(8, TestContext.Current.CancellationToken);

		// Assert
		withARun.ErrorCode.Should().BeNull(withARun.Message);
		withARun.Value!.TotalUsd.Should().Be(4m);
		withARun.Value.MayBeTooLow.Should().BeTrue();
		withNone.ErrorCode.Should().BeNull(withNone.Message);
		withNone.Value!.TotalUsd.Should().Be(0m);
		withNone.Value.MayBeTooLow.Should().BeTrue();
	}

	[Theory]
	[InlineData("a complete record of a12")]
	[InlineData("a complete record of A1")]
	[InlineData("a meta with no transcript")]
	[InlineData("a transcript with no meta")]
	[InlineData("a meta that isn't JSON")]
	[InlineData("a meta whose description is a number")]
	[InlineData("a meta with no agent type")]
	[InlineData("a meta beside a dangling transcript link")]
	[InlineData("a meta and a transcript in two sessions")]
	[InlineData("a complete copy of only one of two")]
	public async Task WriteAsync_NoCompleteCopyOfTheDanglingRecord_StillMarksTheCost(string elsewhere)
	{
		// Arrange
		LinkToNothing("session-1", "agent-a1.meta.json");
		switch (elsewhere)
		{
			case "a complete record of a12":
				Record("session-2", "a12", BuilderOf42);
				break;
			case "a complete record of A1":
				Record("session-2", "A1", BuilderOf42);
				break;
			case "a meta with no transcript":
				Place("session-2", "agent-a1.meta.json", BuilderOf42);
				break;
			case "a transcript with no meta":
				Place("session-2", "agent-a1.jsonl", s_fourDollars);
				break;
			case "a meta that isn't JSON":
				Record("session-2", "a1", "not JSON");
				break;
			case "a meta whose description is a number":
				Record("session-2", "a1", """{"agentType":"workshop-builder","description":42}""");
				break;
			case "a meta with no agent type":
				Record("session-2", "a1", """{"description":"#42 builder round 1"}""");
				break;
			case "a meta beside a dangling transcript link":
				Place("session-2", "agent-a1.meta.json", BuilderOf42);
				LinkToNothing("session-2", "agent-a1.jsonl");
				break;
			case "a meta and a transcript in two sessions":
				Place("session-2", "agent-a1.meta.json", BuilderOf42);
				Place("session-3", "agent-a1.jsonl", s_fourDollars);
				break;
			case "a complete copy of only one of two":
				LinkToNothing("session-1", "agent-a2.meta.json");
				Record("session-2", "a1", BuilderOf42);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(elsewhere), elsewhere, "No such row.");
		}

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().BeNull(written.Message);
		written.Value!.MayBeTooLow.Should().BeTrue();
	}

	[Theory]
	[InlineData("dangling meta", true, 1)]
	[InlineData("dangling meta", false, 1)]
	[InlineData("dangling transcript", true, 1)]
	[InlineData("dangling transcript", false, 1)]
	[InlineData("both dangling", true, 1)]
	[InlineData("both dangling", false, 1)]
	[InlineData("dangling meta whose copy is another job's", true, 0)]
	[InlineData("dangling meta whose copy names agent type Explore", true, 0)]
	[InlineData("missing transcript with no link", true, 0)]
	[InlineData("dangling link to a session's own transcript", true, 0)]
	[InlineData("working relative link in a linked folder", true, 1)]
	[InlineData("working relative link in a linked folder, with no meta", true, 0)]
	[InlineData("empty projects folder", true, 0)]
	[InlineData("missing projects folder", true, 0)]
	public async Task WriteAsync_NoRecordLostToADanglingLink_LeavesTheCostUnmarked(
		string folder, bool linkSortsFirst, int runs)
	{
		// Arrange
		string projects = _projects.Path;
		(string linking, string copy) = linkSortsFirst ? ("session-1", "session-2") : ("session-2", "session-1");
		switch (folder)
		{
			case "dangling meta":
				LinkToNothing(linking, "agent-a1.meta.json");
				Place(linking, "agent-a1.jsonl", s_fourDollars);
				Record(copy, "a1", BuilderOf42);
				break;
			case "dangling transcript":
				Place(linking, "agent-a1.meta.json", BuilderOf42);
				LinkToNothing(linking, "agent-a1.jsonl");
				Record(copy, "a1", BuilderOf42);
				break;
			case "both dangling":
				LinkToNothing(linking, "agent-a1.meta.json");
				LinkToNothing(linking, "agent-a1.jsonl");
				Record(copy, "a1", BuilderOf42);
				break;
			case "dangling meta whose copy is another job's":
				LinkToNothing(linking, "agent-a1.meta.json");
				Record(copy, "a1", BuilderOf7);
				break;
			case "dangling meta whose copy names agent type Explore":
				LinkToNothing(linking, "agent-a1.meta.json");
				Record(copy, "a1", ExploreOf42);
				break;
			case "missing transcript with no link":
				Place(linking, "agent-a1.meta.json", BuilderOf42);
				break;
			case "dangling link to a session's own transcript":
				File.CreateSymbolicLink(
					Path.Combine(projects, "session-9.jsonl"), Path.Combine(_root.Path, "gone.jsonl"));
				break;
			case "working relative link in a linked folder":
				LinkFolderWithARelativeTranscriptLink(linking);
				break;
			case "working relative link in a linked folder, with no meta":
				LinkFolderWithARelativeTranscriptLink(linking);
				File.Delete(Path.Combine(Subagents(linking), "agent-a1.meta.json"));
				break;
			case "empty projects folder":
				break;
			case "missing projects folder":
				projects = Path.Combine(projects, "missing");
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(folder), folder, "No such row.");
		}

		JobCosts costs = new(_root.Path, projects, PriceList.Load(Path.Combine(_root.Path, "config.json")).Value!);

		// Act
		Outcome<JobCost> written = await costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().BeNull(written.Message);
		written.Value!.Runs.Select(run => run.Usd).Should().Equal(Enumerable.Repeat(4m, runs));
		written.Value.TotalUsd.Should().Be(runs == 1 ? 4m : 0m);
		written.Value.MayBeTooLow.Should().BeFalse();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task WriteAsync_WhenAMetaFileCantBeOpened_FailsWithCostUnreadableAndWritesNothing(bool linked)
	{
		// Arrange
		Record("session-1", "a1", BuilderOf42);
		string meta = Path.Combine(_projects.Path, "session-1", "subagents", "agent-a1.meta.json");
		string closed = meta;
		if (linked)
		{
			closed = Path.Combine(_root.Path, "closed.json");
			File.Move(meta, closed);
			File.CreateSymbolicLink(meta, closed);
		}

		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(closed, UnixFileMode.None);
		}

		Assert.SkipWhen(
			CanRead(meta), "Unix file modes make the meta file unreadable, unless the user reads any file.");

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().Be("Cost.Unreadable");
		File.Exists(CostPath).Should().BeFalse();
	}

	// With a meta beside the link the record is its own readable copy, so only the row with none shows the scan's
	// verdict.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task WriteAsync_AnotherTranscriptLinkWhoseTargetCantBeOpened_LeavesTheCostUnmarked(bool hasMeta)
	{
		// Arrange
		string closed = Path.Combine(_root.Path, "closed.jsonl");
		await File.WriteAllTextAsync(closed, s_fourDollars, TestContext.Current.CancellationToken);
		string link = Path.Combine(Subagents("session-1"), "agent-a1.jsonl");
		File.CreateSymbolicLink(link, closed);
		if (hasMeta)
		{
			Place("session-1", "agent-a1.meta.json", BuilderOf7);
		}

		Record("session-2", "a2", BuilderOf42);
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(closed, UnixFileMode.None);
		}

		Assert.SkipWhen(
			CanRead(link), "Unix file modes make the transcript unreadable, unless the user reads any file.");

		// Act
		Outcome<JobCost> written = await _costs.WriteAsync(42, TestContext.Current.CancellationToken);

		// Assert
		written.ErrorCode.Should().BeNull(written.Message);
		written.Value!.Runs.Should().Equal(
			new AgentRunCost("workshop-builder", "#42 builder round 1", 1_000_000, 0, 4m));
		written.Value.TotalUsd.Should().Be(4m);
		written.Value.MayBeTooLow.Should().BeFalse();
	}

	[Fact]
	public async Task ReadCost_CostJsonFromBeforeTheMark_ReadsAsUnmarked()
	{
		// Arrange
		Directory.CreateDirectory(Path.GetDirectoryName(CostPath)!);
		await File.WriteAllTextAsync(
			CostPath,
			"""{ "issue": 42, "totalUsd": 1.25, "runs": [], "unpriced": [] }""",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<JobCost> read = new JobFolders(_root.Path).For(42).ReadCost();

		// Assert
		read.ErrorCode.Should().BeNull(read.Message);
		read.Value!.TotalUsd.Should().Be(1.25m);
		read.Value.MayBeTooLow.Should().BeFalse();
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

	private async Task WriteFactoryFile(string name, string text)
	{
		string folder = Path.Combine(_root.Path, "factory");
		Directory.CreateDirectory(folder);
		await File.WriteAllTextAsync(Path.Combine(folder, name), text, TestContext.Current.CancellationToken);
	}

	// One run of job 42 with a million input tokens, where Claude Code's folder keeps this repository's sessions.
	private async Task RunUnder(string claudeFolder)
	{
		string folder = Path.Combine(CostCli.ProjectsFolder(claudeFolder, _root.Path), "session-1", "subagents");
		Directory.CreateDirectory(folder);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "agent-a1.meta.json"),
			"""{"agentType":"workshop-builder","description":"#42 builder round 1"}""",
			TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "agent-a1.jsonl"),
			Reply("claude-opus-5-5", 1_000_000, 0),
			TestContext.Current.CancellationToken);
	}

	private string Run(string agentId, string description, string session = "session-1")
	{
		string folder = Path.Combine(_projects.Path, session, "subagents");
		Directory.CreateDirectory(folder);
		File.WriteAllText(
			Path.Combine(folder, $"agent-{agentId}.meta.json"),
			$$"""{"agentType":"workshop-builder","description":"{{description}}","toolUseId":"toolu_1"}""");
		return Path.Combine(folder, $"agent-{agentId}.jsonl");
	}

	private void Place(string session, string name, string text)
	{
		File.WriteAllText(Path.Combine(Subagents(session), name), text);
	}

	// An agent's meta file and a transcript worth $4.
	private void Record(string session, string agentId, string meta)
	{
		Place(session, $"agent-{agentId}.meta.json", meta);
		Place(session, $"agent-{agentId}.jsonl", s_fourDollars);
	}

	// A link whose target file, or the target's whole folder, is gone.
	private void LinkToNothing(string session, string name, bool folderIsGone = false)
	{
		string folder = folderIsGone ? Path.Combine(_root.Path, "deleted-session") : _root.Path;
		File.CreateSymbolicLink(Path.Combine(Subagents(session), name), Path.Combine(folder, name));
	}

	// Agent a1's record of job 42 in a linked folder. Its transcript link's ".." climbs from the folder's real place.
	private void LinkFolderWithARelativeTranscriptLink(string session)
	{
		string real = Path.Combine(_root.Path, "elsewhere", "subagents");
		string transcripts = Path.Combine(_root.Path, "elsewhere", "transcripts");
		Directory.CreateDirectory(real);
		Directory.CreateDirectory(transcripts);
		File.WriteAllText(Path.Combine(real, "agent-a1.meta.json"), BuilderOf42);
		File.WriteAllText(Path.Combine(transcripts, "agent-a1.jsonl"), s_fourDollars);
		File.CreateSymbolicLink(
			Path.Combine(real, "agent-a1.jsonl"), Path.Combine("..", "transcripts", "agent-a1.jsonl"));
		string linking = Path.Combine(_projects.Path, session);
		Directory.CreateDirectory(linking);
		Directory.CreateSymbolicLink(Path.Combine(linking, "subagents"), real);
	}

	private string Subagents(string session)
	{
		string folder = Path.Combine(_projects.Path, session, "subagents");
		Directory.CreateDirectory(folder);
		return folder;
	}

	// Links agent a1's transcript and meta file, which are in the folder from, into a session's folder.
	private void LinkRun(string from, string session)
	{
		string folder = Path.Combine(_projects.Path, session, "subagents");
		Directory.CreateDirectory(folder);
		foreach (string name in new[] { "agent-a1.meta.json", "agent-a1.jsonl" })
		{
			File.CreateSymbolicLink(Path.Combine(folder, name), Path.Combine(from, name));
		}
	}

	private static string Reply(string model, long input, long output)
	{
		string usage = $$"""{"input_tokens":{{input}},"output_tokens":{{output}}}""";
		return $$"""{"type":"assistant","message":{"id":"m","model":"{{model}}","usage":{{usage}}""" + "}}\n";
	}
}
