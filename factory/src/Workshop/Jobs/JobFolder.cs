// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFolder.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

using Workshop.Ci;
using Workshop.Costs;
using Workshop.Gates;
using Workshop.Routing;
using Workshop.Shots;

namespace Workshop.Jobs;

/// <summary>
///   One job's folder, <c>factory/jobs/&lt;issue&gt;/</c>, and its worktree. It knows each file's name and schema: a file
///   the scripts read back is read typed, and comes back as <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>, naming
///   it, when it isn't there or isn't what it should be. <c>spec.md</c> and <c>build.md</c> are read as text, and the
///   logs and the shots are paths only.
/// </summary>
public sealed class JobFolder
{
	/// <summary>
	///   The name of the file a job's checked research questions are saved as.
	/// </summary>
	public const string ResearchQuestionsFile = "research-questions.json";

	/// <summary>
	///   The name of the file the question a job waits on its person with is saved as.
	/// </summary>
	public const string QuestionFile = "question.json";

	private const string ReviewPrefix = "review-";

	private readonly JobFolders _folders;

	internal JobFolder(int issue, JobFolders folders)
	{
		string name = issue.ToString(CultureInfo.InvariantCulture);
		_folders = folders;
		Issue = issue;
		Path = System.IO.Path.Combine(folders.Root, name);
		Worktree = System.IO.Path.Combine(folders.WorktreesFolder, name);
	}

	/// <summary>
	///   Gets the job's issue number.
	/// </summary>
	public int Issue { get; }

	/// <summary>
	///   Gets the folder, <c>factory/jobs/&lt;issue&gt;</c>.
	/// </summary>
	public string Path { get; }

	/// <summary>
	///   Gets the job's worktree, <c>.worktrees/&lt;issue&gt;</c>, where the builder commits.
	/// </summary>
	public string Worktree { get; }

	/// <summary>
	///   Gets the folder <c>shoot.cs</c> fills for the UI reviewer.
	/// </summary>
	public string ShotsFolder => System.IO.Path.Combine(Path, "shots");

	/// <summary>
	///   Gets the gate's log of its last run.
	/// </summary>
	public string GateLogPath => System.IO.Path.Combine(Path, "gate.log");

	/// <summary>
	///   Gets the gate's copy of the checks' own summary of its last run.
	/// </summary>
	public string GateSummaryPath => System.IO.Path.Combine(Path, "gate.md");

	private string JobPath => System.IO.Path.Combine(Path, "job.json");

	private string IntakePath => System.IO.Path.Combine(Path, "intake.json");

	private string GatePath => System.IO.Path.Combine(Path, "gate.json");

	/// <summary>
	///   <c>factory/jobs/&lt;issue&gt;/gates/</c>: a copy of every gate run, each in a folder numbered from 1, so a later
	///   run never hides why an earlier one failed.
	/// </summary>
	public string GateRunsFolder => System.IO.Path.Combine(Path, "gates");

	private string RoutePath => System.IO.Path.Combine(Path, "route.json");

	private string ApprovalPath => System.IO.Path.Combine(Path, "approval.json");

	private string CostPath => System.IO.Path.Combine(Path, "cost.json");

	private string ShotsPath => System.IO.Path.Combine(ShotsFolder, "shots.json");

	private string QuestionPath => System.IO.Path.Combine(Path, QuestionFile);

	/// <summary>
	///   Reads the job.
	/// </summary>
	/// <returns>The job, <c>Job.NotFound</c> before <c>job.cs new</c>, or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<Job> ReadJob()
	{
		return File.Exists(JobPath)
			? JobJson.Read(JobPath, WorkshopJson.Default.Job)
			: Outcome<Job>.Fail("Job.NotFound", $"There's no job for issue {Issue}.");
	}

	/// <summary>
	///   Writes the job, replacing <c>job.json</c> whole so a reader never sees half of it.
	/// </summary>
	/// <param name="job">The job, which must be this folder's.</param>
	/// <exception cref="ArgumentException">The job is another issue's.</exception>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteJob(Job job)
	{
		ArgumentNullException.ThrowIfNull(job);
		if (job.Issue != Issue)
		{
			throw new ArgumentException($"Job {job.Issue} doesn't belong in the folder of issue {Issue}.", nameof(job));
		}

		_folders.Write(JobPath, job, WorkshopJson.Default.Job);
	}

