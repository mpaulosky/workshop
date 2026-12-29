// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestLessons.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Gates;

namespace Workshop.Jobs;

/// <summary>
///   A test gap the code reviewer found, kept so later jobs don't repeat it.
/// </summary>
/// <param name="Text">The lesson, one line, as it was first saved.</param>
/// <param name="Jobs">The issue of each job whose review gave it, each once.</param>
/// <param name="LastAdded">When a job was last added to <paramref name="Jobs" />.</param>
public sealed record TestLesson(string Text, IReadOnlyList<int> Jobs, DateTimeOffset LastAdded);

/// <summary>
///   <c>test-lessons.json</c> as it stands on disk, where any field may be missing.
/// </summary>
/// <param name="Lessons">The lessons.</param>
internal sealed record TestLessonsFile(IReadOnlyList<TestLessonEntry?>? Lessons);

/// <summary>
///   One entry of <c>test-lessons.json</c>. A date the file leaves out reads as null, never as the first of all dates.
/// </summary>
/// <param name="Text">The lesson.</param>
/// <param name="Jobs">The jobs it came from.</param>
/// <param name="LastAdded">When a job was last added.</param>
internal sealed record TestLessonEntry(string? Text, IReadOnlyList<int>? Jobs, DateTimeOffset? LastAdded);

