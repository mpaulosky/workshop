// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     StageIndicators.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Gates;
using Workshop.Jobs;
using Workshop.Routing;

namespace Workshop.Dashboards;

/// <summary>
///   The chips a job's card shows at Intake, Spec, Build and Gate, read through <see cref="JobFolder" /> from the files
///   the job's steps leave: what intake decided and the protected files it lists, the research questions and the spec's
///   criteria, the build Round, the commits a <see cref="IBuildProbe" /> found and the notes' Fails if table, and the
///   gate's verdict. A file that's missing or can't be read gives its Stage's waiting chip, or none, never an error.
/// </summary>
public static class StageIndicators
{
	/// <summary>
	///   The chips of one Stage.
	/// </summary>
	/// <param name="job">The job.</param>
	/// <param name="stage">The Stage whose chips its card shows: its own, or the one an escalation left.</param>
	/// <param name="folder">The job's folder.</param>
	/// <returns>The Stage's chips; none for a Stage other than Intake, Spec, Build or Gate.</returns>
	public static IReadOnlyList<JobIndicator> For(Job job, JobStage stage, JobFolder folder)
	{
		return For(job, stage, folder, BuildSignals.Unknown);
	}

	/// <summary>
	///   The chips of one Stage, with what a <see cref="IBuildProbe" /> found of the job's commits at Build.
	/// </summary>
	/// <param name="job">The job.</param>
	/// <param name="stage">The Stage whose chips its card shows: its own, or the one an escalation left.</param>
	/// <param name="folder">The job's folder.</param>
	/// <param name="signals">
	///   What the build probe found; <see cref="BuildSignals.Unknown" /> shows no commit chip.
	/// </param>
	/// <returns>The Stage's chips; none for a Stage other than Intake, Spec, Build or Gate.</returns>
	public static IReadOnlyList<JobIndicator> For(Job job, JobStage stage, JobFolder folder, BuildSignals signals)
	{
		ArgumentNullException.ThrowIfNull(job);
		ArgumentNullException.ThrowIfNull(folder);
		ArgumentNullException.ThrowIfNull(signals);
		return stage switch
		{
			JobStage.Intake => Intake(folder),
			JobStage.Spec => Spec(job, folder),
			JobStage.Build => Build(job, folder, signals),
			JobStage.Gate => [Gate(folder)],
			_ => [],
		};
	}

	// The protected files wait on a person, who reads every change to them before the push, only where
	// personReviewsProtected is true; elsewhere the reviewers and the approver judge them.
	private static List<JobIndicator> Intake(JobFolder folder)
	{
		Intake? intake = folder.ReadIntake().Value;
		List<JobIndicator> chips =
		[
			intake is { Kind: JobKind kind, Risk: Risk risk }
				? new JobIndicator("intake", $"intake: {JobKinds.Name(kind)} · {RiskName(risk)}", IndicatorTone.Done)
				: new JobIndicator("intake", "reading", IndicatorTone.Waiting),
		];
		if (intake?.ProtectedFiles is { Count: > 0 and int count })
		{
			chips.Add(new JobIndicator(
				"protected",
				count == 1 ? "protected: 1 file" : string.Create(CultureInfo.InvariantCulture, $"protected: {count} files"),
				IndicatorTone.Waiting));
		}

		return chips;
	}

	private static string RiskName(Risk risk)
	{
		return risk switch
		{
			Risk.Low => "low",
			Risk.Medium => "medium",
			_ => "high",
		};
	}

	// The research questions count only when saved since the latest move to Spec, so an earlier visit's don't.
	private static List<JobIndicator> Spec(Job job, JobFolder folder)
	{
		List<JobIndicator> chips = [];
		DateTimeOffset? arrived = job.History.LastOrDefault(move => move.To == JobStage.Spec)?.At;
		if (folder.ResearchWrittenAt() is DateTimeOffset written && arrived is DateTimeOffset at && written >= at
			&& folder.ReadResearchQuestions().Value?.Questions is { Count: > 0 and int count })
		{
			chips.Add(new JobIndicator(
				"research",
				count == 1
					? "research: 1 question"
					: string.Create(CultureInfo.InvariantCulture, $"research: {count} questions"),
				IndicatorTone.Done));
		}

		chips.Add(SpecState(folder));
		return chips;
	}