	/// <summary>
	///   Gives the SHA-256 of <c>intake.json</c>'s bytes, which the Gate records so it can tell when a pass judged by an
	///   older intake can't be reused.
	/// </summary>
	/// <returns>
	///   Its lowercase hex, or <see langword="null" /> when there's no <c>intake.json</c>, or none that is a plain file:
	///   a named pipe in its place is never waited on.
	/// </returns>
	public string? IntakeFingerprint()
	{
		return IntakeFingerprint(null);
	}

	// afterLook runs between the look that judged the file and its read.
	internal string? IntakeFingerprint(Action? afterLook)
	{
		return JobJson.ReadIfPlain(IntakePath, path => JobJson.ReadPlainBytes(path, afterLook)) is byte[] bytes
			? Convert.ToHexStringLower(SHA256.HashData(bytes))
			: null;
	}

	/// <summary>
	///   Reads what intake decided. A value intake didn't settle (no kind, a risk or surface it doesn't name) reads as
	///   <see langword="null" />, so each caller decides what an unsettled value means; a list with any such surface reads
	///   as no list, since a misspelled surface must never drop the review it asks for.
	/// </summary>
	/// <returns>The intake, or <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<Intake> ReadIntake()
	{
		Outcome<IntakeFile> read = JobJson.Read(IntakePath, WorkshopJson.Default.IntakeFile);
		if (read.Value is not IntakeFile file)
		{
			return Outcome<Intake>.Fail(read.ErrorCode!, read.Message!); // A failed outcome always has both.
		}

		List<Surface>? surfaces = file.Surfaces is null ? null : [];
		foreach (string? name in file.Surfaces ?? [])
		{
			if (!TryParse(name, out Surface surface))
			{
				surfaces = null;
				break;
			}

			surfaces!.Add(surface); // Set above whenever the file lists surfaces.
		}

		// A blank entry names no file, so it allows none.
		string[] protectedFiles = [.. (file.ProtectedFiles ?? []).OfType<string>().Where(path => path.Length > 0)];
		return Outcome<Intake>.Ok(new Intake(
			JobKinds.Parse(file.Kind), TryParse(file.Risk, out Risk risk) ? risk : null, surfaces, protectedFiles));
	}

	/// <summary>
	///   Saves an agent's checked answer under its file name. A new <c>intake.json</c> first moves the one already there
	///   to <c>intake-&lt;k&gt;.json</c>, with <c>k</c> the next free number from 1, so every intake answer is kept.
	/// </summary>
	/// <param name="answer">The answer, from <see cref="AgentAnswer.Read" />.</param>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteAnswer(AgentAnswerFile answer)
	{
		ArgumentNullException.ThrowIfNull(answer);
		_folders.RequireFolder(Path);
		Directory.CreateDirectory(Path);
		string path = System.IO.Path.Combine(Path, answer.FileName);

		// The earlier intake moves only once the new one is written, so a failed write leaves it where it was.
		JobJson.WriteText(path, answer.Json, path == IntakePath ? KeepIntake : null);
	}

	private void KeepIntake()
	{
		if (!File.Exists(IntakePath))
		{
			return;
		}

		int k = 1;
		while (File.Exists(System.IO.Path.Combine(Path, $"intake-{k}.json")))
		{
			k++;
		}

		File.Move(IntakePath, System.IO.Path.Combine(Path, $"intake-{k}.json"));
	}

	/// <summary>
	///   Saves the questions <see cref="ResearchQuestions.Read" /> checked as <c>research-questions.json</c>, replacing
	///   the file whole: the typed records, never the text they were read from.
	/// </summary>
	/// <param name="questions">The checked questions.</param>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteResearchQuestions(ResearchQuestionSet questions)
	{
		ArgumentNullException.ThrowIfNull(questions);
		_folders.Write(
			System.IO.Path.Combine(Path, ResearchQuestionsFile), questions, WorkshopJson.Default.ResearchQuestionSet);
	}

	/// <summary>
	///   Reads the questions the spec-writer asked the researcher, <c>research-questions.json</c>.
	/// </summary>
	/// <returns>The questions, or <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<ResearchQuestionSet> ReadResearchQuestions()
	{
		return JobJson.Read(System.IO.Path.Combine(Path, ResearchQuestionsFile), WorkshopJson.Default.ResearchQuestionSet);
	}

