// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SummaryCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Ci;

namespace Workshop.Tests.Unit.Ci;

public sealed class SummaryCliTests : IDisposable
{
	private readonly TempDirectory _results = new();
	private readonly StringWriter _error = new();
	private readonly SummaryCli _cli;

	public SummaryCliTests()
	{
		_cli = new SummaryCli(_error);
	}

	private string SummaryPath => Path.Combine(_results.Path, "summary.md");

	public void Dispose()
	{
		_error.Dispose();
		_results.Dispose();
	}

	[Fact]
	public async Task RunAsync_ResultsFolder_WritesSummaryMdIntoIt()
	{
		// Arrange
		await File.WriteAllTextAsync(
			Path.Combine(_results.Path, "steps.tsv"), "passed\t1000\tMarkdown\n", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync([_results.Path], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(SummaryPath, TestContext.Current.CancellationToken))
			.Should().StartWith("## Checks\n\n| | Check | Time |\n");
	}

	[Fact]
	public async Task RunAsync_MissingFolder_FailsAndSaysWhy()
	{
		// Arrange
		string missing = Path.Combine(_results.Path, "missing");

		// Act
		int exitCode = await _cli.RunAsync([missing], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain($"There's no results folder at {missing}.");
	}

	[Fact]
	public async Task RunAsync_UnreadableTrx_FailsAndNamesIt()
	{
		// Arrange
		string trx = Path.Combine(_results.Path, "UI.Tests.Unit.trx");
		await File.WriteAllTextAsync(trx, "<TestRun", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync([_results.Path], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain(trx);
		File.Exists(SummaryPath).Should().BeFalse();
	}

	[Theory]
	[InlineData()]
	[InlineData("a", "b")]
	public async Task RunAsync_NotOneArgument_PrintsUsage(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: summary <results folder>");
	}
}
