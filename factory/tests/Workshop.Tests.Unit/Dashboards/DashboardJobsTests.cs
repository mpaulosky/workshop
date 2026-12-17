// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardJobsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Dashboards;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardJobsTests : IDisposable
{
	private static readonly DateTimeOffset s_start = new(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);

	private readonly TempDirectory _root = new();

	private JobFolders Folders => new(_root.Path);

	private string Folder => Path.Combine(_root.Path, "factory", "jobs", "42");

	public DashboardJobsTests()
	{
		Folders.For(42).WriteJob(Job.Start(42, "Add User search"));
	}

	public void Dispose()
	{
		_root.Dispose();
	}

	[Fact]
	public void Load_JobFolder_ReadsItsAnswersButNotTheDiffLogShotsOrJobFile()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "spec.md"), "# Spec");
		File.WriteAllText(Path.Combine(Folder, "gate.json"), "{}");
		File.WriteAllText(Path.Combine(Folder, "review.diff"), "diff");
		File.WriteAllText(Path.Combine(Folder, "gate.log"), "log");
		Directory.CreateDirectory(Path.Combine(Folder, "shots"));
		File.WriteAllText(Path.Combine(Folder, "shots", "home.json"), "{}");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Files.Select(file => file.Name).Should().Equal("gate.json", "spec.md");
		jobs[0].Files.Single(file => file.Name == "spec.md").Text.Should().Be("# Spec");
	}

	[Fact]
	public void Load_FileTooBigForThePage_CutsIt()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "spec.md"), new string('x', 100_001));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Files.Single().Text.Should().Be($"{new string('x', 100_000)}\n… (cut)");
	}

	[Fact]
	public void Load_UnreadableCost_LeavesTheJobWithoutOne()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "cost.json"), "not json");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Cost.Should().BeNull();
		jobs[0].Answers.Should().Equal(new JobAnswer("cost", "cost", null));
	}

	[Fact]
	public void Load_Answers_ReadsTheGateEachReviewerAndTheApproverInPipelineOrder()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "approval.json"), """{ "decision": "approve" }""");
		File.WriteAllText(Path.Combine(Folder, "review-security.json"), """{ "verdict": "changes" }""");
		File.WriteAllText(Path.Combine(Folder, "review-code.json"), "not json");
		File.WriteAllText(
			Path.Combine(Folder, "gate.json"),
			JsonSerializer.Serialize(new GateReport(42, "abc123", true, FixedTime.Noon, [], []), WorkshopJson.Default.GateReport));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Answers.Should().Equal(
			new JobAnswer("gate", "gate", "pass"),
			new JobAnswer("review-code", "code", null),
			new JobAnswer("review-security", "security", "changes"),
			new JobAnswer("approval", "approver", "approve"));
	}

	[Fact]
	public void Load_EscalationWithRisks_CarriesThemOnTheJob()
	{
		// Arrange
		File.WriteAllText(
			Path.Combine(Folder, "approval.json"), """{ "decision": "escalate", "risks": ["src/A.cs: keeps access"] }""");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Risks.Should().Equal("src/A.cs: keeps access");
	}

	[Fact]
	public void Load_UnreadableGate_IsAnAnswerWithoutAVerdict()
	{
		// Arrange
		File.WriteAllText(Path.Combine(Folder, "gate.json"), "not json");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Answers.Should().Equal(new JobAnswer("gate", "gate", null));
	}

	[Fact]
	public void Load_JobBeforeApprove_HasNoIndicators()
	{
		// Arrange

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().BeEmpty();
	}

	[Fact]
	public void Load_ApprovedAtApprove_ShowsItApprovedInsteadOfTheApproverChip()
	{
		// Arrange
		Folders.For(42).WriteJob(AtApprove());
		File.WriteAllText(Path.Combine(Folder, "approval.json"), """{ "decision": "approve" }""");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("approval", "approved", IndicatorTone.Done));
		jobs[0].Answers.Should().NotContain(answer => answer.Key == "approval");
	}

	[Fact]
	public void Load_ApprovalWrittenBeforeTheLatestMoveToApprove_StillAwaitsApproval()
	{
		// Arrange
		Job job = AtApprove();
		Folders.For(42).WriteJob(job);
		string approval = Path.Combine(Folder, "approval.json");
		File.WriteAllText(approval, """{ "decision": "approve" }""");
		File.SetLastWriteTimeUtc(approval, job.History[^1].At.UtcDateTime.AddMinutes(-1));

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting));
	}

	[Fact]
	public void Load_ApproverAskedForChanges_KeepsItsChip()
	{
		// Arrange
		Folders.For(42).WriteJob(AtApprove());
		File.WriteAllText(Path.Combine(Folder, "approval.json"), """{ "decision": "changes" }""");

		// Act
		IReadOnlyList<DashboardJob> jobs = DashboardJobs.Load(Folders);

		// Assert
		jobs.Should().ContainSingle().Which.Answers.Should().Contain(new JobAnswer("approval", "approver", "changes"));
	}

	[Fact]
	public async Task LoadAsync_JobAtApprove_AsksTheProbe()
	{
		// Arrange
		Job job = AtApprove();
		Folders.For(42).WriteJob(job);
		IApproveProbe probe = Substitute.For<IApproveProbe>();
		probe.ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
			.Returns(new ApproveSignals(false, ChecksState.Pending));

		// Act
		IReadOnlyList<DashboardJob> jobs =
			await DashboardJobs.LoadAsync(Folders, probe, TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().ContainSingle().Which.Indicators.Should().Equal(
			new JobIndicator("sync", "awaiting sync", IndicatorTone.Waiting),
			new JobIndicator("approval", "awaiting approval", IndicatorTone.Waiting),
			new JobIndicator("checks", "awaiting checks", IndicatorTone.Waiting));
		await probe.Received(1)
			.ReadAsync(Arg.Is<Job>(read => read.Issue == 42 && read.Stage == JobStage.Approve), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task LoadAsync_JobsNotAtApprove_AreNotProbed()
	{
		// Arrange
		Job merged = AtApprove().MoveTo(JobStage.Merged, 3, s_start.AddHours(1), "Squash-merged PR #9").Value!;
		Folders.For(43).WriteJob(merged with { Issue = 43 });
		IApproveProbe probe = Substitute.For<IApproveProbe>();

		// Act
		IReadOnlyList<DashboardJob> jobs =
			await DashboardJobs.LoadAsync(Folders, probe, TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().HaveCount(2);
		jobs[0].Indicators.Should().BeEmpty();
		jobs[1].Indicators.Should().HaveCount(3).And.OnlyContain(indicator => indicator.Tone == IndicatorTone.Done);
		await probe.DidNotReceive().ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>());
	}

	private static Job AtApprove()
	{
		Job job = Job.Start(42, "Add User search");
		DateTimeOffset at = s_start;
		JobStage[] stages = [JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve];
		foreach (JobStage stage in stages)
		{
			at = at.AddMinutes(5);
			job = job.MoveTo(stage, 3, at, null).Value!;
		}

		return job;
	}
}