	/// <summary>
	///   Says when the research questions were saved, so questions from before the job's latest move to Spec aren't read
	///   as this visit's.
	/// </summary>
	/// <returns>When <c>research-questions.json</c> was last written, in UTC, or null when there's none.</returns>
	public DateTimeOffset? ResearchWrittenAt()
	{
		string questions = System.IO.Path.Combine(Path, ResearchQuestionsFile);
		return File.Exists(questions) ? WrittenAt(questions) : null;
	}

	/// <summary>
	///   Saves the question <see cref="JobQuestion.Read" /> checked as <c>question.json</c>, replacing the file whole:
	///   the typed record, never the text it was read from. The question the file already holds is left untouched, so one
	///   asked again in the same words keeps the time it was first asked. A file that opens but isn't a valid question is
	///   replaced; one that can't be opened, a folder in its place or anything else that isn't a plain file, such as a
	///   named pipe or a link to one, is left as it is, and never waited on. So is an empty one its user may not write,
	///   which can't be told from a named pipe. Nothing is read or written when the job's folder, or one between the
	///   repository root and it, is a link.
	/// </summary>
	/// <param name="question">The checked question.</param>
	/// <returns>Whether it's saved, or <c>JobFile.Unwritable</c>, with nothing written.</returns>
	public Outcome<bool> WriteQuestion(JobQuestion question)
	{
		ArgumentNullException.ThrowIfNull(question);
		Outcome<bool> folder = _folders.CheckFolder(Path);
		if (folder.ErrorCode is not null)
		{
			return folder;
		}

		try
		{
			// Opened first, whatever it holds: a move over a file that can't be opened would still replace it.
			string? held = System.IO.Path.Exists(QuestionPath) ? JobJson.ReadPlainText(QuestionPath) : null;
			if (held is null || !question.Equals(JobQuestion.Read(held).Value))
			{
				JobJson.Write(QuestionPath, question, WorkshopJson.Default.JobQuestion);
			}

			return Outcome<bool>.Ok(true);
		}
		catch (Exception exception) when (IsFileFailure(exception))
		{
			return Outcome<bool>.Fail(JobJson.Unwritable, $"{QuestionPath} can't be written: {exception.Message}");
		}
	}

	/// <summary>
	///   Reads the question the job waits on its person with, <c>question.json</c>, checking it as <c>job.cs ask</c>
	///   did: agents can write the job's folder, so the file may not be what was saved.
	/// </summary>
	/// <returns>
	///   The question, or <c>JobFile.Missing</c>, or <c>JobFile.Unreadable</c> when it isn't a valid question, can't be
	///   opened, is a folder or isn't a plain file, such as a named pipe or a link to one, which is never waited on.
	/// </returns>
	public Outcome<JobQuestion> ReadQuestion()
	{
		if (!System.IO.Path.Exists(QuestionPath))
		{
			return Outcome<JobQuestion>.Fail(JobJson.Missing, $"There's no {QuestionPath}.");
		}

		try
		{
			Outcome<JobQuestion> read = JobQuestion.Read(JobJson.ReadPlainText(QuestionPath));
			return read.Value is null
				? JobJson.Fail<JobQuestion>(QuestionPath, $"{read.ErrorCode}: {read.Message}")
				: read;
		}
		catch (Exception exception) when (IsFileFailure(exception))
		{
			return JobJson.Fail<JobQuestion>(QuestionPath, exception.Message);
		}
	}

	// A file that can't be opened, or that isn't a plain one.
	private static bool IsFileFailure(Exception exception)
	{
		return exception is IOException or UnauthorizedAccessException or InvalidDataException;
	}

	/// <summary>
	///   Says when the question was asked: when <c>question.json</c> was last written, which a question asked again
	///   unchanged leaves as it was.
	/// </summary>
	/// <returns>When <c>question.json</c> was last written, in UTC, or null when there's none.</returns>
	public DateTimeOffset? QuestionWrittenAt()
	{
		return File.Exists(QuestionPath) ? WrittenAt(QuestionPath) : null;
	}

