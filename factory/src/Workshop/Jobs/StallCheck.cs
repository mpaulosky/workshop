// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     StallCheck.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;

namespace Workshop.Jobs;

/// <summary>
///   Tells a job whose agent stopped before it reported from one that's still working. Only Intake, Spec and Build are
///   watched, each with its own file (<c>intake.json</c>, <c>spec.md</c>, <c>build.md</c>). A job at one of them is
///   stalled when it has been at the Stage longer than the Stage's <see cref="Limit" />, counted from its latest move
///   into the Stage; the Stage's file wasn't written at or after that move; and nothing in its worktree (outside
///   <c>.git</c>) or its job folder was written within the limit, symbolic links there left out, and so is either
///   folder when it's itself one. A manual job at Build waits on its person, so it's never stalled, and neither is a
///   job at any other Stage, nor one its person stopped, until it's resumed. A Stage's limit leaves out the time a
///   job was stopped. Nothing is read until a question is asked.
/// </summary>
/// <param name="folders">Where the jobs are.</param>
/// <param name="settings">The margin and the floor of each Stage's limit.</param>
/// <param name="time">The clock.</param>
public sealed class StallCheck(JobFolders folders, StallSettings settings, TimeProvider time)
{
	private IReadOnlyList<Job>? _jobs;

	/// <summary>
	///   Gives how long a job may stay at <paramref name="stage" />: the longest finished run of it across every job's
	///   history, plus the margin, and never under the floor. A run starts at a move into the Stage and ends at the next
	///   move; one that ended at Escalated, NeedsInfo or Rejected doesn't count, nor one that hasn't ended. The time a
	///   job was stopped within a run is left out of it, up to the run's end for a stop never resumed, so a job that
	///   waited on its person doesn't raise every job's limit.
	/// </summary>
	/// <param name="stage">The Stage.</param>
	/// <returns>Its limit; the floor when no run of it finished.</returns>
	/// <exception cref="InvalidDataException">A <c>job.json</c> isn't a job.</exception>
	public TimeSpan Limit(JobStage stage)
	{
		_jobs ??= folders.ListJobs();
		TimeSpan longest = TimeSpan.Zero;
		foreach (Job job in _jobs)
		{
			for (int index = 0; index < job.History.Count - 1; index++)
			{
				JobEvent next = job.History[index + 1];
				if (job.History[index].To != stage
					|| next.To is JobStage.Escalated or JobStage.NeedsInfo or JobStage.Rejected)
				{
					continue;
				}

				TimeSpan worked = next.At - job.History[index].At - StoppedWithin(job, job.History[index].At, next.At);
				if (worked > longest)
				{
					longest = worked;
				}
			}
		}

		TimeSpan limit = TimeSpan.FromTicks(longest.Ticks + (longest.Ticks * settings.MarginPercent / 100));
		TimeSpan floor = TimeSpan.FromMinutes(settings.FloorMinutes);
		return limit < floor ? floor : limit;
	}

	/// <summary>
	///   Says whether <paramref name="job" /> is stalled.
	/// </summary>
	/// <param name="job">The job.</param>
	/// <returns>Whether its agent seems to have stopped without reporting.</returns>
	/// <exception cref="InvalidDataException">A <c>job.json</c> isn't a job.</exception>
	public bool IsStalled(Job job)
	{
		ArgumentNullException.ThrowIfNull(job);
		string? stageFile = job.Stage switch
		{
			JobStage.Intake => "intake.json",
			JobStage.Spec => "spec.md",
			JobStage.Build when job.Track == JobTrack.Workshop => "build.md",
			_ => null,
		};
		// A stopped job waits on its person, so its quiet folder says nothing about a lost agent.
		if (stageFile is null || job.IsStopped)
		{
			return false;
		}

		TimeSpan limit = Limit(job.Stage);
		DateTimeOffset now = time.GetUtcNow();

		// A job in its first run at Intake has no move into it, so only its quiet folder times it.
		DateTimeOffset since = job.History.LastOrDefault(move => move.To == job.Stage)?.At ?? DateTimeOffset.MinValue;
		if (now - since <= limit)
		{
			return false;
		}

		JobFolder folder = folders.For(job.Issue);
		DateTimeOffset? written = job.Stage == JobStage.Build
			? folder.BuildWrittenAt()
			: WrittenAt(Path.Combine(folder.Path, stageFile));
		if (written >= since)
		{
			return false;
		}

		DateTimeOffset quietSince = now - limit;
		return !WrittenSince(folder.Path, quietSince, leaveOutGit: false)
			&& !WrittenSince(folder.Worktree, quietSince, leaveOutGit: true);
	}

	// How long the job was stopped between the two moves of a run: the part of each stop that falls within it. A stop
	// with no resume lasts to the run's end.
	private static TimeSpan StoppedWithin(Job job, DateTimeOffset from, DateTimeOffset to)
	{
		TimeSpan stopped = TimeSpan.Zero;
		foreach (JobStop stop in job.Stops ?? [])
		{
			DateTimeOffset start = stop.At > from ? stop.At : from;
			DateTimeOffset end = stop.ResumedAt is DateTimeOffset resumed && resumed < to ? resumed : to;
			if (end > start)
			{
				stopped += end - start;
			}
		}

		return stopped;
	}

	private static DateTimeOffset? WrittenAt(string path)
	{
		return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;
	}

	// Hidden files count too, and a folder that can't be read is skipped rather than failing the list. Symbolic links, to
	// a folder or to a file, are skipped at any depth: one an agent plants could lead anywhere, or back to the worktree.
	// The enumeration skips only the links it finds, so a folder that is itself a link is left out before it.
	private static bool WrittenSince(string folder, DateTimeOffset since, bool leaveOutGit)
	{
		if (!Directory.Exists(folder) || new DirectoryInfo(folder).LinkTarget is not null)
		{
			return false;
		}

		EnumerationOptions top = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
		EnumerationOptions below = new()
		{
			AttributesToSkip = FileAttributes.ReparsePoint,
			IgnoreInaccessible = true,
			RecurseSubdirectories = true,
		};
		foreach (string entry in Directory.EnumerateFileSystemEntries(folder, "*", top))
		{
			if (leaveOutGit && Path.GetFileName(entry) == ".git")
			{
				continue;
			}

			IEnumerable<string> files = Directory.Exists(entry) ? Directory.EnumerateFiles(entry, "*", below) : [entry];
			if (files.Any(file => WrittenAt(file) >= since))
			{
				return true;
			}
		}

		return false;
	}
}