/// <summary>
///   The list of test lessons, <c>factory/jobs/test-lessons.json</c>, which every job adds to: what a lesson may be,
///   which two are the same, and the lock each change holds from before it reads the list until it has written it.
/// </summary>
/// <param name="folders">Where the list and its lock are.</param>
/// <param name="time">The clock a lesson is stamped with.</param>
/// <param name="delay">Waits before another try for a lock that's busy.</param>
internal sealed class TestLessons(
	JobFolders folders, TimeProvider time, Func<TimeSpan, CancellationToken, Task> delay)
{
	private const int MaxLength = 160;

	private const int MostShown = 20;

	// A change holds the lock only while it reads and writes one small file, so 5 seconds outlasts any other.
	private const int LockWaits = 50;
	private static readonly TimeSpan s_lockWait = TimeSpan.FromMilliseconds(100);

	/// <summary>
	///   Reads a lesson: one line of at most 160 characters, not blank, with no hidden character
	///   (<see cref="HiddenText" />), <c>&lt;</c> or <c>&gt;</c>.
	/// </summary>
	/// <param name="text">The text as written.</param>
	/// <returns>The lesson without the spaces at its ends, or <see langword="null" /> when it isn't valid.</returns>
	internal static string? Clean(string? text)
	{
		// Before trimming, which would take a line break at an end away.
		if (text is null || HiddenText.IsIn(text) || text.Any(c => c is '<' or '>'))
		{
			return null;
		}

		string trimmed = text.Trim();
		return trimmed.Length is > 0 and <= MaxLength ? trimmed : null;
	}

	/// <summary>
	///   Reads the lessons to show: at most 20, those from the most jobs first, then the most recently added.
	/// </summary>
	/// <returns>The lessons, none when there's no list, or <c>JobFile.Unreadable</c>.</returns>
	internal Outcome<IReadOnlyList<TestLesson>> ReadTop()
	{
		Outcome<IReadOnlyList<TestLesson>> read = Read();
		return read.Value is IReadOnlyList<TestLesson> lessons
			? Outcome<IReadOnlyList<TestLesson>>.Ok(
			[
				.. lessons.OrderByDescending(lesson => lesson.Jobs.Count)
					.ThenByDescending(lesson => lesson.LastAdded)
					.Take(MostShown),
			])
			: read;
	}

	/// <summary>
	///   Adds a job's lessons. One the list already has gains the job, and one that has the job too stays as it is.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="texts">The lessons, each as <see cref="Clean" /> gave it.</param>
	/// <param name="cancellationToken">Cancels the wait for the lock.</param>
	/// <returns>
	///   The list as it is now, or <c>Lessons.Busy</c>, <c>Lessons.LockDenied</c>, <c>JobFile.Unreadable</c>,
	///   <c>JobFile.Unwritable</c> (a linked folder) or <c>Lessons.NotWritten</c>, with the list unchanged.
	/// </returns>
	internal Task<Outcome<IReadOnlyList<TestLesson>>> AddAsync(
		int issue, IReadOnlyList<string> texts, CancellationToken cancellationToken)
	{
		return UnderLockAsync(
			lessons =>
			{
				List<TestLesson> added = [.. lessons];
				bool changed = false;
				foreach (string text in texts)
				{
					int place = added.FindIndex(lesson => IsSame(lesson, text));
					if (place >= 0 && added[place].Jobs.Contains(issue))
					{
						continue;
					}

					changed = true;
					if (place < 0)
					{
						added.Add(new TestLesson(text, [issue], time.GetUtcNow()));
					}
					else
					{
						TestLesson known = added[place];
						added[place] = known with { Jobs = [.. known.Jobs, issue], LastAdded = time.GetUtcNow() };
					}
				}

				return changed ? Write(added) : Outcome<IReadOnlyList<TestLesson>>.Ok(lessons);
			},
			cancellationToken);
	}

	/// <summary>
	///   Takes a lesson out of the list.
	/// </summary>
	/// <param name="text">Its text; letter case and spaces at the ends don't matter.</param>
	/// <param name="cancellationToken">Cancels the wait for the lock.</param>
	/// <returns>
	///   The lesson's text as the list held it, or <c>Lessons.NotFound</c>, <c>Lessons.Busy</c>,
	///   <c>Lessons.LockDenied</c>, <c>JobFile.Unreadable</c>, <c>JobFile.Unwritable</c> (a linked folder) or
	///   <c>Lessons.NotWritten</c>, with the list unchanged.
	/// </returns>
	internal Task<Outcome<string>> RemoveAsync(string text, CancellationToken cancellationToken)
	{
		string named = text.Trim();
		return UnderLockAsync(
			lessons =>
			{
				if (lessons.FirstOrDefault(lesson => IsSame(lesson, named)) is not TestLesson found)
				{
					return Outcome<string>.Fail("Lessons.NotFound", "The list holds no lesson with that text.");
				}

				Outcome<IReadOnlyList<TestLesson>> written = Write([.. lessons.Where(lesson => !IsSame(lesson, named))]);
				return written.ErrorCode is string code
					? Outcome<string>.Fail(code, written.Message!) // A failed outcome always has both.
					: Outcome<string>.Ok(found.Text);
			},
			cancellationToken);
	}

	private static bool IsSame(TestLesson lesson, string text)
	{
		return lesson.Text.Equals(text, StringComparison.OrdinalIgnoreCase);
	}

	// Takes the lock, and only then reads the list the change works on, so two changes at once both stand. The operating
	// system frees the lock when its holder ends.
	private async Task<Outcome<T>> UnderLockAsync<T>(
		Func<IReadOnlyList<TestLesson>, Outcome<T>> change, CancellationToken cancellationToken)
	{
		// Asked before the folder or the lock is made, and never waited for: a linked folder frees nothing.
		if (folders.Refusal<T>(folders.Root) is Outcome<T> linked)
		{
			return linked;
		}

		string path = folders.TestLessonsLockPath;
		FileStream? held;
		try
		{
			held = await TakeLockAsync(path, cancellationToken).ConfigureAwait(false);
		}
		catch (UnauthorizedAccessException) when (JobJson.IsLink(path))
		{
			return Outcome<T>.Fail(
				"Lessons.LockDenied",
				$"The list of test lessons wasn't changed, since {WorktreeGit.Shown(path)} is a link: remove it, "
				+ "then run it again.");
		}
		catch (UnauthorizedAccessException)
		{
			return Outcome<T>.Fail(
				"Lessons.LockDenied",
				"The list of test lessons wasn't changed, since permission to open its lock is missing: give "
				+ $"{path} back to the user that runs job.cs.");
		}

		if (held is null)
		{
			return Outcome<T>.Fail(
				"Lessons.Busy",
				$"The list of test lessons wasn't changed, since {path} stayed held by another command: run it again.");
		}

		await using (held.ConfigureAwait(false))
		{
			Outcome<IReadOnlyList<TestLesson>> read = Read();
			return read.Value is IReadOnlyList<TestLesson> lessons
				? change(lessons)
				: Outcome<T>.Fail(read.ErrorCode!, read.Message!); // A failed outcome always has both.
		}
	}

	// Null when the lock never frees. One that is a link, or that can't be opened for lack of permission, never frees by
	// waiting, so its UnauthorizedAccessException, which is no IOException, leaves at once.
	private async Task<FileStream?> TakeLockAsync(string path, CancellationToken cancellationToken)
	{
		for (int waits = 0; ; waits++)
		{
			try
			{
				Directory.CreateDirectory(folders.Root); // A removal may come before any job.
				return JobJson.OpenLock(path);
			}
			catch (IOException) when (waits < LockWaits)
			{
				await delay(s_lockWait, cancellationToken).ConfigureAwait(false);
			}
			catch (IOException)
			{
				return null;
			}
		}
	}

	// Agents can write the jobs folder, so the list is checked each time it's read. A missing one is empty; any other
	// that can't be read is a failure, never an empty list, which the next change would write over it.
	private Outcome<IReadOnlyList<TestLesson>> Read()
	{
		string path = folders.TestLessonsPath;
		Outcome<TestLessonsFile> read;
		try
		{
			read = JobJson.Read(path, WorkshopJson.Default.TestLessonsFile);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return JobJson.Fail<IReadOnlyList<TestLesson>>(path, exception.Message);
		}

		if (read.ErrorCode == JobJson.Missing)
		{
			return Outcome<IReadOnlyList<TestLesson>>.Ok([]);
		}

		if (read.Value?.Lessons is not IReadOnlyList<TestLessonEntry?> entries)
		{
			return Malformed(path);
		}

		List<TestLesson> lessons = [];
		foreach (TestLessonEntry? entry in entries)
		{
			if (Clean(entry?.Text) is not string text
				|| entry is not { Jobs: { Count: > 0 } jobs, LastAdded: DateTimeOffset lastAdded })
			{
				return Malformed(path);
			}

			lessons.Add(new TestLesson(text, jobs, lastAdded));
		}

		return Outcome<IReadOnlyList<TestLesson>>.Ok(lessons);
	}

	// One fixed line, whatever the parser said: its message can quote the file.
	private static Outcome<IReadOnlyList<TestLesson>> Malformed(string path)
	{
		return JobJson.Fail<IReadOnlyList<TestLesson>>(path, "it isn't a list of test lessons");
	}

	private Outcome<IReadOnlyList<TestLesson>> Write(IReadOnlyList<TestLesson> lessons)
	{
		string path = folders.TestLessonsPath;
		try
		{
			JobJson.Write(
				path,
				new TestLessonsFile(
					[.. lessons.Select(lesson => new TestLessonEntry(lesson.Text, lesson.Jobs, lesson.LastAdded))]),
				WorkshopJson.Default.TestLessonsFile);
			return Outcome<IReadOnlyList<TestLesson>>.Ok(lessons);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return Outcome<IReadOnlyList<TestLesson>>.Fail(
				"Lessons.NotWritten", $"{path} can't be written: {exception.Message}");
		}
	}
}
