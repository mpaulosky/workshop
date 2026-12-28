// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RetroCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Costs;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Retros;
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Retros;

public sealed class RetroCliTests : IDisposable
{
	private const string TooLow =
		"The total is incomplete. An agent record is missing or can't be read, so the total may be too low.";

	private const string UnpricedAndTooLow =
		"The total is incomplete. Models with no price, counted as $0: nova-2. "
		+ "An agent record is missing or can't be read, so the total may be too low.";

	private static readonly DateTimeOffset s_start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly JobFolders _jobs;
	private readonly WorktreeGitTests.RecordingGit _git;
	private readonly RetroCli _cli;

	// What git answers when the retro lists the repository's files, or null to ask real git.
	private CommandResult? _listing = new(0, string.Empty, string.Empty);

	public RetroCliTests()
	{
		_jobs = new JobFolders(_root.Path);
		_git = new WorktreeGitTests.RecordingGit(new ProcessCommandRunner("git")) { Answer = _ => _listing };
		_cli = new RetroCli(_jobs, _git, _output, _error);
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
	}

	[Theory]
	[InlineData("--since")]
	[InlineData("--since", "yesterday")]
	[InlineData("--since", "0")]
	[InlineData("--since", "2026-13-01")]
	[InlineData("42")]
	[InlineData("--since", "42", "extra")]
	public async Task RunAsync_BadArguments_PrintsUsageAndReturnsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Trim().Should().Be("usage: retro [--since <issue> | --since <yyyy-mm-dd>]");
		_output.ToString().Should().BeEmpty();
	}

	[Fact]
	public async Task RunAsync_NoJobs_SaysSoAndReturnsOne()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Trim().Should().Be("NONE no jobs to look back on");
	}

	[Fact]
	public async Task RunAsync_JobsOfSeveralKinds_CountsHowEachEndedByKind()
	{
		// Arrange
		Job(1, "feature", (JobStage.Intake, JobStage.Spec, null), (JobStage.Spec, JobStage.Build, null),
			(JobStage.Build, JobStage.Gate, null), (JobStage.Gate, JobStage.Review, null),
			(JobStage.Review, JobStage.Approve, null), (JobStage.Approve, JobStage.Merged, "merged"));
		Job(2, "fix", (JobStage.Intake, JobStage.Spec, null), (JobStage.Spec, JobStage.Build, null),
			(JobStage.Build, JobStage.Gate, null), (JobStage.Gate, JobStage.Review, null),
			(JobStage.Review, JobStage.Approve, null), (JobStage.Approve, JobStage.Merged, "merged"));
		Job(3, "feature", (JobStage.Intake, JobStage.Rejected, "protected path"));
		Job(4, null, (JobStage.Intake, JobStage.Spec, null));

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		Lines().Should().ContainInOrder(
			"# Workshop retro",
			"4 jobs, #1 to #4.",
			"## How jobs ended",
			"- Merged: 2 (feature 1, fix 1)",
			"- Rejected: 1 (feature 1)",
			"- Spec: 1 (unknown 1)");
	}

	[Fact]
	public async Task RunAsync_JobsSentBack_CountsRoundsAndWhyTheyWentBack()
	{
		// Arrange
		Job(1, "feature", (JobStage.Spec, JobStage.Build, null), (JobStage.Build, JobStage.Gate, null),
			(JobStage.Gate, JobStage.Build, "gate failed"), (JobStage.Build, JobStage.Gate, null),
			(JobStage.Gate, JobStage.Review, null), (JobStage.Review, JobStage.Build, "review findings"),
			(JobStage.Build, JobStage.Gate, null));
		Job(2, "fix", (JobStage.Spec, JobStage.Build, null), (JobStage.Build, JobStage.Gate, null),
			(JobStage.Gate, JobStage.Build, "gate failed"), (JobStage.Build, JobStage.Gate, null));
		Job(3, "fix", (JobStage.Spec, JobStage.Build, null), (JobStage.Build, JobStage.Gate, null));

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"## Rounds",
			"- 1 round: 1 job (#3)",
			"- 2 rounds: 1 job (#2)",
			"- 3 rounds: 1 job (#1)",
			"### Sent back to the builder",
			"- gate failed: 2 (#1, #2)",
			"- review findings: 1 (#1)");
	}

	// A send-back for tests spends no Round, so it's counted apart from the send-backs to the builder, and no other
	// move to Spec is counted with it.
	[Fact]
	public async Task RunAsync_JobsSentBackForTests_ListsThemUnderTheirOwnHeading()
	{
		// Arrange
		Job(
			1,
			"feature",
			[
				new JobEvent(JobStage.Intake, JobStage.Spec, s_start, "accepted"),
				new JobEvent(JobStage.Spec, JobStage.Build, s_start.AddMinutes(1), null),
				new JobEvent(JobStage.Build, JobStage.Gate, s_start.AddMinutes(2), null),
				new JobEvent(JobStage.Gate, JobStage.Review, s_start.AddMinutes(3), null),
				new JobEvent(JobStage.Review, JobStage.Spec, s_start.AddMinutes(4), "tests: 1, 3", Tests: true),
			]);

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		string[] lines = Lines();
		lines.Should().ContainInOrder("## Rounds", "### Sent back to the builder", "### Sent back for tests");
		lines[Array.IndexOf(lines, "### Sent back for tests") + 1].Should().Be("- tests: 1, 3: 1 (#1)");
		lines.Should().NotContain("- accepted: 1 (#1)");
	}

	[Fact]
	public async Task RunAsync_EscalatedJobs_GroupsEscalationsByReason()
	{
		// Arrange
		Job(1, "feature", (JobStage.Spec, JobStage.Escalated, "spec blocked"));
		Job(2, "fix", (JobStage.Approve, JobStage.Escalated, "review findings after the last round"),
			(JobStage.Escalated, JobStage.Build, "feedback"), (JobStage.Build, JobStage.Escalated, "spec blocked"));
		Job(3, "fix", (JobStage.Approve, JobStage.Escalated, "review findings after the last round"));

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"## Escalations",
			"- review findings after the last round: 2 (#2, #3)",
			"- spec blocked: 2 (#1, #2)");
	}

	[Fact]
	public async Task RunAsync_EscalatedJobsAPersonDropped_ListsWhyUnderDropped()
	{
		// Arrange
		Job(1, "fix", (JobStage.Build, JobStage.Escalated, "spec blocked"),
			(JobStage.Escalated, JobStage.Rejected, "replaced by #3"));
		Job(2, "feature", (JobStage.Intake, JobStage.Rejected, null));

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		string[] lines = Lines();
		lines.Should().ContainInOrder(
			"## How jobs ended",
			"- Rejected: 2 (feature 1, fix 1)",
			"## Escalations",
			"- spec blocked: 1 (#1)",
			"### Dropped by a person",
			"- replaced by #3: 1 (#1)");
		lines.Should().NotContain("- (no note): 1 (#2)");
	}

	[Fact]
	public async Task RunAsync_EscalationsNoneDropped_LeavesOutTheDroppedHeading()
	{
		// Arrange
		Job(1, "fix", (JobStage.Build, JobStage.Escalated, "spec blocked"));

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().NotContain("### Dropped by a person");
	}

	[Fact]
	public async Task RunAsync_EscalationWithRisks_ListsEachUnderItsJobAndRound()
	{
		// Arrange
		Job(1, "feature", (JobStage.Spec, JobStage.Build, null),
			(JobStage.Approve, JobStage.Escalated, "a removed Admin keeps access"));
		WriteAnswer(1, "approval.json", """
			{ "issue": 1, "decision": "escalate", "reason": "r", "mustFix": [], "followUps": [],
			  "risks": ["src/A.cs: a removed Admin keeps access", "tests/B.cs: criterion 2 unproven"] }
			""");
		Job(2, "fix", (JobStage.Approve, JobStage.Merged, "merged"));
		WriteAnswer(2, "approval.json", """
			{ "issue": 2, "decision": "approve", "reason": "ok", "mustFix": [], "followUps": [] }
			""");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"### Risks the approver escalated",
			"- #1 round 1: src/A.cs: a removed Admin keeps access",
			"- #1 round 1: tests/B.cs: criterion 2 unproven");
	}

	[Fact]
	public async Task RunAsync_EscalationsWithoutRisks_LeavesOutTheRisksHeading()
	{
		// Arrange
		Job(1, "feature", (JobStage.Approve, JobStage.Escalated, "a product call"));
		WriteAnswer(1, "approval.json", """
			{ "issue": 1, "decision": "escalate", "reason": "r", "mustFix": [], "followUps": [] }
			""");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().NotContain("### Risks the approver escalated");
	}

	[Fact]
	public async Task RunAsync_JobCosts_AddsThemUpByRoleWhateverItsSpacingAndByKind()
	{
		// Arrange
		Job(1, "feature", (JobStage.Intake, JobStage.Spec, null));
		Cost(1, ("#1 intake", 0.25m), ("#1 builder round 1", 2m), ("#1 builder round 2", 1m), ("#1 reviewer-code", 0.5m),
			("#1 spec-writer", 0.1m));
		Job(2, "fix", (JobStage.Intake, JobStage.Spec, null));
		Cost(2, ("#2 builder round 1", 1.5m), ("#2 spec writer", 0.1m));
		Job(3, "fix", (JobStage.Intake, JobStage.Spec, null));

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"## Cost",
			"$5.45 over the 2 jobs with a cost.json.",
			"### By role",
			"- builder: $4.50 (3 runs)",
			"- reviewer-code: $0.50 (1 run)",
			"- intake: $0.25 (1 run)",
			"- spec-writer: $0.20 (2 runs)",
			"### By Kind",
			"- feature: $3.85 over 1 job, $3.85 each",
			"- fix: $1.60 over 1 job, $1.60 each");
	}

	[Fact]
	public async Task RunAsync_ManualJob_CountsItApartFromTheBuildersJobs()
	{
		// Arrange
		Job(1, "feature", (JobStage.Spec, JobStage.Build, null), (JobStage.Build, JobStage.Gate, null),
			(JobStage.Gate, JobStage.Review, null), (JobStage.Review, JobStage.Approve, null),
			(JobStage.Approve, JobStage.Merged, "merged"));
		Job(2, "change", (JobStage.Spec, JobStage.Build, null), (JobStage.Build, JobStage.Gate, null),
			(JobStage.Gate, JobStage.Review, null), (JobStage.Review, JobStage.Build, "review findings"),
			(JobStage.Build, JobStage.Gate, null), (JobStage.Gate, JobStage.Review, null),
			(JobStage.Review, JobStage.Approve, null), (JobStage.Approve, JobStage.Merged, "merged"));
		_jobs.For(2).WriteJob(_jobs.For(2).ReadJob().Value! with { Track = JobTrack.Manual });
		WriteAnswer(2, "rounds/1/review-code.json", """
			{ "issue": 2, "reviewer": "code", "verdict": "changes", "findings": [
				{ "severity": "critical", "axis": "spec", "file": "src/A.cs", "line": 3, "problem": "Wrong", "fix": "x" } ] }
			""");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		string[] lines = Lines();
		lines.Should().ContainInOrder(
			"2 jobs, #1 to #2; 1 manual job, built by a person, is counted on its own under Manual jobs.",
			"## How jobs ended",
			"- Merged: 1 (feature 1)",
			"## Rounds",
			"- 1 round: 1 job (#1)",
			"## Review findings",
			"### By axis (code reviewer)",
			"## Manual jobs",
			"- #2 change: Merged after 2 rounds; 1 critical, 0 warning, 0 advisory findings");
		lines.Should().NotContain(line => line.StartsWith("- code:", StringComparison.Ordinal));
	}

	[Fact]
	public async Task RunAsync_DeliveredManualJob_CountsItAsEndedWithWhatDeliveredIt()
	{
		// Arrange
		Job(4, "change", (JobStage.Intake, JobStage.Spec, null), (JobStage.Spec, JobStage.Build, null),
			(JobStage.Build, JobStage.Delivered, "delivered by the reapply"));
		_jobs.For(4).WriteJob(_jobs.For(4).ReadJob().Value! with { Track = JobTrack.Manual });

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"## Manual jobs",
			"- #4 change: Delivered after 1 round (delivered by the reapply); 0 critical, 0 warning, 0 advisory findings");
	}

	[Fact]
	public async Task RunAsync_ReviewFindings_CountsEveryRoundsFindingsByReviewerAndSeverity()
	{
		// Arrange
		Job(7, "feature", (JobStage.Spec, JobStage.Build, null), (JobStage.Build, JobStage.Gate, null),
			(JobStage.Gate, JobStage.Review, null), (JobStage.Review, JobStage.Build, "review findings"));
		WriteAnswer(7, "rounds/1/review-code.json", """
			{ "issue": 7, "reviewer": "code", "verdict": "changes", "findings": [
				{ "severity": "critical", "axis": "spec", "file": "tests/A.cs", "line": 3, "problem": "Asserts a substring", "fix": "x" },
				{ "severity": "advisory", "axis": "standards", "file": "src/B.cs", "line": 1, "problem": "Possible long method", "fix": "x" } ] }
			""");
		WriteAnswer(7, "review-code.json", """
			{ "issue": 7, "reviewer": "code", "verdict": "pass", "findings": [
				{ "severity": "advisory", "axis": "standards", "file": "src/B.cs", "line": 1, "problem": "Possible long method", "fix": "x" } ] }
			""");
		WriteAnswer(7, "review-security.json", """
			{ "issue": 7, "reviewer": "security", "verdict": "changes", "findings": [
				{ "severity": "warning", "file": "src/C.cs", "line": 9, "problem": "Logs the token", "fix": "x" } ] }
			""");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"## Review findings",
			"- code: 1 critical, 0 warning, 2 advisory",
			"- security: 0 critical, 1 warning, 0 advisory",
			"### By axis (code reviewer)",
			"- spec: 1",
			"- standards: 2",
			"### Critical and warning findings",
			"- #7 round 1 code critical spec tests/A.cs: Asserts a substring",
			"- #7 round 2 security warning src/C.cs: Logs the token");
	}

	[Fact]
	public async Task RunAsync_RepeatedRules_CountsPerJobTheFindingsThatRepeatAnEarlierRound()
	{
		// Arrange
		(JobStage From, JobStage To, string? Note) back = (JobStage.Review, JobStage.Build, "review findings");
		Job(7, "feature", back, back, back);
		WriteAnswer(7, "rounds/2/review-code.json", """
			{ "issue": 7, "reviewer": "code", "verdict": "changes", "findings": [
				{ "severity": "warning", "problem": "Asserts a substring", "specForbidsFix": false, "repeats": 1 } ] }
			""");
		WriteAnswer(7, "review-code.json", """
			{ "issue": 7, "reviewer": "code", "verdict": "changes", "findings": [
				{ "severity": "warning", "problem": "Asserts a substring", "specForbidsFix": false, "repeats": 1 } ] }
			""");
		WriteAnswer(7, "review-security.json", """
			{ "issue": 7, "reviewer": "security", "verdict": "changes", "findings": [
				{ "severity": "warning", "problem": "Logs the token", "specForbidsFix": false } ] }
			""");
		Job(8, "feature", back);
		WriteAnswer(8, "review-code.json", """
			{ "issue": 8, "reviewer": "code", "verdict": "changes", "findings": [
				{ "severity": "warning", "problem": "Long method", "specForbidsFix": false } ] }
			""");
		Job(9, "fix", back, back);
		WriteAnswer(9, "review-ui.json", """
			{ "issue": 9, "reviewer": "ui", "verdict": "changes", "findings": [
				{ "severity": "critical", "problem": "Text clipped", "specForbidsFix": false, "repeats": 1 } ] }
			""");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		string[] lines = Lines();
		int start = Array.IndexOf(lines, "### Repeated rules");
		int end = Array.IndexOf(lines, "## Follow-ups");
		start.Should().BeGreaterThan(Array.IndexOf(lines, "### Critical and warning findings"));
		end.Should().BeGreaterThan(start);
		lines[(start + 1)..end].Should().Equal(
			"- #7: 2 findings repeat an earlier round's rule",
			"- #9: 1 finding repeats an earlier round's rule");
	}

	[Fact]
	public async Task RunAsync_ApproversFollowUps_CountsThemOncePerJob()
	{
		// Arrange
		Job(1, "feature", (JobStage.Approve, JobStage.Merged, "merged"));
		WriteAnswer(1, "approval.json", """
			{ "issue": 1, "decision": "approve", "reason": "ok", "mustFix": [], "followUps": ["Add a test for X", "Rename Y"] }
			""");
		Job(2, "fix", (JobStage.Approve, JobStage.Merged, "merged"));
		WriteAnswer(2, "approval.json", """
			{ "issue": 2, "decision": "approve", "reason": "ok", "mustFix": [], "followUps": [] }
			""");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder(
			"## Follow-ups",
			"2 follow-ups from 1 of 2 approved jobs.",
			"- #1: Add a test for X",
			"- #1: Rename Y");
	}

	// Each job is its number and its follow-ups, split at "|". Job #9 is a manual one with no follow-ups, so a section
	// always comes after this one.
	[Theory]
	[InlineData(
		new[] { "src/Alpha.cs", "src/Beta.cs" }, new[] { "1|Rename Y" },
		new[] { "1 follow-up from 1 of 1 approved job.", "- #1: Rename Y" },
		new string[0])]
	[InlineData(
		new[] { "src/Alpha.cs", "src/Beta.cs" }, new[] { "1|src/Beta.cs: x", "2" },
		new[] { "1 follow-up from 1 of 2 approved jobs.", "- #1: src/Beta.cs: x" },
		new[] { "- src/Beta.cs: 1 (#1)" })]
	[InlineData(
		new[] { "src/beta.cs", "src/Alpha.cs", "src/Zeta.cs", "src/gamma.cs" },
		new[] { "1|src/beta.cs: x|src/gamma.cs: x", "2|gamma.cs and Zeta.cs" },
		new[]
		{
			"3 follow-ups from 2 of 2 approved jobs.", "- #1: src/beta.cs: x", "- #1: src/gamma.cs: x",
			"- #2: gamma.cs and Zeta.cs",
		},
		new[] { "- src/gamma.cs: 2 (#1, #2)", "- src/Zeta.cs: 1 (#2)", "- src/beta.cs: 1 (#1)" })]
	[InlineData(
		new[] { "src/Alpha.cs", "src/Beta.cs" },
		new[] { "1|src/Alpha.cs: split Alpha.cs|src/Alpha.cs: x|Beta.cs: x", "2|Beta.cs: x" },
		new[]
		{
			"4 follow-ups from 2 of 2 approved jobs.", "- #1: src/Alpha.cs: split Alpha.cs", "- #1: src/Alpha.cs: x",
			"- #1: Beta.cs: x", "- #2: Beta.cs: x",
		},
		new[] { "- src/Beta.cs: 2 (#1, #2)", "- src/Alpha.cs: 1 (#1)" })]
	public async Task RunAsync_FollowUpsNamingFiles_CountsEachJobOncePerFileMostJobsFirst(
		string[] files, string[] jobs, string[] followUps, string[] counts)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(jobs);
		Tracked(files);
		foreach (string[] job in jobs.Select(job => job.Split('|')))
		{
			ApprovedJob(int.Parse(job[0], CultureInfo.InvariantCulture), job[1..]);
		}

		ApprovedJob(9);
		MakeManual(9);

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		string[] lines = Lines();
		lines[Array.IndexOf(lines, "## Follow-ups")..(Array.IndexOf(lines, "## Manual jobs") + 1)].Should().Equal(
			["## Follow-ups", .. followUps, "## Follow-ups by file", .. counts, "## Manual jobs"]);
	}

	// The files git lists are split at spaces.
	[Theory]
	[InlineData("src/Gates/Gate.cs", "src/Gates/Gate.cs: x", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "src/Gates/Gate.cs:160 x", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "in `src/Gates/Gate.cs`", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs: x", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "split Gate.cs.", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "split Gate.cs. Then more", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "(Gate.cs)", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "(split Gate.cs.)", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "MyGate.cs and Gate.cs", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs", "MyGate.cs")]
	[InlineData("src/Gates/Gate.cs", "2Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "\u00e9Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "\U0001d4b3Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "My-Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "My_Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "My.Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "Gate.csproj")]
	[InlineData("src/Gates/Gate.cs", "src/Gates/Gate.csproj")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs2")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs\u00e9")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs\U0001d4b3")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs.bak")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs.1")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs._x")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs.\u00e9")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs.\U0001d4b3")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs-old")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs_old")]
	[InlineData("src/Gates/Gate.cs", "Gate.cs/x")]
	[InlineData("src/Gates/Gate.cs", "gate.cs")]
	[InlineData("src/Gates/Gate.cs", "SRC/Gates/Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "Gates/Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "seed/src/Gates/Gate.cs")]
	[InlineData("src/Gates/Gate.cs", "")]
	[InlineData("src/Gates/Gate.cs bin/gate.cs", "Gate.cs", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData("a/SKILL.md b/SKILL.md", "SKILL.md")]
	[InlineData("a/SKILL.md b/SKILL.md", "a/SKILL.md", "- a/SKILL.md: 1 (#1)")]
	[InlineData("CLAUDE.md factory/CLAUDE.md", "CLAUDE.md", "- CLAUDE.md: 1 (#1)")]
	[InlineData("CLAUDE.md factory/CLAUDE.md", "factory/CLAUDE.md", "- factory/CLAUDE.md: 1 (#1)")]
	[InlineData("src/Gates/Gate.cs src/Gates/Gate.cs src/Gates/Gate.cs", "Gate.cs", "- src/Gates/Gate.cs: 1 (#1)")]
	[InlineData(".gitignore", ".gitignore: x", "- .gitignore: 1 (#1)")]
	public async Task RunAsync_FollowUpText_CountsOnlyTheFilesItNames(
		string files, string followUp, params string[] counts)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(files);
		Tracked(files.Split(' '));
		ApprovedJob(1, followUp);

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		CountsByFile().Should().Equal(counts);
	}

	// The names hold spaces, so a listed name can stand whole inside a longer one.
	[Theory]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "docs/my notes.md: x",
		"- docs/my notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "my notes.md: x",
		"- docs/my notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "my notes.md or my notes.md",
		"- docs/my notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "my notes.md and notes.md",
		"- docs/my notes.md: 1 (#1)", "- docs/notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "notes.md and my notes.md",
		"- docs/my notes.md: 1 (#1)", "- docs/notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "xmy notes.md",
		"- docs/notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md" }, "My notes.md",
		"- docs/notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/notes.md", "docs/notes.md copy" }, "notes.md copy: x",
		"- docs/notes.md copy: 1 (#1)")]
	[InlineData(
		new[] { "docs/notes.md", "docs/notes.md copy" }, "notes.md copyx",
		"- docs/notes.md: 1 (#1)")]
	[InlineData(
		new[] { "docs/notes.md", "docs/my notes.md old" }, "my notes.md old",
		"- docs/my notes.md old: 1 (#1)")]
	[InlineData(
		new[] { "docs/my notes.md", "docs/notes.md old" }, "my notes.md old",
		"- docs/my notes.md: 1 (#1)", "- docs/notes.md old: 1 (#1)")]
	[InlineData(
		new[] { "docs/notes.md", "my docs/notes.md" }, "my docs/notes.md: x",
		"- my docs/notes.md: 1 (#1)")]
	[InlineData(
		new[] { "a/my notes.md", "b/my notes.md", "docs/notes.md" }, "my notes.md: x")]
	public async Task RunAsync_FollowUpNamingAFileInsideALongerName_CountsOnlyTheLongerOne(
		string[] files, string followUp, params string[] counts)
	{
		// Arrange
		Tracked(files);
		ApprovedJob(1, followUp);

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		CountsByFile().Should().Equal(counts);
	}

	// Each approval is its decision and the file its follow-up names, or text that isn't JSON, or null for none.
	[Theory]
	[InlineData(null, "approve src/Alpha.cs", "- src/Alpha.cs: 1 (#1)")]
	[InlineData(null, "changes src/Alpha.cs")]
	[InlineData(null, "escalate src/Alpha.cs")]
	[InlineData("approve src/Alpha.cs", "changes src/Beta.cs")]
	[InlineData("changes src/Alpha.cs", "approve src/Beta.cs", "- src/Beta.cs: 1 (#1)")]
	[InlineData("approve src/Alpha.cs", "approve src/Beta.cs", "- src/Beta.cs: 1 (#1)")]
	[InlineData(null, "unreadable")]
	[InlineData(null, null)]
	public async Task RunAsync_ApprovalsOfSeveralKinds_CountsFilesOnlyFromALastApprovalThatApproves(
		string? firstRound, string? lastRound, params string[] counts)
	{
		// Arrange
		Tracked("src/Alpha.cs", "src/Beta.cs");
		Job(1, "feature", (JobStage.Spec, JobStage.Build, null), (JobStage.Approve, JobStage.Build, "must fix"));
		foreach ((string name, string? approval) in
			(ReadOnlySpan<(string, string?)>)[("rounds/1/approval.json", firstRound), ("approval.json", lastRound)])
		{
			switch (approval?.Split(' '))
			{
				case [string decision, string file]:
					WriteApproval(1, name, decision, file);
					break;
				case [string text]:
					WriteAnswer(1, name, text);
					break;
				default:
					break;
			}
		}

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		CountsByFile().Should().Equal(counts);
	}

	[Fact]
	public async Task RunAsync_ManualJobsFollowUps_CountByFileButStayOutOfFollowUps()
	{
		// Arrange
		Tracked("src/Alpha.cs");
		ApprovedJob(1, "src/Alpha.cs: split it");
		ApprovedJob(2, "src/Alpha.cs: rename it");
		MakeManual(2);

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		CountsByFile().Should().Equal("- src/Alpha.cs: 2 (#1, #2)");
		Section("## Follow-ups").Should().Equal(
			"1 follow-up from 1 of 1 approved job.", "- #1: src/Alpha.cs: split it");
	}

	[Fact]
	public async Task RunAsync_SinceIssue_CountsFollowUpsByFileOnlyForTheJobsKept()
	{
		// Arrange
		Tracked("src/Alpha.cs");
		ApprovedJob(5, "src/Alpha.cs: x");
		ApprovedJob(6, "src/Alpha.cs: x");
		ApprovedJob(7, "src/Alpha.cs: x");

		// Act
		await _cli.RunAsync(["--since", "6"], TestContext.Current.CancellationToken);

		// Assert
		CountsByFile().Should().Equal("- src/Alpha.cs: 2 (#6, #7)");
	}

	[Fact]
	public async Task RunAsync_RealRepository_ListsItsTrackedFilesWithTheProtections()
	{
		// Arrange
		_listing = null;
		await WorktreeGitTests.NewRepositoryAsync(new ProcessCommandRunner("git"), _root.Path, "src/Tracked.cs");
		await File.WriteAllTextAsync(
			Path.Combine(_root.Path, "src", "Untracked.cs"), "x\n", TestContext.Current.CancellationToken);
		ApprovedJob(1, "src/Tracked.cs and src/Untracked.cs: x");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		CountsByFile().Should().Equal("- src/Tracked.cs: 1 (#1)");
		_git.Calls.Should().Equal(
			($"-C|{_root.Path}|{WorktreeGitTests.Options}ls-files|-z", WorktreeGitTests.Variables));
	}

	// The names in a folder, and one in the root, where a space at the name's start is at the start of what git prints.
	public static TheoryData<string> AwkwardPaths =>
	[
		.. AwkwardFileNames.Utf8.Select(row => "docs/" + row.Data), "docs/a\\b.log", "docs/a\u001b[31mb.log", " x.log",
	];

	[Theory]
	[MemberData(nameof(AwkwardPaths))]
	public async Task RunAsync_TrackedFileWithAnAwkwardName_CountsItOnOneLine(string path)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(path);
		Assert.SkipWhen(
			OperatingSystem.IsWindows() && (path[0] == ' ' || path.AsSpan().IndexOfAny('\\', '\u001b') >= 0),
			"Windows can't hold this name.");
		_listing = null;
		await WorktreeGitTests.NewRepositoryAsync(new ProcessCommandRunner("git"), _root.Path, path);
		ApprovedJob(1, $"In `{path}`: x");

		// Act
		await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		CountsByFile().Should().Equal($"- {path.Replace('\n', ' ').Replace('\u001b', ' ')}: 1 (#1)");
	}

	[Theory]
	[InlineData(128, "", "fatal: index file corrupt\n", "(exit code 128). fatal: index file corrupt")]
	[InlineData(128, "", "error: bad signature\nfatal: index file corrupt\n",
		"(exit code 128). error: bad signature fatal: index file corrupt")]
	[InlineData(1, "", "", "(exit code 1).")]
	[InlineData(1, "", "\n", "(exit code 1).")]
	[InlineData(1, "", "  ", "(exit code 1).")]
	[InlineData(128, "src/Alpha.cs\0", "fatal: index file corrupt\n", "(exit code 128). fatal: index file corrupt")]
	public async Task RunAsync_GitCantListTheFiles_SaysSoInsteadOfCounting(
		int gitsExitCode, string printed, string gitsError, string why)
	{
		// Arrange
		_listing = new CommandResult(gitsExitCode, printed, gitsError);
		ApprovedJob(1, "src/Alpha.cs: x");
		WriteAnswer(1, "review-code.json", "not json");
		ApprovedJob(9);
		MakeManual(9);

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		CountsByFile().Should().Equal($"The files weren't counted: git couldn't list them {why}");
		Section("## Follow-ups").Should().Equal(
			"1 follow-up from 1 of 1 approved job.", "- #1: src/Alpha.cs: x");
		Section("## Manual jobs").Should().NotBeEmpty();
		Section("## Not counted").Should().Equal("- #1 review-code.json");
	}

	// retro.cs is the only place that builds the RetroCli a person runs: with another program's runner, or none, it
	// would list no files.
	[Fact]
	public void RetroScript_RetroCli_GetsRealGitAsItsRequiredRunner()
	{
		// Arrange
		DirectoryInfo? folder = new(AppContext.BaseDirectory);
		while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "factory", "bin", "retro.cs")))
		{
			folder = folder.Parent;
		}

		string script = File.ReadAllText(Path.Combine(folder!.FullName, "factory", "bin", "retro.cs"));

		// Act: the script with its comments and whitespace left out
		string code = string.Concat(
			script.Split('\n').Select(line => line.Split("//")[0])
				.SelectMany(line => line.Where(c => !char.IsWhiteSpace(c))));

		// Assert
		code.Should().Contain(
			"returnawaitnewRetroCli(newJobFolders(root.FullName),newProcessCommandRunner(\"git\"),Console.Out,Console.Error)"
			+ ".RunAsync(args,");
		typeof(RetroCli).GetConstructors().Should().ContainSingle().Which.GetParameters()
			.Should().ContainSingle(parameter => parameter.ParameterType == typeof(ICommandRunner))
			.Which.IsOptional.Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_SinceIssue_LeavesOutEarlierJobs()
	{
		// Arrange
		Job(5, "feature", (JobStage.Intake, JobStage.Rejected, "no"));
		Job(9, "fix", (JobStage.Intake, JobStage.Rejected, "no"));

		// Act
		await _cli.RunAsync(["--since", "6"], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder("1 job, #9 to #9.", "- Rejected: 1 (fix 1)");
	}

	[Fact]
	public async Task RunAsync_SinceDate_KeepsOnlyJobsStartedThatDayOrLater()
	{
		// Arrange
		Job(5, "feature", (JobStage.Intake, JobStage.Rejected, "no"));
		Job(9, "fix", (JobStage.Intake, JobStage.Rejected, "no"));
		_jobs.For(9).WriteJob(new Job(9, "Job 9", JobStage.Rejected, 0,
			[new JobEvent(JobStage.Intake, JobStage.Rejected, s_start.AddDays(3), "no")]));

		// Act
		await _cli.RunAsync(["--since", "2026-12-04"], TestContext.Current.CancellationToken);

		// Assert
		Lines().Should().ContainInOrder("1 job, #9 to #9.", "- Rejected: 1 (fix 1)");
	}

	[Fact]
	public async Task RunAsync_UnreadableAnswer_ListsItInsteadOfCountingIt()
	{
		// Arrange
		Job(3, "feature", (JobStage.Review, JobStage.Approve, null));
		WriteAnswer(3, "review-code.json", "not json");

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		Lines().Should().ContainInOrder(
			"- code: 0 critical, 0 warning, 0 advisory",
			"## Not counted",
			"- #3 review-code.json");
	}

	[Theory]
	[InlineData(new[] { "nova-2" }, null, "nova-2")]
	[InlineData(new[] { "zeta-1", "alpha-9" }, new[] { "alpha-9", "Mid-5" }, "Mid-5, alpha-9, zeta-1")]
	public async Task RunAsync_JobsWithUnpricedModels_SaysTheTotalIsIncompleteAndNamesThem(
		string[] first, string[]? second, string named)
	{
		// Arrange
		Job(1, "feature", (JobStage.Intake, JobStage.Spec, null));
		Unpriced(1, first);
		if (second is not null)
		{
			Job(2, "fix", (JobStage.Intake, JobStage.Spec, null));
			Unpriced(2, second);
		}

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		string[] lines = Lines();
		string sentence = $"The total is incomplete. Models with no price, counted as $0: {named}.";
		int total = Array.IndexOf(
			lines, second is null ? "$1.25 over the 1 job with a cost.json." : "$2.50 over the 2 jobs with a cost.json.");
		total.Should().BePositive();
		lines[total + 1].Should().Be(sentence);
		lines.Where(line => line.Contains("incomplete", StringComparison.Ordinal)).Should().ContainSingle();
	}

	// A model's name comes from a session's transcript, and a line break or a terminal escape in it would pass for the
	// report's own words. The names are still sorted as they are: a line break sorts before a space.
	[Theory]
	[InlineData(new[] { "nova\n2" }, "nova 2")]
	[InlineData(new[] { "nova\u001b[31m2" }, "nova [31m2")]
	[InlineData(new[] { "nova\u2028\u202e2" }, "nova  2")]
	[InlineData(new[] { "a b", "a\nc" }, "a c, a b")]
	[InlineData(new[] { "alpha-9", "zeta\n\u001b[31m1" }, "alpha-9, zeta  [31m1")]
	public async Task RunAsync_UnpricedModelNamesWithHiddenCharacters_ShowsThemAsSpaces(string[] models, string named)
	{
		// Arrange
		Job(1, "feature", (JobStage.Intake, JobStage.Spec, null));
		Unpriced(1, models);

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().IndexOfAny(['\u001b', '\u2028', '\u202e']).Should().Be(-1);
		string[] lines = Lines();
		string sentence = $"The total is incomplete. Models with no price, counted as $0: {named}.";
		int total = Array.IndexOf(lines, "$1.25 over the 1 job with a cost.json.");
		total.Should().BePositive();
		lines[(total + 1)..(total + 3)].Should().Equal(sentence, "### By role");
		string[] parts = ["nova", "alpha", "zeta", "[31m"];
		lines.Where(line => line != sentence && parts.Any(part => line.Contains(part, StringComparison.Ordinal)))
			.Should().BeEmpty();
	}

	[Theory]
	[InlineData("an empty list")]
	[InlineData("no list")]
	[InlineData("a manual job's model")]
	[InlineData("a manual job's cost that may be too low")]
	public async Task RunAsync_NoUnpricedModelInTheTotal_DoesntSayItsIncomplete(string scenario)
	{
		// Arrange
		Job(1, "feature", (JobStage.Intake, JobStage.Spec, null));
		Unpriced(1);
		if (scenario == "no list")
		{
			WriteAnswer(1, "cost.json", """{ "issue": 1, "totalUsd": 1.25, "runs": [] }""");
		}
		else if (scenario == "a manual job's model")
		{
			Job(2, "fix", (JobStage.Intake, JobStage.Spec, null));
			_jobs.For(2).WriteJob(_jobs.For(2).ReadJob().Value! with { Track = JobTrack.Manual });
			Unpriced(2, "nova-2");
		}
		else if (scenario == "a manual job's cost that may be too low")
		{
			Job(2, "fix", (JobStage.Intake, JobStage.Spec, null));
			_jobs.For(2).WriteJob(_jobs.For(2).ReadJob().Value! with { Track = JobTrack.Manual });
			MayBeTooLow(2);
		}

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Contain("$1.25 over the 1 job with a cost.json.")
			.And.NotContain("incomplete").And.NotContain("no price");
	}

	// Each cost is one job's $1.25: "marked" when it may be too low.
	[Theory]
	[InlineData(TooLow, "marked")]
	[InlineData(TooLow, "marked", "unmarked")]
	[InlineData(TooLow, "unmarked", "marked")]
	[InlineData(TooLow, "marked", "marked")]
	[InlineData(UnpricedAndTooLow, "marked, with nova-2")]
	[InlineData(UnpricedAndTooLow, "with nova-2", "marked")]
	[InlineData(TooLow, "marked, with no unpriced list")]
	public async Task RunAsync_JobsWhoseCostMayBeTooLow_SaysTheTotalIsIncomplete(string sentence, params string[] costs)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(costs);
		for (int index = 0; index < costs.Length; index++)
		{
			int issue = index + 1;
			Job(issue, "feature", (JobStage.Intake, JobStage.Spec, null));
			switch (costs[index])
			{
				case "marked":
					MayBeTooLow(issue);
					break;
				case "unmarked":
					Unpriced(issue);
					break;
				case "with nova-2":
					Unpriced(issue, "nova-2");
					break;
				case "marked, with nova-2":
					MayBeTooLow(issue, "nova-2");
					break;
				case "marked, with no unpriced list":
					WriteAnswer(
						issue, "cost.json", """{ "issue": 1, "totalUsd": 1.25, "runs": [], "mayBeTooLow": true }""");
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(costs), costs[index], "No such cost.");
			}
		}

		// Act
		int exitCode = await _cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		string[] lines = _output.ToString().ReplaceLineEndings("\n").Split('\n');
		int total = Array.IndexOf(
			lines,
			costs.Length == 1 ? "$1.25 over the 1 job with a cost.json." : "$2.50 over the 2 jobs with a cost.json.");
		total.Should().BePositive();
		lines[total + 1].Should().Be(sentence);
		lines.Skip(total + 2).First(line => line.Length > 0).Should().Be("### By role");
		lines.Where(line => line.Contains("incomplete", StringComparison.Ordinal)).Should().ContainSingle();
	}

	// Saves a cost of $1.25 for the job, whose runs used these models with no price.
	private void Unpriced(int issue, params string[] models)
	{
		_jobs.For(issue).WriteCost(new JobCost(
			issue, 1.25m, [new AgentRunCost("agent", $"#{issue} builder", 0, 0, 1.25m)], models));
	}

	// The same, for a cost that an agent record may be missing from.
	private void MayBeTooLow(int issue, params string[] models)
	{
		Unpriced(issue, models);
		_jobs.For(issue).WriteCost(_jobs.For(issue).ReadCost().Value! with { MayBeTooLow = true });
	}

	private string[] Lines()
	{
		return _output.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
	}

	// The lines under a heading, up to the next section, without the blank ones. They aren't trimmed, so a space at a
	// line's end shows.
	private string[] Section(string heading)
	{
		string[] lines = _output.ToString().ReplaceLineEndings("\n").Split('\n');
		int start = Array.IndexOf(lines, heading);
		start.Should().BeGreaterThanOrEqualTo(0, $"the report has the section {heading}");
		return
		[
			.. lines.Skip(start + 1).TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))
				.Where(line => line.Length > 0),
		];
	}

	private string[] CountsByFile()
	{
		return Section("## Follow-ups by file");
	}

	// Has git list these files as the repository's tracked ones.
	private void Tracked(params string[] files)
	{
		_listing = new CommandResult(0, string.Concat(files.Select(file => file + "\0")), string.Empty);
	}

	// A merged job whose one approval approves, with these follow-ups.
	private void ApprovedJob(int issue, params string[] followUps)
	{
		Job(issue, "feature", (JobStage.Approve, JobStage.Merged, "merged"));
		WriteApproval(issue, "approval.json", "approve", followUps);
	}

	private void MakeManual(int issue)
	{
		_jobs.For(issue).WriteJob(_jobs.For(issue).ReadJob().Value! with { Track = JobTrack.Manual });
	}

	private void WriteApproval(int issue, string name, string decision, params string[] followUps)
	{
		string texts = string.Join(", ", followUps.Select(followUp => $"\"{JsonEncodedText.Encode(followUp)}\""));
		WriteAnswer(issue, name, $$"""
			{ "issue": {{issue}}, "decision": "{{decision}}", "reason": "r", "mustFix": [],
			  "followUps": [{{texts}}] }
			""");
	}

	private void Job(int issue, string? kind, params (JobStage From, JobStage To, string? Note)[] moves)
	{
		JobEvent[] history =
		[
			.. moves.Select((move, index) => new JobEvent(move.From, move.To, s_start.AddMinutes(index), move.Note)),
		];
		Job(issue, kind, history);
	}

	// The same, for a history with a move the tuples can't say, such as a send-back for tests.
	private void Job(int issue, string? kind, JobEvent[] history)
	{
		int round = history.Count(move => move.To == JobStage.Build);
		JobStage stage = history.Length == 0 ? JobStage.Intake : history[^1].To;
		_jobs.For(issue).WriteJob(new Job(issue, $"Job {issue}", stage, round, history));
		if (kind is not null)
		{
			WriteAnswer(issue, "intake.json", $$"""{ "issue": {{issue}}, "decision": "accept", "kind": "{{kind}}" }""");
		}
	}

	private void Cost(int issue, params (string Description, decimal Usd)[] runs)
	{
		_jobs.For(issue).WriteCost(new JobCost(
			issue,
			runs.Sum(run => run.Usd),
			[.. runs.Select(run => new AgentRunCost("agent", run.Description, 0, 0, run.Usd))],
			[]));
	}

	private void WriteAnswer(int issue, string name, string json)
	{
		string path = Path.Combine(_jobs.For(issue).Path, name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // A path under the job's folder always has a parent.
		File.WriteAllText(path, json);
	}
}
