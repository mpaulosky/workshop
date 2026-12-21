// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     StageIndicatorsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Dashboards;
using Workshop.Gates;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class StageIndicatorsTests : IDisposable
{
	private static readonly DateTimeOffset s_start = new(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);

	private readonly TempDirectory _root = new();

	public StageIndicatorsTests()
	{
		Directory.CreateDirectory(Folder.Path);
	}

	public static TheoryData<string?, JobIndicator[]> Intakes => new()
	{
		{ null, [new("intake", "reading", IndicatorTone.Waiting)] },
		{ "not json", [new("intake", "reading", IndicatorTone.Waiting)] },
		{
			"""{ "issue": 42, "kind": "change", "risk": "medium" }""",
			[new("intake", "intake: change · medium", IndicatorTone.Done)]
		},
		{
			"""{ "issue": 42, "kind": "test-fix", "risk": "low" }""",
			[new("intake", "intake: test-fix · low", IndicatorTone.Done)]
		},
		{ """{ "issue": 42, "risk": "low" }""", [new("intake", "reading", IndicatorTone.Waiting)] },
	};

	public static TheoryData<string?, JobIndicator[]> Specs => new()
	{
		{ null, [new("spec", "writing", IndicatorTone.Waiting)] },
		{ "BLOCKED: needs a person\n", [new("spec", "blocked", IndicatorTone.Waiting)] },
		{
			"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n\n   ```text\n3. inside a fence\n   ```\n\n"
			+ "2. Two.\n   1. a step\n   Test: B\n\n## Files\n",
			[new("spec", "spec: 2 criteria", IndicatorTone.Done)]
		},
		{
			"# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n",
			[new("spec", "spec: 1 criterion", IndicatorTone.Done)]
		},
		{ "# Spec", [new("spec", "writing", IndicatorTone.Waiting)] },
	};

	public static TheoryData<string?, JobIndicator[]> Builds => new()
	{
		{ null, [new("round", "round 2", IndicatorTone.Waiting)] },
		{ "2026-12-07T01:12:00Z", [new("round", "round 2", IndicatorTone.Waiting)] },
		{
			"2026-12-07T01:22:00Z",
			[new("round", "round 2", IndicatorTone.Waiting), new("built", "built", IndicatorTone.Done)]
		},
	};

	public static TheoryData<string?, JobIndicator[]> Gates => new()
	{
		{ "passed", [new("gate", "gate passed", IndicatorTone.Done)] },
		{ "failed", [new("gate", "gate failed: Gate.LongLine", IndicatorTone.Failed)] },
		{ "failed-empty", [new("gate", "gate failed", IndicatorTone.Failed)] },
		{ "held", [new("gate", "push held", IndicatorTone.Waiting)] },
		{ null, [new("gate", "gating", IndicatorTone.Waiting)] },
		{ "not json", [new("gate", "gating", IndicatorTone.Waiting)] },
	};

	private JobFolder Folder => new JobFolders(_root.Path).For(42);

	public void Dispose()
	{
		_root.Dispose();
	}

	[Theory]
	[MemberData(nameof(Intakes))]
	public void For_JobAtIntake_ShowsWhatIntakeDecided(string? intake, JobIndicator[] expected)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search");
		if (intake is not null)
		{
			File.WriteAllText(Path.Combine(Folder.Path, "intake.json"), intake);
		}

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Intake, Folder);

		// Assert
		indicators.Should().Equal(expected);
	}

	[Theory]
	[MemberData(nameof(Specs))]
	public void For_JobAtSpec_ShowsTheSpecsState(string? spec, JobIndicator[] expected)
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec);
		if (spec is not null)
		{
			File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), spec);
		}

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Spec, Folder);

		// Assert
		indicators.Should().Equal(expected);
	}

	[Theory]
	[MemberData(nameof(Builds))]
	public void For_JobAtBuild_ShowsItsRoundAndBuiltOnlyForThisRoundsNotes(string? writtenAt, JobIndicator[] expected)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search");
		job = job.MoveTo(JobStage.Spec, 3, new DateTimeOffset(2026, 12, 7, 1, 5, 0, TimeSpan.Zero), null).Value!;
		job = job.MoveTo(JobStage.Build, 3, new DateTimeOffset(2026, 12, 7, 1, 10, 0, TimeSpan.Zero), null).Value!;
		job = job.MoveTo(JobStage.Gate, 3, new DateTimeOffset(2026, 12, 7, 1, 15, 0, TimeSpan.Zero), null).Value!;
		job = job.MoveTo(JobStage.Build, 3, new DateTimeOffset(2026, 12, 7, 1, 20, 0, TimeSpan.Zero), null).Value!;
		if (writtenAt is not null)
		{
			string notes = Path.Combine(Folder.Path, "build.md");
			File.WriteAllText(notes, "# Build");
			File.SetLastWriteTimeUtc(notes, DateTimeOffset.Parse(writtenAt, CultureInfo.InvariantCulture).UtcDateTime);
		}

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Build, Folder);

		// Assert
		job.Round.Should().Be(2);
		indicators.Should().Equal(expected);
	}

	[Theory]
	[MemberData(nameof(Gates))]
	public void For_JobAtGate_ShowsTheGatesVerdict(string? gate, JobIndicator[] expected)
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build, JobStage.Gate);
		GateFailure[] failures = [new("Gate.LongLine", "Too long."), new("Gate.NoFailsIfRow", "No row.")];
		string? text = gate switch
		{
			"passed" => Report(true, [], held: false),
			"failed" => Report(false, failures, held: false),
			"failed-empty" => Report(false, [], held: false),
			"held" => Report(true, [], held: true),
			_ => gate,
		};
		if (text is not null)
		{
			File.WriteAllText(Path.Combine(Folder.Path, "gate.json"), text);
		}

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Gate, Folder);

		// Assert
		indicators.Should().Equal(expected);
	}

	private static string Report(bool passed, GateFailure[] failures, bool held)
	{
		return JsonSerializer.Serialize(
			new GateReport(42, "abc123", passed, s_start, failures, [], Held: held), WorkshopJson.Default.GateReport);
	}

	private static Job Moved(Job job, params JobStage[] stages)
	{
		DateTimeOffset at = s_start;
		foreach (JobStage stage in stages)
		{
			at = at.AddMinutes(5);
			job = job.MoveTo(stage, 3, at, null).Value!;
		}

		return job;
	}
}
