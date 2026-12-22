// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCliTurnTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobCliTurnTests : IDisposable
{
	private static readonly WorkshopConfig s_config = new(
		4, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(
			new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly JobCli _cli;

	public JobCliTurnTests()
	{
		JobFolders jobs = new(_folder.Path);
		jobs.For(42).WriteJob(new Job(42, "Add User search", JobStage.Gate, 1, []));
		jobs.For(43).WriteJob(new Job(43, "Add User sort", JobStage.Gate, 1, []));
		_cli = new JobCli(
			new Pipeline(
				jobs, s_config, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(),
				new FixedTime(FixedTime.Noon)),
			_output,
			_error);
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Fact]
	public async Task RunAsync_TurnTake_PrintsTaken()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["turn", "take", "42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Trim().Should().Be("TAKEN 42");
	}

	[Fact]
	public async Task RunAsync_TurnTakeWhileHeld_RefusesWithTurnBusy()
	{
		// Arrange
		await _cli.RunAsync(["turn", "take", "42"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["turn", "take", "43"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Turn.Busy: ");
	}

	[Fact]
	public async Task RunAsync_TurnShow_PrintsTheHolderOrFree()
	{
		// Arrange
		await _cli.RunAsync(["turn", "show"], TestContext.Current.CancellationToken);
		await _cli.RunAsync(["turn", "take", "42"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["turn", "show"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			.Should().Equal("FREE", "TAKEN 42", "HELD 42 2026-12-06T12:00:00.0000000+00:00");
	}

	[Fact]
	public async Task RunAsync_TurnRelease_PrintsReleased()
	{
		// Arrange
		await _cli.RunAsync(["turn", "take", "42"], TestContext.Current.CancellationToken);

		// Act
		int refused = await _cli.RunAsync(["turn", "release", "43"], TestContext.Current.CancellationToken);
		int released = await _cli.RunAsync(["turn", "release", "42"], TestContext.Current.CancellationToken);

		// Assert
		refused.Should().Be(1);
		_error.ToString().Should().StartWith("Turn.NotHeld: ");
		released.Should().Be(0);
		_output.ToString().Trim().Split('\n').Last().Trim().Should().Be("RELEASED 42");
	}

	[Fact]
	public async Task RunAsync_TurnReleaseForced_PrintsTheJobThatHeldIt()
	{
		// Arrange
		await _cli.RunAsync(["turn", "take", "42"], TestContext.Current.CancellationToken);

		// Act
		int exitCode = await _cli.RunAsync(["turn", "release", "43", "--force"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Trim().Split('\n').Last().Trim().Should().Be("RELEASED 42");
	}

	[Theory]
	[InlineData("turn")]
	[InlineData("turn", "take")]
	[InlineData("turn", "take", "x")]
	[InlineData("turn", "take", "42", "--force")]
	[InlineData("turn", "release")]
	[InlineData("turn", "release", "0")]
	[InlineData("turn", "show", "42")]
	[InlineData("turn", "grab", "42")]
	public async Task RunAsync_TurnBadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("job turn take <issue>");
	}
}
