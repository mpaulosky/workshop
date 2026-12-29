// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestLessonsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json.Nodes;

using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class TestLessonsTests : IDisposable
{
	private const string Lesson = "Assert the exact value";

	private const string AnotherLesson = "Cover the empty list";

	// A list job 41 left a lesson in, on one line, so any save that writes it again changes its bytes.
	private const string SavedList =
		"""{"lessons":[{"text":"Name the state in the test","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""";

	private const string ReadableAnyway =
		"Unix file modes keep a file from being opened, unless the user opens any file.";

	// More tries than any wait for the lock makes, so a wait without a limit fails instead of hanging.
	private const int TooManyWaits = 1000;

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(
			new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly List<TimeSpan> _waits = [];
	private readonly JobFolders _jobs;

	public TestLessonsTests()
	{
		_jobs = new JobFolders(_folder.Path);
		StartJob(42);
		StartJob(43);
	}

	private string ListPath => Path.Combine(_folder.Path, "factory", "jobs", "test-lessons.json");

	private string LockPath => Path.Combine(_folder.Path, "factory", "jobs", "test-lessons.lock");

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Theory]
	[InlineData("Assert the exact value")]
	[InlineData("ASSERT the Exact Value")]
	[InlineData("  Assert the exact value  ")]
	public async Task SaveAnswerAsync_SameLessonFromAnotherJob_RaisesItsCount(string second)
	{
		// Arrange
		await SaveAsync(PipelineAt(FixedTime.Noon), 42, Lesson);

		// Act
		Outcome<string> saved = await SaveAsync(PipelineAt(FixedTime.Noon.AddHours(1)), 43, second);

		// Assert
		saved.Value.Should().Be("review-code.json");
		(await ReadListAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Assert the exact value", "jobs": [42, 43], "lastAdded": "2026-12-06T13:00:00+00:00" } ] }
			"""));
	}

	[Theory]
	[InlineData("the same review again")]
	[InlineData("a later Round")]
	[InlineData("twice in one review")]
	public async Task SaveAnswerAsync_SameLessonFromTheSameJob_ChangesNothing(string repeat)
	{
		// Arrange
		bool twice = repeat == "twice in one review";
		await SaveAsync(PipelineAt(FixedTime.Noon), 42, twice ? [Lesson, Lesson] : [Lesson]);
		if (repeat == "a later Round")
		{
			StartJob(42, round: 2);
		}

		// Act
		if (!twice)
		{
			await SaveAsync(PipelineAt(FixedTime.Noon.AddHours(1)), 42, Lesson);
		}

		// Assert
		(await ReadListAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Assert the exact value", "jobs": [42], "lastAdded": "2026-12-06T12:00:00+00:00" } ] }
			"""));
	}

	[Theory]
	[InlineData("held by another process", SavedList)]
	[InlineData("no read permission", SavedList)]
	[InlineData("not JSON", "not json")]
	[InlineData("an empty file", "")]
	[InlineData("null", "null")]
	[InlineData("no list", "{}")]
	[InlineData("a null entry", """{"lessons":[null]}""")]
	[InlineData(
		"no jobs", """{"lessons":[{"text":"Name the state in the test","lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	[InlineData(
		"an empty jobs list",
		"""{"lessons":[{"text":"Name the state in the test","jobs":[],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	[InlineData("no lastAdded", """{"lessons":[{"text":"Name the state in the test","jobs":[41]}]}""")]
	[InlineData(
		"a line break in the text",
		"""{"lessons":[{"text":"Name the state\nin the test","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	[InlineData(
		"a bidi override in the text",
		"""{"lessons":[{"text":"Name the\u202e state","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	[InlineData(
		"a zero-width space in the text",
		"""{"lessons":[{"text":"Name the\u200b state","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	[InlineData(
		"a tag character in the text",
		"""{"lessons":[{"text":"Name the\udb40\udc41 state","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	public async Task SaveAnswerAsync_ListThatCantBeRead_SavesTheReviewAndKeepsTheFile(string fault, string list)
	{
		// Arrange
		await WriteListAsync(list);
		byte[] before = await File.ReadAllBytesAsync(ListPath, TestContext.Current.CancellationToken);
		if (fault == "no read permission")
		{
			Assert.SkipUnless(Deny(ListPath), ReadableAnyway);
		}

		Pipeline pipeline = PipelineAt(FixedTime.Noon);

		// Act
		Outcome<string> saved;
		using (FileStream? held = fault == "held by another process" ? Hold(ListPath) : null)
		{
			saved = await SaveAsync(pipeline, 42, Lesson);
		}

		// Assert
		if (fault == "no read permission")
		{
			Allow(ListPath);
		}

		saved.Value.Should().Be("review-code.json");
		(await ReadReviewAsync(42)).Should().Be(Review(42, Lesson));
		pipeline.LessonsWarning.Should().StartWith("JobFile.Unreadable: ");
		(await File.ReadAllBytesAsync(ListPath, TestContext.Current.CancellationToken)).Should().Equal(before);
	}

	[Fact]
	public async Task SaveAnswerAsync_NoListYet_CreatesItWithTheLesson()
	{
		// Arrange
		Pipeline pipeline = PipelineAt(FixedTime.Noon);

		// Act
		Outcome<string> saved = await SaveAsync(pipeline, 42, Lesson);

		// Assert
		saved.Value.Should().Be("review-code.json");
		pipeline.LessonsWarning.Should().BeNull();
		(await ReadListAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Assert the exact value", "jobs": [42], "lastAdded": "2026-12-06T12:00:00+00:00" } ] }
			"""));
	}

	[Fact]
	public async Task SaveAnswerAsync_ListThatCantBeWritten_SavesTheReviewAndKeepsTheFile()
	{
		// Arrange: the lock file is there already, and no other file can be made beside the list
		await WriteListAsync(SavedList);
		await File.WriteAllBytesAsync(LockPath, [], TestContext.Current.CancellationToken);
		using ReadOnlyFolder readOnly = new(_jobs.Root);
		Pipeline pipeline = PipelineAt(FixedTime.Noon);

		// Act
		Outcome<string> saved = await SaveAsync(pipeline, 42, Lesson);

		// Assert
		saved.Value.Should().Be("review-code.json");
		(await ReadReviewAsync(42)).Should().Be(Review(42, Lesson));
		pipeline.LessonsWarning.Should().StartWith("Lessons.NotWritten: ");
		(await File.ReadAllTextAsync(ListPath, TestContext.Current.CancellationToken)).Should().Be(SavedList);
	}

	[Fact]
	public async Task SaveAnswerAsync_AnotherSaveAtTheSameMoment_KeepsBothLessons()
	{
		// Arrange: job 42's save finds the lock held, and while it waits job 43's whole save goes through
		using FileStream held = Hold(LockPath);
		Pipeline second = PipelineAt(FixedTime.Noon.AddHours(1));
		Pipeline first = PipelineAt(FixedTime.Noon, async () =>
		{
			if (_waits.Count == 1)
			{
				await held.DisposeAsync();
				await SaveAsync(second, 43, AnotherLesson);
			}
		});

		// Act
		await SaveAsync(first, 42, Lesson);

		// Assert
		first.LessonsWarning.Should().BeNull();
		second.LessonsWarning.Should().BeNull();
		(await ReadListAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Cover the empty list", "jobs": [43], "lastAdded": "2026-12-06T13:00:00+00:00" },
			  { "text": "Assert the exact value", "jobs": [42], "lastAdded": "2026-12-06T12:00:00+00:00" } ] }
			"""));
	}

	[Fact]
	public async Task SaveAnswerAsync_LockNeverFrees_SavesTheReviewAndSaysSo()
	{
		// Arrange
		await WriteListAsync(SavedList);
		using FileStream held = Hold(LockPath);
		Pipeline pipeline = PipelineAt(FixedTime.Noon);

		// Act
		Outcome<string> saved = await SaveAsync(pipeline, 42, Lesson);

		// Assert
		saved.Value.Should().Be("review-code.json");
		(await ReadReviewAsync(42)).Should().Be(Review(42, Lesson));
		pipeline.LessonsWarning.Should().StartWith("Lessons.Busy: ");
		_waits.Should().AllBeEquivalentTo(TimeSpan.FromMilliseconds(100));
		_waits.Aggregate(TimeSpan.Zero, (sum, wait) => sum + wait).Should().Be(TimeSpan.FromSeconds(5));
		(await File.ReadAllTextAsync(ListPath, TestContext.Current.CancellationToken)).Should().Be(SavedList);
	}

	[Fact]
	public async Task SaveAnswerAsync_LockCantBeOpened_SavesTheReviewAndSaysSo()
	{
		// Arrange
		await WriteListAsync(SavedList);
		await File.WriteAllBytesAsync(LockPath, [], TestContext.Current.CancellationToken);
		Assert.SkipUnless(Deny(LockPath), ReadableAnyway);
		Pipeline pipeline = PipelineAt(FixedTime.Noon);

		// Act
		Outcome<string> saved = await SaveAsync(pipeline, 42, Lesson);

		// Assert
		saved.Value.Should().Be("review-code.json");
		(await ReadReviewAsync(42)).Should().Be(Review(42, Lesson));
		pipeline.LessonsWarning.Should().StartWith("Lessons.LockDenied: ");
		_waits.Should().BeEmpty();
		(await File.ReadAllTextAsync(ListPath, TestContext.Current.CancellationToken)).Should().Be(SavedList);
	}

	// The last row's repository folder has a line break and a terminal escape in its name, which the warning shows as
	// spaces.
	[Theory]
	[InlineData(true, "repository", "repository")]
	[InlineData(false, "repository", "repository")]
	[InlineData(false, "a\nb\u001bc", "a b c")]
	public async Task SaveAnswerAsync_LinkAtTheLocksName_SavesTheReviewAndLeavesItsTarget(
		bool targetExists, string repository, string shown)
	{
		// Arrange
		JobFolders jobs = new(Path.Combine(_folder.Path, repository));
		jobs.For(42).WriteJob(new Job(42, "Title", JobStage.Review, 1, []));
		await File.WriteAllTextAsync(jobs.TestLessonsPath, SavedList, TestContext.Current.CancellationToken);
		PlantedLink link = new(jobs.TestLessonsLockPath, Path.Combine(_folder.Path, "other.txt"), targetExists);
		Pipeline pipeline = PipelineAt(FixedTime.Noon, jobs: jobs);

		// Act
		Outcome<string> saved = await SaveAsync(pipeline, 42, Lesson);

		// Assert
		saved.Value.Should().Be("review-code.json");
		(await File.ReadAllTextAsync(
			Path.Combine(jobs.For(42).Path, "review-code.json"), TestContext.Current.CancellationToken))
			.Should().Be(Review(42, Lesson));
		pipeline.LessonsWarning.Should().StartWith("Lessons.LockDenied: ");
		pipeline.LessonsWarning.Should().Contain(
			$"{_folder.Path}/{shown}/factory/jobs/test-lessons.lock is a link");
		pipeline.LessonsWarning.Should().NotContainAny("permission", "\n", "\u001b");
		_waits.Should().BeEmpty();
		(await File.ReadAllTextAsync(jobs.TestLessonsPath, TestContext.Current.CancellationToken)).Should().Be(SavedList);
		link.ShouldBeLeftWithItsTarget();
	}

	[Theory]
	[InlineData("factory", true)]
	[InlineData("factory/jobs", true)]
	[InlineData("factory/jobs", false)]
	public async Task RemoveLessonAsync_LinkedJobsFolder_IsRefusedAtOnceAndMakesNoLock(string linked, bool targetExists)
	{
		// Arrange
		await WriteListAsync(SavedList);
		string folder = Path.Combine(_folder.Path, linked);
		string target = Path.Combine(_folder.Path, "elsewhere");
		if (!targetExists)
		{
			Directory.Delete(folder, recursive: true);
		}

		_ = new LinkedFolder(folder, target, targetExists);
		string[] before = LinkedFolder.Contents(_folder.Path);

		// Act
		Outcome<string> removed = await PipelineAt(FixedTime.Noon)
			.RemoveLessonAsync("Name the state in the test", TestContext.Current.CancellationToken);

		// Assert
		removed.ErrorCode.Should().Be("JobFile.Unwritable");
		removed.Message.Should().Contain($"{folder} is a link");
		_waits.Should().BeEmpty();
		LinkedFolder.Contents(_folder.Path).Should().Equal(before);
		Path.Exists(target).Should().Be(targetExists);
	}

	[Fact]
	public async Task SaveAnswerAsync_ReviewWithTwoLessons_AddsBothAndKeepsTheRest()
	{
		// Arrange
		await WriteListAsync(SavedList);

		// Act
		await SaveAsync(PipelineAt(FixedTime.Noon), 42, Lesson, AnotherLesson);

		// Assert
		(await ReadListAsync()).Should().Be(Compact(
			"""
			{ "lessons": [
			  { "text": "Name the state in the test", "jobs": [41], "lastAdded": "2026-12-01T08:00:00+00:00" },
			  { "text": "Assert the exact value", "jobs": [42], "lastAdded": "2026-12-06T12:00:00+00:00" },
			  { "text": "Cover the empty list", "jobs": [42], "lastAdded": "2026-12-06T12:00:00+00:00" } ] }
			"""));
	}

	// A pipeline whose clock reads the given time, and whose waits are counted and run onWait instead of the clock.
	private Pipeline PipelineAt(DateTimeOffset now, Func<Task>? onWait = null, JobFolders? jobs = null)
	{
		return new Pipeline(
			jobs ?? _jobs, s_config, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(), new FixedTime(now),
			delay: (wait, _) =>
			{
				_waits.Add(wait);
				return _waits.Count > TooManyWaits
					? throw new InvalidOperationException("The wait for the lock has no limit.")
					: onWait?.Invoke() ?? Task.CompletedTask;
			});
	}

	private static Task<Outcome<string>> SaveAsync(Pipeline pipeline, int issue, params string[] lessons)
	{
		return pipeline.SaveAnswerAsync(issue, "code", Review(issue, lessons), TestContext.Current.CancellationToken);
	}

	// A code review with one advisory finding for each lesson.
	private static string Review(int issue, params string[] lessons)
	{
		IEnumerable<string> findings = lessons.Select(
			lesson => $$"""{ "severity": "advisory", "problem": "x", "lesson": "{{lesson}}" }""");
		return $$"""
			{ "issue": {{issue}}, "reviewer": "code", "verdict": "pass", "findings": [ {{string.Join(", ", findings)}} ] }
			""";
	}

	private void StartJob(int issue, int round = 1)
	{
		_jobs.For(issue).WriteJob(new Job(issue, "Title", JobStage.Review, round, []));
	}

	private Task WriteListAsync(string text)
	{
		return File.WriteAllTextAsync(ListPath, text, TestContext.Current.CancellationToken);
	}

	private async Task<string> ReadListAsync()
	{
		return Compact(await File.ReadAllTextAsync(ListPath, TestContext.Current.CancellationToken));
	}

	private Task<string> ReadReviewAsync(int issue)
	{
		return File.ReadAllTextAsync(
			Path.Combine(_jobs.For(issue).Path, "review-code.json"), TestContext.Current.CancellationToken);
	}

	// The JSON without the spaces between its values, so only what it says is compared.
	private static string Compact(string json)
	{
		return JsonNode.Parse(json)!.ToJsonString();
	}

	private static FileStream Hold(string path)
	{
		return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
	}

	// Takes away this user's permission to open the file; false when the user opens it all the same.
	private static bool Deny(string path)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path, UnixFileMode.None);
		}

		try
		{
			using FileStream opened = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return true;
		}
	}

	private static void Allow(string path)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
		}
	}
}
