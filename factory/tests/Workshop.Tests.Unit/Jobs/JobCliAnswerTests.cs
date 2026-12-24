// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobCliAnswerTests.cs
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

public sealed class JobCliAnswerTests : IDisposable
{
	private const string Review = """{ "issue": 42, "reviewer": "code", "verdict": "pass", "findings": [] }""";

	private const string ReviewWithALesson = """
		{ "issue": 42, "reviewer": "code", "verdict": "pass",
		  "findings": [ { "severity": "advisory", "problem": "x", "lesson": "Assert the exact value" } ] }
		""";

	private const string Intake = """{ "issue": 42, "decision": "needs-info", "reason": "r", "questions": ["q"] }""";

	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
		new ReviewRouting(
			new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
		new BrowserSettings(5100, 10, ["blue", "rose"]));

	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly JobFolders _jobs;
	private readonly Pipeline _pipeline;

	public JobCliAnswerTests()
	{
		_jobs = new JobFolders(_folder.Path);
		_pipeline = new Pipeline(
			_jobs, s_config, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(), new FixedTime(FixedTime.Noon));
	}

	private string LessonsPath => Path.Combine(_folder.Path, "factory", "jobs", "test-lessons.json");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Fact]
	public async Task RunAsync_Answer_SavesTheLastJsonBlockAsTheReview()
	{
		// Arrange
		StartJob();
		string answer = $"Looks fine.\n\n```json\n{Review}\n```\n";

		// Act
		int exitCode = await Cli(answer).RunAsync(["answer", "42", "code"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_output.ToString().Trim().Should().Be("SAVED review-code.json");
		(await ReadAsync("review-code.json")).Should().Be(Review);
		_jobs.For(42).ReadReviews().Should().ContainSingle().Which.Review.Value.Should().Be(new Review("pass"));
	}

	[Fact]
	public async Task RunAsync_AnswerMalformed_RefusesAndWritesNothing()
	{
		// Arrange
		StartJob();
		string answer = """```json { "issue": 42, "reviewer": "code", "findings": [] }```""";

		// Act
		int exitCode = await Cli(answer).RunAsync(["answer", "42", "code"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Answer.");
		File.Exists(Path.Combine(_jobs.For(42).Path, "review-code.json")).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_AnswerForNoJob_RefusesWithNotFound()
	{
		// Arrange

		// Act
		int exitCode = await Cli(Review).RunAsync(["answer", "42", "code"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith("Job.NotFound");
		Directory.Exists(_jobs.For(42).Path).Should().BeFalse();
	}

	[Fact]
	public async Task RunAsync_ApproverAnswer_SavesApprovalJson()
	{
		// Arrange
		StartJob();
		string answer = """{ "issue": 42, "decision": "approve", "mustFix": [], "followUps": [], "risks": [] }""";

		// Act
		int exitCode = await Cli(answer).RunAsync(["answer", "42", "approver"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		_jobs.For(42).ReadApproval().Value!.Decision.Should().Be("approve");
	}

	[Fact]
	public async Task RunAsync_SecondIntakeAnswer_KeepsTheFirstAsIntake1()
	{
		// Arrange
		StartJob();
		await Cli(Intake).RunAsync(["answer", "42", "intake"], TestContext.Current.CancellationToken);
		string accepted = """{ "issue": 42, "decision": "accept", "risk": "low", "surfaces": [], "kind": "fix" }""";

		// Act
		int exitCode = await Cli(accepted).RunAsync(["answer", "42", "intake"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		(await ReadAsync("intake-1.json")).Should().Be(Intake);
		(await ReadAsync("intake.json")).Should().Be(accepted);
	}

	[Fact]
	public async Task RunAsync_ThirdIntakeAnswer_TakesTheNextFreeNumber()
	{
		// Arrange
		StartJob();
		for (int i = 0; i < 2; i++)
		{
			await Cli(Intake).RunAsync(["answer", "42", "intake"], TestContext.Current.CancellationToken);
		}

		// Act
		int exitCode = await Cli(Intake).RunAsync(["answer", "42", "intake"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0, _error.ToString());
		string folder = _jobs.For(42).Path;
		File.Exists(Path.Combine(folder, "intake-1.json")).Should().BeTrue();
		File.Exists(Path.Combine(folder, "intake-2.json")).Should().BeTrue();
		File.Exists(Path.Combine(folder, "intake.json")).Should().BeTrue();
	}

	[Theory]
	[InlineData("answer")]
	[InlineData("answer", "42")]
	[InlineData("answer", "x", "code")]
	[InlineData("answer", "42", "code", "extra")]
	public async Task RunAsync_AnswerBadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await Cli(Review).RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("job answer <issue> <role>");
	}

	// The `research` route reaches Pipeline.SaveResearch: a set about a package the repository names is saved, and one
	// about a package it doesn't is refused on stderr, with nothing written.
	[Theory]
	[InlineData("FluentAssertions", true)]
	[InlineData("Unknown.Package", false)]
	public async Task RunAsync_Research_SavesValidQuestionsAndRefusesAnUnknownPackage(string package, bool saves)
	{
		// Arrange
		StartJob();
		await File.WriteAllTextAsync(
			Path.Combine(_folder.Path, "Directory.Packages.props"),
			"""<Project><ItemGroup><PackageVersion Include="FluentAssertions" Version="8.11.0" /></ItemGroup></Project>""",
			TestContext.Current.CancellationToken);
		string questions = $$"""
			{ "questions": [ { "package": "{{package}}", "version": "8.11.0", "question": "Does it compare order?" } ] }
			""";
		string saved = Path.Combine(_jobs.For(42).Path, "research-questions.json");

		// Act
		int exitCode = await Cli(questions).RunAsync(["research", "42"], TestContext.Current.CancellationToken);

		// Assert
		if (saves)
		{
			exitCode.Should().Be(0, _error.ToString());
			_output.ToString().Trim().Should().Be("SAVED research-questions.json");
			File.Exists(saved).Should().BeTrue();
		}
		else
		{
			exitCode.Should().Be(1);
			_error.ToString().Should().StartWith("Research.UnknownPackage");
			_output.ToString().Should().BeEmpty();
			File.Exists(saved).Should().BeFalse();
		}
	}

	[Fact]
	public async Task RunAsync_CodeReviewWithALesson_AddsItWithItsJob()
	{
		// Arrange
		StartJob();

		// Act
		int exitCode = await Cli($"```json\n{ReviewWithALesson}\n```")
			.RunAsync(["answer", "42", "code"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"SAVED review-code.json{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
		(await ReadAsync("review-code.json")).Should().Be(ReviewWithALesson);
		JsonNode.Parse(await File.ReadAllTextAsync(LessonsPath, TestContext.Current.CancellationToken))!.ToJsonString()
			.Should().Be(JsonNode.Parse(
				"""
				{ "lessons": [
				  { "text": "Assert the exact value", "jobs": [42], "lastAdded": "2026-12-06T12:00:00+00:00" } ] }
				""")!.ToJsonString());
	}

	[Theory]
	[InlineData(null)]
	[InlineData(
		"""{"lessons":[{"text":"Name the state in the test","jobs":[41],"lastAdded":"2026-12-01T08:00:00+00:00"}]}""")]
	[InlineData("not json")]
	public async Task RunAsync_CodeReviewWithoutALesson_LeavesTheListAsItWas(string? list)
	{
		// Arrange
		StartJob();
		if (list is not null)
		{
			await File.WriteAllTextAsync(LessonsPath, list, TestContext.Current.CancellationToken);
		}

		string answer = """
			{ "issue": 42, "reviewer": "code", "verdict": "pass", "findings": [ { "severity": "advisory", "problem": "x" } ] }
			""";

		// Act
		int exitCode = await Cli(answer).RunAsync(["answer", "42", "code"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"SAVED review-code.json{Environment.NewLine}");
		_error.ToString().Should().BeEmpty();
		(await ReadAsync("review-code.json")).Should().Be(answer);
		string? after = File.Exists(LessonsPath)
			? await File.ReadAllTextAsync(LessonsPath, TestContext.Current.CancellationToken)
			: null;
		after.Should().Be(list);
	}

	[Fact]
	public async Task RunAsync_LessonsCantBeSaved_WarnsAndExitsZero()
	{
		// Arrange
		StartJob();
		await File.WriteAllTextAsync(LessonsPath, "not json", TestContext.Current.CancellationToken);

		// Act
		int exitCode = await Cli(ReviewWithALesson)
			.RunAsync(["answer", "42", "code"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"SAVED review-code.json{Environment.NewLine}");
		_error.ToString().TrimEnd().Split('\n').Should().ContainSingle().Which.Should().StartWith("JobFile.Unreadable: ");
		(await ReadAsync("review-code.json")).Should().Be(ReviewWithALesson);
	}

	private JobCli Cli(string input)
	{
		return new JobCli(_pipeline, _output, _error, new StringReader(input));
	}

	private Task<string> ReadAsync(string file)
	{
		return File.ReadAllTextAsync(Path.Combine(_jobs.For(42).Path, file), TestContext.Current.CancellationToken);
	}

	private void StartJob()
	{
		_jobs.For(42).WriteJob(new Job(42, "Title", JobStage.Intake, 1, []));
	}
}
