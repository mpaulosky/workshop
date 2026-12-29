// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Jobs;

/// <summary>
///   The commands of <c>factory/bin/job.cs</c>: parses each one, asks the <see cref="Pipeline" />, and prints what it
///   answers.
/// </summary>
/// <param name="pipeline">Where every decision about a job is made.</param>
/// <param name="output">Where results go.</param>
/// <param name="error">Where refusals, warnings and usage go.</param>
/// <param name="input">
///   Where <c>answer</c> reads an agent's answer, <c>research</c> the questions and <c>ask</c> the question for the
///   person; standard input when none is given.
/// </param>
/// <param name="stalls">
///   What tells <c>list</c> which jobs are stalled, so it prints <c>stalled?</c> after their Stage; with none it marks
///   none.
/// </param>
public sealed class JobCli(
	Pipeline pipeline, TextWriter output, TextWriter error, TextReader? input = null, StallCheck? stalls = null)
{
	private const int Succeeded = 0;
	private const int Refused = 1;
	private const int BadArguments = 2;

	private const string Usage = """
		usage: job new <issue> <title> [--manual]
		       job move <issue> <stage> [--note <text>]
		       job move <issue> build --conflict [--note <text>]
		       job move <issue> spec --tests [--note <text>]
		       job move <issue> spec --widen [--note <text>]
		       job move <issue> build --extra-rounds [--note <text>]
		       job move <issue> spec --widen --extra-rounds [--note <text>]
		       job move <issue> build --end-go-ahead [--note <text>]
		       job move <issue> build --conflict --end-go-ahead [--note <text>]
		       job move <issue> build --extra-rounds --end-go-ahead [--note <text>]
		       job move <issue> delivered --note <text>
		       job move <issue> rejected --note <text> [--replaced-by <issue>]
		       job move <issue> approve --go-ahead <head> [--note <text>]
		       job go-ahead <issue>
		       job stop <issue> --note <text>
		       job resume <issue> --note <text>
		       job show <issue>
		       job list
		       job queue
		       job next
		       job merge <issue> --head <commit>
		       job sync
		       job pr <issue> --title <title> --body-file <file>
		       job answer <issue> <role>    (the answer on stdin; role: intake, spec-review, approver, code,
		                                    security, ux, ui)
		       job lessons
		       job lessons --remove <text>
		       job files
		       job research <issue>    (the questions on stdin)
		       job ask <issue>    (the question on stdin)
		       job turn take <issue>
		       job turn release <issue> [--force]
		       job turn show
		""";

	/// <summary>
	///   Runs one command.
	/// </summary>
	/// <param name="args">The command and its arguments.</param>
	/// <param name="cancellationToken">Cancels a call to GitHub.</param>
	/// <returns>0 when it succeeded, 1 when it was refused, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		return args switch
		{
			["new", string issue, string title] when TryParseIssue(issue, out int number) =>
				PrintJob(await pipeline.StartAsync(number, title, cancellationToken).ConfigureAwait(false), _ => null),
			["new", string issue, string title, "--manual"] when TryParseIssue(issue, out int number) =>
				PrintJob(
					await pipeline.StartAsync(number, title, cancellationToken, JobTrack.Manual).ConfigureAwait(false),
					_ => null),
			["move", string issue, string stage] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, stage, null, cancellationToken).ConfigureAwait(false),
			["move", string issue, string stage, "--note", string note] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, stage, note, cancellationToken).ConfigureAwait(false),
			["move", string issue, "build", "--conflict"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", null, cancellationToken, conflict: true).ConfigureAwait(false),
			["move", string issue, "build", "--conflict", "--note", string note] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", note, cancellationToken, conflict: true).ConfigureAwait(false),
			["move", string issue, "spec", "--tests"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "spec", null, cancellationToken, tests: true).ConfigureAwait(false),
			["move", string issue, "spec", "--tests", "--note", string note] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "spec", note, cancellationToken, tests: true).ConfigureAwait(false),
			["move", string issue, "spec", "--widen"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "spec", null, cancellationToken, widen: true).ConfigureAwait(false),
			["move", string issue, "spec", "--widen", "--note", string note] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "spec", note, cancellationToken, widen: true).ConfigureAwait(false),
			["move", string issue, "build", "--extra-rounds"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", null, cancellationToken, extraRounds: true).ConfigureAwait(false),
			["move", string issue, "build", "--extra-rounds", "--note", string note]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", note, cancellationToken, extraRounds: true).ConfigureAwait(false),
			["move", string issue, "spec", "--widen", "--extra-rounds"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "spec", null, cancellationToken, widen: true, extraRounds: true)
					.ConfigureAwait(false),
			["move", string issue, "spec", "--widen", "--extra-rounds", "--note", string note]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "spec", note, cancellationToken, widen: true, extraRounds: true)
					.ConfigureAwait(false),
			["move", string issue, "build", "--end-go-ahead"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", null, cancellationToken, endGoAhead: true).ConfigureAwait(false),
			["move", string issue, "build", "--end-go-ahead", "--note", string note]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", note, cancellationToken, endGoAhead: true).ConfigureAwait(false),
			["move", string issue, "build", "--conflict", "--end-go-ahead"] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", null, cancellationToken, conflict: true, endGoAhead: true)
					.ConfigureAwait(false),
			["move", string issue, "build", "--conflict", "--end-go-ahead", "--note", string note]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", note, cancellationToken, conflict: true, endGoAhead: true)
					.ConfigureAwait(false),
			["move", string issue, "build", "--extra-rounds", "--end-go-ahead"]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", null, cancellationToken, extraRounds: true, endGoAhead: true)
					.ConfigureAwait(false),
			["move", string issue, "build", "--extra-rounds", "--end-go-ahead", "--note", string note]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "build", note, cancellationToken, extraRounds: true, endGoAhead: true)
					.ConfigureAwait(false),
			["move", string issue, "approve", "--go-ahead", string head] when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "approve", null, cancellationToken, goAhead: head).ConfigureAwait(false),
			["move", string issue, "approve", "--go-ahead", string head, "--note", string note]
				when TryParseIssue(issue, out int number) =>
				await MoveAsync(number, "approve", note, cancellationToken, goAhead: head).ConfigureAwait(false),
			["move", string issue, "rejected", "--note", string note, "--replaced-by", string replacement]
				when TryParseIssue(issue, out int number) && TryParseIssue(replacement, out int replacedBy) =>
				await MoveAsync(number, "rejected", note, cancellationToken, replacedBy: replacedBy).ConfigureAwait(false),
			["go-ahead", string issue] when TryParseIssue(issue, out int number) =>
				Print(
					await pipeline.FindGoAheadAsync(number, cancellationToken).ConfigureAwait(false),
					goAhead => string.Create(
						CultureInfo.InvariantCulture, $"HOLDS {goAhead.GoAhead} {goAhead.At:O} {goAhead.Note}").TrimEnd()),
			["stop", string issue, "--note", string note] when TryParseIssue(issue, out int number) =>
				Print(
					await pipeline.StopAsync(number, note, cancellationToken).ConfigureAwait(false),
					job => string.Create(CultureInfo.InvariantCulture, $"STOPPED {job.Issue} at {job.Stage}")),
			["resume", string issue, "--note", string note] when TryParseIssue(issue, out int number) =>
				PrintJob(
					await pipeline.ResumeAsync(number, note, cancellationToken).ConfigureAwait(false),
					job => string.Create(CultureInfo.InvariantCulture, $"RESUMED {job.Issue} at {job.Stage}")),
			["show", string issue] when TryParseIssue(issue, out int number) =>
				Print(pipeline.Find(number), job => JsonSerializer.Serialize(job, WorkshopJson.Default.Job)),
			["list"] => Print(Outcome<IReadOnlyList<Job>>.Ok(pipeline.List()), ListLines),
			["queue"] => Print(await pipeline.QueueAsync(cancellationToken).ConfigureAwait(false), QueueLines),
			["next"] => PrintJob(
				await pipeline.NextAsync(cancellationToken).ConfigureAwait(false),
				job => job.Issue.ToString(CultureInfo.InvariantCulture)),
			["merge", string issue, "--head", string head] when TryParseIssue(issue, out int number) && Job.IsCommit(head) =>
				PrintMerge(await pipeline.MergeAsync(number, head, cancellationToken).ConfigureAwait(false)),
			["answer", string issue, string role] when TryParseIssue(issue, out int number) =>
				await AnswerAsync(number, role, cancellationToken).ConfigureAwait(false),
			["lessons"] => Print(pipeline.ListLessons(), LessonLines),
			["lessons", "--remove", string text] =>
				Print(
					await pipeline.RemoveLessonAsync(text, cancellationToken).ConfigureAwait(false),
					removed => $"REMOVED {removed}"),
			["files"] => PrintFiles(await pipeline.ListFilesToReadAsync(cancellationToken).ConfigureAwait(false)),
			["research", string issue] when TryParseIssue(issue, out int number) =>
				Print(
					pipeline.SaveResearch(
						number, await (input ?? Console.In).ReadToEndAsync(cancellationToken).ConfigureAwait(false)),
					file => $"SAVED {file}"),
			["ask", string issue] when TryParseIssue(issue, out int number) =>
				Print(
					pipeline.SaveQuestion(
						number, await (input ?? Console.In).ReadToEndAsync(cancellationToken).ConfigureAwait(false)),
					file => $"SAVED {file}"),
			["turn", "take", string issue] when TryParseIssue(issue, out int number) =>
				Print(pipeline.TakeTurn(number), holder => $"TAKEN {holder.Issue}"),
			["turn", "release", string issue] when TryParseIssue(issue, out int number) =>
				PrintRelease(pipeline.ReleaseTurn(number, force: false)),
			["turn", "release", string issue, "--force"] when TryParseIssue(issue, out int number) =>
				PrintRelease(pipeline.ReleaseTurn(number, force: true)),
			["turn", "show"] => PrintTurn(pipeline.ShowTurn()),
			["sync"] => PrintSync(await pipeline.SyncAsync(cancellationToken).ConfigureAwait(false)),
			["pr", string issue, "--title", string title, "--body-file", string bodyFile]
				when TryParseIssue(issue, out int number) =>
				await OpenPullRequestAsync(number, title, bodyFile, cancellationToken).ConfigureAwait(false),
			_ => PrintUsage(),
		};
	}

	private static bool TryParseIssue(string text, out int issue)
	{
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out issue) && issue > 0;
	}

	private async Task<int> MoveAsync(
		int issue,
		string stageName,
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
		// Enum.TryParse also accepts numbers, which would let "3" name a stage.
		if (!Enum.TryParse(stageName, ignoreCase: true, out JobStage stage) || char.IsDigit(stageName[0]))
		{
			return Refuse("Job.UnknownStage", $"There's no stage called '{stageName}'.");
		}

		return PrintJob(
			await pipeline.MoveAsync(
				issue, stage, note, cancellationToken, conflict, goAhead, tests, replacedBy, widen, extraRounds, endGoAhead)
				.ConfigureAwait(false),
			_ => null);
	}

	private async Task<int> AnswerAsync(int issue, string role, CancellationToken cancellationToken)
	{
		string answer = await (input ?? Console.In).ReadToEndAsync(cancellationToken).ConfigureAwait(false);
		Outcome<string> saved =
			await pipeline.SaveAnswerAsync(issue, role, answer, cancellationToken).ConfigureAwait(false);
		PrintLessonsWarning();
		return Print(saved, file => $"SAVED {file}");
	}

	private async Task<int> OpenPullRequestAsync(
		int issue, string title, string bodyFile, CancellationToken cancellationToken)
	{
		string body;
		try
		{
			body = await File.ReadAllTextAsync(bodyFile, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
		{
			return Refuse("Job.BodyUnreadable", exception.Message);
		}

		return Print(
			await pipeline.OpenPullRequestAsync(issue, title, body, cancellationToken).ConfigureAwait(false),
			pull => string.Create(
				CultureInfo.InvariantCulture, $"{(pull.Created ? "OPENED" : "EXISTS")} {pull.Number}"));
	}

	private string? ListLines(IReadOnlyList<Job> jobs)
	{
		return Lines(jobs.Select(job =>
		{
			// A stopped job waits on its person, so it's never asked whether it stalled.
			string stage = job.IsStopped ? $"{job.Stage} stopped"
				: stalls?.IsStalled(job) == true ? $"{job.Stage} stalled?"
				: job.Stage.ToString();
			return string.Create(
				CultureInfo.InvariantCulture, $"{job.Issue}\t{stage}\t{job.Round}\t{job.Track}\t{job.Title}");
		}));
	}

	private static string? LessonLines(IReadOnlyList<TestLesson> lessons)
	{
		return Lines(lessons.Select(lesson =>
			string.Create(CultureInfo.InvariantCulture, $"{lesson.Jobs.Count}\t{lesson.Text}"))) ?? "No test lessons.";
	}

	private static string? QueueLines(IReadOnlyList<QueueEntry> queue)
	{
		return Lines(queue.Select(entry =>
		{
			QueuedIssue issue = entry.Issue;
			string status = entry.Job?.Stage.ToString()
				?? (issue.IsBlocked ? "blocked" : entry.NeedsMilestone ? "no milestone" : "waiting");
			return string.Create(CultureInfo.InvariantCulture, $"{issue.Number}\t{status}\t{issue.Title}");
		}));
	}

	// A freed slot sends the orchestrator to fill it before it works another job.
	private static IEnumerable<string> NextLine(int freeSlots)
	{
		if (freeSlots > 0)
		{
			yield return string.Create(
				CultureInfo.InvariantCulture,
				$"NEXT: {freeSlots} {(freeSlots == 1 ? "slot" : "slots")} free; run job.cs next (step 1.4)");
		}
	}

	private static string? Lines(IEnumerable<string> lines)
	{
		List<string> all = [.. lines];
		return all.Count == 0 ? null : string.Join(Environment.NewLine, all);
	}

	private int PrintMerge(Outcome<MergeResult> outcome)
	{
		if (outcome.Value?.Warning is string warning)
		{
			error.WriteLine(warning);
		}

		PrintCommentWarning();
		return Print(outcome, merge => Lines(
		[
			string.Create(
				CultureInfo.InvariantCulture,
				$"MERGED {merge.Job.Issue} PR {merge.PullRequest.Number} at {merge.PullRequest.HeadSha}"),
			.. NextLine(merge.FreeSlots),
		]));
	}

	// A sync that stops part-way has already ended some jobs, so those are printed before the refusal.
	private int PrintSync(SyncResult result)
	{
		foreach (EndedJob ended in result.Ended)
		{
			output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"MERGED {ended.Job.Issue} PR {ended.PullRequest}"));
			if (ended.Warning is string warning)
			{
				error.WriteLine(warning);
			}
		}

		// One line for the whole sync, and only when it ended a job: a slot that was already free isn't news.
		if (result.Ended.Count > 0)
		{
			foreach (string line in NextLine(result.FreeSlots))
			{
				output.WriteLine(line);
			}
		}

		PrintCommentWarning();
		return result.ErrorCode is null ? Succeeded : Refuse(result.ErrorCode, result.Message ?? string.Empty);
	}

	// Print reads a refusal from a missing value, which an int never is, so a release is judged by its code. A forced
	// release that found no holder it could read has no job to name.
	private int PrintRelease(Outcome<int> outcome)
	{
		if (outcome.ErrorCode is string code)
		{
			return Refuse(code, outcome.Message ?? string.Empty);
		}

		output.WriteLine(
			outcome.Value > 0 ? string.Create(CultureInfo.InvariantCulture, $"RELEASED {outcome.Value}") : "RELEASED");
		return Succeeded;
	}

	private int PrintTurn(Outcome<TurnHolder?> outcome)
	{
		if (outcome.ErrorCode is string code)
		{
			return Refuse(code, outcome.Message ?? string.Empty);
		}

		output.WriteLine(
			outcome.Value is TurnHolder holder
				? string.Create(CultureInfo.InvariantCulture, $"HELD {holder.Issue} {holder.Since:O}")
				: "FREE");
		return Succeeded;
	}

	// Each line on stdout goes into an agent's prompt as a path, so an empty list prints nothing. A refusal can carry
	// GitHub's own words, line breaks included, and stays one line.
	private int PrintFiles(Outcome<IReadOnlyList<string>> outcome)
	{
		return outcome.ErrorCode is string code
			? Refuse(code, WorktreeGit.Shown(outcome.Message ?? string.Empty))
			: Print(outcome, Lines);
	}

	private int PrintJob(Outcome<Job> outcome, Func<Job, string?> format)
	{
		PrintCommentWarning();
		return Print(outcome, format);
	}

	// A start, move, merge or sync whose comment GitHub refused still stands, and so does a rejection whose issue or pull
	// request GitHub wouldn't close or whose links it wouldn't move, and any move, resume, merge or sync that couldn't
	// delete the job's question, so it's a warning and the exit code doesn't change.
	private void PrintCommentWarning()
	{
		if (pipeline.CommentWarning is string warning)
		{
			error.WriteLine(warning);
		}
	}

	// A review whose test lessons couldn't be saved is saved all the same, so that's a warning, and the exit code
	// doesn't change.
	private void PrintLessonsWarning()
	{
		if (pipeline.LessonsWarning is string warning)
		{
			error.WriteLine(warning);
		}
	}

	private int Print<T>(Outcome<T> outcome, Func<T, string?> format)
	{
		if (outcome.Value is not T value)
		{
			return Refuse(outcome.ErrorCode ?? "Job.Unknown", outcome.Message ?? string.Empty);
		}

		if (format(value) is string text)
		{
			output.WriteLine(text);
		}

		return Succeeded;
	}

	private int Refuse(string errorCode, string message)
	{
		error.WriteLine($"{errorCode}: {message}");
		return Refused;
	}

	private int PrintUsage()
	{
		error.WriteLine(Usage);
		return BadArguments;
	}
}
