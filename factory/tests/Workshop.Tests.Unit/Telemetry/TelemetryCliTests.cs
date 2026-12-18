// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TelemetryCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Jobs;
using Workshop.Telemetry;

namespace Workshop.Tests.Unit.Telemetry;

public sealed class TelemetryCliTests : IDisposable
{
	private readonly TempDirectory _root = new();
	private readonly TempDirectory _projects = new();
	private readonly TempDirectory _telemetry = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
		_projects.Dispose();
		_telemetry.Dispose();
	}

	private string ReportPath => Path.Combine(_root.Path, "docs", "reports", "issue-42.md");

	[Fact]
	public async Task RunAsync_JobWithTelemetry_WritesTheReportFromThisRepositorysSessionsOnly()
	{
		// Arrange
		StartJob();
		await File.WriteAllTextAsync(
			Path.Combine(_projects.Path, Otlp.Session + ".jsonl"), string.Empty, TestContext.Current.CancellationToken);
		await File.WriteAllLinesAsync(Path.Combine(_telemetry.Path, "claude-code.jsonl"),
		[
			Otlp.Spans(
				Otlp.Span("t1", "a", null, "claude_code.tool", 1, 2, ("session.id", Otlp.Session), ("tool_name", "Agent"),
					("tool_use_id", "toolu_1")),
				Otlp.Span("t2", "b", null, "claude_code.tool", 1, 2, ("session.id", "elsewhere"), ("tool_name", "Agent"),
					("tool_use_id", "toolu_2"))),
		], TestContext.Current.CancellationToken);
		await File.WriteAllLinesAsync(Path.Combine(_telemetry.Path, "claude-code-2026-12-05.jsonl"),
		[
			Otlp.Logs(
				Otlp.AgentResult("toolu_1", "#42 intake", 2),
				Otlp.AgentResult("toolu_2", "#42 spec-writer", 2, session: "elsewhere")),
		], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await Cli(_telemetry.Path).RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		string report = await File.ReadAllTextAsync(ReportPath, TestContext.Current.CancellationToken);
		report.Should().Contain("| intake |").And.NotContain("spec-writer");
		_output.ToString().Should().Be($"REPORT 42 {ReportPath} (1 agent runs, 0 script calls)\n");
	}

	[Theory]
	[InlineData(null, "WORKSHOP_TELEMETRY_DIR isn't set")]
	[InlineData("missing", "there's no folder at")]
	public async Task RunAsync_NoTelemetryFolder_WritesTheStepsAndSaysWhy(string? folder, string reason)
	{
		// Arrange
		StartJob();
		string? telemetry = folder is null ? null : Path.Combine(_telemetry.Path, folder);

		// Act
		int exitCode = await Cli(telemetry).RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		string report = await File.ReadAllTextAsync(ReportPath, TestContext.Current.CancellationToken);
		report.Should().Contain("| Intake |").And.Contain(reason);
		report.Split('\n').Where(line => line is not ['|', ..]).Should().OnlyContain(line => line.Length <= 120);
	}

	[Fact]
	public async Task RunAsync_NoJob_Refuses()
	{
		// Act
		int exitCode = await Cli(_telemetry.Path).RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Job.NotFound: ");
		File.Exists(ReportPath).Should().BeFalse();
	}

	[Theory]
	[InlineData]
	[InlineData("0")]
	[InlineData("forty-two")]
	[InlineData("42", "43")]
	public async Task RunAsync_BadArguments_PrintsUsage(params string[] args)
	{
		// Act
		int exitCode = await Cli(_telemetry.Path).RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Be("usage: telemetry <issue>\n");
	}

	private TelemetryCli Cli(string? telemetryFolder)
	{
		return new TelemetryCli(_root.Path, _projects.Path, telemetryFolder, _output, _error);
	}

	private void StartJob()
	{
		Job job = new(
			42, "Add a thing", JobStage.Spec, 0, [new JobEvent(JobStage.Intake, JobStage.Spec, Otlp.At(3), null)]);
		new JobFolders(_root.Path).For(42).WriteJob(job);
	}
}
