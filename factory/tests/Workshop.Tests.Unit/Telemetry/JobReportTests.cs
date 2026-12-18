// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobReportTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Jobs;
using Workshop.Telemetry;

namespace Workshop.Tests.Unit.Telemetry;

public sealed class JobReportTests
{
	private static readonly Job s_merged = new(
		42, "Add a | thing", JobStage.Merged, 2,
		[
			new JobEvent(JobStage.Intake, JobStage.Spec, Otlp.At(10), "accepted"),
			new JobEvent(JobStage.Spec, JobStage.Build, Otlp.At(20), null),
			new JobEvent(JobStage.Build, JobStage.Gate, Otlp.At(80), null),
			new JobEvent(JobStage.Gate, JobStage.Build, Otlp.At(81), "conflicts", Conflict: true),
			new JobEvent(JobStage.Build, JobStage.Gate, Otlp.At(90), null),
			new JobEvent(JobStage.Gate, JobStage.Review, Otlp.At(95), null),
			new JobEvent(JobStage.Review, JobStage.Build, Otlp.At(100), "changes asked"),
			new JobEvent(JobStage.Build, JobStage.Gate, Otlp.At(130), null),
			new JobEvent(JobStage.Gate, JobStage.Review, Otlp.At(131), null),
			new JobEvent(JobStage.Review, JobStage.Approve, Otlp.At(140), null),
			new JobEvent(JobStage.Approve, JobStage.Merged, Otlp.At(150), "Squash-merged PR #57"),
		]);

	[Fact]
	public void Write_MergedJob_NamesTheIssueAndThePullRequest()
	{
		// Act
		string report = JobReport.Write(s_merged, Activity(), null);

		// Assert
		report.Should().StartWith("# Issue #42: Add a \\| thing\n");
		report.Should().Contain("- Pull request: #57\n");
		report.Should().Contain("- Now: Merged, round 2, Workshop track\n");
	}

	[Fact]
	public void Write_History_ListsEachStepWithWhenItEndedHowLongItTookAndItsOutcome()
	{
		// Act
		string report = JobReport.Write(s_merged, Activity(), null);

		// Assert
		report.Should().Contain("| Ended (UTC) | Step | Took | Outcome | Round | Note |");
		report.Should().Contain("| 2026-12-06 12:10 | Intake | — | passed | 0 | accepted |");
		report.Should().Contain("| 2026-12-06 13:20 | Build | 1 h 00 min | passed | 1 | — |");
		report.Should().Contain("| 2026-12-06 13:21 | Gate | 1 min | sent back: conflicts with main | 1 | conflicts |");
		report.Should().Contain("| 2026-12-06 13:40 | Review | 5 min | sent back to Build | 1 | changes asked |");
		report.Should().Contain("| 2026-12-06 14:30 | Approve | 10 min | merged | 2 | Squash-merged PR #57 |");
	}

	[Theory]
	[InlineData(JobStage.Review, JobStage.Escalated, false, "escalated to a person")]
	[InlineData(JobStage.Escalated, JobStage.Rejected, false, "rejected")]
	[InlineData(JobStage.Intake, JobStage.NeedsInfo, false, "asked for more information")]
	[InlineData(JobStage.Approve, JobStage.Merged, false, "merged")]
	[InlineData(JobStage.Build, JobStage.Delivered, false, "delivered")]
	[InlineData(JobStage.NeedsInfo, JobStage.Intake, false, "answered")]
	[InlineData(JobStage.Escalated, JobStage.Approve, false, "go-ahead from a person")]
	[InlineData(JobStage.Escalated, JobStage.Build, false, "sent back to Build by a person")]
	[InlineData(JobStage.Approve, JobStage.Build, true, "sent back: conflicts with main")]
	[InlineData(JobStage.Gate, JobStage.Build, false, "sent back to Build")]
	[InlineData(JobStage.Review, JobStage.Build, false, "sent back to Build")]
	[InlineData(JobStage.Approve, JobStage.Build, false, "sent back to Build")]
	[InlineData(JobStage.Spec, JobStage.Build, false, "passed")]
	public void Write_Move_SaysHowTheStepCameOut(JobStage from, JobStage to, bool conflict, string outcome)
	{
		// Arrange
		Job job = new(42, "Add a thing", to, 1, [new JobEvent(from, to, Otlp.At(10), null, Conflict: conflict)]);

		// Act
		string report = JobReport.Write(job, Activity(), null);

		// Assert
		report.Should().Contain($"| 2026-12-06 12:10 | {from} | — | {outcome} |");
	}