	/// <summary>
	///   Removes the job's question, once the job has moved and no longer waits on it. A folder in its place is left as
	///   it is, with what it holds, and so is a file behind a linked folder.
	/// </summary>
	/// <returns>
	///   Whether it's gone, or <c>JobFile.Unwritable</c> when it can't be deleted, or when the job's folder, or one
	///   between the repository root and it, is a link.
	/// </returns>
	public Outcome<bool> DeleteQuestion()
	{
		Outcome<bool> folder = _folders.CheckFolder(Path);
		if (folder.ErrorCode is not null)
		{
			return folder;
		}

		try
		{
			if (Directory.Exists(Path))
			{
				File.Delete(QuestionPath);
			}

			return Outcome<bool>.Ok(true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return Outcome<bool>.Fail(JobJson.Unwritable, $"{QuestionPath} can't be deleted: {exception.Message}");
		}
	}

	/// <summary>
	///   Reads the gate's last verdict.
	/// </summary>
	/// <returns>The report, or <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<GateReport> ReadGate()
	{
		return JobJson.Read(GatePath, WorkshopJson.Default.GateReport);
	}

	/// <summary>
	///   Records a gate run: its log, the checks' summary when they wrote one, and last its report, so a report is never
	///   seen beside an older run's log. It keeps a copy of all three in the next numbered folder under
	///   <see cref="GateRunsFolder" />. Nothing is written when a folder between the repository root and these files is a
	///   link.
	/// </summary>
	/// <param name="report">The verdict.</param>
	/// <param name="log">The run's output.</param>
	/// <param name="summary">The checks' <c>summary.md</c>, or <see langword="null" /> when they wrote none.</param>
	/// <exception cref="IOException">A folder on the way to the files is a link, which the message names.</exception>
	public void WriteGate(GateReport report, string log, string? summary)
	{
		WriteGate(report, log, summary, null);
	}

	// beforeKeeping runs between the write of the run's files and that of their copy.
	internal void WriteGate(GateReport report, string log, string? summary, Action? beforeKeeping)
	{
		_folders.RequireFolder(GateRunsFolder); // The last of the folders, so every one above it is looked at too.
		Directory.CreateDirectory(Path);
		JobJson.WriteText(GateLogPath, log);
		if (summary is not null)
		{
			JobJson.WriteText(GateSummaryPath, summary);
		}

		string verdict = JsonSerializer.Serialize(report, WorkshopJson.Default.GateReport);
		JobJson.WriteText(GatePath, verdict);
		beforeKeeping?.Invoke();
		KeepGateRun(log, summary, verdict);
	}

	/// <summary>
	///   Says whether a gate run can be recorded: whether <see cref="GateRunsFolder" /> and each folder between the
	///   repository root and it is no link, which would take the files elsewhere.
	/// </summary>
	/// <returns>Whether it can, or <c>JobFile.Unwritable</c> naming the folder that is a link.</returns>
	public Outcome<bool> CheckGateFolders()
	{
		return _folders.CheckFolder(GateRunsFolder);
	}

	// The number after the highest that anything there has: a link that leads nowhere, or a file, takes its number too,
	// since no folder can be made at its name. The copy is written from the run's own texts, never read back from its
	// files: a command left running could have put a link or a named pipe at their names since.
	private void KeepGateRun(string log, string? summary, string verdict)
	{
		int run = Directory.Exists(GateRunsFolder)
			? Directory.EnumerateFileSystemEntries(GateRunsFolder)
				.Select(System.IO.Path.GetFileName)
				.Select(name => int.TryParse(name, out int number) ? number : 0)
				.DefaultIfEmpty(0)
				.Max() + 1
			: 1;
		string folder = System.IO.Path.Combine(GateRunsFolder, run.ToString(CultureInfo.InvariantCulture));
		Directory.CreateDirectory(folder);
		JobJson.WriteText(Kept(GateLogPath), log);
		if (summary is not null)
		{
			JobJson.WriteText(Kept(GateSummaryPath), summary);
		}

		JobJson.WriteText(Kept(GatePath), verdict);

		string Kept(string file) => System.IO.Path.Combine(folder, System.IO.Path.GetFileName(file));
	}

	/// <summary>
	///   Reads the summary the checks wrote in the job's worktree, <c>TestResults/summary.md</c>.
	/// </summary>
	/// <returns>
	///   The summary, or <see langword="null" /> when the checks wrote none, when it's a link or in a folder below the
	///   repository root that is one, or when it isn't a plain file: a named pipe in its place is never waited on.
	/// </returns>
	public string? ReadChecksSummary()
	{
		return ReadTextIfNotLinked(System.IO.Path.Combine(ResultsFolder, "summary.md"));
	}

	// For a text the Gate copies into its report, so a link never puts a file from elsewhere there. The check asks about
	// each part of the path, and so about the file itself too.
	private string? ReadTextIfNotLinked(string path)
	{
		return _folders.CheckFolder(path).ErrorCode is null ? JobJson.ReadTextIfPlain(path) : null;
	}

	/// <summary>
	///   Reads the builder's notes, <c>build.md</c> in the job's folder, whose <c>## Fails if</c> table the Gate judges.
	/// </summary>
	/// <returns>
	///   The notes, or <see langword="null" /> when the job has none, as a manual job may not, or none that is a plain
	///   file: a named pipe in its place is never waited on.
	/// </returns>
	public string? ReadBuildNotes()
	{
		return JobJson.ReadTextIfPlain(System.IO.Path.Combine(Path, "build.md"));
	}

	/// <summary>
	///   Reads the job's spec, <c>spec.md</c> in its folder, whose criteria the Gate holds the <c>## Fails if</c> table
	///   to.
	/// </summary>
	/// <returns>
	///   The spec, or <see langword="null" /> when the job has none, or none that is a plain file: a named pipe in its
	///   place is never waited on.
	/// </returns>
	public string? ReadSpec()
	{
		return JobJson.ReadTextIfPlain(System.IO.Path.Combine(Path, "spec.md"));
	}

	/// <summary>
	///   Reads the gate's log of its last run, <c>gate.log</c>.
	/// </summary>
	/// <returns>
	///   The log, or <see langword="null" /> when there's none, when it's a link or in a folder below the repository root
	///   that is one, or when it isn't a plain file: a named pipe in its place is never waited on.
	/// </returns>
	public string? ReadGateLog()
	{
		return ReadTextIfNotLinked(GateLogPath);
	}

	/// <summary>
	///   Reads the tests the checks reran and saw pass in the job's worktree, <c>TestResults/flaky.tsv</c>.
	/// </summary>
	/// <returns>
	///   Each flaky test as <c>Project: Class.Method</c>, or none when the checks listed none, when the list is a link or
	///   in a folder below the repository root that is one, or when it isn't a plain file.
	/// </returns>
	public IReadOnlyList<string> ReadFlakyTests()
	{
		return _folders.CheckFolder(ResultsFolder).ErrorCode is null
			? FlakyTests.Read(ResultsFolder)
				.Select(test => $"{test.Project}: {test.Method}")
				.ToList()
			: [];
	}

	/// <summary>
	///   Removes the last gate run's report and summary, so neither outlives a run that couldn't judge the job. The
	///   copies under <see cref="GateRunsFolder" /> stay. Nothing is deleted when the job's folder, or one between the
	///   repository root and it, is a link.
	/// </summary>
	/// <returns>Whether they're gone, or <c>JobFile.Unwritable</c> naming the folder that is a link.</returns>
	public Outcome<bool> DeleteGate()
	{
		Outcome<bool> folder = _folders.CheckFolder(Path);
		if (folder.ErrorCode is not null)
		{
			return folder;
		}

		if (Directory.Exists(Path))
		{
			File.Delete(GatePath);
			File.Delete(GateSummaryPath);
		}

		return Outcome<bool>.Ok(true);
	}

	/// <summary>
	///   Reads the job's reviewers.
	/// </summary>
	/// <returns>The route, or <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<JobRoute> ReadRoute()
	{
		return JobJson.Read(RoutePath, WorkshopJson.Default.JobRoute);
	}

	/// <summary>
	///   Records the job's reviewers.
	/// </summary>
	/// <param name="route">The reviewers and their models.</param>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteRoute(JobRoute route)
	{
		_folders.Write(RoutePath, route, WorkshopJson.Default.JobRoute);
	}

	/// <summary>
	///   Reads each reviewer's saved answer to the job's latest Review, <c>review-&lt;reviewer&gt;.json</c>. An answer
	///   last written before the job's latest move to Review judged an earlier diff, so it's left out, not even listed
	///   as unreadable. A job with no <c>job.json</c>, one that can't be read or one that never moved to Review has no
	///   such move to compare with, so every answer is read.
	/// </summary>
	/// <returns>The answers in reviewer-name order; none before the first review.</returns>
	public IReadOnlyList<ReviewAnswer> ReadReviews()
	{
		if (!Directory.Exists(Path))
		{
			return [];
		}

		DateTimeOffset? arrived = ReadJob().Value?.History.LastOrDefault(move => move.To == JobStage.Review)?.At;
		return
		[
			.. Directory.EnumerateFiles(Path, $"{ReviewPrefix}*.json")
				.Where(path => arrived is not DateTimeOffset at || WrittenAt(path) >= at)
				.Order(StringComparer.Ordinal)
				.Select(path =>
				{
					string name = System.IO.Path.GetFileNameWithoutExtension(path);
					return new ReviewAnswer(name[ReviewPrefix.Length..], ReadReview(path));
				}),
		];
	}

	/// <summary>
	///   Gives the folder that keeps a finished round's reviews and approval, <c>rounds/&lt;round&gt;</c>.
	/// </summary>
	/// <param name="round">The build round.</param>
	/// <returns>Its folder, whether or not it exists yet.</returns>
	public string RoundFolder(int round)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(round);
		return System.IO.Path.Combine(Path, "rounds", round.ToString(System.Globalization.CultureInfo.InvariantCulture));
	}

