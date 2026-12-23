// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RouteCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Jobs;
using Workshop.Routing;

namespace Workshop.Tests.Unit.Routing;

public sealed class RouteCliTests : IDisposable
{
	private static readonly ReviewRouting Routing =
		new(
			new CodeReviewModels("haiku", "sonnet", "sonnet"),
			"opus",
			"sonnet",
			"haiku",
			new SpecRouting("opus", [new SpecOverride("test-fix", "low", "sonnet")]));

	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly RouteCli _cli;

	public RouteCliTests()
	{
		_cli = new RouteCli(new JobFolders(_root.Path), Routing, _output, _error);
	}

	private string JobFolder => Path.Combine(_root.Path, "factory", "jobs", "42");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
	}

	[Fact]
	public async Task RunAsync_Triage_WritesRouteJsonAndPrintsTheSpecWriterAndEachReviewer()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "feature", "risk": "medium", "surfaces": ["security"] }""");

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tsonnet{Environment.NewLine}"
			+ $"code\tsonnet{Environment.NewLine}security\topus{Environment.NewLine}");
		string route = await File.ReadAllTextAsync(Path.Combine(JobFolder, "route.json"), TestContext.Current.CancellationToken);
		route.Should().Contain("\"specWriter\": \"opus\"")
			.And.Contain("\"model\": \"sonnet\"")
			.And.Contain("\"model\": \"opus\"");
	}

	[Fact]
	public async Task RunAsync_GateListsProtectedChanges_AddsTheSecurityReviewer()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "change", "risk": "low", "surfaces": [] }""");
		WriteGate(["factory/checks.sh"]);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tsonnet{Environment.NewLine}"
			+ $"code\thaiku{Environment.NewLine}security\topus{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_GateListsHumanPaths_AddsTheSecurityReviewer()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "refactor", "risk": "low", "surfaces": [] }""");
		new JobFolders(_root.Path).For(42).WriteGate(
			new GateReport(42, "abc", true, FixedTime.Noon, [], ["src/Access/AccessCheck.cs"]), "log", null);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tsonnet{Environment.NewLine}"
			+ $"code\thaiku{Environment.NewLine}security\topus{Environment.NewLine}");
	}

	// Where no person reads a protected change, the security reviewer is one of those who read it in their place, so
	// routing adds it whatever the report says about a person's review.
	[Theory]
	[InlineData("factory/checks.sh", null, true)]
	[InlineData("factory/checks.sh", null, false)]
	[InlineData(null, "src/Access/AccessCheck.cs", true)]
	[InlineData(null, "src/Access/AccessCheck.cs", false)]
	public async Task RunAsync_ProtectedOrHumanPathsWithOrWithoutAPersonsReview_AddsTheSecurityReviewer(
		string? protectedFile, string? humanPath, bool noPersonReview)
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "change", "risk": "low", "surfaces": [] }""");
		new JobFolders(_root.Path).For(42).WriteGate(
			new GateReport(
				42, "abc", true, FixedTime.Noon, [], humanPath is null ? [] : [humanPath],
				protectedFile is null ? [] : [protectedFile], NoPersonReview: noPersonReview),
			"log",
			null);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(Path.Combine(JobFolder, "gate.json"), TestContext.Current.CancellationToken))
			.Contains("\"noPersonReview\": true", StringComparison.Ordinal).Should().Be(noPersonReview);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tsonnet{Environment.NewLine}"
			+ $"code\thaiku{Environment.NewLine}security\topus{Environment.NewLine}");
	}

	[Fact]
	public async Task RunAsync_GateListsUiPaths_AddsTheUxAndUiReviewers()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "fix", "risk": "low", "surfaces": [] }""");
		new JobFolders(_root.Path).For(42).WriteGate(
			new GateReport(42, "abc", true, FixedTime.Noon, [], [], UiPaths: ["src/Web/Components/Table.razor"]), "log",
			null);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tsonnet{Environment.NewLine}"
			+ $"code\thaiku{Environment.NewLine}ux\tsonnet{Environment.NewLine}"
			+ $"ui\thaiku{Environment.NewLine}");
	}

	[Theory]
	[InlineData("""["security"]""", new[] { "factory/checks.sh" })]
	[InlineData("[]", new string[0])]
	public async Task RunAsync_SecurityAlreadyRoutedOrNoProtectedChanges_RoutesItAtMostOnce(
		string surfaces, string[] changed)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(surfaces);
		await WriteIntakeAsync($$"""{ "decision": "accept", "kind": "change", "risk": "low", "surfaces": {{surfaces}} }""");
		WriteGate(changed);

		// Act
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		int expected = surfaces.Contains("security", StringComparison.Ordinal) ? 1 : 0;
		_output.ToString().Split(Environment.NewLine).Count(line => line.StartsWith("security\t", StringComparison.Ordinal))
			.Should().Be(expected);
	}

	[Fact]
	public async Task RunAsync_LowRiskTestFix_RoutesTheSpecWriterToItsOverride()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "test-fix", "risk": "low", "surfaces": [] }""");

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().StartWith($"spec-writer\tsonnet{Environment.NewLine}");
		string route = await File.ReadAllTextAsync(Path.Combine(JobFolder, "route.json"), TestContext.Current.CancellationToken);
		route.Should().Contain("\"specWriter\": \"sonnet\"");
	}

	[Fact]
	public async Task RunAsync_BuilderRouted_WritesAndPrintsTheBuilderAfterTheSpecWriter()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "feature", "risk": "high", "surfaces": [] }""");
		ReviewRouting routing = Routing with { Builder = new BuilderModels("opus", "opus", "fable") };
		RouteCli cli = new(new JobFolders(_root.Path), routing, _output, _error);

		// Act
		int exitCode = await cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tsonnet{Environment.NewLine}"
			+ $"builder\tfable{Environment.NewLine}code\tsonnet{Environment.NewLine}");
		string route = await File.ReadAllTextAsync(
			Path.Combine(JobFolder, "route.json"), TestContext.Current.CancellationToken);
		route.Should().Contain("\"builder\": \"fable\"");
	}

	// The spec's reviewer never runs on its writer's model, so a job whose writer took it gets the alternate.
	[Fact]
	public async Task RunAsync_SpecReviewModelIsTheSpecWriters_WritesAndPrintsTheAlternate()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "feature", "risk": "medium", "surfaces": [] }""");
		ReviewRouting routing = Routing with
		{
			Builder = new BuilderModels("haiku", "opus", "haiku"),
			SpecReview = new SpecReviewRouting("opus", "fable"),
		};
		RouteCli cli = new(new JobFolders(_root.Path), routing, _output, _error);

		// Act
		int exitCode = await cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be(
			$"spec-writer\topus{Environment.NewLine}spec-reviewer\tfable{Environment.NewLine}"
			+ $"builder\topus{Environment.NewLine}code\tsonnet{Environment.NewLine}");
		string route = await File.ReadAllTextAsync(
			Path.Combine(JobFolder, "route.json"), TestContext.Current.CancellationToken);
		JsonElement.Parse(route).GetProperty("specReviewer").GetString().Should().Be("fable");
	}

	[Fact]
	public async Task RunAsync_NoBuilderRouting_LeavesTheBuilderOutOfRouteJson()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "kind": "feature", "risk": "high", "surfaces": [] }""");

		// Act
		await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		_output.ToString().Should().NotContain("builder");
		string route = await File.ReadAllTextAsync(
			Path.Combine(JobFolder, "route.json"), TestContext.Current.CancellationToken);
		route.Should().NotContain("builder");
	}

	[Fact]
	public async Task RunAsync_NoIntake_IsRefused()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("JobFile.Missing:").And.Contain("intake.json");
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("null")]
	[InlineData("""{ "risk": 0, "surfaces": [] }""")]
	public async Task RunAsync_IntakeThatIsntJson_IsRefusedWithUnreadable(string intake)
	{
		// Arrange
		await WriteIntakeAsync(intake);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("JobFile.Unreadable:").And.Contain("intake.json");
		File.Exists(Path.Combine(JobFolder, "route.json")).Should().BeFalse();
	}

	[Theory]
	[InlineData("""{ "surfaces": [] }""")]
	[InlineData("""{ "risk": "extreme", "surfaces": [] }""")]
	[InlineData("""{ "kind": "fix", "risk": "low" }""")]
	[InlineData("""{ "kind": "fix", "risk": "low", "surfaces": ["database"] }""")]
	[InlineData("""{ "kind": "fix", "risk": " 1", "surfaces": [] }""")]
	[InlineData("""{ "kind": "fix", "risk": "low", "surfaces": [null] }""")]
	[InlineData("""{ "risk": "low", "surfaces": [] }""")]
	[InlineData("""{ "kind": "chore", "risk": "low", "surfaces": [] }""")]
	public async Task RunAsync_IntakeWithoutKindRiskOrSurfaces_IsRefusedAndWritesNoRoute(string intake)
	{
		// Arrange
		await WriteIntakeAsync(intake);

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Route.BadIntake");
		File.Exists(Path.Combine(JobFolder, "route.json")).Should().BeFalse();
	}

	[Theory]
	[InlineData()]
	[InlineData("x")]
	[InlineData("0")]
	[InlineData("42", "43")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: route");
	}

	private async Task WriteIntakeAsync(string json)
	{
		Directory.CreateDirectory(JobFolder);
		await File.WriteAllTextAsync(Path.Combine(JobFolder, "intake.json"), json, TestContext.Current.CancellationToken);
	}

	private void WriteGate(IReadOnlyList<string> protectedChanged)
	{
		new JobFolders(_root.Path).For(42).WriteGate(
			new GateReport(42, "abc", true, FixedTime.Noon, [], [], protectedChanged), "log", null);
	}
}
