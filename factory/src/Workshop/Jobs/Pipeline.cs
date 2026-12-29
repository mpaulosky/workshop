// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Pipeline.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;
using System.Text.Json;

using Workshop.Config;
using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Routing;

namespace Workshop.Jobs;

/// <summary>
///   A queued issue and the job it already has, if any.
/// </summary>
/// <param name="Issue">The issue labelled for the Workshop.</param>
/// <param name="Job">Its job, or <see langword="null" /> when it has none yet.</param>
/// <param name="NeedsMilestone">
///   Whether it waits for a milestone: <c>queue.requireMilestone</c> is set and it has none.
/// </param>
public sealed record QueueEntry(QueuedIssue Issue, Job? Job, bool NeedsMilestone = false);

/// <summary>
///   A merge <see cref="Pipeline.MergeAsync" /> made.
/// </summary>
/// <param name="Job">The job, now at Merged.</param>
/// <param name="PullRequest">The pull request it squash-merged.</param>
/// <param name="Warning">What still needs a person, such as a label GitHub wouldn't remove; otherwise null.</param>
/// <param name="FreeSlots">
///   How many more jobs may start: the concurrency minus the jobs still active after the merge, never below 0, and 0
///   when a job's <c>job.json</c> can't be read.
/// </param>
public sealed record MergeResult(Job Job, PullRequest PullRequest, string? Warning, int FreeSlots);

/// <summary>
///   A job <see cref="Pipeline.SyncAsync" /> ended because its pull request merged outside <c>job.cs</c>.
/// </summary>
/// <param name="Job">The job, now at Merged.</param>
/// <param name="PullRequest">The number of the pull request that merged.</param>
/// <param name="Warning">
///   What still needs a person, such as a <c>cost.json</c> that wasn't written; otherwise null.
/// </param>
public sealed record EndedJob(Job Job, int PullRequest, string? Warning = null);

/// <summary>
///   A job's open pull request, as <c>job.cs pr</c> leaves it.
/// </summary>
/// <param name="Number">The pull request.</param>
/// <param name="Created">Whether this call opened it, rather than finding it open.</param>
public sealed record OpenedPull(int Number, bool Created);

/// <summary>
///   What <see cref="Pipeline.SyncAsync" /> did: the jobs it ended before it stopped, and why it stopped early, if it did.
/// </summary>
/// <param name="Ended">The jobs it ended, in issue order.</param>
/// <param name="ErrorCode">The failure that stopped it, or null when it finished.</param>
/// <param name="Message">The failure's message, or null when it finished.</param>
/// <param name="FreeSlots">
///   How many more jobs may start: the concurrency minus the jobs still active after the sync, finished or stopped,
///   never below 0, and 0 when a job's <c>job.json</c> can't be read.
/// </param>
public sealed record SyncResult(IReadOnlyList<EndedJob> Ended, string? ErrorCode, string? Message, int FreeSlots);