	// The spec-writer writes BLOCKED: first when it can't write the spec; otherwise the criteria count as the Gate's.
	private static JobIndicator SpecState(JobFolder folder)
	{
		string? spec = folder.ReadSpec();
		if (spec is null)
		{
			return new JobIndicator("spec", "writing", IndicatorTone.Waiting);
		}

		if (spec.TrimStart().StartsWith("BLOCKED:", StringComparison.Ordinal))
		{
			return new JobIndicator("spec", "blocked", IndicatorTone.Waiting);
		}

		return FailsIfTable.CountCriteria(spec) switch
		{
			int count => new JobIndicator(
				"spec",
				count == 1 ? "spec: 1 criterion" : string.Create(CultureInfo.InvariantCulture, $"spec: {count} criteria"),
				IndicatorTone.Done),
			null => new JobIndicator("spec", "writing", IndicatorTone.Waiting),
		};
	}

	// The commits come from the probe; a kind that skips test-first commits no tests first, so it shows no tests chip.
	// Proven and built read build.md only when it was written at or after the latest move to Build, so an earlier
	// Round's notes don't count, and built only once its Fails if table passes as the Gate judges it.
	private static List<JobIndicator> Build(Job job, JobFolder folder, BuildSignals signals)
	{
		List<JobIndicator> chips =
		[
			new("round", string.Create(CultureInfo.InvariantCulture, $"round {job.Round}"), IndicatorTone.Waiting),
		];
		bool testFirst = folder.ReadIntake().Value?.Kind is not JobKind kind || JobKinds.CommitsTestsFirst(kind);
		if (signals.Tests == true && testFirst)
		{
			chips.Add(new JobIndicator("tests", "tests", IndicatorTone.Done));
		}

		if (signals.Code == true)
		{
			chips.Add(new JobIndicator("code", "code", IndicatorTone.Done));
		}

		DateTimeOffset? arrived = job.History.LastOrDefault(move => move.To == JobStage.Build)?.At;
		if (folder.BuildWrittenAt() is not DateTimeOffset written || arrived is not DateTimeOffset at || written < at
			|| folder.ReadBuildNotes() is not string notes)
		{
			return chips;
		}

		string? spec = folder.ReadSpec();
		if (spec is not null && FailsIfTable.CountProven(notes, spec) is int proven
			&& FailsIfTable.CountCriteria(spec) is int criteria)
		{
			chips.Add(new JobIndicator(
				"proven",
				string.Create(CultureInfo.InvariantCulture, $"proven: {proven}/{criteria}"),
				proven == criteria ? IndicatorTone.Done : IndicatorTone.Waiting));
		}

		if (FailsIfTable.Judge(notes, spec, manual: job.Track == JobTrack.Manual).Count == 0)
		{
			chips.Add(new JobIndicator("built", "built", IndicatorTone.Done));
		}

		return chips;
	}

	private static JobIndicator Gate(JobFolder folder)
	{
		return folder.ReadGate().Value switch
		{
			null => new JobIndicator("gate", "gating", IndicatorTone.Waiting),
			{ Held: true } => new JobIndicator("gate", "push held", IndicatorTone.Waiting),
			{ Passed: true } => new JobIndicator("gate", "gate passed", IndicatorTone.Done),
			{ Failures: [GateFailure first, ..] } => new JobIndicator(
				"gate", $"gate failed: {first.Code}", IndicatorTone.Failed),
			_ => new JobIndicator("gate", "gate failed", IndicatorTone.Failed),
		};
	}
}