	/// <summary>
	///   Moves a round's <c>review-&lt;reviewer&gt;.json</c> and <c>approval.json</c> into its <see cref="RoundFolder" />,
	///   replacing any earlier copies, so the next round's answers start fresh and what sent the job back is kept.
	/// </summary>
	/// <param name="round">The round that's ending.</param>
	/// <exception cref="IOException">
	///   The round's folder, or one between the repository root and it, is a link, which the message names. No answer has
	///   moved then.
	/// </exception>
	public void ArchiveRound(int round)
	{
		string folder = RoundFolder(round);
		_folders.RequireFolder(folder);
		if (!Directory.Exists(Path))
		{
			return;
		}

		string[] answers =
		[
			.. Directory.EnumerateFiles(Path, $"{ReviewPrefix}*.json"),
			.. File.Exists(ApprovalPath) ? [ApprovalPath] : Array.Empty<string>(),
		];
		if (answers.Length == 0)
		{
			return;
		}

		Directory.CreateDirectory(folder);
		foreach (string answer in answers)
		{
			File.Move(answer, System.IO.Path.Combine(folder, System.IO.Path.GetFileName(answer)), overwrite: true);
		}
	}

	/// <summary>
	///   Reads every Round's reviews and approval: the ones in <see cref="RoundFolder" />s and the current ones beside
	///   them. An answer that can't be read is listed, not counted.
	/// </summary>
	/// <param name="currentRound">The Round the top-level answers belong to: the job's round.</param>
	/// <returns>The answers; none before the first review.</returns>
	public JobAnswers ReadAnswers(int currentRound)
	{
		SortedSet<string> reviewers = new(StringComparer.Ordinal);
		List<ReviewFinding> findings = [];
		List<RoundApproval> approvals = [];
		List<string> unreadable = [];
		List<(int Round, string Folder)> rounds = [];
		string roundsFolder = System.IO.Path.Combine(Path, "rounds");
		if (Directory.Exists(roundsFolder))
		{
			foreach (string folder in Directory.EnumerateDirectories(roundsFolder))
			{
				if (int.TryParse(System.IO.Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture,
						out int round) && round > 0)
				{
					rounds.Add((round, folder));
				}
			}
		}

		if (Directory.Exists(Path))
		{
			rounds.Add((currentRound, Path));
		}

		foreach ((int round, string folder) in rounds.OrderBy(entry => entry.Round))
		{
			foreach (string path in Directory.EnumerateFiles(folder, $"{ReviewPrefix}*.json").Order(StringComparer.Ordinal))
			{
				string reviewer = System.IO.Path.GetFileNameWithoutExtension(path)[ReviewPrefix.Length..];
				reviewers.Add(reviewer);
				if (JobJson.Read(path, WorkshopJson.Default.ReviewFile).Value is not ReviewFile review)
				{
					unreadable.Add(System.IO.Path.GetRelativePath(Path, path));
					continue;
				}

				foreach (FindingFile? finding in review.Findings ?? [])
				{
					if (finding is { Severity: string severity, Problem: string problem })
					{
						findings.Add(new ReviewFinding(round, reviewer, severity, finding.Axis, finding.File, problem,
							Instances(finding.Instances), Repeats(finding.Repeats, round)));
					}
				}
			}

			string approvalPath = System.IO.Path.Combine(folder, "approval.json");
			if (!File.Exists(approvalPath))
			{
				continue;
			}

			if (JobJson.Read(approvalPath, WorkshopJson.Default.ApprovalFile).Value is { Decision: string decision } approval)
			{
				approvals.Add(new RoundApproval(round, decision, Texts(approval.FollowUps), Texts(approval.Risks)));
			}
			else
			{
				unreadable.Add(System.IO.Path.GetRelativePath(Path, approvalPath));
			}
		}

		return new JobAnswers([.. reviewers], findings, approvals, unreadable);
	}