/// <summary>
///   Every decision about where a job is in the Pipeline: starting it, moving it, taking the next one from the queue,
///   merging it and ending one a person merged. The only writer of <c>job.json</c>.
/// </summary>
/// <param name="folders">Where the jobs are kept.</param>
/// <param name="config">The Workshop's settings.</param>
/// <param name="issues">
///   The repository's issues: the queue, the jobs' labels, the comment each start, move, merge and synced merge
///   leaves on a job's issue, an issue's author and their permission on the repository, and the close of a rejected
///   job's issue, with whether the issue replacing it is open and the "blocked by" links that move to it.
/// </param>
/// <param name="pulls">
///   The repository's pull requests, for merging and syncing, and for closing a rejected job's open ones whose head
///   is in this repository.
/// </param>
/// <param name="time">The clock for the history.</param>
/// <param name="protectedPatch">
///   Reads the id of a branch's protected changes, which a go-ahead on a held job records and must still match; with
///   none, a go-ahead on a held job can't be given.
/// </param>
/// <param name="costs">Writes a job's <c>cost.json</c> once it's merged; with none, nothing is priced.</param>
/// <param name="branches">Reads the branch a job's worktree is on; with none, no pull request is opened.</param>
/// <param name="delay">
///   Waits before a retry of a call GitHub answered 5xx, and before another try for a job's lock, or the test lessons'
///   lock, that's busy;
///   <see cref="Task.Delay(TimeSpan, CancellationToken)" /> when none is given.
/// </param>
/// <param name="origin">
///   Reads GitHub's <c>main</c>, the commit a go-ahead's protected changes are read against and whose config the files
///   agents read in full come from; with none, a go-ahead on a held job can't be given, one already given on protected
///   changes lapses, and no file is listed.
/// </param>
public sealed class Pipeline(
	JobFolders folders,
	WorkshopConfig config,
	IIssueTracker issues,
	IPullRequests pulls,
	TimeProvider time,
	IProtectedPatch? protectedPatch = null,
	IJobCosts? costs = null,
	IWorktreeBranch? branches = null,
	Func<TimeSpan, CancellationToken, Task>? delay = null,
	IOriginCheck? origin = null)
{
	// GitHub's reasons for closing a rejected job's issue: dropped, or replaced by another issue.
	private const string NotPlanned = "not_planned";
	private const string Duplicate = "duplicate";

	// As much of a go-ahead's head as a comment shows; Job.MoveTo only takes a whole one.
	private const int ShortHeadLength = 7;

	// Four tries in all, about 14 seconds: GitHub's 5xx spells are mostly brief.
	private static readonly TimeSpan[] s_retryWaits =
		[TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

	// A save holds job.lock only while it reads and writes job.json, so 10 seconds outlasts any other save.
	private const int LockWaits = 100;
	private static readonly TimeSpan s_lockWait = TimeSpan.FromMilliseconds(100);

	/// <summary>
	///   Gets the warning the last <see cref="StartAsync" />, <see cref="NextAsync" />, <see cref="MoveAsync" />,
	///   <see cref="ResumeAsync" />, <see cref="MergeAsync" /> or <see cref="SyncAsync" /> left: the job is where the
	///   call put it, but GitHub refused the comment on its issue, its <c>question.json</c> couldn't be deleted, or,
	///   where <c>gate.jobsMayAddFiles</c> is <c>true</c>, a move to Spec couldn't read whether the issue's author can
	///   write. A sync leaves such lines for each job it ended, in issue order. It's <see langword="null" /> when
	///   nothing went wrong, or the call started, moved, resumed or ended nothing.
	///   A move to Rejected also leaves here, one line each, what GitHub refused after the job was saved: the close of
	///   its issue, the list of open pull requests, the comment on one of the job's or its close, and the move of its
	///   "blocked by" links to the issue replacing it, which leaves the issue open.
	/// </summary>
	public string? CommentWarning { get; private set; }

	/// <summary>
	///   Gets why the last <see cref="SaveAnswerAsync" /> saved its review but not the review's test lessons, as
	///   <c>&lt;code&gt;: &lt;message&gt;</c>, or <see langword="null" /> when it saved them or had none to save.
	/// </summary>
	public string? LessonsWarning { get; private set; }

	/// <summary>
	///   Starts a job for an issue at Intake and adds the in-progress label to the issue, leaving its other labels: a
	///   manual job's issue keeps <c>manual-run</c>. Once the job is saved, it says so in a comment on the issue; a
	///   comment GitHub refuses leaves the job started, with <see cref="CommentWarning" /> set.
	/// </summary>
	/// <param name="issue">The issue's number.</param>
	/// <param name="title">The issue's title.</param>
	/// <param name="cancellationToken">Cancels the call to GitHub.</param>
	/// <param name="track">Who builds it.</param>
	/// <returns>
	///   The new job, or <c>Job.AlreadyExists</c> (an issue gets one job, ever), <c>JobFile.Unwritable</c> when the job's
	///   folder, or one between the repository root and it, is a link, or GitHub's failure, with no job started. A linked
	///   folder is refused before GitHub changes.
	/// </returns>
	public async Task<Outcome<Job>> StartAsync(
		int issue,
		string title,
		CancellationToken cancellationToken,
		JobTrack track = JobTrack.Workshop)
	{
		CommentWarning = null;
		if (folders.Refusal<Job>(folders.For(issue).Path) is Outcome<Job> linked)
		{
			return linked;
		}

		if (folders.For(issue).ReadJob().ErrorCode != "Job.NotFound")
		{
			return Outcome<Job>.Fail("Job.AlreadyExists", $"There's already a job for issue {issue}.");
		}

		// Labelled before the job is saved, as `next` does, so a failure leaves no job and `new` can simply be run again.
		Outcome<bool> claimed = await issues.AddLabelAsync(issue, config.Labels.InProgress, cancellationToken)
			.ConfigureAwait(false);
		if (claimed.ErrorCode is not null)
		{
			return Fail<Job>(claimed.ErrorCode, claimed.Message);
		}

		Job job = Job.Start(issue, title, track);
		Save(job);
		await CommentAsync(job, StartComment(job), cancellationToken).ConfigureAwait(false);
		return Outcome<Job>.Ok(job);
	}

	/// <summary>
	///   Takes the checkout turn for a job, which <c>/workshop run --team</c> holds while it changes the main checkout.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <returns>
	///   The holder, the job itself again when it already held the turn; or <c>Job.NotFound</c>, <c>Turn.Busy</c>
	///   naming the job that holds it and since when, <c>Turn.Unreadable</c>, or <c>JobFile.Unwritable</c> when
	///   <c>factory</c> or <c>factory/jobs</c> is a link, which is asked before the job is looked for.
	/// </returns>
	public Outcome<TurnHolder> TakeTurn(int issue)
	{
		if (folders.Refusal<TurnHolder>(folders.Root) is Outcome<TurnHolder> linked)
		{
			return linked;
		}

		Outcome<Job> job = folders.For(issue).ReadJob();
		return job.ErrorCode is string code
			? Outcome<TurnHolder>.Fail(code, job.Message ?? string.Empty)
			: CheckoutTurn.Take(folders.TurnPath, issue, time.GetUtcNow());
	}

	/// <summary>
	///   Releases the checkout turn a job holds.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="force">Whether to release it whoever holds it, for a run that lost the session holding it.</param>
	/// <returns>
	///   The issue that held it, 0 when a forced release found none it could read; or <c>Turn.NotHeld</c> or
	///   <c>Turn.Unreadable</c>, unforced; or <c>JobFile.Unwritable</c>, forced or not, when <c>factory</c> or
	///   <c>factory/jobs</c> is a link.
	/// </returns>
	public Outcome<int> ReleaseTurn(int issue, bool force)
	{
		if (folders.Refusal<int>(folders.Root) is Outcome<int> linked)
		{
			return linked;
		}

		return CheckoutTurn.Release(folders.TurnPath, issue, force);
	}

	/// <summary>
	///   Reads who holds the checkout turn.
	/// </summary>
	/// <returns>The holder, <see langword="null" /> when no job does, or <c>Turn.Unreadable</c>.</returns>
	public Outcome<TurnHolder?> ShowTurn()
	{
		return CheckoutTurn.Show(folders.TurnPath);
	}

	/// <summary>
	///   Reads one job.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <returns>The job, or <c>Job.NotFound</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<Job> Find(int issue)
	{
		return folders.For(issue).ReadJob();
	}

	/// <summary>
	///   Saves an agent's answer to its job's files, once <see cref="AgentAnswer.Read" /> finds it whole. It leaves a
	///   code review's test lessons out of the list: <see cref="SaveAnswerAsync" /> adds them.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="role"><c>intake</c>, <c>approver</c>, or a reviewer's name.</param>
	/// <param name="answer">The agent's whole answer.</param>
	/// <returns>
	///   The saved file's name, or the read job's or the answer's failure, or <c>JobFile.Unwritable</c> when the job's
	///   folder, or one between the repository root and it, is a link, with nothing written.
	/// </returns>
	public Outcome<string> SaveAnswer(int issue, string role, string answer)
	{
		return SavedName(WriteAnswer(issue, role, answer));
	}

	/// <summary>
	///   Saves an agent's answer as <see cref="SaveAnswer" /> does, and then adds a code review's test lessons to the
	///   list every job shares. Whatever goes wrong with the lessons, the review stays saved, with
	///   <see cref="LessonsWarning" /> set.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="role"><c>intake</c>, <c>approver</c>, or a reviewer's name.</param>
	/// <param name="answer">The agent's whole answer.</param>
	/// <param name="cancellationToken">Cancels the wait for the list's lock.</param>
	/// <returns>
	///   The saved file's name, or the read job's or the answer's failure, or <c>JobFile.Unwritable</c> when the job's
	///   folder, or one between the repository root and it, is a link, with nothing written.
	/// </returns>
	public async Task<Outcome<string>> SaveAnswerAsync(
		int issue, string role, string answer, CancellationToken cancellationToken)
	{
		LessonsWarning = null;
		Outcome<AgentAnswerFile> written = WriteAnswer(issue, role, answer);
		if (written.Value is AgentAnswerFile { Lessons.Count: > 0 } file)
		{
			Outcome<IReadOnlyList<TestLesson>> added =
				await Lessons().AddAsync(issue, file.Lessons, cancellationToken).ConfigureAwait(false);
			LessonsWarning = added.ErrorCode is string code ? $"{code}: {added.Message}" : null;
		}

		return SavedName(written);
	}

	/// <summary>
	///   Reads the test lessons to show: at most 20, those from the most jobs first, then the most recently added.
	/// </summary>
	/// <returns>The lessons, none when there's no list yet, or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<IReadOnlyList<TestLesson>> ListLessons()
	{
		return Lessons().ReadTop();
	}

	/// <summary>
	///   Takes one test lesson out of the list.
	/// </summary>
	/// <param name="text">The lesson's text; letter case and spaces at the ends don't matter.</param>
	/// <param name="cancellationToken">Cancels the wait for the list's lock.</param>
	/// <returns>
	///   The lesson's text as the list held it, or <c>Lessons.NotFound</c>, <c>Lessons.Busy</c>,
	///   <c>Lessons.LockDenied</c>, <c>JobFile.Unreadable</c>, <c>JobFile.Unwritable</c> (<c>factory</c> or
	///   <c>factory/jobs</c> is a link) or <c>Lessons.NotWritten</c>, with the list unchanged.
	/// </returns>
	public Task<Outcome<string>> RemoveLessonAsync(string text, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(text);
		return Lessons().RemoveAsync(text, cancellationToken);
	}

	/// <summary>
	///   Lists the files the repository has some agents read in full before they work: the <c>readInFull</c> of the main
	///   checkout's <c>factory/config.json</c>, as written and in its order. Commands a job runs can write that file, so
	///   the list is given only while the file is the one GitHub's <c>main</c> holds, and never from this Pipeline's own
	///   settings.
	/// </summary>
	/// <param name="cancellationToken">Cancels the calls to GitHub.</param>
	/// <returns>
	///   The files, none when the setting is left out; or the origin check's failure (<c>Gate.OriginUnverified</c>
	///   without a check), <c>Files.ConfigNotGitHubs</c>, <c>Config.Invalid</c>, or <c>Files.LeadsOutside</c> naming the
	///   first entry that a link leads out of the repository or whose place can't be told.
	/// </returns>
	public Task<Outcome<IReadOnlyList<string>>> ListFilesToReadAsync(CancellationToken cancellationToken)
	{
		return ListFilesToReadAsync(null, cancellationToken);
	}

	// afterComparison runs once the config's bytes were found to be GitHub's, and before the list is taken from them.
	internal Task<Outcome<IReadOnlyList<string>>> ListFilesToReadAsync(
		Action? afterComparison, CancellationToken cancellationToken)
	{
		return new FilesToRead(folders.RepositoryRoot, origin).ListAsync(afterComparison, cancellationToken);
	}

	/// <summary>
	///   Saves the questions a job's spec-writer asks the researcher, once <see cref="ResearchQuestions.Read" /> finds
	///   them whole and about packages the repository's own dependency files name.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="questions">The questions' JSON, as the spec-writer gave it.</param>
	/// <returns>
	///   The saved file's name, <c>research-questions.json</c>, or the read job's or the questions' failure, or
	///   <c>JobFile.Unwritable</c> when the job's folder, or one between the repository root and it, is a link, with
	///   nothing written.
	/// </returns>
	public Outcome<string> SaveResearch(int issue, string questions)
	{
		JobFolder folder = folders.For(issue);
		if (folders.Refusal<string>(folder.Path) is Outcome<string> linked)
		{
			return linked;
		}

		Outcome<Job> job = folder.ReadJob();
		if (job.Value is null)
		{
			return Outcome<string>.Fail(job.ErrorCode!, job.Message!); // A failed outcome always has both.
		}

		// The main checkout's files say what the repository depends on, never the jobs folder, which agents write.
		Outcome<ResearchQuestionSet> read =
			ResearchQuestions.Read(questions, ResearchQuestions.Packages(folders.RepositoryRoot));
		if (read.Value is not ResearchQuestionSet set)
		{
			return Outcome<string>.Fail(read.ErrorCode!, read.Message!);
		}

		folder.WriteResearchQuestions(set);
		return Outcome<string>.Ok(JobFolder.ResearchQuestionsFile);
	}

	/// <summary>
	///   Saves the question a job waits on its person with, once <see cref="JobQuestion.Read" /> finds it whole, so the
	///   board can show it. Every move of the job, a resume that lifts its stop, and a merge or sync that ends it,
	///   deletes it again; a refused one keeps it.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="question">The question's JSON, as the lead gave it.</param>
	/// <returns>
	///   The saved file's name, <c>question.json</c>, or the read job's or the question's failure, or
	///   <c>JobFile.Unwritable</c> when the file can't be opened or written, or the job's folder, or one between the
	///   repository root and it, is a link, with nothing written.
	/// </returns>
	public Outcome<string> SaveQuestion(int issue, string question)
	{
		JobFolder folder = folders.For(issue);
		if (folders.Refusal<string>(folder.Path) is Outcome<string> linked)
		{
			return linked;
		}

		Outcome<Job> job = folder.ReadJob();
		if (job.Value is null)
		{
			return Outcome<string>.Fail(job.ErrorCode!, job.Message!); // A failed outcome always has both.
		}

		Outcome<JobQuestion> read = JobQuestion.Read(question);
		if (read.Value is not JobQuestion asked)
		{
			return Outcome<string>.Fail(read.ErrorCode!, read.Message!);
		}

		Outcome<bool> written = folder.WriteQuestion(asked);
		return written.ErrorCode is null
			? Outcome<string>.Ok(JobFolder.QuestionFile)
			: Outcome<string>.Fail(written.ErrorCode, written.Message!);
	}

	/// <summary>
	///   Finds a job's go-ahead, while it holds (<see cref="Job.GoAhead" />).
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <remarks>
	///   Once the job has been through Review since the go-ahead, every reviewer's answer must pass: one with
	///   <c>critical</c> or <c>warning</c> findings, or one that can't be read, ends it, whatever the builder disputed,
	///   since the person never saw them. A go-ahead on protected changes also ends once the branch's protected changes
	///   aren't the ones the person saw (<see cref="JobEvent.ProtectedPatch" />), or can't be read.
	/// </remarks>
	/// <param name="cancellationToken">Stops the read of the branch's protected changes.</param>
	/// <returns>
	///   The move that gave it, or <c>Job.NoGoAhead</c>, <c>Job.GoAheadLapsed</c>, <c>Job.NotFound</c> or
	///   <c>JobFile.Unreadable</c>.
	/// </returns>
	public async Task<Outcome<JobEvent>> FindGoAheadAsync(int issue, CancellationToken cancellationToken)
	{
		JobFolder folder = folders.For(issue);
		Outcome<Job> loaded = folder.ReadJob();
		if (loaded.Value is not Job job)
		{
			return Fail<JobEvent>(loaded.ErrorCode, loaded.Message);
		}

		if (job.GoAhead is not JobEvent goAhead)
		{
			return Outcome<JobEvent>.Fail(
				"Job.NoGoAhead",
				$"Job {issue} has no go-ahead that holds: none was given, or it ended when the job escalated, was "
				+ "stopped or moved back to Spec or Build.");
		}

		bool reviewedSince = job.History.SkipWhile(move => !ReferenceEquals(move, goAhead)).Skip(1)
			.Any(move => move.From == JobStage.Review);
		string[] notPassed = reviewedSince ? NotPassed(folder) : [];
		if (notPassed.Length > 0)
		{
			return Outcome<JobEvent>.Fail(
				"Job.GoAheadLapsed",
				$"Job {issue}'s go-ahead lapsed: since it, {string.Join(", ", notPassed)} didn't pass the branch.");
		}

		if (goAhead.ProtectedPatch is not string approved)
		{
			return Outcome<JobEvent>.Ok(goAhead);
		}

		// A merge of main keeps the protected changes' id unless it changes the job's hunks or a line within 10 lines of
		// them. Any other id ends the go-ahead, and so does one that can't be read, GitHub's main not verified included.
		Outcome<string> current = await ReadProtectedPatchAsync(folder, job, "HEAD", cancellationToken)
			.ConfigureAwait(false);
		return current.Value == approved
			? Outcome<JobEvent>.Ok(goAhead)
			: Outcome<JobEvent>.Fail(
				"Job.GoAheadLapsed",
				$"Job {issue}'s go-ahead lapsed: the branch's protected changes aren't the ones the person approved"
				+ (current.Message is null ? "." : $" ({current.Message})."));
	}

	// The id of the protected changes at a commit, over the files intake listed and the ones the Gate found the job
	// added, read against GitHub's main as it is now: the checkout's origin/main is a name the branch's tests can move,
	// and the main gate.json names is the builder's to write.
	private async Task<Outcome<string>> ReadProtectedPatchAsync(
		JobFolder folder, Job job, string head, CancellationToken cancellationToken)
	{
		if (protectedPatch is null)
		{
			return Outcome<string>.Fail("Gate.GitFailed", "No reader for the branch's protected changes was given.");
		}

		if (origin is null)
		{
			return Outcome<string>.Fail(
				"Gate.OriginUnverified", "No check of GitHub's main was given to read the branch's protected changes against.");
		}

		Outcome<OriginMain> github = await origin.ReadAsync(folders.RepositoryRoot, cancellationToken)
			.ConfigureAwait(false);
		if (github.Value is not OriginMain main)
		{
			return Outcome<string>.Fail(
				github.ErrorCode ?? "Gate.OriginUnverified", github.Message ?? "GitHub's main couldn't be verified.");
		}

		IReadOnlyList<string> files = job.GoAheadFiles(
			folder.ReadIntake().Value?.ProtectedFiles ?? [], folder.ReadGate().Value?.AddedFiles);
		return await protectedPatch.ReadAsync(folder.Worktree, main.Commit, head, files, cancellationToken)
			.ConfigureAwait(false);
	}

	// The move to Spec with the protected files intake listed, once the issue's author is known to be able to push them.
	// An intake.json that can't be read, or an author of listed files GitHub can't tell about, fails closed. Where a job
	// may add protected files, the author is asked about though none is listed, and the move records one who can write.
	// Such a job may need no protected file, so an author who can't, or can't be told about, only leaves it unmarked.
	// That it couldn't be told is handed back beside the move, for the person to hear once the move is saved.
	private async Task<(Outcome<JobEvent> Move, Outcome<IssueAuthor>? Unread)> CheckAuthorAsync(
		JobFolder folder, int issue, JobEvent move, CancellationToken cancellationToken)
	{
		Outcome<Intake> intake = folder.ReadIntake();
		if (intake.Value is null && intake.ErrorCode != "JobFile.Missing")
		{
			return (Fail<JobEvent>(intake.ErrorCode, intake.Message), null);
		}

		IReadOnlyList<string> listed = intake.Value?.ProtectedFiles ?? [];
		bool mayAdd = config.GateRules.JobsMayAddFiles;
		if (listed.Count == 0 && !mayAdd)
		{
			return (Outcome<JobEvent>.Ok(move), null);
		}

		Outcome<IssueAuthor> author = await issues.ReadAuthorAsync(issue, cancellationToken).ConfigureAwait(false);
		if (author.Value is { CanWrite: true })
		{
			JobEvent known = move with
			{
				ProtectedFiles = listed.Count > 0 ? listed : null,
				AuthorCanWrite = mayAdd,
			};
			return (Outcome<JobEvent>.Ok(known), null);
		}

		if (listed.Count == 0)
		{
			return (Outcome<JobEvent>.Ok(move), author.Value is null ? author : null);
		}

		return (
			author.Value is not IssueAuthor reader
				? Fail<JobEvent>(author.ErrorCode, author.Message)
				: Fail<JobEvent>(
					"Job.UntrustedAuthor",
					$"Only an author with write access may name protected files: {reader.Login} has {reader.Permission} "
					+ "permission on the repository."),
			null);
	}

	// The reviewers route.json lists that have no answer that passes, and those that answered without passing; with no
	// route.json to say who should have answered, the review can't be trusted at all.
	private static string[] NotPassed(JobFolder folder)
	{
		IReadOnlyList<ReviewAnswer> answers = folder.ReadReviews();
		if (folder.ReadRoute().Value is not JobRoute route)
		{
			return ["route.json"];
		}

		// review-<name>.json names each reviewer as route.json does: code, security, ux, ui.
		string[] listed =
		[
			.. route.Reviewers.Select(assignment => JsonNamingPolicy.CamelCase.ConvertName(assignment.Reviewer.ToString())),
		];
		return
		[
			.. listed
				.Where(reviewer => !answers.Any(answer =>
					string.Equals(answer.Reviewer, reviewer, StringComparison.OrdinalIgnoreCase)))
				.Select(reviewer => reviewer + " (no answer)"),
			.. answers.Where(answer => answer.Review.Value is not { Verdict: "pass" }).Select(answer => answer.Reviewer),
		];
	}

	/// <summary>
	///   Lists every job.
	/// </summary>
	/// <returns>The jobs, in issue order.</returns>
	public IReadOnlyList<Job> List()
	{
		return folders.ListJobs();
	}

	/// <summary>
	///   Stops a job for its person at whatever unfinished Stage it's at, as a mark in <c>job.json</c> beside the Stage.
	///   It calls nothing on GitHub, so an outage can't block a stop, and waits for no other command: a move, merge or
	///   push that is under way reads the mark again before its save, its squash-merge or its push, though a move's
	///   labels, which a refused move puts back, and a merge's ready pull request are already changed by then. That
	///   read refuses only a move forward, a merge, a release and a push: any push while the stop was never resumed,
	///   and one that rests on a go-ahead even once it was. A move to Escalated or Rejected, a sync and a pull
	///   request's number are still saved.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="note">Why, in the person's words.</param>
	/// <param name="cancellationToken">Cancels a wait for the job's lock.</param>
	/// <returns>
	///   The stopped job, or <c>Job.NotFound</c>, <c>JobFile.Unreadable</c>, <c>Job.NoteRequired</c>,
	///   <c>Job.Finished</c>, <c>Job.Busy</c>, <c>Job.LockDenied</c> or <c>JobFile.Unwritable</c> (a linked folder), with
	///   nothing written.
	/// </returns>
	public async Task<Outcome<Job>> StopAsync(int issue, string? note, CancellationToken cancellationToken)
	{
		// Read before the lock is taken, so a job that isn't there gets no folder and no lock file.
		Outcome<Job> loaded = folders.For(issue).ReadJob();
		return loaded.Value is null
			? loaded
			: await SaveUnderLockAsync(issue, current => current.Stop(time.GetUtcNow(), note), cancellationToken)
				.ConfigureAwait(false);
	}

	/// <summary>
	///   Lifts a person's stop, leaving the job at its Stage, and deletes the question it waited with. The go-aheads
	///   given before the stop stay ended. It calls nothing on GitHub. A question that can't be deleted leaves the job
	///   resumed, with <see cref="CommentWarning" /> set.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="note">What the person wants.</param>
	/// <param name="cancellationToken">Cancels a wait for the job's lock.</param>
	/// <returns>
	///   The resumed job, or <c>Job.NotFound</c>, <c>JobFile.Unreadable</c>, <c>Job.NoteRequired</c>,
	///   <c>Job.NotStopped</c>, <c>Job.Busy</c>, <c>Job.LockDenied</c> or <c>JobFile.Unwritable</c> (a linked folder),
	///   with nothing written.
	/// </returns>
	public async Task<Outcome<Job>> ResumeAsync(int issue, string? note, CancellationToken cancellationToken)
	{
		CommentWarning = null;
		Outcome<Job> loaded = folders.For(issue).ReadJob();
		if (loaded.Value is null)
		{
			return loaded;
		}

		Outcome<Job> resumed = await SaveUnderLockAsync(
			issue, current => current.Resume(time.GetUtcNow(), note), cancellationToken).ConfigureAwait(false);
		if (resumed.Value is Job job)
		{
			DeleteQuestion(job);
		}

		return resumed;
	}

	/// <summary>
	///   Moves a job to another stage and gives its issue the label of whoever acts next. Once the move is saved, it
	///   says where the job went, its round and the note in a one-line comment on the issue; a comment GitHub refuses
	///   leaves the job moved, with <see cref="CommentWarning" /> set.
	/// </summary>
	/// <remarks>
	///   A move to Rejected ends the issue on GitHub too, once the job is saved and the comment posted. It posts the
	///   same comment on each open pull request on the job's branch whose head is in this repository and closes it,
	///   unmerged, with its branch left; a fork's, or one whose fork was deleted, is left open and uncommented. Then
	///   it closes the issue as <c>not_planned</c>. With <paramref name="replacedBy" />, which must be an open issue
	///   and is read before the labels change or the job is saved, the comment ends with
	///   <c>Replaced by #m.</c>, the replacement gets each open blocker of the issue it lacks, each open issue the issue
	///   blocks is blocked by the replacement instead, and the issue closes as <c>duplicate</c>. A call GitHub refuses
	///   never undoes the move: it's a line in <see cref="CommentWarning" />, and a link that didn't move leaves the
	///   issue open, since closing it would free what it blocks.
	/// </remarks>
	/// <param name="issue">The job's issue.</param>
	/// <param name="stage">The stage to move to.</param>
	/// <param name="note">
	///   Why, kept in the job's history. A move to Rejected needs one that isn't blank once made one line, as the
	///   comment shows it.
	/// </param>
	/// <param name="cancellationToken">Cancels a call to GitHub.</param>
	/// <param name="conflict">A move back to Build for a conflict with <c>main</c>, which keeps the round.</param>
	/// <param name="goAhead">
	///   The branch's head a person's go-ahead was given at, on the move from Escalated to Approve; it holds until the
	///   job escalates again. On a Workshop job whose Gate listed <c>protectedChanged</c>, it also records the id of the
	///   protected changes at that head, which the push and the go-ahead then check.
	/// </param>
	/// <param name="tests">
	///   A send-back for tests, from Review, Build or Approve to Spec, which keeps the round. It trusts the protected
	///   files the job's earlier move to Spec checked, and doesn't read <c>intake.json</c> again.
	/// </param>
	/// <param name="replacedBy">
	///   The issue that replaces this one, on a move to Rejected; any other move ignores it. It can't be the job's own,
	///   and it must be an open issue: not a closed one, and not a pull request.
	/// </param>
	/// <param name="widen">
	///   A widening, from Approve to Spec, for a leftover the approver ruled needs the spec changed. It keeps the round
	///   and, as a send-back for tests does, trusts only the protected files the job's earlier move to Spec checked.
	/// </param>
	/// <param name="extraRounds">
	///   Gives the job its extra Rounds, on a move to Build from Review or Approve or on a widening.
	/// </param>
	/// <param name="endGoAhead">
	///   Ends the go-ahead given before the move, on a move from Approve back to Build (<see cref="Job.MoveTo" />).
	/// </param>
	/// <returns>
	///   The moved job, or why it didn't move, with the job left as it was: <c>Job.NoteRequired</c>,
	///   <c>Job.ReplacedByInvalid</c>, <c>Job.ReplacedBySelf</c>, <c>Job.ReplacedByNotOpen</c> for a replacement that
	///   isn't an open issue, and GitHub's own error for one it can't read, among them. <c>Job.Stopped</c> refuses
	///   every move of a stopped job but one to Escalated or Rejected, and one a stop was saved under while it waited
	///   on GitHub, resumed since or not. <c>Job.MovedMeanwhile</c> refuses every move but one to Escalated or
	///   Rejected when another command moved the job meanwhile, with no stop: its Stage or its history differs from
	///   the first read's, and the issue then keeps the label of the Stage the job is at now. <c>Job.Busy</c> (a
	///   <c>job.lock</c> that never frees), <c>Job.LockDenied</c> (one that is a link or can't be opened for lack of
	///   permission), <c>JobFile.Unreadable</c> (a <c>job.json</c> that can't be read again) and
	///   <c>JobFile.Unwritable</c> (the job's folder, the ending round's or one above them is a link) refuse a move
	///   whose save can't be made. Each of the five, once the issue's label has changed, puts the Stage's own label back,
	///   with a line in <see cref="CommentWarning" /> when GitHub refuses that, and keeps the job's question.
	/// </returns>
	public async Task<Outcome<Job>> MoveAsync(
		int issue,
		JobStage stage,
		string? note,
		CancellationToken cancellationToken,
		bool conflict = false,
		string? goAhead = null,
		bool tests = false,
		int? replacedBy = null,
		bool widen = false,
		bool extraRounds = false,
		bool endGoAhead = false)
	{
		CommentWarning = null;
		Outcome<Job> loaded = folders.For(issue).ReadJob();
		if (loaded.Value is not Job job)
		{
			return loaded;
		}

		Outcome<Job> moved = job.MoveTo(
			stage, config.MaxBuildRounds, time.GetUtcNow(), note, conflict, goAhead, tests, widen, extraRounds,
			endGoAhead);
		if (moved.Value is not Job next)
		{
			return moved;
		}

		// The note is the reason the issue is closed with, so it must still say something as the comment shows it.
		int? replacement = next.Stage == JobStage.Rejected ? replacedBy : null;
		if (next.Stage == JobStage.Rejected && OneLine(note).Length == 0)
		{
			return Outcome<Job>.Fail(
				"Job.NoteRequired",
				string.Create(
					CultureInfo.InvariantCulture,
					$"Say why job {issue} is rejected, with --note: its issue is closed with that reason."));
		}

		if (replacement < 1)
		{
			return Outcome<Job>.Fail(
				"Job.ReplacedByInvalid",
				string.Create(
					CultureInfo.InvariantCulture,
					$"{replacement} is no issue number: name the issue that replaces issue {issue}."));
		}

		if (replacement == issue)
		{
			return Outcome<Job>.Fail(
				"Job.ReplacedBySelf",
				string.Create(CultureInfo.InvariantCulture, $"Issue {issue} can't replace itself: name the issue that does."));
		}

		// A closed issue blocks nothing, so the links moved onto one would free what this issue blocks: the replacement
		// must be an open issue, read before anything changes. A read that fails refuses the move with GitHub's error.
		if (replacement is int replacing)
		{
			Outcome<bool> open = await issues.IsOpenIssueAsync(replacing, cancellationToken).ConfigureAwait(false);
			if (open.ErrorCode is not null)
			{
				return Fail<Job>(open.ErrorCode, open.Message);
			}

			if (!open.Value)
			{
				return Outcome<Job>.Fail(
					"Job.ReplacedByNotOpen",
					string.Create(
						CultureInfo.InvariantCulture,
						$"#{replacing} isn't an open issue: only an open issue can replace issue {issue}."));
			}
		}

		// The Gate lets a Workshop job change the protected files intake listed, so only an author who could push them
		// may have them listed; an organisation's read-only members can't. The move records the list it checked, the
		// only one the Gate trusts, and, only for the record, whether the author can write: the Gate asks again before the
		// job adds a file. A send-back for tests, or a widening, is no second intake, so it checks nothing and carries
		// forward what the job's earlier move to Spec recorded: intake.json, which may have changed since, isn't read.
		JobFolder folder = folders.For(issue);
		Outcome<IssueAuthor>? unreadAuthor = null;
		if ((tests || widen) && next.Stage == JobStage.Spec && next.Track == JobTrack.Workshop)
		{
			if (job.LastSpec is JobEvent earlier)
			{
				JobEvent kept = next.History[^1] with
				{
					ProtectedFiles = earlier.ProtectedFiles,
					AuthorCanWrite = earlier.AuthorCanWrite,
				};
				next = next with { History = [.. next.History.SkipLast(1), kept] };
				moved = Outcome<Job>.Ok(next);
			}
		}
		else if (next.Stage == JobStage.Spec && next.Track == JobTrack.Workshop)
		{
			(Outcome<JobEvent> author, unreadAuthor) = await CheckAuthorAsync(
				folder, issue, next.History[^1], cancellationToken).ConfigureAwait(false);
			if (author.Value is not JobEvent recorded)
			{
				return Fail<Job>(author.ErrorCode, author.Message);
			}

			next = next with { History = [.. next.History.SkipLast(1), recorded] };
			moved = Outcome<Job>.Ok(next);
		}

		// A held job's go-ahead is on its protected changes as the person saw them.
		if (goAhead is not null && next.Track == JobTrack.Workshop
			&& folder.ReadGate().Value?.ProtectedChanged is { Count: > 0 })
		{
			Outcome<string> patch = await ReadProtectedPatchAsync(folder, next, goAhead, cancellationToken)
				.ConfigureAwait(false);
			if (patch.Value is not string id || id.Length == 0)
			{
				return Fail<Job>(
					patch.ErrorCode ?? "Gate.GitFailed",
					patch.Message ?? $"The branch has no protected changes at {goAhead} to give the go-ahead on.");
			}

			next = next with { History = [.. next.History.SkipLast(1), next.History[^1] with { ProtectedPatch = id }] };
			moved = Outcome<Job>.Ok(next);
		}

		// The labels change before the job is saved, so a failed GitHub call leaves the job where it was and the move
		// can simply be run again.
		Outcome<bool> labelled = await SyncLabelAsync(job.Stage, next.Stage, issue, cancellationToken)
			.ConfigureAwait(false);
		if (labelled.ErrorCode is not null)
		{
			return Fail<Job>(labelled.ErrorCode, labelled.Message);
		}

		// The job is read again under its lock, since a stop may have been saved during the calls above: it refuses
		// every move but one to Escalated or Rejected, and is kept in the file either way. So does a move another
		// command saved meanwhile, with no stop: this move was checked against a job that is no longer the one saved.
		// Each move back to Build ends a round: keep that round's answers before the next round's overwrite them, but
		// only once the move is sure to be saved. A conflict keeps the round, so its answers stay, and the round's next
		// reviews replace them.
		Job checkedMove = next;
		JobStage stageNow = job.Stage;
		Outcome<Job> saved = await SaveUnderLockAsync(
			issue,
			current =>
			{
				if (checkedMove.Stage is not (JobStage.Escalated or JobStage.Rejected) && StoppedSince(job, current))
				{
					return StoppedMeanwhile<Job>(issue);
				}

				if (checkedMove.Stage is not (JobStage.Escalated or JobStage.Rejected) && current.MovedSince(job))
				{
					stageNow = current.Stage;
					return MovedMeanwhile<Job>(issue, current.Stage);
				}

				if (checkedMove.Stage == JobStage.Build && checkedMove.Round > job.Round && job.Round > 0)
				{
					if (folders.Refusal<Job>(folder.RoundFolder(job.Round)) is Outcome<Job> linked)
					{
						return linked;
					}

					folder.ArchiveRound(job.Round);
				}

				return Outcome<Job>.Ok(checkedMove with { Stops = current.Stops });
			},
			cancellationToken).ConfigureAwait(false);
		if (saved.Value is null)
		{
			// The label already changed for a move that isn't saved, so the Stage's own goes back on: the Stage job.json
			// holds now, when another command moved the job meanwhile. The question stays.
			Outcome<bool> putBack = await SyncLabelAsync(next.Stage, stageNow, issue, cancellationToken)
				.ConfigureAwait(false);
			if (putBack.ErrorCode is not null)
			{
				Warn(job, "its issue's label wasn't put back", putBack);
			}

			return saved;
		}

		next = saved.Value;
		moved = saved;
		if (unreadAuthor is not null)
		{
			Warn(
				next,
				"its author's write access couldn't be read, so the Gate has to ask again before this job adds a "
				+ "protected file",
				unreadAuthor);
		}

		DeleteQuestion(next);
		string comment = MoveComment(job, next, note, conflict, goAhead, tests, widen, extraRounds)
			+ (replacement is int replacedWith
				? string.Create(CultureInfo.InvariantCulture, $" Replaced by #{replacedWith}.")
				: null);
		await CommentAsync(next, comment, cancellationToken).ConfigureAwait(false);
		if (next.Stage == JobStage.Rejected)
		{
			await EndIssueAsync(next, comment, replacement, cancellationToken).ConfigureAwait(false);
		}

		return moved;
	}

	// Ends a rejected job's issue on GitHub, after job.json holds it at Rejected: its open pull requests are commented
	// and closed, its links moved to the issue replacing it, and the issue closed last. Nothing here undoes the move, so
	// each call GitHub refuses becomes a line of the warning for the person to finish by hand.
	private async Task EndIssueAsync(Job job, string comment, int? replacedBy, CancellationToken cancellationToken)
	{
		await ClosePullRequestsAsync(job, comment, cancellationToken).ConfigureAwait(false);
		if (replacedBy is int replacement)
		{
			// A closed blocker blocks nothing, so closing the issue before its links moved would free what it blocks.
			Outcome<bool> linked = await MoveLinksAsync(job.Issue, replacement, cancellationToken).ConfigureAwait(false);
			if (linked.ErrorCode is not null)
			{
				Warn(
					job,
					string.Create(
						CultureInfo.InvariantCulture,
						$"its links weren't moved to #{replacement}, so its issue was left open"),
					linked);
				return;
			}
		}

		Outcome<bool> closed = await issues
			.CloseAsync(job.Issue, replacedBy is null ? NotPlanned : Duplicate, cancellationToken)
			.ConfigureAwait(false);
		if (closed.ErrorCode is not null)
		{
			Warn(job, "its issue wasn't closed", closed);
		}
	}

	// Each open pull request on the job's branch gets the move's comment and is closed, never merged; its branch stays
	// for the person, as clean.cs keeps a branch no pull request merged. A branch's name is anyone's to pick in a fork,
	// so only a pull request whose head is in this repository is the job's: any other is left open and uncommented.
	private async Task ClosePullRequestsAsync(Job job, string comment, CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<PullRequest>> listed = await pulls.ListOpenAsync(cancellationToken).ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<PullRequest> open)
		{
			Warn(job, "its open pull requests couldn't be listed", listed);
			return;
		}

		foreach (PullRequest pull in open.Where(pull => IsJobsPull(pull.InThisRepository, pull.Branch, job.Issue)))
		{
			string named = string.Create(CultureInfo.InvariantCulture, $"its pull request #{pull.Number}");

			// A pull request is an issue to GitHub, so the issue's comment call posts on it.
			Outcome<bool> commented = await issues.CommentAsync(pull.Number, comment, cancellationToken)
				.ConfigureAwait(false);
			if (commented.ErrorCode is not null)
			{
				Warn(job, named + " wasn't commented", commented);
			}

			Outcome<bool> closed = await pulls.CloseAsync(pull.Number, cancellationToken).ConfigureAwait(false);
			if (closed.ErrorCode is not null)
			{
				Warn(job, named + " wasn't closed", closed);
			}
		}
	}

	// Gives the replacement each open blocker of the issue it lacks, then makes each open issue the issue blocks wait on
	// the replacement instead. The replacement is never made to block itself, and its own link to the issue is left: the
	// issue's close ends it. It stops at the first call GitHub refuses.
	private async Task<Outcome<bool>> MoveLinksAsync(int issue, int replacement, CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<LinkedIssue>> listed = await issues.ListBlockersAsync(issue, cancellationToken)
			.ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<LinkedIssue> blockers)
		{
			return Fail<bool>(listed.ErrorCode, listed.Message);
		}

		listed = await issues.ListBlockersAsync(replacement, cancellationToken).ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<LinkedIssue> has)
		{
			return Fail<bool>(listed.ErrorCode, listed.Message);
		}

		foreach (LinkedIssue blocker in blockers.Where(blocker =>
			blocker.Number != replacement && has.All(own => own.Number != blocker.Number)))
		{
			Outcome<bool> added = await issues.AddBlockerAsync(replacement, blocker.Id, cancellationToken)
				.ConfigureAwait(false);
			if (added.ErrorCode is not null)
			{
				return added;
			}
		}

		listed = await issues.ListBlockingAsync(issue, cancellationToken).ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<LinkedIssue> blocked)
		{
			return Fail<bool>(listed.ErrorCode, listed.Message);
		}

		List<LinkedIssue> waiting = [.. blocked.Where(waits => waits.Number != replacement)];
		if (waiting.Count == 0)
		{
			return Outcome<bool>.Ok(true);
		}

		listed = await issues.ListBlockingAsync(replacement, cancellationToken).ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<LinkedIssue> blocksAlready)
		{
			return Fail<bool>(listed.ErrorCode, listed.Message);
		}

		// A link names its blocker by GitHub's id, never by its number.
		Outcome<long> issueId = await issues.ReadIdAsync(issue, cancellationToken).ConfigureAwait(false);
		if (issueId.ErrorCode is not null)
		{
			return Fail<bool>(issueId.ErrorCode, issueId.Message);
		}

		Outcome<long> replacementId = await issues.ReadIdAsync(replacement, cancellationToken).ConfigureAwait(false);
		if (replacementId.ErrorCode is not null)
		{
			return Fail<bool>(replacementId.ErrorCode, replacementId.Message);
		}

		foreach (LinkedIssue waits in waiting)
		{
			// The new link goes on before the old one comes off, so a failure between the two never leaves the issue
			// waiting on neither.
			if (blocksAlready.All(own => own.Number != waits.Number))
			{
				Outcome<bool> added = await issues.AddBlockerAsync(waits.Number, replacementId.Value, cancellationToken)
					.ConfigureAwait(false);
				if (added.ErrorCode is not null)
				{
					return added;
				}
			}

			Outcome<bool> removed = await issues.RemoveBlockerAsync(waits.Number, issueId.Value, cancellationToken)
				.ConfigureAwait(false);
			if (removed.ErrorCode is not null)
			{
				return removed;
			}
		}

		return Outcome<bool>.Ok(true);
	}

	// The job is where it was put whatever happens to its question, so one that can't be deleted is only a warning.
	private void DeleteQuestion(Job job)
	{
		Outcome<bool> deleted = folders.For(job.Issue).DeleteQuestion();
		if (deleted.ErrorCode is not null)
		{
			Warn(job, "its question.json wasn't deleted", deleted);
		}
	}

	// A sync comments each job it ends, and a rejection makes several calls, so a warning joins the earlier ones of the
	// same call.
	private void Warn<T>(Job job, string what, Outcome<T> failed)
	{
		CommentWarning = Join(
			CommentWarning,
			string.Create(
				CultureInfo.InvariantCulture,
				$"Job {job.Issue} is at {job.Stage}, but {what}: {failed.ErrorCode}: {failed.Message}"));
	}

	/// <summary>
	///   Lists the issues labelled for the Workshop, oldest first, each with the job it already has.
	/// </summary>
	/// <param name="cancellationToken">Cancels the call to GitHub.</param>
	/// <returns>The queue, or GitHub's failure.</returns>
	public async Task<Outcome<IReadOnlyList<QueueEntry>>> QueueAsync(CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<QueuedIssue>> queued =
			await issues.ListQueuedAsync(config.Labels.Queue, cancellationToken).ConfigureAwait(false);
		if (queued.Value is not IReadOnlyList<QueuedIssue> queue)
		{
			return Fail<IReadOnlyList<QueueEntry>>(queued.ErrorCode, queued.Message);
		}

		Dictionary<int, Job> jobs = folders.ListJobs().ToDictionary(job => job.Issue);
		return Outcome<IReadOnlyList<QueueEntry>>.Ok(
			[.. queue.Select(issue =>
				new QueueEntry(issue, jobs.GetValueOrDefault(issue.Number), WaitsForMilestone(issue)))]);
	}

	/// <summary>
	///   Starts a job for the oldest queued issue that has none, isn't blocked, carries no label in
	///   <c>labels.exclusive</c> and names no path in <c>protectedPaths</c> in its title or body, while fewer jobs than
	///   the concurrency are active, and swaps the issue's queue label for the in-progress one. Once the job is saved, it
	///   says so in a comment on the issue, as <see cref="StartAsync" /> does.
	/// </summary>
	/// <param name="cancellationToken">Cancels a call to GitHub.</param>
	/// <returns>
	///   The new job, or <c>Queue.Full</c>, <c>Queue.Empty</c>, <c>JobFile.Unwritable</c> when the new job's folder, or
	///   one between the repository root and it, is a link, or GitHub's failure, with no job started. A linked folder is
	///   refused before GitHub changes.
	/// </returns>
	public async Task<Outcome<Job>> NextAsync(CancellationToken cancellationToken)
	{
		CommentWarning = null;
		if (folders.Refusal<Job>(folders.Root) is Outcome<Job> linked)
		{
			return linked;
		}

		IReadOnlyList<Job> jobs = folders.ListJobs();
		int active = jobs.Count(job => job.IsActive);
		if (active >= config.Concurrency)
		{
			return Outcome<Job>.Fail(
				"Queue.Full",
				string.Create(CultureInfo.InvariantCulture, $"{active} job(s) active; concurrency is {config.Concurrency}."));
		}

		Outcome<IReadOnlyList<QueuedIssue>> queued =
			await issues.ListQueuedAsync(config.Labels.Queue, cancellationToken).ConfigureAwait(false);
		if (queued.Value is not IReadOnlyList<QueuedIssue> queue)
		{
			return Fail<Job>(queued.ErrorCode, queued.Message);
		}

		Dictionary<int, Job> started = jobs.ToDictionary(job => job.Issue);
		IReadOnlyList<string> exclusive = config.Labels.ExcludedLabels;
		List<QueuedIssue> unstarted = [.. queue.Where(issue => !started.ContainsKey(issue.Number))];
		int skipped = unstarted.RemoveAll(issue => issue.Carries(exclusive));
		// A blocked issue counts as blocked, as `queue` shows it, whatever its milestone.
		int withoutMilestone = unstarted.RemoveAll(issue => !issue.IsBlocked && WaitsForMilestone(issue));

		// An issue that names a protected path is intake's to judge: it accepts the protected files a trusted author names.
		if (unstarted.FirstOrDefault(issue => !issue.IsBlocked) is not QueuedIssue oldest)
		{
			return Outcome<Job>.Fail(
				"Queue.Empty", EmptyQueueMessage(queue, started, unstarted.Count, skipped, withoutMilestone));
		}

		if (folders.Refusal<Job>(folders.For(oldest.Number).Path) is Outcome<Job> linkedJob)
		{
			return linkedJob;
		}

		// Added before the queue label is removed, so a failure between the two never leaves the issue with neither. No
		// job is saved until both succeed, so `next` can simply be run again.
		Outcome<bool> claimed = await issues.AddLabelAsync(oldest.Number, config.Labels.InProgress, cancellationToken)
			.ConfigureAwait(false);
		if (claimed.ErrorCode is null)
		{
			claimed = await issues.RemoveLabelAsync(oldest.Number, config.Labels.Queue, cancellationToken)
				.ConfigureAwait(false);
		}

		if (claimed.ErrorCode is not null)
		{
			return Fail<Job>(claimed.ErrorCode, claimed.Message);
		}

		Job job = Job.Start(oldest.Number, oldest.Title);
		Save(job);
		await CommentAsync(job, StartComment(job), cancellationToken).ConfigureAwait(false);
		return Outcome<Job>.Ok(job);
	}

	/// <summary>
	///   Squash-merges an approved job's one open pull request, pinned to the commit given, the one its reviewers saw,
	///   and only once a <c>--merge</c> run of the Gate passed at that commit and didn't hold it for a person's review,
	///   the pull request and its branch are at
	///   it and every check run on it finished green, then moves the job to Merged and clears its label. Only a pull
	///   request whose head is in this repository counts as the job's: a fork's on a branch named for the job is
	///   neither merged nor counted. Once
	///   the job is saved, it says so in a comment on the issue, naming the pull request; a comment GitHub refuses leaves
	///   the job merged, with <see cref="CommentWarning" /> set.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="head">The full commit to merge.</param>
	/// <param name="cancellationToken">Cancels a call to GitHub.</param>
	/// <returns>
	///   The merge, or why it didn't happen, with the job left at Approve: <c>Job.IllegalMove</c>,
	///   <c>Merge.GateNotPassed</c> (no <c>gate.json</c> that passed, one a run without <c>--merge</c> passed, or one
	///   held for a person's review, whatever its head) and <c>Merge.HeadMoved</c> (one a <c>--merge</c> run passed,
	///   and didn't hold, at another commit), both before GitHub is called; <c>Merge.HeadMoved</c> again for a pull
	///   request at another
	///   commit, before its checks are read or a draft is marked ready; <c>Job.MovedMeanwhile</c> for a job another
	///   command moved while the checks were read; <c>Merge.NoPullRequest</c>, <c>Merge.AmbiguousPullRequest</c>,
	///   <c>Merge.HeadNotCurrent</c>,
	///   <c>Merge.NoChecks</c>, <c>Merge.ChecksPending</c>, <c>Merge.ChecksFailed</c> or GitHub's failure;
	///   <c>Job.Stopped</c> for a job its person stopped, before the merge or while it read the checks, resumed since or
	///   not; <c>Job.NoGoAhead</c> for one stopped earlier with no go-ahead since; and <c>JobFile.Unreadable</c> for a
	///   <c>job.json</c> that can't be read right before the squash-merge. A save that can't be made after the
	///   squash-merge fails with <c>Job.Busy</c>, <c>Job.LockDenied</c>, <c>JobFile.Unreadable</c> or
	///   <c>JobFile.Unwritable</c> (a linked folder) and leaves the pull request merged: the message names it,
	///   and <c>job.cs sync</c> ends the job.
	/// </returns>
	public async Task<Outcome<MergeResult>> MergeAsync(int issue, string head, CancellationToken cancellationToken)
	{
		CommentWarning = null;
		Outcome<Job> loaded = folders.For(issue).ReadJob();
		if (loaded.Value is not Job job)
		{
			return Fail<MergeResult>(loaded.ErrorCode, loaded.Message);
		}

		// Only an approved job may merge; checking the move first keeps every other job away from GitHub. A stopped job,
		// and one resumed with no go-ahead since, is told so: what it needs isn't a move.
		Outcome<Job> allowed = job.MoveTo(JobStage.Merged, config.MaxBuildRounds, time.GetUtcNow(), null);
		if (allowed.ErrorCode is "Job.Stopped" or "Job.NoGoAhead")
		{
			return Fail<MergeResult>(allowed.ErrorCode, allowed.Message);
		}

		if (allowed.Value is null)
		{
			return Outcome<MergeResult>.Fail("Job.IllegalMove", $"Job {issue} is at {job.Stage}; only an approved job merges.");
		}

		// The Gate's word is on one commit: without its pass at the commit given, GitHub isn't asked anything. Only
		// the merge gate runs the slow tier, so a pass of a run without --merge counts as none, whatever its head. So
		// does a held one: it pushed nothing, and its protected changes still wait for a person.
		if (folders.For(issue).ReadGate().Value is not { Passed: true, Merge: true, Held: false } gate)
		{
			return Outcome<MergeResult>.Fail(
				"Merge.GateNotPassed",
				string.Create(
					CultureInfo.InvariantCulture,
					$"Job {issue} has no gate.json that a --merge run passed and didn't hold for a person's review, so ")
				+ $"{head} isn't merged: run the merge gate at it first, after a person's go-ahead when it's held.");
		}

		if (gate.Head != head)
		{
			return Outcome<MergeResult>.Fail(
				"Merge.HeadMoved",
				string.Create(
					CultureInfo.InvariantCulture,
					$"Job {issue}'s gate.json passed at {gate.Head}, not at {head}, the commit to merge."));
		}

		Outcome<PullRequest> found = await FindMergeablePullAsync(issue, head, cancellationToken).ConfigureAwait(false);
		if (found.Value is not PullRequest pull)
		{
			return Fail<MergeResult>(found.ErrorCode, found.Message);
		}

		if (pull.Draft)
		{
			Outcome<bool> ready = await pulls.MarkReadyAsync(pull.Number, cancellationToken).ConfigureAwait(false);
			if (ready.ErrorCode is not null)
			{
				return Fail<MergeResult>(ready.ErrorCode, ready.Message);
			}
		}

		// The last look at the mark, right before the merge that can't be taken back: a stop saved while the checks were
		// read refuses it, resumed since or not, and a job.json that can't be read may hold one.
		Outcome<Job> again = folders.For(issue).ReadJob();
		if (again.Value is not Job latest)
		{
			return Fail<MergeResult>(again.ErrorCode, again.Message);
		}

		if (StoppedSince(job, latest))
		{
			return StoppedMeanwhile<MergeResult>(issue);
		}

		// Nor is a job another command moved meanwhile, with no stop, the one this merge was asked for.
		if (latest.MovedSince(job))
		{
			return MovedMeanwhile<MergeResult>(issue, latest.Stage);
		}

		// Pinned to the commit given, never to a head read again: GitHub refuses the merge when the branch left it.
		Outcome<bool> merged = await pulls.SquashMergeAsync(pull.Number, head, cancellationToken).ConfigureAwait(false);
		if (merged.ErrorCode is not null)
		{
			return Fail<MergeResult>(merged.ErrorCode, merged.Message);
		}

		string note = string.Create(CultureInfo.InvariantCulture, $"Squash-merged PR #{pull.Number}");

		// The move was checked above, before anything reached GitHub. A stop saved during the merge call is kept, though
		// it came too late to hold the merge.
		Job merging = job.MoveTo(JobStage.Merged, config.MaxBuildRounds, time.GetUtcNow(), note).Value!;
		Outcome<Job> saved = await SaveUnderLockAsync(
			issue, current => Outcome<Job>.Ok(merging with { Stops = current.Stops }), cancellationToken)
			.ConfigureAwait(false);
		if (saved.Value is not Job done)
		{
			// GitHub has merged it, so nothing here can be run again: job.cs sync ends the job from GitHub's word.
			return Outcome<MergeResult>.Fail(
				saved.ErrorCode ?? "JobFile.Unreadable",
				string.Create(
					CultureInfo.InvariantCulture,
					$"PR #{pull.Number} is merged, but job.json wasn't updated ({saved.Message}): "
					+ $"run job.cs sync to end job {issue}."));
		}

		DeleteQuestion(done);
		await CommentAsync(done, MergedComment(job, done, pull.Number), cancellationToken).ConfigureAwait(false);

		// The pull request is merged whatever happens to the label, so a failure here is only reported.
		Outcome<bool> cleared = await issues.RemoveLabelAsync(issue, config.Labels.InProgress, cancellationToken)
			.ConfigureAwait(false);
		string? warning = cleared.ErrorCode is null
			? null
			: $"Merged, but {config.Labels.InProgress} is still on the issue: {cleared.Message}";
		string? costWarning = await WriteCostAsync(issue, cancellationToken).ConfigureAwait(false);
		return Outcome<MergeResult>.Ok(new MergeResult(done, pull, Join(warning, costWarning), FreeSlots()));
	}

	/// <summary>
	///   Opens the draft pull request of a job's branch, the one its worktree is on, unless the branch already has one
	///   open, and gives it the issue's milestone. A 5xx from GitHub may still have opened one, so each retry looks for
	///   an open pull request on the branch first, and never opens a second.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="title">The pull request's title.</param>
	/// <param name="body">The pull request's body.</param>
	/// <param name="cancellationToken">Cancels a call to GitHub, or a wait before a retry.</param>
	/// <returns>
	///   The pull request, and whether this call opened it; or <c>Job.NotFound</c>, <c>JobFile.Unreadable</c>,
	///   <c>Job.NoBranch</c>, <c>PullRequest.NotJobBranch</c>, <c>PullRequest.MilestoneNotSet</c> (the pull request is
	///   open, so running it again only sets the milestone), <c>GitHub.ServerError</c> after the last try, or GitHub's
	///   failure.
	/// </returns>
	public async Task<Outcome<OpenedPull>> OpenPullRequestAsync(
		int issue, string title, string body, CancellationToken cancellationToken)
	{
		JobFolder folder = folders.For(issue);
		Outcome<Job> loaded = folder.ReadJob();
		if (loaded.Value is null)
		{
			return Fail<OpenedPull>(loaded.ErrorCode, loaded.Message);
		}

		if (branches is null)
		{
			return Outcome<OpenedPull>.Fail("Job.NoBranch", "No reader for the worktree's branch was given.");
		}

		Outcome<string> read = await branches.ReadAsync(folder.Worktree, cancellationToken).ConfigureAwait(false);
		if (read.Value is not string branch)
		{
			return Fail<OpenedPull>(read.ErrorCode, read.Message);
		}

		if (!IsJobBranch(branch, issue))
		{
			return Outcome<OpenedPull>.Fail(
				"PullRequest.NotJobBranch",
				string.Create(
					CultureInfo.InvariantCulture,
					$"{folder.Worktree} is on {branch}, not a branch of job {issue} (feature/{issue}-* or fix/{issue}-*)."));
		}

		Outcome<OpenedPull> opened = await OpenOnceAsync(branch, title, body, cancellationToken).ConfigureAwait(false);
		if (opened.Value is not OpenedPull pull)
		{
			return opened;
		}

		// Kept before the milestone step: the pull request is open either way, so the board can name it. The job is read
		// again, since a move saved during the calls to GitHub must not be undone; one that can't be read keeps no number.
		// It's written under the job's lock, and one that never frees, or can't be opened for lack of permission, keeps
		// no number either: the answer is the pull request all the same, and its milestone is still set.
		await SaveUnderLockAsync(
			issue, current => Outcome<Job>.Ok(current with { PullRequest = pull.Number }), cancellationToken)
			.ConfigureAwait(false);

		Outcome<int> milestone = await issues.ReadMilestoneAsync(issue, cancellationToken).ConfigureAwait(false);
		Outcome<bool> set = milestone.Value switch
		{
			0 when milestone.ErrorCode is null => Outcome<bool>.Ok(true),
			int number when milestone.ErrorCode is null =>
				await pulls.SetMilestoneAsync(pull.Number, number, cancellationToken).ConfigureAwait(false),
			_ => Outcome<bool>.Fail(milestone.ErrorCode ?? "GitHub.Failed", milestone.Message ?? string.Empty),
		};
		return set.ErrorCode is null
			? opened
			: Outcome<OpenedPull>.Fail(
				"PullRequest.MilestoneNotSet",
				string.Create(
					CultureInfo.InvariantCulture,
					$"PR {pull.Number} is open, but it has no milestone yet: {set.ErrorCode}: {set.Message}"));
	}

	// Opens the branch's pull request unless one is open, retrying a 5xx after a wait and a fresh look for one it opened.
	private async Task<Outcome<OpenedPull>> OpenOnceAsync(
		string branch, string title, string body, CancellationToken cancellationToken)
	{
		Outcome<int?> open = await FindOpenAsync(branch, cancellationToken).ConfigureAwait(false);
		if (open.ErrorCode is not null)
		{
			return Fail<OpenedPull>(open.ErrorCode, open.Message);
		}

		if (open.Value is int existing)
		{
			return Outcome<OpenedPull>.Ok(new OpenedPull(existing, Created: false));
		}

		Func<TimeSpan, CancellationToken, Task> wait = delay ?? Task.Delay;
		for (int tried = 0; ; tried++)
		{
			Outcome<int> created = await pulls.CreateDraftAsync(branch, title, body, cancellationToken).ConfigureAwait(false);
			if (created.ErrorCode is null)
			{
				return Outcome<OpenedPull>.Ok(new OpenedPull(created.Value, Created: true));
			}

			// Only a 5xx may have opened one, so a first failure that isn't one ends it; a later one, such as GitHub's 422
			// for a second pull request on the branch, may only mean an earlier try opened it.
			bool serverError = created.ErrorCode == "GitHub.ServerError";
			if (!serverError && tried == 0)
			{
				return Fail<OpenedPull>(created.ErrorCode, created.Message);
			}

			bool retry = serverError && tried < s_retryWaits.Length;
			if (retry)
			{
				await wait(s_retryWaits[tried], cancellationToken).ConfigureAwait(false);
			}

			open = await FindOpenAsync(branch, cancellationToken).ConfigureAwait(false);
			if (open.ErrorCode is not null)
			{
				return Fail<OpenedPull>(open.ErrorCode, open.Message);
			}

			if (open.Value is int opened)
			{
				return Outcome<OpenedPull>.Ok(new OpenedPull(opened, Created: true));
			}

			if (!retry)
			{
				return serverError ? GaveUp(created, tried) : Fail<OpenedPull>(created.ErrorCode, created.Message);
			}
		}
	}

	private static Outcome<OpenedPull> GaveUp(Outcome<int> created, int tried)
	{
		return Outcome<OpenedPull>.Fail(
			"GitHub.ServerError",
			string.Create(
				CultureInfo.InvariantCulture, $"No pull request was opened after {tried + 1} tries: {created.Message}"));
	}

	private async Task<Outcome<int?>> FindOpenAsync(string branch, CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<BranchPull>> listed =
			await pulls.ListForBranchAsync(branch, cancellationToken).ConfigureAwait(false);
		return listed.Value is IReadOnlyList<BranchPull> onBranch
			? Outcome<int?>.Ok(onBranch.FirstOrDefault(pull => pull.Open)?.Number)
			: Fail<int?>(listed.ErrorCode, listed.Message);
	}

	/// <summary>
	///   Ends each active job whose pull request a person merged on GitHub: one on the job's branch, merged after the job
	///   started, with none still open on it. Only pull requests whose head is in this repository count, merged or open:
	///   a fork's on a branch named for the job neither ends the job nor keeps it waiting. Once such a job is saved, it
	///   says so in a comment on the issue, naming the pull request; a comment GitHub refuses leaves the job ended, with
	///   its warning added to <see cref="CommentWarning" />.
	/// </summary>
	/// <param name="cancellationToken">Cancels a call to GitHub.</param>
	/// <returns>
	///   The jobs it ended, and the failure that stopped it, if one did. A job it couldn't end is left as it was, for the
	///   next run. A job whose save can't be made stops the sync with <c>Job.Busy</c> (a <c>job.lock</c> that never
	///   frees), <c>Job.LockDenied</c> (one that is a link or can't be opened for lack of permission),
	///   <c>JobFile.Unreadable</c> or <c>JobFile.Unwritable</c> (a linked folder): it isn't listed as ended and stays at
	///   its Stage for the next run, with the label the sync removed left off, since its pull request is merged.
	/// </returns>
	public async Task<SyncResult> SyncAsync(CancellationToken cancellationToken)
	{
		CommentWarning = null;

		// A job with no history is still at intake and has no branch.
		List<Job> waiting = [.. folders.ListJobs().Where(job => job.IsActive && job.History.Count > 0)];
		List<EndedJob> ended = [];
		if (waiting.Count == 0)
		{
			return new SyncResult(ended, null, null, FreeSlots());
		}

		Outcome<IReadOnlyList<PullRequest>> listedOpen = await pulls.ListOpenAsync(cancellationToken).ConfigureAwait(false);
		if (listedOpen.Value is not IReadOnlyList<PullRequest> open)
		{
			return Stopped(ended, listedOpen.ErrorCode, listedOpen.Message);
		}

		Outcome<IReadOnlyList<MergedPull>> listedMerged =
			await pulls.ListMergedAsync(cancellationToken).ConfigureAwait(false);
		if (listedMerged.Value is not IReadOnlyList<MergedPull> merged)
		{
			return Stopped(ended, listedMerged.ErrorCode, listedMerged.Message);
		}

		foreach (Job job in waiting)
		{
			if (open.Any(pull => IsJobsPull(pull.InThisRepository, pull.Branch, job.Issue))
				|| merged.FirstOrDefault(pull =>
						IsJobsPull(pull.InThisRepository, pull.Branch, job.Issue) && pull.MergedAt > job.History[0].At)
					is not MergedPull done)
			{
				continue;
			}

			// The label goes before the job is saved, so a failed GitHub call leaves the job for the next run.
			Outcome<bool> cleared = await SyncLabelAsync(job.Stage, JobStage.Merged, job.Issue, cancellationToken)
				.ConfigureAwait(false);
			if (cleared.ErrorCode is not null)
			{
				return Stopped(ended, cleared.ErrorCode, cleared.Message);
			}

			string note = string.Create(CultureInfo.InvariantCulture, $"PR #{done.Number} was merged outside job.cs");
			Job ending = job.RecordMerge(time.GetUtcNow(), note);

			// A stop saved meanwhile is kept, and a job that can't be saved is left for the next run: its pull request
			// is merged, so the label stays off.
			Outcome<Job> saved = await SaveUnderLockAsync(
				job.Issue, current => Outcome<Job>.Ok(ending with { Stops = current.Stops }), cancellationToken)
				.ConfigureAwait(false);
			if (saved.Value is not Job recorded)
			{
				return Stopped(ended, saved.ErrorCode, saved.Message);
			}

			DeleteQuestion(recorded);
			await CommentAsync(recorded, MergedComment(job, recorded, done.Number), cancellationToken).ConfigureAwait(false);
			string? costWarning = await WriteCostAsync(job.Issue, cancellationToken).ConfigureAwait(false);
			ended.Add(new EndedJob(recorded, done.Number, costWarning));
		}

		return new SyncResult(ended, null, null, FreeSlots());
	}

	// The job is merged whatever happens to its cost, so a failure to price it is only reported.
	private async Task<string?> WriteCostAsync(int issue, CancellationToken cancellationToken)
	{
		if (costs is null)
		{
			return null;
		}

		Outcome<JobCost> written = await costs.WriteAsync(issue, cancellationToken).ConfigureAwait(false);
		return written.ErrorCode is null
			? null
			: $"Merged, but its cost.json wasn't written: {written.ErrorCode}: {written.Message}";
	}

	private static string? Join(string? first, string? second)
	{
		return first is null ? second : second is null ? first : first + Environment.NewLine + second;
	}

	// The job's one open pull request, once it is at the commit to merge, shows its branch's head and every check run
	// on that head finished green. A fork's pull request on a branch named for the job isn't the job's, so it's passed
	// over before any is counted.
	private async Task<Outcome<PullRequest>> FindMergeablePullAsync(
		int issue, string head, CancellationToken cancellationToken)
	{
		Outcome<IReadOnlyList<PullRequest>> listed = await pulls.ListOpenAsync(cancellationToken).ConfigureAwait(false);
		if (listed.Value is not IReadOnlyList<PullRequest> open)
		{
			return Fail<PullRequest>(listed.ErrorCode, listed.Message);
		}

		List<PullRequest> mine = [.. open.Where(pull => IsJobsPull(pull.InThisRepository, pull.Branch, issue))];
		if (mine is not [PullRequest pull])
		{
			return mine.Count == 0
				? Outcome<PullRequest>.Fail("Merge.NoPullRequest", $"No open pull request is on a branch of job {issue}.")
				: Outcome<PullRequest>.Fail(
					"Merge.AmbiguousPullRequest", $"{mine.Count} open pull requests are on branches of job {issue}.");
		}

		// Before the branch or a check is read, and before a draft is marked ready: only the commit given merges.
		if (pull.HeadSha != head)
		{
			return Outcome<PullRequest>.Fail(
				"Merge.HeadMoved",
				$"PR {pull.Number} is at {pull.HeadSha}, not at {head}, the commit to merge.");
		}

		// Just after a push GitHub can still show the pull request's old head, whose checks are green.
		Outcome<string> read = await pulls.GetBranchHeadAsync(pull.Branch, cancellationToken).ConfigureAwait(false);
		if (read.Value is not string branchHead)
		{
			return Fail<PullRequest>(read.ErrorCode, read.Message);
		}

		if (branchHead != pull.HeadSha)
		{
			return Outcome<PullRequest>.Fail(
				"Merge.HeadNotCurrent",
				$"PR {pull.Number} still shows {pull.HeadSha}, but {pull.Branch} is at {branchHead}.");
		}

		Outcome<IReadOnlyList<CheckRun>> checks =
			await pulls.ListCheckRunsAsync(pull.HeadSha, cancellationToken).ConfigureAwait(false);
		if (checks.Value is not IReadOnlyList<CheckRun> runs)
		{
			return Fail<PullRequest>(checks.ErrorCode, checks.Message);
		}

		return JudgeChecks(runs, pull) is (string code, string message)
			? Outcome<PullRequest>.Fail(code, message)
			: Outcome<PullRequest>.Ok(pull);
	}

	private async Task<Outcome<bool>> SyncLabelAsync(
		JobStage from, JobStage to, int issue, CancellationToken cancellationToken)
	{
		string? leaving = StageLabel(from);
		string? entering = StageLabel(to);
		if (leaving == entering)
		{
			return Outcome<bool>.Ok(true);
		}

		if (leaving is not null)
		{
			Outcome<bool> removed = await issues.RemoveLabelAsync(issue, leaving, cancellationToken).ConfigureAwait(false);
			if (removed.ErrorCode is not null)
			{
				return removed;
			}
		}

		return entering is null
			? Outcome<bool>.Ok(true)
			: await issues.AddLabelAsync(issue, entering, cancellationToken).ConfigureAwait(false);
	}

	// The label that tells people who has the issue: the Workshop, its author or a person. A finished job has none.
	private string? StageLabel(JobStage stage)
	{
		return stage switch
		{
			JobStage.NeedsInfo => config.Labels.NeedsInfo,
			JobStage.Escalated => config.Labels.NeedsHuman,
			JobStage.Rejected or JobStage.Merged or JobStage.Delivered => null,
			_ => config.Labels.InProgress,
		};
	}

	// Where queue.requireMilestone is set, an issue without a milestone waits for one.
	private bool WaitsForMilestone(QueuedIssue issue) => config.QueueRules.RequireMilestone && !issue.HasMilestone;

	// An issue gets one job, ever, so a queued issue that already has one is never picked up; say so, or a person who
	// labels a rejected issue again sees an empty queue and no reason.
	private string EmptyQueueMessage(
		IReadOnlyList<QueuedIssue> queue,
		Dictionary<int, Job> started,
		int blocked,
		int skipped,
		int withoutMilestone)
	{
		List<Job> withJob = [.. queue.Where(issue => started.ContainsKey(issue.Number)).Select(issue => started[issue.Number])];
		string message = string.Create(
			CultureInfo.InvariantCulture,
			$"No open issue labelled {config.Labels.Queue} is ready for a job; {blocked} blocked");
		if (skipped > 0)
		{
			message += string.Create(
				CultureInfo.InvariantCulture,
				$"; {skipped} skipped for carrying {string.Join(" or ", config.Labels.ExcludedLabels)}");
		}

		if (withoutMilestone > 0)
		{
			message += string.Create(
				CultureInfo.InvariantCulture,
				$"; {withoutMilestone} waiting for a milestone (queue.requireMilestone), which its pull request takes");
		}

		if (withJob.Count > 0)
		{
			string named = string.Join(
				", ",
				withJob.Select(job => string.Create(CultureInfo.InvariantCulture, $"#{job.Issue} {job.Stage}")));
			string verb = withJob.Count == 1 ? "has" : "have";
			message += string.Create(CultureInfo.InvariantCulture, $"; {withJob.Count} already {verb} a job ({named})");
			if (withJob.Any(job => job.Stage is JobStage.Rejected or JobStage.Merged or JobStage.Delivered))
			{
				message += ": an issue gets one job, so once its job has ended, file it again as a new issue";
			}
		}

		return message + ".";
	}

	// The one rule for whose pull request is a job's, for merge, sync and the move to Rejected. A fork can give a branch
	// any name, so the branch alone never makes a pull request the job's: its head must be in this repository too.
	private static bool IsJobsPull(bool inThisRepository, string branch, int issue)
	{
		return inThisRepository && IsJobBranch(branch, issue);
	}

	private static bool IsJobBranch(string branch, int issue)
	{
		string number = issue.ToString(CultureInfo.InvariantCulture);
		return branch.StartsWith($"feature/{number}-", StringComparison.Ordinal)
			|| branch.StartsWith($"fix/{number}-", StringComparison.Ordinal);
	}

	// A merge rests on GitHub's checks as well as the local gate, so every check's newest runs must have finished green
	// (CheckRuns.Judge).
	private static (string Code, string Message)? JudgeChecks(IReadOnlyList<CheckRun> listed, PullRequest pull)
	{
		return ChecksRefusal(CheckRuns.Judge(listed), pull);
	}

	// Only Passed lets a merge through: a state this doesn't name refuses it, so a new one can't merge unseen.
	internal static (string Code, string Message)? ChecksRefusal(ChecksVerdict verdict, PullRequest pull)
	{
		return verdict.State switch
		{
			ChecksState.Passed => null,
			ChecksState.None => ("Merge.NoChecks", $"No check has run on {pull.HeadSha} (PR #{pull.Number}) yet."),
			ChecksState.Pending =>
				("Merge.ChecksPending", $"Still running on PR #{pull.Number}: {string.Join(", ", verdict.Names)}."),
			ChecksState.Failed =>
				("Merge.ChecksFailed", $"Failed on PR #{pull.Number}: {string.Join(", ", verdict.Names)}."),
			_ => ("Merge.ChecksUnknown", $"The checks on PR #{pull.Number} are in a state the merge doesn't know."),
		};
	}

	// A failure from GitHub or the job's folder, passed on with its code. One with no code is GitHub's: the folder always
	// gives one.
	private static Outcome<T> Fail<T>(string? errorCode, string? message)
	{
		return Outcome<T>.Fail(errorCode ?? "GitHub.Failed", message ?? string.Empty);
	}

	// A sync that stops part-way may already have ended jobs, so the slots are counted from the jobs as they are now.
	private SyncResult Stopped(List<EndedJob> ended, string? errorCode, string? message)
	{
		return new SyncResult(ended, errorCode ?? "GitHub.Failed", message ?? string.Empty, FreeSlots());
	}

	// How many more jobs may start, counted from the jobs as they're saved now. It's counted after a merge or sync
	// already changed GitHub and the job, so a job.json it can't read reports no slot rather than throwing.
	private int FreeSlots()
	{
		try
		{
			return Math.Max(0, config.Concurrency - folders.ListJobs().Count(job => job.IsActive));
		}
		catch (InvalidDataException)
		{
			return 0;
		}
	}

	private Outcome<AgentAnswerFile> WriteAnswer(int issue, string role, string answer)
	{
		JobFolder folder = folders.For(issue);
		if (folders.Refusal<AgentAnswerFile>(folder.Path) is Outcome<AgentAnswerFile> linked)
		{
			return linked;
		}

		Outcome<Job> job = folder.ReadJob();
		if (job.Value is null)
		{
			return Outcome<AgentAnswerFile>.Fail(job.ErrorCode!, job.Message!); // A failed outcome always has both.
		}

		Outcome<AgentAnswerFile> read = AgentAnswer.Read(answer, issue, role, job.Value.Round);
		if (read.Value is AgentAnswerFile file)
		{
			folder.WriteAnswer(file);
		}

		return read;
	}

	private static Outcome<string> SavedName(Outcome<AgentAnswerFile> written)
	{
		return written.Value is AgentAnswerFile file
			? Outcome<string>.Ok(file.FileName)
			: Outcome<string>.Fail(written.ErrorCode!, written.Message!); // A failed outcome always has both.
	}

	private TestLessons Lessons()
	{
		return new TestLessons(folders, time, delay ?? Task.Delay);
	}

	private void Save(Job job)
	{
		folders.For(job.Issue).WriteJob(job);
	}

	// Saves an existing job: takes its lock, reads job.json again and writes what the change makes of it, so a stop
	// another command saved meanwhile is seen and kept. The lock, job.lock in the job's folder, is held only for that
	// file work, never during a call to GitHub, and the operating system frees it when its holder ends. A refused
	// change, a job that can't be read again, a lock that never frees (Job.Busy) and one that is a link or can't be
	// opened for lack of permission (Job.LockDenied, refused at once, since waiting changes neither) write nothing. So
	// does a job's folder that is a link, or in one (JobFile.Unwritable, refused at once before the lock is made). Once
	// the job is saved, a job that moved, merged, ended or resumed has its question deleted by the caller, so the board
	// stops showing it.
	private async Task<Outcome<Job>> SaveUnderLockAsync(
		int issue, Func<Job, Outcome<Job>> change, CancellationToken cancellationToken)
	{
		JobFolder folder = folders.For(issue);
		if (folders.Refusal<Job>(folder.Path) is Outcome<Job> linked)
		{
			return linked;
		}

		string path = Path.Combine(folder.Path, "job.lock");
		FileStream? held;
		try
		{
			held = await TakeLockAsync(path, cancellationToken).ConfigureAwait(false);
		}
		catch (UnauthorizedAccessException) when (JobJson.IsLink(path))
		{
			return Outcome<Job>.Fail(
				"Job.LockDenied",
				string.Create(
					CultureInfo.InvariantCulture,
					$"Job {issue}'s job.lock isn't opened, so job.json wasn't written: {WorktreeGit.Shown(path)} is a link, ")
				+ "so remove it, then run it again.");
		}
		catch (UnauthorizedAccessException)
		{
			return Outcome<Job>.Fail(
				"Job.LockDenied",
				string.Create(
					CultureInfo.InvariantCulture,
					$"Job {issue}'s job.lock can't be opened, since permission to it is missing, so job.json wasn't "
					+ $"written: give {path} back to the user that runs job.cs."));
		}

		if (held is null)
		{
			return Outcome<Job>.Fail(
				"Job.Busy",
				string.Create(
					CultureInfo.InvariantCulture,
					$"Job {issue}'s job.lock stayed held by another command, so job.json wasn't written: run it again."));
		}

		await using (held.ConfigureAwait(false))
		{
			Outcome<Job> current = folder.ReadJob();
			if (current.Value is not Job job)
			{
				return current;
			}

			Outcome<Job> changed = change(job);
			if (changed.Value is Job next)
			{
				folder.WriteJob(next);
			}

			return changed;
		}
	}

	// Opens the job's lock for this command alone, trying again while another holds it; null when it never frees. A
	// lock that is a link, or that can't be opened for lack of permission, isn't a busy one and never frees by waiting,
	// so its UnauthorizedAccessException, which is no IOException, leaves at once: SaveUnderLockAsync turns it into
	// Job.LockDenied, so the caller still undoes or reports what it did on GitHub.
	private async Task<FileStream?> TakeLockAsync(string path, CancellationToken cancellationToken)
	{
		Func<TimeSpan, CancellationToken, Task> wait = delay ?? Task.Delay;
		for (int waits = 0; ; waits++)
		{
			try
			{
				return JobJson.OpenLock(path);
			}
			catch (IOException) when (waits < LockWaits)
			{
				await wait(s_lockWait, cancellationToken).ConfigureAwait(false);
			}
			catch (IOException)
			{
				return null;
			}
		}
	}

	// Whether the job as it's saved now is stopped, or holds a stop the command's first read didn't: a new stop counts
	// even when a resume has lifted it since, as the person stopped what this command was doing.
	private static bool StoppedSince(Job first, Job current)
	{
		return current.IsStopped || (current.Stops?.Count ?? 0) > (first.Stops?.Count ?? 0);
	}

	private static Outcome<T> StoppedMeanwhile<T>(int issue)
	{
		return Outcome<T>.Fail(
			"Job.Stopped",
			string.Create(
				CultureInfo.InvariantCulture,
				$"Job {issue} was stopped while the command ran, so nothing was saved: run it again once the job goes on."));
	}

	private static Outcome<T> MovedMeanwhile<T>(int issue, JobStage now)
	{
		return Outcome<T>.Fail(
			"Job.MovedMeanwhile",
			MovedMessage(issue, now));
	}

	private static string MovedMessage(int issue, JobStage now)
	{
		return string.Create(
				CultureInfo.InvariantCulture,
				$"Job {issue} was moved by another command while this one ran, and is at {now} now, so nothing was ")
			+ "saved: look at the job, and run the command again if it still applies.";
	}

	// Posted only once the job is saved, so the issue never shows a start or move that didn't happen. A comment GitHub
	// refuses is a warning and isn't tried again: the job's own record is job.json, and the comment only mirrors it.
	private async Task CommentAsync(Job job, string body, CancellationToken cancellationToken)
	{
		Outcome<bool> commented = await issues.CommentAsync(job.Issue, body, cancellationToken).ConfigureAwait(false);
		if (commented.ErrorCode is not null)
		{
			Warn(job, "its issue wasn't commented", commented);
		}
	}

	// Only the stages, the round and the pull request's number: with no code span, GitHub links `#<pr>`.
	private static string MergedComment(Job from, Job to, int pullRequest)
	{
		return string.Create(
			CultureInfo.InvariantCulture, $"Workshop: {from.Stage} → {to.Stage}, Round {to.Round}: PR #{pullRequest}.");
	}

	private static string StartComment(Job job)
	{
		return string.Create(
			CultureInfo.InvariantCulture, $"Workshop: {job.Stage} (Round {job.Round}, {job.Track} track).");
	}

	// One line, and nothing from the job's files: the move, the round, the go-ahead's short head and the note.
	private static string MoveComment(
		Job from, Job to, string? note, bool conflict, string? goAhead, bool tests, bool widen, bool extraRounds)
	{
		string how = goAhead is not null
			? $" at {goAhead[..ShortHeadLength]}"
			: conflict ? " (conflict, Round kept)"
			: tests ? " (tests, Round kept)"
			: widen && extraRounds ? " (widening, extra Rounds)"
			: widen ? " (widening, Round kept)"
			: extraRounds ? " (extra Rounds)" : string.Empty;
		string line = OneLine(note);
		string why = line.Length == 0 ? string.Empty : ": " + CodeSpan(line);
		return string.Create(
			CultureInfo.InvariantCulture, $"Workshop: {from.Stage} → {to.Stage}{how}, Round {to.Round}{why}.");
	}

	// A note comes from whoever ran the move, and GitHub renders the comment as Markdown. A newline or a line or
	// paragraph separator in it would turn the comment into more than its one line, and a hidden character would
	// reorder or hide what it says, so each becomes a space (HiddenText). A note that's blank after that is no note.
	private static string OneLine(string? note)
	{
		if (string.IsNullOrWhiteSpace(note))
		{
			return string.Empty;
		}

		StringBuilder builder = new(note.Length);
		foreach (Rune rune in note.EnumerateRunes())
		{
			if (HiddenText.BreaksOrHides(rune))
			{
				builder.Append(' ');
			}
			else
			{
				builder.Append(rune);
			}
		}

		string line = builder.ToString();
		return string.IsNullOrWhiteSpace(line) ? string.Empty : line;
	}

	// The note as an inline code span, so an @name in it pings nobody and a #12 links nothing. The fence is one
	// backtick longer than the note's longest run of them, so no run in the note closes it, and a note that starts or
	// ends with a backtick is padded with a space on each side, which keeps that backtick out of the fence.
	private static string CodeSpan(string line)
	{
		int longest = 0;
		int run = 0;
		foreach (char character in line)
		{
			run = character == '`' ? run + 1 : 0;
			longest = Math.Max(longest, run);
		}

		string fence = new('`', longest + 1);
		string padding = line[0] == '`' || line[^1] == '`' ? " " : string.Empty;
		return fence + padding + line + padding + fence;
	}
}
