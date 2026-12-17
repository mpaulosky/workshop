// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CheckRuns.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Issues;

/// <summary>
///   Judges a commit's check runs on GitHub, for <c>job.cs merge</c> and the dashboard alike.
/// </summary>
public static class CheckRuns
{
	/// <summary>
	///   Judges the newest runs of each check. A workflow that runs again on the same head, such as Milestone when a pull
	///   request gets its milestone, leaves its earlier runs listed, so of the runs of one name from one source (an app's
	///   workflow and event) only those in the newest check suite, the one holding the largest id, count: every job of
	///   that name in it. Runs whose source, id or suite GitHub didn't give all count, so a later run can only hide a
	///   failure of its own workflow. Skipped and neutral runs count as green: GitHub's own required-check rule treats
	///   them so.
	/// </summary>
	/// <param name="listed">Every check run GitHub lists on the commit.</param>
	/// <returns>Where the checks stand.</returns>
	public static ChecksVerdict Judge(IReadOnlyList<CheckRun> listed)
	{
		ArgumentNullException.ThrowIfNull(listed);
		List<CheckRun> runs = [.. listed.GroupBy(run => (run.Source, run.Name)).SelectMany(NewestRuns)];
		if (runs.Count == 0)
		{
			return new ChecksVerdict(ChecksState.None, []);
		}

		if (runs.Where(run => run.Status != "completed").Select(run => run.Name).ToList() is [_, ..] pending)
		{
			return new ChecksVerdict(ChecksState.Pending, pending);
		}

		List<string> failed =
		[
			.. runs.Where(run => run.Conclusion is not ("success" or "neutral" or "skipped"))
				.Select(run => $"{run.Name} ({run.Conclusion})"),
		];
		return failed.Count > 0 ? new ChecksVerdict(ChecksState.Failed, failed) : new ChecksVerdict(ChecksState.Passed, []);
	}

	private static IEnumerable<CheckRun> NewestRuns(IGrouping<(string? Source, string Name), CheckRun> same)
	{
		if (same.Key.Source is null || same.Any(run => run.Id == 0 || run.Suite == 0))
		{
			return same;
		}

		long newest = same.MaxBy(run => run.Id)!.Suite;
		return same.Where(run => run.Suite == newest);
	}
}