	/// <summary>
	///   Reads the approver's saved answer.
	/// </summary>
	/// <returns>The decision, or <c>JobFile.Missing</c>, or <c>JobFile.Unreadable</c> when it names none.</returns>
	public Outcome<Approval> ReadApproval()
	{
		Outcome<ApprovalFile> read = JobJson.Read(ApprovalPath, WorkshopJson.Default.ApprovalFile);
		return read.Value switch
		{
			{ Decision: string decision } file => Outcome<Approval>.Ok(new Approval(decision, Texts(file.Risks))),
			null => Outcome<Approval>.Fail(read.ErrorCode!, read.Message!), // A failed outcome always has both.
			_ => JobJson.Fail<Approval>(ApprovalPath, "it has no decision"),
		};
	}

	/// <summary>
	///   Says when the approver's answer was saved, so an answer from before the job's latest move to Approve isn't read
	///   as this visit's.
	/// </summary>
	/// <returns>When <c>approval.json</c> was last written, or null when there's none.</returns>
	public DateTimeOffset? ApprovalWrittenAt()
	{
		return File.Exists(ApprovalPath) ? new DateTimeOffset(File.GetLastWriteTimeUtc(ApprovalPath), TimeSpan.Zero) : null;
	}

	/// <summary>
	///   Says when the builder's notes were saved, so notes from an earlier Round aren't read as this Round's.
	/// </summary>
	/// <returns>When <c>build.md</c> was last written, in UTC, or null when there's none.</returns>
	public DateTimeOffset? BuildWrittenAt()
	{
		string notes = System.IO.Path.Combine(Path, "build.md");
		return File.Exists(notes) ? new DateTimeOffset(File.GetLastWriteTimeUtc(notes), TimeSpan.Zero) : null;
	}

