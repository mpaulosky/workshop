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
///   A person's stop of a job, which holds until they resume it. A stop isn't a move: it adds no
///   <see cref="JobEvent" />, so the Round, the send-back rules and the stall limits don't change.
/// </summary>
/// <param name="At">When the job was stopped.</param>
/// <param name="Note">Why, in the person's words.</param>
/// <param name="Moves">
///   How many moves the history held then: every go-ahead among them ended for good with the stop.
/// </param>
/// <param name="ResumedAt">When the person resumed the job. Null, and left out of the file, while it's stopped.</param>
/// <param name="ResumeNote">What the person wants on the resume. Null, and left out of the file, until then.</param>
public sealed record JobStop(
	DateTimeOffset At,
	string Note,
	int Moves,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ResumedAt = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ResumeNote = null);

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
/// <param name="Stops">
///   Each time a person stopped the job, oldest first, kept beside the Stage. Null, and left out of the file, for a job
///   never stopped.
/// </param>
/// <param name="ExtraRounds">
///   How many moves the history held when the job was given its extra Rounds: two beyond <c>maxBuildRounds</c>, and one
///   more widening. They're given once. Null, and left out of the file, until then.
/// </param>
public sealed record Job(
	int Issue,
	string Title,
	JobStage Stage,
	int Round,
	IReadOnlyList<JobEvent> History,
	JobTrack Track = JobTrack.Workshop,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? PullRequest = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<JobStop>? Stops = null,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ExtraRounds = null)
{
	// The Rounds the extra Rounds add to maxBuildRounds.
	private const int ExtraBuildRounds = 2;

	// What the note of a move from Approve back to Build ends in when review findings ended the job's go-ahead.
	private const string GoAheadEndedNote = "; go-ahead ended";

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
	///   Gets a value indicating whether a person stopped the job and hasn't resumed it: the last stop has no resume and
	///   the job is unfinished. A stopped job moves only to <see cref="JobStage.Escalated" /> or
	///   <see cref="JobStage.Rejected" />, and is neither merged nor pushed.
	/// </summary>
	[JsonIgnore]
	public bool IsStopped => Stops is [.., { ResumedAt: null }] && !IsFinished;

	/// <summary>
	///   Gets a value indicating whether the job's last stop was never resumed, whatever its Stage: a stopped job that
	///   was dropped or ended since still answers true, though <see cref="IsStopped" /> is false once it's finished. A
	///   push and a release ask this, since a person can drop a stopped job while the Gate runs.
	/// </summary>
	[JsonIgnore]
	public bool HasUnresumedStop => Stops is [.., { ResumedAt: null }];

	/// <summary>
	///   Gets a value indicating whether the job has ended, at <see cref="JobStage.Merged" />,
	///   <see cref="JobStage.Rejected" /> or <see cref="JobStage.Delivered" />, so it can be neither stopped nor resumed.
	/// </summary>
	[JsonIgnore]
	public bool IsFinished => Stage is JobStage.Merged or JobStage.Rejected or JobStage.Delivered;

	/// <summary>
	///   Gets the person's go-ahead to merge the job when it's green, while it holds: it's given on a move from
	///   <see cref="JobStage.Escalated" /> to <see cref="JobStage.Approve" />, holds through merges of <c>main</c>,
	///   failed checks and the rounds back through the Gate and Review, and lapses when the job escalates again, as it
	///   does when a reviewer raises a new finding or a fix needs a person, or goes back to Spec for tests or as a
	///   widening, which changes what the job does after the person saw it. It also ends on a move from
	///   <see cref="JobStage.Approve" /> back to <see cref="JobStage.Build" /> with
	///   <see cref="JobEvent.GoAheadEnded" />, whatever its note, a conflict move or one that gives the extra Rounds
	///   included: review findings ended it and the approver sent the job back, so a later pass of the reviewers
	///   doesn't bring it back. Such a move saved before that field, whose note ends in <c>; go-ahead ended</c>, still
	///   ends it. A stop ends every go-ahead given before it for good, whether or not the job is resumed. Null when
	///   there's none.
	/// </summary>
	[JsonIgnore]
	public JobEvent? GoAhead
	{
		get
		{
			// The latest go-ahead counts, unless the job escalated, went back to Spec, for tests or as a widening, or
			// went back from Approve to Build on a move with GoAheadEnded, or on an older one whose note ends in
			// "; go-ahead ended", after it: each ends every go-ahead before it.
			// A stop ended every go-ahead among the moves the history held then, so the search ends at the last stop's.
			int first = Stops is [.., { } last] ? last.Moves : 0;
			for (int index = History.Count - 1; index >= first; index--)
			{
				if (History[index].GoAhead is not null)
				{
					return History[index];
				}

				if (History[index].To == JobStage.Escalated || History[index].Tests || IsWidening(History[index])
					|| EndsTheGoAhead(History[index]))
				{
					return null;
				}
			}

			return null;
		}
	}

	/// <summary>
	///   Gets a value indicating whether a Workshop job's last move to <see cref="JobStage.Spec" /> found that the
	///   issue's author can write to the repository (<see cref="JobEvent.AuthorCanWrite" />), without which
	///   <c>gate.jobsMayAddFiles</c> lets the job add nothing.
	/// </summary>
	[JsonIgnore]
	public bool AuthorCanWrite => Track == JobTrack.Workshop && LastSpec is { AuthorCanWrite: true };

	/// <summary>Gets the job's latest move to <see cref="JobStage.Spec" />, or none when it never got there.</summary>
	internal JobEvent? LastSpec => History.LastOrDefault(move => move.To == JobStage.Spec);

	/// <summary>
	///   Narrows the protected files intake lists to the ones trusted as listed: on a Workshop job, only those its last
	///   move to <see cref="JobStage.Spec" /> checked the author may name (<see cref="JobEvent.ProtectedFiles" />), so a
	///   list written or changed after the check counts for nothing. A manual job's person names them.
	/// </summary>
	/// <param name="listed">The protected files <c>intake.json</c> lists now.</param>
	/// <returns>The ones the job may change because intake lists them.</returns>
	public IReadOnlyList<string> TrustedProtectedFiles(IReadOnlyList<string> listed)
	{
		if (Track == JobTrack.Manual)
		{
			return listed;
		}

		IReadOnlyList<string> checkedFiles = LastSpec?.ProtectedFiles ?? [];
		return [.. listed.Where(file => checkedFiles.Contains(file, StringComparer.Ordinal))];
	}

	/// <summary>
	///   Gives the files a go-ahead on this job's protected changes covers: the trusted ones intake lists
	///   (<see cref="TrustedProtectedFiles" />), then the ones the Gate found the job added. The move that records the
	///   go-ahead and the Gate that checks it both read the changes over this list, in this order.
	/// </summary>
	/// <param name="listed">The protected files <c>intake.json</c> lists now.</param>
	/// <param name="added">The files the Gate listed as added; <see langword="null" /> for none.</param>
	/// <returns>The files, each once.</returns>
	public IReadOnlyList<string> GoAheadFiles(IReadOnlyList<string> listed, IReadOnlyList<string>? added)
	{
		return [.. TrustedProtectedFiles(listed).Union(added ?? [], StringComparer.Ordinal)];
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
	///   Stops the job for its person, at whatever unfinished Stage it's at. Stopping a stopped job changes nothing, so
	///   one resume clears it.
	/// </summary>
	/// <param name="at">When the person stopped it.</param>
	/// <param name="note">Why, in the person's words.</param>
	/// <returns>The stopped job, or <c>Job.NoteRequired</c> or <c>Job.Finished</c>.</returns>
	public Outcome<Job> Stop(DateTimeOffset at, string? note)
	{
		if (string.IsNullOrWhiteSpace(note))
		{
			return Outcome<Job>.Fail("Job.NoteRequired", $"Say why job {Issue} is stopped, with --note.");
		}

		if (IsFinished)
		{
			return Outcome<Job>.Fail("Job.Finished", $"Job {Issue} is {Stage}, so it can't be stopped.");
		}

		JobStop stop = new(at, note, History.Count);
		return Outcome<Job>.Ok(IsStopped ? this : this with { Stops = [.. Stops ?? [], stop] });
	}

	/// <summary>
	///   Lifts the person's stop, leaving the job at its Stage. The go-aheads given before the stop stay ended.
	/// </summary>
	/// <param name="at">When the person resumed it.</param>
	/// <param name="note">What the person wants.</param>
	/// <returns>The resumed job, or <c>Job.NoteRequired</c> or <c>Job.NotStopped</c>.</returns>
	public Outcome<Job> Resume(DateTimeOffset at, string? note)
	{
		if (string.IsNullOrWhiteSpace(note))
		{
			return Outcome<Job>.Fail("Job.NoteRequired", $"Say what job {Issue}'s person wants, with --note.");
		}

		if (!IsStopped || Stops is not [.., { } last])
		{
			return Outcome<Job>.Fail("Job.NotStopped", $"Job {Issue} isn't stopped.");
		}

		JobStop resumed = last with { ResumedAt = at, ResumeNote = note };
		return Outcome<Job>.Ok(this with { Stops = [.. Stops.SkipLast(1), resumed] });
	}

	/// <summary>
	///   Moves the job to <paramref name="to" /> when that's a legal move, starting a new build round on each move to
	///   <see cref="JobStage.Build" />, except one for a conflict with <c>main</c> and the one from
	///   <see cref="JobStage.Spec" /> right after a send-back for tests or a widening that wasn't given the extra
	///   Rounds. Only a manual job at Build or Escalated moves
	///   to <see cref="JobStage.Delivered" />, and only with a note saying what delivered its change. A person drops an
	///   escalated job by moving it to <see cref="JobStage.Rejected" />, also only with a note saying why. A stopped job
	///   moves only to <see cref="JobStage.Escalated" />, where it stays stopped, or to <see cref="JobStage.Rejected" />,
	///   from any Stage with a note; and a job that was ever stopped merges only on a go-ahead given since.
	/// </summary>
	/// <param name="to">The stage to move to.</param>
	/// <param name="maxBuildRounds">
	///   The rounds a job gets before a person is asked, or two more once it was given its extra Rounds, and as many
	///   send-backs for a conflict with <c>main</c>, and as many again for tests, whether or not it was.
	/// </param>
	/// <param name="at">When the move happens.</param>
	/// <param name="note">Why, for the history.</param>
	/// <param name="conflict">
	///   The gate or the merge found the branch conflicts with <c>main</c>: a move back to Build from Gate or Approve
	///   that keeps the round, since the builder's work wasn't wrong; <c>main</c> moved under it.
	/// </param>
	/// <param name="goAhead">
	///   The branch's head when a person gave their go-ahead to merge the job when it's green, which holds for as long
	///   as <see cref="GoAhead" /> says: only on the move from <see cref="JobStage.Escalated" /> to
	///   <see cref="JobStage.Approve" />.
	/// </param>
	/// <param name="tests">
	///   Review, the builder or the approver found behavior the spec left untested: a move back to Spec from Review,
	///   Build or Approve that keeps the round, so the spec-writer adds the criteria and tests before the builder goes
	///   on.
	/// </param>
	/// <param name="widen">
	///   The approver ruled that a leftover's fix goes against the spec or adds behavior the issue doesn't ask for: a
	///   move back to Spec from Approve that keeps the round and isn't marked <see cref="JobEvent.Tests" />, so the
	///   history tells a widening from a send-back for tests. A job gets one, or two once it was given its extra Rounds.
	/// </param>
	/// <param name="extraRounds">
	///   Gives the job its extra Rounds, once, when a build round or a widening is missing: on a move to Build from
	///   Review or Approve, which starts the next round, or on a widening, where the build that follows starts it.
	/// </param>
	/// <param name="endGoAhead">
	///   The move ends the go-ahead given before it (<see cref="JobEvent.GoAheadEnded" />): only on a move from
	///   <see cref="JobStage.Approve" /> back to <see cref="JobStage.Build" />, plain, for a conflict or with the extra
	///   Rounds.
	/// </param>
	/// <returns>
	///   The moved job, or <c>Job.IllegalMove</c>, <c>Job.RoundsExhausted</c>, <c>Job.ConflictsExhausted</c>,
	///   <c>Job.TestsExhausted</c>, <c>Job.WideningsExhausted</c>, <c>Job.ExtraRoundsExhausted</c>,
	///   <c>Job.ExtraRoundsNotNeeded</c>, <c>Job.NoteRequired</c>, <c>Job.HeadRequired</c>, <c>Job.Stopped</c> or
	///   <c>Job.NoGoAhead</c>.
	/// </returns>
	public Outcome<Job> MoveTo(
		JobStage to,
		int maxBuildRounds,
		DateTimeOffset at,
		string? note,
		bool conflict = false,
		string? goAhead = null,
		bool tests = false,
		bool widen = false,
		bool extraRounds = false,
		bool endGoAhead = false)
	{
		// Before every other rule, so no flag (a go-ahead, tests, a conflict, a widening, the extra Rounds) and no move
		// to Delivered gets past a stop.
		if (IsStopped)
		{
			bool plain = goAhead is null && !conflict && !tests && !widen && !extraRounds && !endGoAhead;
			return MoveWhileStopped(to, at, note, plain);
		}

		// Before any other move is weighed, so the option is never dropped on a move that's legal without it.
		if (endGoAhead && (Stage != JobStage.Approve || to != JobStage.Build || tests || widen || goAhead is not null))
		{
			return Outcome<Job>.Fail(
				"Job.IllegalMove",
				$"Job {Issue} can't end its go-ahead moving from {Stage} to {to}: only a move from Approve back to Build "
				+ "does, plain, for a conflict or with the extra Rounds.");
		}

		// Before any other move is weighed, so neither flag is dropped on a move that's legal without it.
		if (widen || extraRounds)
		{
			bool mixed = conflict || tests || goAhead is not null;
			return MoveForLeftovers(to, maxBuildRounds, at, note, widen, extraRounds, mixed, endGoAhead);
		}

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
			return MoveBackForAConflict(to, maxBuildRounds, at, note, endGoAhead);
		}

		// The stop ended the approver's word with the go-aheads: only the person's own, given since, merges the job.
		if (to == JobStage.Merged && Stops is { Count: > 0 } && GoAhead is null)
		{
			return Outcome<Job>.Fail(
				"Job.NoGoAhead",
				$"Job {Issue} was stopped, and no go-ahead was given since: its merge needs a new one from the person.");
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
		if (automaticReturn && Round >= RoundLimit(maxBuildRounds))
		{
			return Outcome<Job>.Fail(
				"Job.RoundsExhausted",
				$"Job {Issue} has had its {RoundLimit(maxBuildRounds)} build rounds; escalate it to a person.");
		}

		// The build after a send-back for tests goes on with the round Review sent back: only its tests were missing.
		// So does the build after a widening, but one given the extra Rounds, whose build starts the first of them.
		bool sentBack = Stage == JobStage.Spec && History is [.., { } last]
			&& (last.Tests || (IsWidening(last) && ExtraRounds != History.Count - 1));
		return Outcome<Job>.Ok(this with
		{
			Stage = to,
			Round = to == JobStage.Build && !sentBack ? Round + 1 : Round,
			History = [.. History, new JobEvent(Stage, to, at, note, GoAhead: goAhead, GoAheadEnded: endGoAhead)],
		});
	}

	// A move from Approve to Spec is marked Tests unless it's a widening, so the history alone counts the widenings.
	private static bool IsWidening(JobEvent move)
	{
		return move is { From: JobStage.Approve, To: JobStage.Spec, Tests: false };
	}

	// A move from Approve back to Build that says so, whatever its other flags, or, in a job.json saved before a move
	// could say so, one whose note ends in these words: the words anywhere else in the note, or on a move from
	// another Stage, end nothing.
	private static bool EndsTheGoAhead(JobEvent move)
	{
		if (move is { From: JobStage.Approve, To: JobStage.Build, GoAheadEnded: true })
		{
			return true;
		}

		return move is { From: JobStage.Approve, To: JobStage.Build, Note: { } note }
			&& note.EndsWith(GoAheadEndedNote, StringComparison.Ordinal);
	}

	// Counted from maxBuildRounds whatever the job's round, so rounds a person added to an escalated job count too.
	private int RoundLimit(int maxBuildRounds)
	{
		return ExtraRounds is null ? maxBuildRounds : maxBuildRounds + ExtraBuildRounds;
	}

	// The approver's leftovers send a job back beyond a plain round: a widening to Spec, and the extra Rounds, given
	// once on a move to Build or on a widening. Each refusal comes in a fixed order, the move's own first.
	private Outcome<Job> MoveForLeftovers(
		JobStage to, int maxBuildRounds, DateTimeOffset at, string? note, bool widen, bool extraRounds, bool mixed,
		bool endGoAhead)
	{
		bool widening = widen && Stage == JobStage.Approve && to == JobStage.Spec;
		bool build = !widen && extraRounds && Stage is JobStage.Review or JobStage.Approve && to == JobStage.Build;
		if (mixed || !(widening || build))
		{
			return Outcome<Job>.Fail(
				"Job.IllegalMove",
				$"Job {Issue} can't move from {Stage} to {to} as a widening or with the extra Rounds: only Approve widens a "
				+ "job, to Spec, and only that move and one from Review or Approve to Build take the extra Rounds.");
		}

		int widenings = History.Count(IsWidening);
		if (extraRounds && (ExtraRounds is not null || Round >= maxBuildRounds + ExtraBuildRounds))
		{
			return Outcome<Job>.Fail(
				"Job.ExtraRoundsExhausted",
				$"Job {Issue} has had its extra Rounds; escalate it to a person.");
		}

		if (extraRounds && Round < maxBuildRounds && widenings < 1)
		{
			return Outcome<Job>.Fail(
				"Job.ExtraRoundsNotNeeded",
				$"Job {Issue} still has a build round and a widening left, so it needs no extra Rounds yet.");
		}

		if (!extraRounds && Round >= RoundLimit(maxBuildRounds))
		{
			return Outcome<Job>.Fail(
				"Job.RoundsExhausted",
				$"Job {Issue} has had its {RoundLimit(maxBuildRounds)} build rounds, so it has none left to build a "
				+ "widening in.");
		}

		if (!extraRounds && widenings >= (ExtraRounds is null ? 1 : 2))
		{
			return Outcome<Job>.Fail(
				"Job.WideningsExhausted",
				$"Job {Issue} has used every widening it may have ({widenings}); escalate it to a person.");
		}

		// A widening keeps the round; given the extra Rounds, the build that follows starts the next one.
		return Outcome<Job>.Ok(this with
		{
			Stage = to,
			Round = to == JobStage.Build ? Round + 1 : Round,
			History = [.. History, new JobEvent(Stage, to, at, note, GoAheadEnded: endGoAhead)],
			ExtraRounds = extraRounds ? History.Count : ExtraRounds,
		});
	}

	// A stopped job waits on its person: it only escalates, staying stopped, or is dropped, from wherever it stopped.
	private Outcome<Job> MoveWhileStopped(JobStage to, DateTimeOffset at, string? note, bool plain)
	{
		bool escalates = to == JobStage.Escalated && s_legalMoves.TryGetValue(Stage, out JobStage[]? moves)
			&& moves.Contains(to);
		if (!plain || (to != JobStage.Rejected && !escalates))
		{
			return Outcome<Job>.Fail(
				"Job.Stopped",
				$"Job {Issue} is stopped, so it can't move from {Stage} to {to}: its person resumes it with job.cs resume.");
		}

		if (to == JobStage.Rejected && string.IsNullOrWhiteSpace(note))
		{
			return Outcome<Job>.Fail(
				"Job.NoteRequired",
				$"Say why job {Issue} is dropped, with --note, such as the issue that replaces it.");
		}

		return Outcome<Job>.Ok(this with { Stage = to, History = [.. History, new JobEvent(Stage, to, at, note)] });
	}

	/// <summary>
	///   Whether this is a full commit name, SHA-1 or SHA-256, in git's lowercase hex: never a ref or a short name that
	///   can move.
	/// </summary>
	/// <param name="head">The name.</param>
	/// <returns>True for 40 or 64 lowercase hex digits.</returns>
	public static bool IsCommit(string head)
	{
		ArgumentNullException.ThrowIfNull(head);
		return head.Length is 40 or 64 && head.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
	}

	/// <summary>
	///   Whether another command moved the job since an earlier read of it: its Stage differs or its history does,
	///   compared move by move and by content, since two reads of one file hold two lists of protected files. A stop
	///   is no move, so it isn't asked here.
	/// </summary>
	/// <param name="earlier">The job as the command first read it.</param>
	/// <returns>True when the Stage or any move differs.</returns>
	public bool MovedSince(Job earlier)
	{
		ArgumentNullException.ThrowIfNull(earlier);
		return Stage != earlier.Stage || History.Count != earlier.History.Count
			|| History.Zip(earlier.History).Any(pair => !SameMove(pair.First, pair.Second));
	}

	private static bool SameMove(JobEvent one, JobEvent other)
	{
		return one with { ProtectedFiles = null } == other with { ProtectedFiles = null }
			&& (one.ProtectedFiles ?? []).SequenceEqual(other.ProtectedFiles ?? [], StringComparer.Ordinal);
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

	private Outcome<Job> MoveBackForAConflict(
		JobStage to, int maxBuildRounds, DateTimeOffset at, string? note, bool endGoAhead)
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
			History = [.. History, new JobEvent(Stage, to, at, note, Conflict: true, GoAheadEnded: endGoAhead)],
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