	[Fact]
	public void Write_ActiveJob_ShowsTheStepItIsOnAndNoPullRequestYet()
	{
		// Arrange
		Job job = new(42, "Add a thing", JobStage.Review, 1,
		[
			new JobEvent(JobStage.Intake, JobStage.Spec, Otlp.At(10), null),
			new JobEvent(JobStage.Spec, JobStage.Build, Otlp.At(20), null),
			new JobEvent(JobStage.Build, JobStage.Gate, Otlp.At(30), null),
			new JobEvent(JobStage.Gate, JobStage.Review, Otlp.At(31), null),
		]);

		// Act
		string report = JobReport.Write(job, Activity(), null);

		// Assert
		report.Should().Contain("- Pull request: none recorded in the job's history yet\n");
		report.Should().Contain("| — | Review | since 2026-12-06 12:31 | in progress | 1 | — |");
	}

	[Fact]
	public void Write_Telemetry_ListsTheAgentsAndScriptsInPlainWords()
	{
		// Arrange
		JobActivity activity = new(
			[
				new AgentActivity("builder", "#42 builder round 1", 1, Otlp.At(21), TimeSpan.FromSeconds(754), 31, 120_000,
					9_500, 1.2345m, 40, 2, true),
			],
			[new ScriptActivity("gate", "gate.cs -- 42 --push", Otlp.At(79), TimeSpan.FromSeconds(95), false)]);

		// Act
		string report = JobReport.Write(s_merged, activity, null);

		// Assert
		report.Should().Contain(
			"| Started (UTC) | Agent | Round | Took | Model calls | Tokens in / out | Cost | Tool calls (failed) | "
			+ "Outcome |");
		report.Should().Contain(
			"| 2026-12-06 12:21 | builder | 1 | 12 min 34 s | 31 | 120,000 / 9,500 | $1.23 | 40 (2) | finished |");
		report.Should().Contain("| Started (UTC) | Script | Took | Outcome |");
		report.Should().Contain("| 2026-12-06 13:19 | `gate.cs -- 42 --push` | 1 min 35 s | failed |");
		report.Should().Contain("Agents cost $1.23 in all.");
		report.Should().Contain("A call that took 0 s was started in the background: its outcome is only that it started.");
	}

	[Fact]
	public void Write_NoTelemetry_StillShowsTheStepsAndSaysWhy()
	{
		// Act
		string report = JobReport.Write(s_merged, null, "WORKSHOP_TELEMETRY_DIR isn't set.");

		// Assert
		report.Should().Contain("| 2026-12-06 14:30 | Approve |");
		report.Should().Contain("No session data: WORKSHOP_TELEMETRY_DIR isn't set.");
		report.Should().NotContain("| Started (UTC) | Agent |");
	}

	[Fact]
	public void Write_AnyJob_PassesTheMarkdownLintsBlankRules()
	{
		// Arrange
		JobActivity activity = new(
			[new AgentActivity("builder", "#42 builder", 1, Otlp.At(21), TimeSpan.FromMinutes(1), 1, 1, 1, 1m, 1, 0, true)],
			[new ScriptActivity("gate", "gate.cs -- 42", Otlp.At(79), TimeSpan.FromSeconds(95), true)]);

		// Act
		string report = JobReport.Write(s_merged, activity, null);

		// Assert
		report.Should().EndWith(".\n").And.NotContain("\n\n\n").And.NotContain("|  |");
	}

	private static JobActivity Activity()
	{
		return new JobActivity([], []);
	}
}