	/// <summary>
	///   Reads what the job's agents cost.
	/// </summary>
	/// <returns>
	///   The cost, or <c>JobFile.Missing</c> before its merge or <c>cost.cs</c> wrote it, or <c>JobFile.Unreadable</c>.
	/// </returns>
	public Outcome<JobCost> ReadCost()
	{
		return JobJson.Read(CostPath, WorkshopJson.Default.JobCost);
	}

	/// <summary>
	///   Records what the job's agents cost.
	/// </summary>
	/// <param name="cost">The priced runs.</param>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteCost(JobCost cost)
	{
		_folders.Write(CostPath, cost, WorkshopJson.Default.JobCost);
	}

	/// <summary>
	///   Reads the job's Markdown and JSON files other than <c>job.json</c>, in name order: what a person reads of the
	///   job. The diff, the gate's log and the shots aren't among them. Neither is a file that is a link, whatever it
	///   leads to, since the board shows these texts, one that isn't a plain file, such as a named pipe, which is never
	///   waited on, or a <c>question.json</c> that can't be opened.
	/// </summary>
	/// <returns>
	///   Each file's name and text; none when the job's folder, or one between the repository root and it, is a link.
	/// </returns>
	public IReadOnlyList<JobFile> ReadTextFiles()
	{
		return _folders.CheckFolder(Path).ErrorCode is null && Directory.Exists(Path)
			? Directory.EnumerateFiles(Path)
				.Select(System.IO.Path.GetFileName)
				.OfType<string>()
				.Where(name => name != "job.json" && System.IO.Path.GetExtension(name) is ".json" or ".md")
				.Order(StringComparer.Ordinal)
				.Select(ReadTextFile)
				.OfType<JobFile>()
				.ToList()
			: [];
	}

	private JobFile? ReadTextFile(string name)
	{
		string path = System.IO.Path.Combine(Path, name);
		if (JobJson.IsLink(path))
		{
			return null;
		}

		try
		{
			return new JobFile(name, JobJson.ReadPlainText(path));
		}
		catch (Exception exception) when (exception is InvalidDataException
			|| (name == QuestionFile && exception is IOException or UnauthorizedAccessException))
		{
			return null;
		}
	}

