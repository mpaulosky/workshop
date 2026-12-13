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
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardJobsTests : IDisposable
{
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
}
