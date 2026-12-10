// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RouteCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Routing;

namespace Workshop.Tests.Unit.Routing;

public sealed class RouteCliTests : IDisposable
{
	private static readonly ReviewRouting Routing =
		new(new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku");

	private readonly TempDirectory _jobs = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly RouteCli _cli;

	public RouteCliTests()
	{
		_cli = new RouteCli(_jobs.Path, Routing, _output, _error);
	}

	private string JobFolder => Path.Combine(_jobs.Path, "42");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_jobs.Dispose();
	}

	[Fact]
	public async Task RunAsync_Triage_WritesRouteJsonAndPrintsEachReviewer()
	{
		// Arrange
		await WriteIntakeAsync("""{ "decision": "accept", "risk": "medium", "surfaces": ["security"] }""");

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"code\tsonnet{Environment.NewLine}security\topus{Environment.NewLine}");
		string route = await File.ReadAllTextAsync(Path.Combine(JobFolder, "route.json"), TestContext.Current.CancellationToken);
		route.Should().Contain("\"model\": \"sonnet\"").And.Contain("\"model\": \"opus\"");
	}

	[Fact]
	public async Task RunAsync_NoIntake_IsRefused()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Route.NoIntake");
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("null")]
	[InlineData("""{ "surfaces": [] }""")]
	[InlineData("""{ "risk": "extreme", "surfaces": [] }""")]
	[InlineData("""{ "risk": "low" }""")]
	[InlineData("""{ "risk": "low", "surfaces": ["database"] }""")]
	[InlineData("""{ "risk": 0, "surfaces": [] }""")]
	[InlineData("""{ "risk": " 1", "surfaces": [] }""")]
	[InlineData("""{ "risk": "low", "surfaces": [null] }""")]
	public async Task RunAsync_UnreadableTriage_IsRefusedAndWritesNoRoute(string intake)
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
}