	/// <summary>
	///   Deletes the shots of an earlier run and their list, so the UI reviewer never sees shots of another head. A link
	///   among them is removed as a link, with nothing behind it changed.
	/// </summary>
	/// <exception cref="IOException">
	///   The shots folder, or one between the repository root and it, is a link, which the message names. Nothing is
	///   deleted then.
	/// </exception>
	public void ClearShots()
	{
		_folders.RequireFolder(ShotsFolder);
		if (Directory.Exists(ShotsFolder))
		{
			Directory.Delete(ShotsFolder, recursive: true);
		}
	}

	/// <summary>
	///   Gives where a screenshot goes, creating the shots folder.
	/// </summary>
	/// <param name="shot">The screenshot.</param>
	/// <returns>Its file in the shots folder.</returns>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public string ShotPath(Shot shot)
	{
		ArgumentNullException.ThrowIfNull(shot);
		_folders.RequireFolder(ShotsFolder);
		Directory.CreateDirectory(ShotsFolder);
		return System.IO.Path.Combine(ShotsFolder, shot.File);
	}

	/// <summary>
	///   Reads <c>shots/shots.json</c>, the list of what <c>shoot.cs</c> captured.
	/// </summary>
	/// <returns>The list, or <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<ShotReport> ReadShots()
	{
		return JobJson.Read(ShotsPath, WorkshopJson.Default.ShotReport);
	}

	/// <summary>
	///   Writes <c>shots/shots.json</c> beside the screenshots it lists.
	/// </summary>
	/// <param name="report">What was captured.</param>
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteShots(ShotReport report)
	{
		_folders.Write(ShotsPath, report, WorkshopJson.Default.ShotReport);
	}

	// The checks' results in the job's worktree.
	private string ResultsFolder => System.IO.Path.Combine(Worktree, "TestResults");

	private static DateTimeOffset WrittenAt(string path)
	{
		return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
	}

	private static Outcome<Review> ReadReview(string path)
	{
		Outcome<ReviewFile> read = JobJson.Read(path, WorkshopJson.Default.ReviewFile);
		return read.Value switch
		{
			null => Outcome<Review>.Fail(read.ErrorCode!, read.Message!), // A failed outcome always has both.
			{ Verdict: null } => JobJson.Fail<Review>(path, "it has no verdict"),
			{ Findings: { } findings } when findings.Any(Unmarked) =>
				JobJson.Fail<Review>(path, "a critical or warning finding has no specForbidsFix"),
			{ Verdict: string verdict } => Outcome<Review>.Ok(new Review(verdict)),
		};
	}

	// The workshop skill sends findings to a person instead of a round only when every critical and warning one says
	// whether the spec forbids its fix, so an answer that leaves it out on one can't be taken as it stands.
	private static bool Unmarked(FindingFile? finding)
	{
		return finding is { SpecForbidsFix: null, Severity: string severity }
			&& (severity.Equals("critical", StringComparison.OrdinalIgnoreCase)
				|| severity.Equals("warning", StringComparison.OrdinalIgnoreCase));
	}

	// A finding's instances are optional, so one that isn't an array reads as none, and an entry that isn't text is
	// dropped, rather than failing the whole answer.
	private static string[] Instances(JsonElement? instances)
	{
		if (instances is not { ValueKind: JsonValueKind.Array } array)
		{
			return [];
		}

		// Only text entries are kept, and each of them has a string.
		IEnumerable<JsonElement> texts = array.EnumerateArray().Where(entry => entry.ValueKind == JsonValueKind.String);
		return [.. texts.Select(entry => entry.GetString()!)];
	}

	// A finding can repeat only an earlier Round than its own; anything else reads as no repeat.
	private static int? Repeats(JsonElement? repeats, int round)
	{
		return repeats is { ValueKind: JsonValueKind.Number } number && number.TryGetInt32(out int earlier)
			&& earlier > 0 && earlier < round
				? earlier
				: null;
	}

	// A list the answer left out reads as empty, and an entry that isn't text is dropped.
	private static string[] Texts(IReadOnlyList<string?>? texts)
	{
		return [.. (texts ?? []).OfType<string>()];
	}

	// Enum.TryParse also takes numbers and comma lists, so only a plain name is let through to it.
	private static bool TryParse<TEnum>(string? name, out TEnum value)
		where TEnum : struct, Enum
	{
		value = default;
		return name is { Length: > 0 } && name.All(char.IsAsciiLetter) && Enum.TryParse(name, ignoreCase: true, out value);
	}
}
