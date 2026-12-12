// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SummaryCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Ci;

namespace Workshop.Tests.Unit.Ci;

public sealed class SummaryCliTests : IDisposable
{
	private readonly TempDirectory _results = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly SummaryCli _cli;

	public SummaryCliTests()
	{
		_cli = new SummaryCli(_output, _error);
	}

	private string SummaryPath => Path.Combine(_results.Path, "summary.md");

	public void Dispose()
	{
		_output.Dispose();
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
	[InlineData("--failed")]
	[InlineData("--failed", "a", "b")]
	public async Task RunAsync_WrongArguments_PrintsUsage(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: summary <results folder> | summary --failed <trx>");
	}

	[Fact]
	public async Task RunAsync_Failed_PrintsEachFailedTestMethodOnALine()
	{
		// Arrange
		string trx = Path.Combine(_results.Path, "Fx.Tests.trx");
		TrxFile.Write(
			trx,
			new TrxTest("1", "Fx.Tests.Outer", "Fails", "Fx.Tests.Outer.Fails", "Failed"),
			new TrxTest("2", "Fx.Tests.Outer+Inner", "Theory", "Fx.Tests.Outer+Inner.Theory(n: 1)", "Failed"));

		// Act
		int exitCode = await _cli.RunAsync(["--failed", trx], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().ReplaceLineEndings("\n").Should().Be("Fx.Tests.Outer.Fails\nFx.Tests.Outer+Inner.Theory\n");
	}

	[Theory]
	[InlineData("missing.trx")]
	[InlineData("broken.trx")]
	public async Task RunAsync_FailedWithAnUnreadableTrx_FailsAndNamesIt(string file)
	{
		// Arrange
		string trx = Path.Combine(_results.Path, file);
		await File.WriteAllTextAsync(
			Path.Combine(_results.Path, "broken.trx"), "<TestRun", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["--failed", trx], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain(trx);
		_output.ToString().Should().BeEmpty();
	}
}
