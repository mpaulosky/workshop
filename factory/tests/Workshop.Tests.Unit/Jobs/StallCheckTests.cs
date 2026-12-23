// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     StallCheckTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;

using Workshop.Config;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class StallCheckTests : IDisposable
{
	private const int Issue = 42;

	// Older than every limit in these tests.
	private static readonly DateTimeOffset s_old = FixedTime.Noon.AddDays(-2);

	// Within every limit in these tests.
	private static readonly DateTimeOffset s_recent = FixedTime.Noon.AddMinutes(-1);

	private readonly TempDirectory _root = new();

	private JobFolders Folders => new(_root.Path);

	private JobFolder Job42 => Folders.For(Issue);

	public static TheoryData<string, JobStage, TimeSpan> Limits => new()
	{
		{ "one Build run of 50 minutes", JobStage.Build, TimeSpan.FromMinutes(60) },
		{ "two Build runs of 50 and 30 minutes", JobStage.Build, TimeSpan.FromMinutes(60) },
		{ "a Build run of 50 minutes and one of 200 that escalated", JobStage.Build, TimeSpan.FromMinutes(60) },
		{ "a Spec run of 100 minutes and a Build run of 50", JobStage.Build, TimeSpan.FromMinutes(60) },
		{ "an Intake run of 40 minutes", JobStage.Intake, TimeSpan.FromMinutes(48) },
		{ "an Intake run of 40 minutes and one of 200 that needed info", JobStage.Intake, TimeSpan.FromMinutes(48) },
		{ "an Intake run of 40 minutes and one of 200 that was rejected", JobStage.Intake, TimeSpan.FromMinutes(48) },
		{ "one Build run of 3 minutes", JobStage.Build, TimeSpan.FromMinutes(5) },
		{ "no finished Build run", JobStage.Build, TimeSpan.FromMinutes(5) },
	};

	public void Dispose()
	{
		_root.Dispose();
	}

	[Theory]
	[MemberData(nameof(Limits))]
	public void Limit_FinishedRuns_IsTheLongestPlusTheMarginNeverUnderTheFloor(
		string history, JobStage stage, TimeSpan expected)
	{
		// Arrange
		switch (history)
		{
			case "one Build run of 50 minutes":
				Save(1, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 550)]);
				break;
			case "two Build runs of 50 and 30 minutes":
				Save(1, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 550)]);
				Save(2, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 400), (JobStage.Build, JobStage.Gate, 370)]);
				break;
			case "a Build run of 50 minutes and one of 200 that escalated":
				Save(1, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 550)]);
				Save(2, JobStage.Escalated, [(JobStage.Spec, JobStage.Build, 500), (JobStage.Build, JobStage.Escalated, 300)]);
				break;
			case "a Spec run of 100 minutes and a Build run of 50":
				Save(
					1,
					JobStage.Gate,
					[
						(JobStage.Intake, JobStage.Spec, 700), (JobStage.Spec, JobStage.Build, 600),
						(JobStage.Build, JobStage.Gate, 550),
					]);
				break;
			case "an Intake run of 40 minutes":
				Save(
					1,
					JobStage.Spec,
					[
						(JobStage.Intake, JobStage.NeedsInfo, 700), (JobStage.NeedsInfo, JobStage.Intake, 600),
						(JobStage.Intake, JobStage.Spec, 560),
					]);
				break;
			case "an Intake run of 40 minutes and one of 200 that needed info":
				Save(
					1,
					JobStage.Spec,
					[
						(JobStage.Intake, JobStage.NeedsInfo, 700), (JobStage.NeedsInfo, JobStage.Intake, 600),
						(JobStage.Intake, JobStage.Spec, 560),
					]);
				Save(
					2,
					JobStage.NeedsInfo,
					[(JobStage.Intake, JobStage.NeedsInfo, 900), (JobStage.NeedsInfo, JobStage.Intake, 800),
						(JobStage.Intake, JobStage.NeedsInfo, 600)]);
				break;
			case "an Intake run of 40 minutes and one of 200 that was rejected":
				Save(
					1,
					JobStage.Spec,
					[
						(JobStage.Intake, JobStage.NeedsInfo, 700), (JobStage.NeedsInfo, JobStage.Intake, 600),
						(JobStage.Intake, JobStage.Spec, 560),
					]);
				Save(
					2,
					JobStage.Rejected,
					[(JobStage.Intake, JobStage.NeedsInfo, 900), (JobStage.NeedsInfo, JobStage.Intake, 800),
						(JobStage.Intake, JobStage.Rejected, 600)]);
				break;
			case "one Build run of 3 minutes":
				Save(1, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 597)]);
				break;
			case "no finished Build run":
				Save(1, JobStage.Build, [(JobStage.Intake, JobStage.Spec, 700), (JobStage.Spec, JobStage.Build, 600)]);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(history), history, "No such history.");
		}

		StallCheck check = Check();

		// Act
		TimeSpan limit = check.Limit(stage);

		// Assert
		limit.Should().Be(expected);
	}

	[Theory]
	[InlineData(JobStage.Build)]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Intake)]
	[InlineData(null)]
	public void IsStalled_PastTheLimitWithoutTheStagesFileAndQuiet_IsTrue(JobStage? stage)
	{
		// Arrange
		// A null stage is a job still in its first run at Intake: no move into it.
		Job job = stage switch
		{
			JobStage.Build => Save(
				Issue, JobStage.Build, [(JobStage.Intake, JobStage.Spec, 600), (JobStage.Spec, JobStage.Build, 598)]),
			JobStage.Spec => Save(Issue, JobStage.Spec, [(JobStage.Intake, JobStage.Spec, 600)]),
			JobStage.Intake => Save(
				Issue,
				JobStage.Intake,
				[(JobStage.Intake, JobStage.NeedsInfo, 600), (JobStage.NeedsInfo, JobStage.Intake, 500)]),
			_ => Save(Issue, JobStage.Intake, []),
		};
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeTrue();
	}

	[Fact]
	public void IsStalled_AtTheStageWithinTheLimit_IsFalse()
	{
		// Arrange
		Job job = Save(Issue, JobStage.Build, [(JobStage.Intake, JobStage.Spec, 10), (JobStage.Spec, JobStage.Build, 2)]);
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeFalse();
	}

	[Theory]
	[InlineData("worktree src", false)]
	[InlineData("job folder", false)]
	[InlineData("worktree .git", true)]
	public void IsStalled_FileWrittenWithinTheLimit_CountsOutsideGitOnly(string where, bool expected)
	{
		// Arrange
		Job job = Save(
			Issue, JobStage.Build, [(JobStage.Intake, JobStage.Spec, 600), (JobStage.Spec, JobStage.Build, 598)]);
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);
		WriteInWorktree(Path.Combine(".git", "HEAD"), s_old);
		DateTimeOffset recent = FixedTime.Noon.AddMinutes(-1);
		switch (where)
		{
			case "worktree src":
				WriteInWorktree(Path.Combine("src", "Search.cs"), recent);
				break;
			case "job folder":
				WriteInJobFolder("gate.log", recent);
				break;
			case "worktree .git":
				WriteInWorktree(Path.Combine(".git", "index"), recent);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(where), where, "No such place.");
		}

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().Be(expected);
	}

	[Theory]
	[InlineData("worktree top")]
	[InlineData("worktree src")]
	[InlineData("job folder top")]
	[InlineData("loop to the worktree")]
	public void IsStalled_RecentFileOnlyBehindAFolderLink_IsTrue(string link)
	{
		// Arrange
		using TempDirectory outside = new();
		Touch(Path.Combine(outside.Path, "new.txt"), s_recent);
		Job job = SaveQuietPastTheLimit();
		switch (link)
		{
			case "worktree top":
				Directory.CreateSymbolicLink(Path.Combine(Job42.Worktree, "linked"), outside.Path);
				break;
			case "worktree src":
				Directory.CreateSymbolicLink(Path.Combine(Job42.Worktree, "src", "linked"), outside.Path);
				break;
			case "job folder top":
				Directory.CreateSymbolicLink(Path.Combine(Job42.Path, "linked"), outside.Path);
				break;
			case "loop to the worktree":
				WriteInWorktree(Path.Combine(".git", "index"), s_recent);
				Directory.CreateSymbolicLink(Path.Combine(Job42.Worktree, "src", "loop"), Job42.Worktree);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(link), link, "No such link.");
		}

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeTrue();
	}

	[Theory]
	[InlineData("linked.txt")]
	[InlineData("src/linked.txt")]
	public void IsStalled_RecentFileOnlyThroughAFileLink_IsTrue(string link)
	{
		// Arrange
		using TempDirectory outside = new();
		string target = Path.Combine(outside.Path, "new.txt");
		Touch(target, s_recent);
		Job job = SaveQuietPastTheLimit();
		File.CreateSymbolicLink(Path.Combine(Job42.Worktree, link), target);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeTrue();
	}

	[Theory]
	[InlineData("worktree")]
	[InlineData("job folder")]
	public void IsStalled_RecentFileOnlyBehindALinkedRoot_IsTrue(string root)
	{
		// Arrange
		using TempDirectory outside = new();
		Touch(Path.Combine(outside.Path, "new.txt"), s_recent);
		Job job = SaveQuietPastTheLimit();
		switch (root)
		{
			case "worktree":
				Directory.Delete(Job42.Worktree, recursive: true);
				Directory.CreateSymbolicLink(Job42.Worktree, outside.Path);
				break;
			case "job folder":
				// A move keeps job.json's old last write.
				File.Move(Path.Combine(Job42.Path, "job.json"), Path.Combine(outside.Path, "job.json"));
				Directory.Delete(Job42.Path);
				Directory.CreateSymbolicLink(Job42.Path, outside.Path);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(root), root, "No such root.");
		}

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeTrue();
	}

	[Theory]
	[InlineData("README.md")]
	[InlineData("src/Jobs/Search.cs")]
	[InlineData(".config/tools.json")]
	[InlineData("src/.editorconfig")]
	public void IsStalled_RecentOrdinaryFile_IsFalse(string file)
	{
		// Arrange
		Job job = SaveQuietPastTheLimit();
		WriteInWorktree(file, s_recent);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeFalse();
	}

	[Theory]
	[InlineData("build.md after the latest move to Build", false)]
	[InlineData("build.md only before the latest move to Build", true)]
	[InlineData("spec.md only before the send-back for tests", true)]
	[InlineData("spec.md after the move to Spec", false)]
	[InlineData("intake.json only before the move back from NeedsInfo", true)]
	[InlineData("intake.json after the move back from NeedsInfo", false)]
	[InlineData("intake.json in the first run", false)]
	public void IsStalled_StagesFile_CountsOnlyWhenWrittenSinceTheLatestMoveIn(string file, bool expected)
	{
		// Arrange
		Job job;
		switch (file)
		{
			case "build.md after the latest move to Build":
				job = SaveAtBuildInRoundTwo();
				WriteInJobFolder("build.md", At(390));
				break;
			case "build.md only before the latest move to Build":
				job = SaveAtBuildInRoundTwo();
				WriteInJobFolder("build.md", At(550));
				break;
			case "spec.md only before the send-back for tests":
				job = Save(
					Issue,
					JobStage.Spec,
					[
						(JobStage.Intake, JobStage.Spec, 700), (JobStage.Spec, JobStage.Build, 698),
						(JobStage.Build, JobStage.Gate, 696), (JobStage.Gate, JobStage.Review, 694),
						(JobStage.Review, JobStage.Spec, 400),
					],
					round: 1,
					testsOnLast: true);
				WriteInJobFolder("spec.md", At(699));
				break;
			case "spec.md after the move to Spec":
				job = Save(Issue, JobStage.Spec, [(JobStage.Intake, JobStage.Spec, 600)]);
				WriteInJobFolder("spec.md", At(590));
				break;
			case "intake.json only before the move back from NeedsInfo":
				job = SaveAtIntakeAfterNeedsInfo();
				WriteInJobFolder("intake.json", At(650));
				break;
			case "intake.json after the move back from NeedsInfo":
				job = SaveAtIntakeAfterNeedsInfo();
				WriteInJobFolder("intake.json", At(490));
				break;
			case "intake.json in the first run":
				job = Save(Issue, JobStage.Intake, []);
				WriteInJobFolder("intake.json", s_old);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(file), file, "No such file.");
		}

		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().Be(expected);
	}

	[Fact]
	public void IsStalled_ManualJobAtBuild_IsFalse()
	{
		// Arrange
		Job job = Save(
			Issue,
			JobStage.Build,
			[(JobStage.Intake, JobStage.Spec, 600), (JobStage.Spec, JobStage.Build, 598)],
			track: JobTrack.Manual);
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeFalse();
	}

	[Theory]
	[InlineData(JobStage.Gate)]
	[InlineData(JobStage.Review)]
	[InlineData(JobStage.Approve)]
	[InlineData(JobStage.Escalated)]
	[InlineData(JobStage.NeedsInfo)]
	public void IsStalled_UnwatchedStage_IsFalse(JobStage stage)
	{
		// Arrange
		JobStage from = stage == JobStage.NeedsInfo ? JobStage.Intake : JobStage.Build;
		Job job = Save(Issue, stage, [(JobStage.Intake, JobStage.Spec, 1000), (from, stage, 900)]);
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);

		// Act
		bool stalled = Check().IsStalled(job);

		// Assert
		stalled.Should().BeFalse();
	}

	[Fact]
	public void Constructor_UnreadableJob_DoesNotThrow()
	{
		// Arrange
		Directory.CreateDirectory(Job42.Path);
		File.WriteAllText(Path.Combine(Job42.Path, "job.json"), "not a job");

		// Act
		Func<StallCheck> build = () => new StallCheck(Folders, StallSettings.Default, new FixedTime(FixedTime.Noon));

		// Assert
		build.Should().NotThrow();
	}

	[Theory]
	[InlineData(JobStage.Intake)]
	[InlineData(JobStage.Spec)]
	[InlineData(JobStage.Build)]
	public void IsStalled_StoppedJob_IsFalseUntilItsResumed(JobStage stage)
	{
		// Arrange: past the limit, without the Stage's file and quiet, so only the stop keeps it from being stalled
		Job job = stage switch
		{
			JobStage.Build => Save(
				Issue, JobStage.Build, [(JobStage.Intake, JobStage.Spec, 600), (JobStage.Spec, JobStage.Build, 598)]),
			JobStage.Spec => Save(Issue, JobStage.Spec, [(JobStage.Intake, JobStage.Spec, 600)]),
			_ => Save(
				Issue,
				JobStage.Intake,
				[(JobStage.Intake, JobStage.NeedsInfo, 600), (JobStage.NeedsInfo, JobStage.Intake, 500)]),
		};
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);
		Job stopped = job.Stop(s_old, "hold on").Value!;
		Job resumed = stopped.Resume(s_old, "go on").Value!;
		StallCheck check = Check();

		// Act
		bool whileStopped = check.IsStalled(stopped);
		bool onceResumed = check.IsStalled(resumed);

		// Assert
		whileStopped.Should().BeFalse();
		onceResumed.Should().BeTrue();
	}

	[Theory]
	[InlineData("a Build run of 110 minutes with one resumed stop of 60")]
	[InlineData("a Build run of 110 minutes with two resumed stops, of 20 and 40")]
	[InlineData("a Build run of 50 minutes after a Spec run with a resumed stop of 40")]
	[InlineData("a Build run of 500 minutes a sync ended at Merged, stopped after 50 and never resumed")]
	[InlineData("a Build run of 50 minutes, and in another job one of 200 with a resumed stop of 170")]
	[InlineData("a Build run of 50 minutes before a resumed stop of 40 in a later Stage")]
	public void Limit_RunWithAStop_LeavesOutTheStoppedTime(string history)
	{
		// Arrange: each Build run is 50 minutes of work once its stopped time is left out
		(JobStage, JobStage, int)[] buildOf110 =
			[(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 490)];
		switch (history)
		{
			case "a Build run of 110 minutes with one resumed stop of 60":
				SaveStopped(1, JobStage.Gate, buildOf110, (580, 520));
				break;
			case "a Build run of 110 minutes with two resumed stops, of 20 and 40":
				SaveStopped(1, JobStage.Gate, buildOf110, (580, 560), (550, 510));
				break;
			case "a Build run of 50 minutes after a Spec run with a resumed stop of 40":
				SaveStopped(
					1,
					JobStage.Gate,
					[
						(JobStage.Intake, JobStage.Spec, 700), (JobStage.Spec, JobStage.Build, 600),
						(JobStage.Build, JobStage.Gate, 550),
					],
					(680, 640));
				break;
			case "a Build run of 500 minutes a sync ended at Merged, stopped after 50 and never resumed":
				SaveStopped(
					1,
					JobStage.Merged,
					[(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Merged, 100)],
					(550, null));
				break;
			case "a Build run of 50 minutes, and in another job one of 200 with a resumed stop of 170":
				Save(1, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 550)]);
				SaveStopped(
					2,
					JobStage.Gate,
					[(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 400)],
					(590, 420));
				break;
			case "a Build run of 50 minutes before a resumed stop of 40 in a later Stage":
				SaveStopped(
					1, JobStage.Gate, [(JobStage.Spec, JobStage.Build, 600), (JobStage.Build, JobStage.Gate, 550)], (540, 500));
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(history), history, "No such history.");
		}

		StallCheck check = Check();

		// Act
		TimeSpan limit = check.Limit(JobStage.Build);

		// Assert
		limit.Should().Be(TimeSpan.FromMinutes(60));
	}

	// Saves a job with the given moves and stops, each the given minutes before noon; a stop with no resume is still on.
	private void SaveStopped(
		int issue,
		JobStage stage,
		(JobStage From, JobStage To, int Minutes)[] moves,
		params (int At, int? ResumedAt)[] stops)
	{
		Job job = Save(issue, stage, moves);
		JobStop[] saved =
		[
			.. stops.Select(stop => new JobStop(
				At(stop.At),
				"hold on",
				moves.Count(move => move.Minutes >= stop.At),
				stop.ResumedAt is int resumed ? At(resumed) : null,
				stop.ResumedAt is null ? null : "go on")),
		];
		JobFolder folder = Folders.For(issue);
		folder.WriteJob(job with { Stops = saved });
		File.SetLastWriteTimeUtc(Path.Combine(folder.Path, "job.json"), s_old.UtcDateTime);
	}

	private static DateTimeOffset At(int minutesBeforeNoon)
	{
		return FixedTime.Noon.AddMinutes(-minutesBeforeNoon);
	}

	private static void Touch(string path, DateTimeOffset at)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, at.ToString("O", CultureInfo.InvariantCulture));
		File.SetLastWriteTimeUtc(path, at.UtcDateTime);
	}

	private StallCheck Check()
	{
		return new StallCheck(
			Folders, new StallSettings(MarginPercent: 20, FloorMinutes: 5), new FixedTime(FixedTime.Noon));
	}

	// Saves a job with the given moves, each the given minutes before noon, and ages every file of its folder.
	private Job Save(
		int issue,
		JobStage stage,
		(JobStage From, JobStage To, int Minutes)[] moves,
		JobTrack track = JobTrack.Workshop,
		int round = 1,
		bool testsOnLast = false)
	{
		JobEvent[] history =
		[
			.. moves.Select((move, index) => new JobEvent(
				move.From, move.To, At(move.Minutes), null, Tests: testsOnLast && index == moves.Length - 1)),
		];
		Job job = new(issue, $"Job {issue}", stage, round, history, track);
		JobFolder folder = Folders.For(issue);
		folder.WriteJob(job);
		File.SetLastWriteTimeUtc(Path.Combine(folder.Path, "job.json"), s_old.UtcDateTime);
		return job;
	}

	// Saves a job at Build past its limit with no build.md, every file of its worktree and job folder old.
	private Job SaveQuietPastTheLimit()
	{
		Job job = Save(
			Issue, JobStage.Build, [(JobStage.Intake, JobStage.Spec, 600), (JobStage.Spec, JobStage.Build, 598)]);
		WriteInWorktree(Path.Combine("src", "Program.cs"), s_old);
		return job;
	}

	private Job SaveAtBuildInRoundTwo()
	{
		return Save(
			Issue,
			JobStage.Build,
			[
				(JobStage.Intake, JobStage.Spec, 700), (JobStage.Spec, JobStage.Build, 698),
				(JobStage.Build, JobStage.Gate, 696), (JobStage.Gate, JobStage.Build, 400),
			],
			round: 2);
	}

	private Job SaveAtIntakeAfterNeedsInfo()
	{
		return Save(
			Issue, JobStage.Intake, [(JobStage.Intake, JobStage.NeedsInfo, 700), (JobStage.NeedsInfo, JobStage.Intake, 500)]);
	}

	private void WriteInWorktree(string relativePath, DateTimeOffset at)
	{
		Touch(Path.Combine(Job42.Worktree, relativePath), at);
	}

	private void WriteInJobFolder(string name, DateTimeOffset at)
	{
		Touch(Path.Combine(Job42.Path, name), at);
	}
}
