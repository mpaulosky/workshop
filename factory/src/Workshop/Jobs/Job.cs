// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Job.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Collections.Frozen;
using System.Text.Json.Serialization;

namespace Workshop.Jobs;

/// <summary>
///   The Workshop's work on one GitHub issue.
/// </summary>
/// <param name="Issue">The issue number, which is also the job's id.</param>
/// <param name="Title">The issue's title.</param>
/// <param name="Stage">Where the job is.</param>
/// <param name="Round">The build round: 0 before the first build, then 1, 2 and so on.</param>
/// <param name="History">Every move so far, oldest first.</param>
/// <param name="Track">
///   Who builds it; <see cref="JobTrack.Workshop" /> for a <c>job.json</c> written before jobs had a track.
/// </param>
/// <param name="PullRequest">
///   The number of the job's pull request, saved once <see cref="Pipeline.OpenPullRequestAsync" /> has opened or found
///   it, so the board can name it. Null before then, and for a <c>job.json</c> written before jobs kept it; left out of
///   the file while it's null.
/// </param>
public sealed record Job(
	int Issue,
	string Title,
	JobStage Stage,
	int Round,
	IReadOnlyList<JobEvent> History,
	JobTrack Track = JobTrack.Workshop,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PullRequest = null)
{
	private static readonly FrozenDictionary<JobStage, JobStage[]> s_legalMoves = new Dictionary<JobStage, JobStage[]>
	{
		[JobStage.Intake] = [JobStage.Spec, JobStage.NeedsInfo, JobStage.Rejected],
		[JobStage.NeedsInfo] = [JobStage.Intake],
		[JobStage.Spec] = [JobStage.Build, JobStage.Escalated],
		[JobStage.Build] = [JobStage.Gate, JobStage.Escalated],
		[JobStage.Gate] = [JobStage.Review, JobStage.Build, JobStage.Escalated],
		[JobStage.Review] = [JobStage.Approve, JobStage.Build, JobStage.Escalated],
		[JobStage.Approve] = [JobStage.Merged, JobStage.Escalated, JobStage.Build],
		[JobStage.Escalated] = [JobStage.Build, JobStage.Approve, JobStage.Rejected],
	}.ToFrozenDictionary();

	/// <summary>
	///   Gets a value indicating whether the job is active, counting against <c>concurrency</c>: everything but a job
	///   waiting on its issue's author (which has no branch yet) or a finished one. An escalated job stays active, since
	///   its branch is still open.
	/// </summary>
	[JsonIgnore]
	public bool IsActive =>
		Stage is not (JobStage.NeedsInfo or JobStage.Rejected or JobStage.Merged or JobStage.Delivered);

	/// <summary>
	///   Gets the person's go-ahead to merge the job when it's green, while it holds: it's given on a move from
	///   <see cref="JobStage.Escalated" /> to <see cref="JobStage.Approve" />, holds through merges of <c>main</c>,
	///   failed checks and the rounds back through the Gate and Review, and lapses when the job escalates again, as it
	///   does when a reviewer raises a new finding or a fix needs a person, or goes back to Spec for tests, which
	///   changes what the job does after the person saw it. Null when there's none.
	/// </summary>
	[JsonIgnore]
	public JobEvent? GoAhead
	{
		get
		{
			// The latest go-ahead counts, unless the job escalated or went back to Spec for tests after it: either ends
			// every go-ahead before it.
			for (int index = History.Count - 1; index >= 0; index--)
			{
				if (History[index].GoAhead is not null)
				{
					return History[index];
				}

				if (History[index].To == JobStage.Escalated || History[index].Tests)
				{
					return null;
				}
			}

			return null;
		}
	}

	/// <summary>
	///   Narrows the protected files intake lists to the ones this job may change: on a Workshop job, only those its last
	///   move to <see cref="JobStage.Spec" /> checked the author may name (<see cref="JobEvent.ProtectedFiles" />), so a
	///   list written or changed after the check counts for nothing. A manual job's person names them.
	/// </summary>
	/// <param name="listed">The protected files <c>intake.json</c> lists now.</param>
	/// <returns>The ones the job may change.</returns>
	public IReadOnlyList<string> TrustedProtectedFiles(IReadOnlyList<string> listed)
	{
		if (Track == JobTrack.Manual)
		{
			return listed;
		}

		IReadOnlyList<string> checkedFiles = History.LastOrDefault(move => move.To == JobStage.Spec)?.ProtectedFiles ?? [];
		return [.. listed.Where(file => checkedFiles.Contains(file, StringComparer.Ordinal))];
	}

	/// <summary>
	///   Starts a job for an issue, at intake.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <param name="title">The issue's title.</param>
	/// <param name="track">Who builds it.</param>
	/// <returns>The new job.</returns>
	public static Job Start(int issue, string title, JobTrack track = JobTrack.Workshop)
	{
		return new Job(issue, title, JobStage.Intake, 0, [], track);
	}

	/// <summary>
	///   Ends the job because its pull request is already merged, whatever stage it was at. Only <c>job.cs sync</c> calls
	///   this, on GitHub's word; <see cref="MoveTo" /> still reaches <see cref="JobStage.Merged" /> only from
	///   <see cref="JobStage.Approve" />.
	/// </summary>
	/// <param name="at">When the Workshop found out.</param>
	/// <param name="note">Which pull request, for the history.</param>
	/// <returns>The merged job.</returns>
	public Job RecordMerge(DateTimeOffset at, string note)
	{
		return this with { Stage = JobStage.Merged, History = [.. History, new JobEvent(Stage, JobStage.Merged, at, note)] };
	}

	/// <summary>
	///   Moves the job to <paramref name="to" /> when that's a legal move, starting a new build round on each move to
	///   <see cref="JobStage.Build" />, except one for a conflict with <c>main</c> and the one from
	///   <see cref="JobStage.Spec" /> right after a send-back for tests. Only a manual job at Build or Escalated moves
	///   to <see cref="JobStage.Delivered" />, and only with a note saying what delivered its change. A person drops an
	///   escalated job by moving it to <see cref="JobStage.Rejected" />, also only with a note saying why.
	/// </summary>
	/// <param name="to">The stage to move to.</param>
	/// <param name="maxBuildRounds">
	///   The rounds a job gets before a person is asked, and as many send-backs for a conflict with <c>main</c>, and as
	///   many again for tests.
	/// </param>
	/// <param name="at">When the move happens.</param>
	/// <param name="note">Why, for the history.</param>
	/// <param name="conflict">
	///   The gate or the merge found the branch conflicts with <c>main</c>: a move back to Build from Gate or Approve
	///   that keeps the round, since the builder's work wasn't wrong; <c>main</c> moved under it.
	/// </param>
	/// <param name="goAhead">
	///   The branch's head when a person gave their go-ahead to merge the job when it's green, which holds until the job
	///   escalates again: only on the move from <see cref="JobStage.Escalated" /> to <see cref="JobStage.Approve" />.
	/// </param>
	/// <param name="tests">
	///   Review, the builder or the approver found behavior the spec left untested: a move back to Spec from Review,
	///   Build or Approve, the only ways there, that keeps the round, so the spec-writer adds the criteria and tests
	///   before the builder goes on.
	/// </param>
	/// <returns>
	///   The moved job, or <c>Job.IllegalMove</c>, <c>Job.RoundsExhausted</c>, <c>Job.ConflictsExhausted</c>,
	///   <c>Job.TestsExhausted</c>, <c>Job.NoteRequired</c> or <c>Job.HeadRequired</c>.
	/// </returns>
	public Outcome<Job> MoveTo(
		JobStage to,
		int maxBuildRounds,
		DateTimeOffset at,
		string? note,
		bool conflict = false,
		string? goAhead = null,
		bool tests = false)
	{
		if (goAhead is not null && (Stage != JobStage.Escalated || to != JobStage.Approve || conflict))
		{
			return Outcome<Job>.Fail(
				"Job.IllegalMove",
				$"Job {Issue} can't take a go-ahead moving from {Stage} to {to}: "
				+ "only an escalated job moving to Approve does.");
		}

		if (goAhead is not null && !IsCommit(goAhead))
		{
			return Outcome<Job>.Fail(
				"Job.HeadRequired",
				$"Give the full commit job {Issue}'s go-ahead was given at, the pull request's head the person saw.");
		}

		// Before any other move is weighed, so the flag is never dropped on a move that's legal without it.
		if (tests)
		{
			return MoveBackForTests(to, maxBuildRounds, at, note, conflict);
		}

		if (to == JobStage.Delivered && !conflict)
		{
			return Deliver(at, note);
		}

		if (!s_legalMoves.TryGetValue(Stage, out JobStage[]? moves) || !moves.Contains(to))
		{
			return Outcome<Job>.Fail("Job.IllegalMove", $"Job {Issue} can't move from {Stage} to {to}.");
		}

		if (conflict)
		{
			return MoveBackForAConflict(to, maxBuildRounds, at, note);
		}

		// Intake rejects with its reasons in intake.json; a person dropping an escalated job leaves only this note.
		if (Stage == JobStage.Escalated && to == JobStage.Rejected && string.IsNullOrWhiteSpace(note))
		{
			return Outcome<Job>.Fail(
				"Job.NoteRequired",
				$"Say why job {Issue} is dropped, with --note, such as the issue that replaces it.");
		}

		// A gate, reviewer or approver sending the job back is an automatic round, and those are capped; a person
		// returning an escalated job to the builder (or the first build after the spec) isn't.
		bool automaticReturn = to == JobStage.Build && Stage is JobStage.Gate or JobStage.Review or JobStage.Approve;
		if (automaticReturn && Round >= maxBuildRounds)
		{
			return Outcome<Job>.Fail(
				"Job.RoundsExhausted",
				$"Job {Issue} has had its {maxBuildRounds} build rounds; escalate it to a person.");
		}

		// The build after a send-back for tests goes on with the round Review sent back: only its tests were missing.
		bool sentBackForTests = Stage == JobStage.Spec && History is [.., { Tests: true }];
		return Outcome<Job>.Ok(this with
		{
			Stage = to,
			Round = to == JobStage.Build && !sentBackForTests ? Round + 1 : Round,
			History = [.. History, new JobEvent(Stage, to, at, note, GoAhead: goAhead)],
		});
	}

	// A full commit name, SHA-1 or SHA-256, in git's lowercase hex: never a ref or a short name that can move.
	private static bool IsCommit(string head)
	{
		return head.Length is 40 or 64 && head.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
	}

	// A manual job's change can reach main without its own pull request, as a reapply of the Workshop brings an engine
	// change. A Workshop job can't skip its Gate and Review this way: it ends only by merging or at intake.
	private Outcome<Job> Deliver(DateTimeOffset at, string? note)
	{
		if (Track != JobTrack.Manual || Stage is not (JobStage.Build or JobStage.Escalated))
		{
			return Outcome<Job>.Fail(
				"Job.IllegalMove",
				$"Job {Issue} can't move from {Stage} to {JobStage.Delivered}: "
				+ "only a manual job at Build or Escalated is delivered.");
		}

		if (string.IsNullOrWhiteSpace(note))
		{
			return Outcome<Job>.Fail(
				"Job.NoteRequired",
				$"Say what delivered job {Issue}'s change, with --note, such as the pull request that merged it.");
		}

		return Outcome<Job>.Ok(this with
		{
			Stage = JobStage.Delivered,
			History = [.. History, new JobEvent(Stage, JobStage.Delivered, at, note)],
		});
	}

	private Outcome<Job> MoveBackForAConflict(JobStage to, int maxBuildRounds, DateTimeOffset at, string? note)
	{
		if (to != JobStage.Build || Stage is not (JobStage.Gate or JobStage.Approve))
		{
			return Outcome<Job>.Fail(
				"Job.IllegalMove",
				$"Job {Issue} can't move from {Stage} to {to} for a conflict: only a gate or a merge sends a job back to Build for one.");
		}

		// A conflict keeps the round, so it's capped on its own: main can't keep a job going back forever.
		if (History.Count(move => move.Conflict) >= maxBuildRounds)
		{
			return Outcome<Job>.Fail(
				"Job.ConflictsExhausted",
				$"Job {Issue} has gone back for {maxBuildRounds} conflicts with main; escalate it to a person.");
		}

		return Outcome<Job>.Ok(this with
		{
			Stage = to,
			History = [.. History, new JobEvent(Stage, to, at, note, Conflict: true)],
		});
	}

	private Outcome<Job> MoveBackForTests(JobStage to, int maxBuildRounds, DateTimeOffset at, string? note, bool conflict)
	{
		if (to != JobStage.Spec || Stage is not (JobStage.Review or JobStage.Build or JobStage.Approve) || conflict)
		{
			return Outcome<Job>.Fail(
				"Job.IllegalMove",
				$"Job {Issue} can't move from {Stage} to {to} for tests: "
				+ "only Review, Build or Approve sends one back to Spec.");
		}

		// A send-back for tests keeps the round, so it's capped on its own, as a conflict is: neither counts toward the
		// other's cap, nor the round toward either.
		if (History.Count(move => move.Tests) >= maxBuildRounds)
		{
			return Outcome<Job>.Fail(
				"Job.TestsExhausted",
				$"Job {Issue} has gone back for tests {maxBuildRounds} times; escalate it to a person.");
		}

		return Outcome<Job>.Ok(this with
		{
			Stage = to,
			History = [.. History, new JobEvent(Stage, to, at, note, Tests: true)],
		});
	}
}
