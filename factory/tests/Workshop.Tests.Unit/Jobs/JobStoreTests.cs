// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobStoreTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobStoreTests : IDisposable
{
	private readonly TempDirectory _folder = new();

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public void Load_SavedJob_ReturnsTheSameJob()
	{
		// Arrange
		JobStore store = new(_folder.Path);
		Job job = Job.Start(42, "Add User search") with
		{
			Stage = JobStage.Gate,
			Round = 2,
			History = [new JobEvent(JobStage.Build, JobStage.Gate, FixedTime.Noon, "built")],
		};
		store.Save(job);

		// Act
		Outcome<Job> outcome = store.Load(42);

		// Assert
		outcome.Value.Should().BeEquivalentTo(job);
	}

	[Fact]
	public void Save_Job_WritesJobJsonInTheIssuesFolder()
	{
		// Arrange
		JobStore store = new(_folder.Path);

		// Act
		store.Save(Job.Start(42, "Add User search"));

		// Assert
		File.ReadAllText(Path.Combine(_folder.Path, "42", "job.json")).Should().Contain("\"stage\": \"Intake\"");
	}

	[Fact]
	public void Load_UnknownIssue_FailsWithJobNotFound()
	{
		// Arrange
		JobStore store = new(_folder.Path);

		// Act
		Outcome<Job> outcome = store.Load(7);

		// Assert
		outcome.ErrorCode.Should().Be("Job.NotFound");
	}

	[Fact]
	public void List_SavedJobs_ReturnsThemByIssueNumber()
	{
		// Arrange
		JobStore store = new(_folder.Path);
		store.Save(Job.Start(30, "Later"));
		store.Save(Job.Start(4, "Earlier"));

		// Act
		IReadOnlyList<Job> jobs = store.List();

		// Assert
		jobs.Select(job => job.Issue).Should().Equal(4, 30);
	}
}
