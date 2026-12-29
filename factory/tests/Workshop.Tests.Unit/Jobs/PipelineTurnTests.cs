// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelineTurnTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class PipelineTurnTests : IDisposable
{
	private static readonly WorkshopConfig s_config = new(
		4, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(
			new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly JobFolders _jobs;

	public PipelineTurnTests()
	{
		_jobs = new JobFolders(_folder.Path);
		foreach (int issue in Enumerable.Range(40, 10))
		{
			_jobs.For(issue).WriteJob(new Job(issue, $"Job {issue}", JobStage.Gate, 1, []));
		}
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public void TakeTurn_NoHolder_RecordsTheJobAndWhen()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);

		// Act
		Outcome<TurnHolder> taken = pipeline.TakeTurn(42);

		// Assert
		taken.Value.Should().Be(new TurnHolder(42, FixedTime.Noon));
		pipeline.ShowTurn().Value.Should().Be(new TurnHolder(42, FixedTime.Noon));
	}

	[Fact]
	public void TakeTurn_AnotherJobHoldsIt_RefusesWithTurnBusyNamingTheHolder()
	{
		// Arrange
		At(FixedTime.Noon).TakeTurn(42);

		// Act
		Outcome<TurnHolder> refused = At(FixedTime.Noon.AddMinutes(5)).TakeTurn(43);

		// Assert
		refused.ErrorCode.Should().Be("Turn.Busy");
		refused.Message.Should().Contain("Job 42").And.Contain("2026-12-06T12:00:00");
		At(FixedTime.Noon).ShowTurn().Value.Should().Be(new TurnHolder(42, FixedTime.Noon));
	}

	[Fact]
	public void TakeTurn_TheHolderAgain_KeepsItFromWhenItFirstTookIt()
	{
		// Arrange
		At(FixedTime.Noon).TakeTurn(42);

		// Act
		Outcome<TurnHolder> again = At(FixedTime.Noon.AddMinutes(5)).TakeTurn(42);

		// Assert
		again.Value.Should().Be(new TurnHolder(42, FixedTime.Noon));
	}

	[Fact]
	public void TakeTurn_NoSuchJob_RefusesWithJobNotFoundAndTakesNothing()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);

		// Act
		Outcome<TurnHolder> refused = pipeline.TakeTurn(99);

		// Assert
		refused.ErrorCode.Should().Be("Job.NotFound");
		pipeline.ShowTurn().Value.Should().BeNull();
	}

	// Four job panes may ask at the same moment: the file is created exclusively, so exactly one gets the turn.
	[Fact]
	public void TakeTurn_ManyJobsAtOnce_LeavesExactlyOneHolder()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);
		int[] issues = [.. Enumerable.Range(40, 10)];

		// Act
		Outcome<TurnHolder>[] outcomes = new Outcome<TurnHolder>[issues.Length];
		Parallel.For(0, issues.Length, index => outcomes[index] = pipeline.TakeTurn(issues[index]));

		// Assert
		Outcome<TurnHolder> winner = outcomes.Where(outcome => outcome.Value is not null).Should().ContainSingle().Subject;
		outcomes.Where(outcome => outcome.Value is null).Select(outcome => outcome.ErrorCode)
			.Should().AllBe("Turn.Busy").And.HaveCount(issues.Length - 1);
		pipeline.ShowTurn().Value.Should().Be(winner.Value);
	}

	[Fact]
	public void ReleaseTurn_TheHolder_FreesIt()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);
		pipeline.TakeTurn(42);

		// Act
		Outcome<int> released = pipeline.ReleaseTurn(42, force: false);

		// Assert
		released.Value.Should().Be(42);
		pipeline.ShowTurn().Value.Should().BeNull();
		pipeline.TakeTurn(43).Value.Should().Be(new TurnHolder(43, FixedTime.Noon));
	}

	[Fact]
	public void ReleaseTurn_AnotherJob_RefusesWithTurnNotHeldAndTheHolderKeepsIt()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);
		pipeline.TakeTurn(42);

		// Act
		Outcome<int> refused = pipeline.ReleaseTurn(43, force: false);

		// Assert
		refused.ErrorCode.Should().Be("Turn.NotHeld");
		refused.Message.Should().Contain("Job 42");
		pipeline.ShowTurn().Value.Should().Be(new TurnHolder(42, FixedTime.Noon));
	}

	[Fact]
	public void ReleaseTurn_NoHolder_RefusesWithTurnNotHeld()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);

		// Act
		Outcome<int> refused = pipeline.ReleaseTurn(42, force: false);

		// Assert
		refused.ErrorCode.Should().Be("Turn.NotHeld");
	}

	// A run that restarted lost its teammates, so the lead frees a turn whose holder has no pane left.
	[Fact]
	public void ReleaseTurn_Forced_FreesItWhoeverHoldsIt()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);
		pipeline.TakeTurn(42);

		// Act
		Outcome<int> released = pipeline.ReleaseTurn(43, force: true);

		// Assert
		released.Value.Should().Be(42);
		pipeline.ShowTurn().Value.Should().BeNull();
	}

	[Fact]
	public void TakeTurn_TurnFileUnreadable_RefusesWithTurnUnreadableUntilForced()
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);
		Directory.CreateDirectory(_jobs.Root);
		File.WriteAllText(_jobs.TurnPath, "not json");

		// Act
		Outcome<TurnHolder> refused = pipeline.TakeTurn(42);
		Outcome<int> notReleased = pipeline.ReleaseTurn(42, force: false);
		Outcome<int> forced = pipeline.ReleaseTurn(42, force: true);

		// Assert
		refused.ErrorCode.Should().Be("Turn.Unreadable");
		notReleased.ErrorCode.Should().Be("Turn.Unreadable");
		forced.Value.Should().Be(0);
		pipeline.TakeTurn(42).Value.Should().Be(new TurnHolder(42, FixedTime.Noon));
	}

	[Theory]
	[InlineData("take", "factory", true)]
	[InlineData("take", "factory/jobs", true)]
	[InlineData("take", "factory/jobs", false)]
	[InlineData("release", "factory", true)]
	[InlineData("release", "factory/jobs", true)]
	[InlineData("forced release by another job", "factory", true)]
	[InlineData("forced release by another job", "factory/jobs", true)]
	[InlineData("forced release of an unreadable turn", "factory", true)]
	[InlineData("forced release of an unreadable turn", "factory/jobs", true)]
	public void ChangeTurn_LinkedJobsFolder_IsRefusedAndLeavesTheTurn(string change, string linked, bool targetExists)
	{
		// Arrange
		Pipeline pipeline = At(FixedTime.Noon);
		switch (change)
		{
			case "take":
				break;
			case "forced release of an unreadable turn":
				File.WriteAllText(_jobs.TurnPath, "not json");
				break;
			default:
				pipeline.TakeTurn(42).ErrorCode.Should().BeNull();
				break;
		}

		string folder = Path.Combine(_folder.Path, linked);
		string target = Path.Combine(_folder.Path, "elsewhere");
		if (!targetExists)
		{
			Directory.Delete(folder, recursive: true);
		}

		_ = new LinkedFolder(folder, target, targetExists);
		string[] before = LinkedFolder.Contents(_folder.Path);

		// Act
		(string? code, string? message) = change switch
		{
			"take" => Of(pipeline.TakeTurn(42)),
			"release" => Of(pipeline.ReleaseTurn(42, force: false)),
			_ => Of(pipeline.ReleaseTurn(43, force: true)),
		};

		// Assert
		code.Should().Be("JobFile.Unwritable");
		message.Should().Contain($"{folder} is a link");
		LinkedFolder.Contents(_folder.Path).Should().Equal(before);
		Path.Exists(target).Should().Be(targetExists);

		static (string?, string?) Of<T>(Outcome<T> outcome) => (outcome.ErrorCode, outcome.Message);
	}

	[Theory]
	[InlineData("pipe")]
	[InlineData("pipe of mode 0444")]
	[InlineData("link to a pipe")]
	[InlineData("socket")]
	[InlineData("link to itself")]
	public async Task ShowTurn_NamedPipeAtTheTurn_IsUnreadableWithoutWaitingOnIt(string what)
	{
		// Arrange
		await PlantedFiles.PipeAtAsync(_jobs.TurnPath, what, _folder.Path);

		// Act
		Outcome<TurnHolder?> shown = await PlantedFiles.WithinPipeWaitAsync(() => At(FixedTime.Noon).ShowTurn());

		// Assert
		shown.ErrorCode.Should().Be("Turn.Unreadable");
		shown.Message.Should().StartWith($"{_jobs.TurnPath} can't be read: ");
	}

	private Pipeline At(DateTimeOffset now)
	{
		return new Pipeline(
			_jobs, s_config, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(), new FixedTime(now));
	}
}
