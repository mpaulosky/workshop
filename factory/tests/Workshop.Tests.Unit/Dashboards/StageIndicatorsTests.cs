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
	private const string OneCriterion = "# Spec\n\n## Acceptance criteria\n\n1. One.\n   Test: A\n";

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
			[
				new("round", "round 2", IndicatorTone.Waiting),
				new("proven", "proven: 1/1", IndicatorTone.Done),
				new("built", "built", IndicatorTone.Done),
			]
		},
	};

	public static TheoryData<string, JobIndicator[]> UnpassedNotes => new()
	{
		{ "# Build\n\nNo table yet.\n", [new("round", "round 1", IndicatorTone.Waiting)] },
		{
			Table((1, 0)),
			[new("round", "round 1", IndicatorTone.Waiting), new("proven", "proven: 0/1", IndicatorTone.Waiting)]
		},
	};

	public static TheoryData<string, JobIndicator[]> Researches => new()
	{
		{
			"two questions",
			[
				new("research", "research: 2 questions", IndicatorTone.Done),
				new("spec", "spec: 1 criterion", IndicatorTone.Done),
			]
		},
		{
			"one question",
			[
				new("research", "research: 1 question", IndicatorTone.Done),
				new("spec", "spec: 1 criterion", IndicatorTone.Done),
			]
		},
		{ "older than the move", [new("spec", "spec: 1 criterion", IndicatorTone.Done)] },
		{ "missing", [new("spec", "spec: 1 criterion", IndicatorTone.Done)] },
		{ "not json", [new("spec", "spec: 1 criterion", IndicatorTone.Done)] },
		{ "{}", [new("spec", "spec: 1 criterion", IndicatorTone.Done)] },
		{ "no question", [new("spec", "spec: 1 criterion", IndicatorTone.Done)] },
	};

	public static TheoryData<string, JobIndicator[]> ProtectedIntakes => new()
	{
		{
			"""{ "issue": 42, "kind": "change", "risk": "medium", "protectedFiles": ["a.cs", "b.cs", "c.cs"] }""",
			[
				new("intake", "intake: change · medium", IndicatorTone.Done),
				new("protected", "protected: 3 files", IndicatorTone.Waiting),
			]
		},
		{
			"""{ "issue": 42, "kind": "change", "risk": "medium", "protectedFiles": ["a.cs"] }""",
			[
				new("intake", "intake: change · medium", IndicatorTone.Done),
				new("protected", "protected: 1 file", IndicatorTone.Waiting),
			]
		},
		{
			"""{ "issue": 42, "kind": "change", "risk": "medium", "protectedFiles": [] }""",
			[new("intake", "intake: change · medium", IndicatorTone.Done)]
		},
		{
			"""{ "issue": 42, "kind": "change", "risk": "medium", "protectedFiles": [""] }""",
			[new("intake", "intake: change · medium", IndicatorTone.Done)]
		},
		{ "not json", [new("intake", "reading", IndicatorTone.Waiting)] },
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
		File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), OneCriterion);
		if (writtenAt is not null)
		{
			string notes = Path.Combine(Folder.Path, "build.md");
			File.WriteAllText(notes, Table((1, 2)));
			File.SetLastWriteTimeUtc(notes, DateTimeOffset.Parse(writtenAt, CultureInfo.InvariantCulture).UtcDateTime);
		}

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Build, Folder);

		// Assert
		job.Round.Should().Be(2);
		indicators.Should().Equal(expected);
	}

	[Theory]
	[MemberData(nameof(UnpassedNotes))]
	public void For_JobAtBuild_NotesWithoutAPassingFailsIfTable_ShowsNoBuilt(string notes, JobIndicator[] expected)
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build);
		File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), OneCriterion);
		WriteNotes(notes);

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Build, Folder, BuildSignals.Unknown);

		// Assert
		indicators.Should().Equal(expected);
	}

	[Fact]
	public void For_JobAtBuild_TestsCodeAndEveryCriterionProven_ShowsEveryChipInOrder()
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build);
		File.WriteAllText(
			Path.Combine(Folder.Path, "intake.json"), """{ "issue": 42, "kind": "change", "risk": "medium" }""");
		File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), Criteria(2));
		WriteNotes(Table((1, 1), (2, 3)));

		// Act
		IReadOnlyList<JobIndicator> indicators =
			StageIndicators.For(job, JobStage.Build, Folder, new BuildSignals(true, true));

		// Assert
		indicators.Should().Equal(
			new JobIndicator("round", "round 1", IndicatorTone.Waiting),
			new JobIndicator("tests", "tests", IndicatorTone.Done),
			new JobIndicator("code", "code", IndicatorTone.Done),
			new JobIndicator("proven", "proven: 2/2", IndicatorTone.Done),
			new JobIndicator("built", "built", IndicatorTone.Done));
	}

	[Fact]
	public void For_JobAtBuild_TableProvingSomeCriteria_ShowsProvenAmberAndNoBuilt()
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build);
		File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), Criteria(3));
		WriteNotes(Table((1, 1)));

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Build, Folder, BuildSignals.Unknown);

		// Assert
		indicators.Should().Equal(
			new JobIndicator("round", "round 1", IndicatorTone.Waiting),
			new JobIndicator("proven", "proven: 1/3", IndicatorTone.Waiting));
	}

	[Theory]
	[InlineData("refactor")]
	[InlineData("test-fix")]
	public void For_JobAtBuild_KindThatSkipsTestFirst_ShowsNoTestsChip(string kind)
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build);
		File.WriteAllText(
			Path.Combine(Folder.Path, "intake.json"), $$"""{ "issue": 42, "kind": "{{kind}}", "risk": "low" }""");

		// Act
		IReadOnlyList<JobIndicator> indicators =
			StageIndicators.For(job, JobStage.Build, Folder, new BuildSignals(true, true));

		// Assert
		indicators.Should().Equal(
			new JobIndicator("round", "round 1", IndicatorTone.Waiting),
			new JobIndicator("code", "code", IndicatorTone.Done));
	}

	[Theory]
	[MemberData(nameof(Researches))]
	public void For_JobAtSpec_ResearchQuestions_ShowsTheirCountBeforeTheSpec(string research, JobIndicator[] expected)
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec);
		File.WriteAllText(Path.Combine(Folder.Path, "spec.md"), OneCriterion);
		ResearchQuestion question = new("Bogus", "35.6.1", "Does Faker<T> seed per instance?");
		string? text = research switch
		{
			"two questions" or "older than the move" => Json(new ResearchQuestionSet([question, question])),
			"one question" => Json(new ResearchQuestionSet([question])),
			"no question" => Json(new ResearchQuestionSet([])),
			"missing" => null,
			_ => research,
		};
		if (text is not null)
		{
			string path = Path.Combine(Folder.Path, JobFolder.ResearchQuestionsFile);
			File.WriteAllText(path, text);
			// The move to Spec was at 01:05.
			int minutes = research == "older than the move" ? 4 : 6;
			File.SetLastWriteTimeUtc(path, s_start.AddMinutes(minutes).UtcDateTime);
		}

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Spec, Folder);

		// Assert
		indicators.Should().Equal(expected);
	}

	[Theory]
	[MemberData(nameof(ProtectedIntakes))]
	public void For_JobAtIntake_ProtectedFiles_ShowsHowManyTheJobNames(string intake, JobIndicator[] expected)
	{
		// Arrange
		Job job = Job.Start(42, "Add User search");
		File.WriteAllText(Path.Combine(Folder.Path, "intake.json"), intake);

		// Act
		IReadOnlyList<JobIndicator> indicators = StageIndicators.For(job, JobStage.Intake, Folder);

		// Assert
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

	private static string Criteria(int count)
	{
		return "# Spec\n\n## Acceptance criteria\n\n" + string.Concat(
			Enumerable.Range(1, count).Select(n => string.Create(
				CultureInfo.InvariantCulture, $"{n}. Criterion {n}.\n   Test: T{n}\n   Fails if: it breaks.\n\n")));
	}

	// build.md with a Fails if table of one row per (criterion, failed tests).
	private static string Table(params (int Criterion, int Failed)[] rows)
	{
		return "# Build\n\n## Fails if\n\n| Criterion | Test | Mutation | Failed |\n| --- | --- | --- | --- |\n"
			+ string.Concat(rows.Select(row => string.Create(
				CultureInfo.InvariantCulture, $"| {row.Criterion} | `T{row.Criterion}` | Break it | {row.Failed} |\n")))
			+ "\nSTATUS: DONE\n";
	}

	private static string Json(ResearchQuestionSet questions)
	{
		return JsonSerializer.Serialize(questions, WorkshopJson.Default.ResearchQuestionSet);
	}

	// Writes build.md, last written an hour after the first move's start, so after any move these tests make.
	private void WriteNotes(string notes)
	{
		string path = Path.Combine(Folder.Path, "build.md");
		File.WriteAllText(path, notes);
		File.SetLastWriteTimeUtc(path, s_start.AddHours(1).UtcDateTime);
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
