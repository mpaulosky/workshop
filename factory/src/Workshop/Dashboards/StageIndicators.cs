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
///   the job's steps leave: what intake decided, the spec's criteria, the build Round and its notes, and the gate's
///   verdict. A file that's missing or can't be read gives its Stage's waiting chip, never an error.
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
		ArgumentNullException.ThrowIfNull(job);
		ArgumentNullException.ThrowIfNull(folder);
		return stage switch
		{
			JobStage.Intake => [Intake(folder)],
			JobStage.Spec => [Spec(folder)],
			JobStage.Build => Build(job, folder),
			JobStage.Gate => [Gate(folder)],
			_ => [],
		};
	}

	private static JobIndicator Intake(JobFolder folder)
	{
		return folder.ReadIntake().Value is { Kind: JobKind kind, Risk: Risk risk }
			? new JobIndicator("intake", $"intake: {JobKinds.Name(kind)} · {RiskName(risk)}", IndicatorTone.Done)
			: new JobIndicator("intake", "reading", IndicatorTone.Waiting);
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

	// The spec-writer writes BLOCKED: first when it can't write the spec; otherwise the criteria count as the Gate's.
	private static JobIndicator Spec(JobFolder folder)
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

	// Built only when build.md was written at or after the latest move to Build, so an earlier Round's notes don't count.
	private static IReadOnlyList<JobIndicator> Build(Job job, JobFolder folder)
	{
		JobIndicator round = new(
			"round", string.Create(CultureInfo.InvariantCulture, $"round {job.Round}"), IndicatorTone.Waiting);
		DateTimeOffset? arrived = job.History.LastOrDefault(move => move.To == JobStage.Build)?.At;
		return folder.BuildWrittenAt() is DateTimeOffset written && arrived is DateTimeOffset at && written >= at
			? [round, new JobIndicator("built", "built", IndicatorTone.Done)]
			: [round];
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
