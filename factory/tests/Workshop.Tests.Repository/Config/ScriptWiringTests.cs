// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ScriptWiringTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Text.RegularExpressions;

namespace Workshop.Tests.Repository.Config;

// The scripts under factory/bin, read as text: each only wires the engine's classes together, and no test runs it, so
// an argument it drops would leave every engine test green. Comments and whitespace are left out before matching, so
// a line break moves nothing and a commented-out line counts as gone.
public sealed partial class ScriptWiringTests
{
	// A go-ahead reads GitHub's main through the origin check job.cs hands Pipeline; without it every go-ahead fails
	// closed with Gate.OriginUnverified. The check is built from the configured repository and the person's trusted
	// repositories, and the very variable it's assigned to is what Pipeline gets as origin.
	[Fact]
	public void JobScript_BuildsGitHubOriginCheckFromSettingsAndPassesItToPipeline()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "job.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		Match check = OriginCheck().Match(code);
		check.Success.Should().BeTrue(
			"job.cs builds a GitHubOriginCheck from settings.Repository and the repositories "
			+ "TrustedRepositories.Variable names");
		Match pipeline = PipelineConstruction().Match(code);
		pipeline.Success.Should().BeTrue("job.cs builds a Pipeline");
		Match origin = OriginArgument().Match(pipeline.Groups["arguments"].Value);
		origin.Success.Should().BeTrue("job.cs passes Pipeline an origin: argument");
		origin.Groups["name"].Value.Should().Be(
			check.Groups["name"].Value, "Pipeline's origin is the GitHubOriginCheck job.cs built");
	}

	[Fact]
	public void Compact_BlockCommentedOriginCheck_RemovesOnlyTheComments()
	{
		// Arrange
		const string code =
			"""
			a();
			/*
			GitHubOriginCheck origin = new(git, gh, settings.Repository,
				TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)));
			*/
			b(); /* c */ d();
			""";

		// Act
		string compact = Compact(code);

		// Assert
		compact.Should().Be("a();b();d();");
	}

	[Theory]
	[InlineData("/* https://example */\nb();")]
	[InlineData("// src/*\nb(); /* c */")]
	public void Compact_CommentMarkerInsideAComment_FollowsTheOuterComment(string code)
	{
		// Act
		string compact = Compact(code);

		// Assert
		compact.Should().Be("b();");
	}

	// The checked repository a go-ahead's protected changes are read from is made in the person's cache folder, which
	// sandboxed commands can't write, by both scripts that build the read.
	[Theory]
	[InlineData("gate.cs")]
	[InlineData("job.cs")]
	public void Script_ProtectedPatch_IsReadInTheCacheFolder(string script)
	{
		// Arrange
		const string Construction = "newGitProtectedPatch(";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", script);

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		code.Split(Construction).Should().HaveCount(2, $"{script} builds one GitProtectedPatch");
		code.Should().Contain(Construction + "git,GateFolder.Cache())");
		code.Should().NotContain("GetTempPath").And.NotContain("TMPDIR");
	}

	// Without the folder the Gate records and reuses nothing, with every engine test green, and in the repository or the
	// temporary folder a job's commands could plant a count.
	[Fact]
	public void GateScript_TestedTree_IsKeptInTheCacheFolder()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "gate.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		Match gate = Regex.Match(code, @"\bGategate=new\((?<arguments>[^;]*)\);");
		gate.Success.Should().BeTrue("gate.cs builds a Gate");
		Arguments(gate.Groups["arguments"].Value)
			.Where(argument => argument.StartsWith("testedTreeFolder:", StringComparison.Ordinal))
			.Should().Equal("testedTreeFolder:GateFolder.Cache()");
		code.Split("testedTreeFolder").Should().HaveCount(2, "gate.cs names the folder once");
	}

	// gate.cs is the only place that builds the Gate a person runs: without the push it would refuse every one, and
	// with the configured repository as its own trusted list a sandboxed command could name where a push goes.
	[Fact]
	public void GateScript_Gate_GetsThePushForTheTrustedRepository()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "gate.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		const string Construction = "Gategate=new(";
		code.Should().Contain(Construction);
		string construction = code[code.IndexOf(Construction, StringComparison.Ordinal)..];
		construction[..construction.IndexOf(';', StringComparison.Ordinal)].Should().Contain(
			"branchPush:newGitBranchPush(git,settings?.Repository,"
			+ "TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)),"
			+ "GateFolder.Cache())");
	}

	// clean.cs is the only place that builds the CleanCli a person runs: with the configured repository as its own
	// trusted list a sandboxed command could name where branches are deleted, and a plain GhPullRequests would leave
	// gh to read the repository from the checkout's origin.
	[Fact]
	public void CleanScript_CleanCli_GetsTheTrustedRepositoryAndTheCacheFolder()
	{
		// Arrange
		const string Trusted =
			"TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable))";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "clean.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		code.Should().Contain(
			"newCleanCli(root.FullName,newProcessCommandRunner(\"git\"),"
			+ $"CleanCli.PullRequests(newProcessCommandRunner(\"gh\"),settings.Repository,{Trusted}),"
			+ $"Console.Out,Console.Error,settings.Repository,{Trusted},GateFolder.Cache())");
		code.Should().NotContain("newGhPullRequests(");
	}

	// A config clean.cs can't read names no repository it could trust: it's refused as job.cs refuses it, before
	// anything is built to run.
	[Fact]
	public void CleanScript_ConfigItCantRead_IsRefusedBeforeCleanCliIsBuilt()
	{
		// Arrange
		const string Load =
			"Outcome<WorkshopConfig>config=WorkshopConfig.Load(Path.Combine(root.FullName,\"factory\",\"config.json\"));";
		const string Refusal =
			"if(config.ValueisnotWorkshopConfigsettings)"
			+ "{awaitConsole.Error.WriteLineAsync($\"{config.ErrorCode}:{config.Message}\").ConfigureAwait(false);return1;}";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "clean.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		code.Should().Contain(Load + Refusal, "the config of the repository it found is loaded, and refused when unread");
		int built = code.IndexOf("newCleanCli(", StringComparison.Ordinal);
		built.Should().BePositive("clean.cs builds a CleanCli");
		code.IndexOf(Load + Refusal, StringComparison.Ordinal).Should().BeLessThan(built);
	}

	// job.cs calls GitHub outside the sandbox, and gh fills {owner}/{repo} from the checkout's origin, which sandboxed
	// commands can change: both adapters get the one runner that names the trusted repository itself.
	[Fact]
	public void JobScript_IssuesAndPullRequests_GetTheRunnerThatNamesTheTrustedRepository()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "job.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		Match runner = NamingRunner().Match(code);
		runner.Success.Should().BeTrue(
			"job.cs assigns CleanCli.Gh over gh, with settings.Repository and the repositories "
			+ "TrustedRepositories.Variable names, to a variable");
		foreach (string adapter in new[] { "GhIssueTracker", "GhPullRequests" })
		{
			MatchCollection built = Regex.Matches(code, $@"\b{adapter}\w+=new\((?<arguments>[^;]*)\);|new{adapter}\(");
			built.Should().ContainSingle($"job.cs builds one {adapter}")
				.Which.Groups["arguments"].Value.Should().Be(
					runner.Groups["name"].Value, $"{adapter} calls gh through the runner that names the repository");
		}
	}

	// The runner refuses each GitHub call for a repository that isn't trusted, and neither script refuses anything
	// itself: once the config is read, every job.cs command reaches JobCli, so a stop, a list and an answer work with
	// no trusted repository, and dashboard.cs reaches DashboardCli, so the board still shows.
	[Theory]
	[InlineData("job.cs", "returnawaitnewJobCli(")]
	[InlineData("dashboard.cs", "returnawaitnewDashboardCli(")]
	public void Script_NoTrustedRepository_StillRunsItsCommands(string script, string run)
	{
		// Arrange
		const string Refusal =
			"if(config.ValueisnotWorkshopConfigsettings)"
			+ "{awaitConsole.Error.WriteLineAsync($\"{config.ErrorCode}:{config.Message}\").ConfigureAwait(false);return1;}";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", script);

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		int refused = code.IndexOf(Refusal, StringComparison.Ordinal);
		refused.Should().BePositive($"{script} refuses a config it can't read");
		int ran = code.IndexOf(run, refused, StringComparison.Ordinal);
		ran.Should().BePositive($"{script} runs its commands after it read the config");
		string between = code[(refused + Refusal.Length)..ran];
		between.Should().NotContain("return").And.NotContain("throw").And.NotContain("Environment.Exit");
	}

	// dashboard.cs asks GitHub for a job's checks outside the sandbox, and plain gh asks the repository the
	// checkout's origin names, which sandboxed commands can change: its one GhPullRequests gets the runner that names
	// the trusted repository, the probe gets that GhPullRequests itself, and nothing else there runs gh.
	[Fact]
	public void DashboardScript_PullRequests_GetTheRunnerThatNamesTheTrustedRepository()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "dashboard.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		Match runner = DashboardRunner().Match(code);
		runner.Success.Should().BeTrue(
			"dashboard.cs assigns CleanCli.Gh over a gh runner it makes right there, with settings.Repository and the "
			+ "repositories TrustedRepositories.Variable names, to a variable");
		code.Split("\"gh\"").Should().HaveCount(2, "dashboard.cs names gh once, inside CleanCli.Gh");
		Match built = Regex.Matches(code, @"\bGhPullRequests(?<name>\w+)=new\((?<arguments>[^;]*)\);|newGhPullRequests\(")
			.Should().ContainSingle("dashboard.cs builds one GhPullRequests").Subject;
		string pulls = built.Groups["name"].Success ? built.Groups["name"].Value : $"newGhPullRequests({RunnerName()})";
		if (built.Groups["name"].Success)
		{
			built.Groups["arguments"].Value.Should().Be(
				RunnerName(), "GhPullRequests calls gh through the runner that names the repository");
		}

		Match probe = Regex.Matches(code, @"\bLiveApproveProbe\w+=new\((?<arguments>[^;]*)\);|newLiveApproveProbe\(")
			.Should().ContainSingle("dashboard.cs builds one LiveApproveProbe").Subject;
		probe.Groups["arguments"].Success.Should().BeTrue("dashboard.cs assigns its LiveApproveProbe to a variable");
		Arguments(probe.Groups["arguments"].Value).Should().HaveCount(4).And.HaveElementAt(
			2, pulls, "the probe's pull requests are that GhPullRequests itself, with nothing around it");

		string RunnerName() => runner.Groups["name"].Value;
	}

	[Theory]
	[InlineData("a,b", new[] { "a", "b" })]
	[InlineData("a,newB(c,d),e", new[] { "a", "newB(c,d)", "e" })]
	[InlineData("newA(newB(c,d),e)", new[] { "newA(newB(c,d),e)" })]
	public void Arguments_NestedCalls_SplitsOnlyAtTheOutermostCommas(string list, string[] expected)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(list);

		// Act
		List<string> arguments = Arguments(list);

		// Assert
		arguments.Should().Equal(expected);
	}

	// Both notes are in the bullet of the script they describe, so a reader of that script's notes finds them.
	[Theory]
	[InlineData(
		"- `job.cs new`, which labels", "\n- ",
		"`GhPullRequests` reads each of its lists to the last page, and one with more than 50 pages fails with "
		+ "`GitHub.TooManyPages`, naming the list, except the closed pull requests into `main`, which end at their "
		+ "first 50 pages, the most recently updated, with no further read to compare them with.")]
	[InlineData(
		"- `dashboard.cs` writes", "\n- `ci.cs",
		"It asks GitHub only about the trusted repository, through `CleanCli.Gh` as `job.cs` does, and with none the "
		+ "board still shows, with the checks unknown.")]
	public void FactoryNotes_GitHubCalls_NameThePageLimitAndTheDashboardsRepository(
		string from, string to, string sentence)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(from);
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "CLAUDE.md");

		// Act
		string notes = File.ReadAllText(path).ReplaceLineEndings("\n");

		// Assert
		int start = notes.IndexOf(from, StringComparison.Ordinal);
		start.Should().BeGreaterThanOrEqualTo(0, $"factory/CLAUDE.md has the bullet that starts with {from}");
		int end = notes.IndexOf(to, start + from.Length, StringComparison.Ordinal);
		end.Should().BePositive("another bullet follows it");
		string bullet = Whitespace().Replace(notes[start..end], " ");
		bullet.Should().Contain(sentence);
		bullet.Should().NotContain(
			"`GhPullRequests` reads each of its lists to the last page, and one with more than 50 pages fails with "
			+ "`GitHub.TooManyPages`, naming the list.",
			"the closed pull requests are an exception");
	}

	// The size a list's call asks for and the size that marks its last page are one number, GhCalls.PageSize, so the
	// two can't differ: every per_page in GhPullRequests.cs is built from it.
	[Fact]
	public void GhPullRequests_PageSize_ComesFromGhCalls()
	{
		// Arrange
		const string Asked = "per_page=";
		const string Size = "{GhCalls.PageSize}";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "src", "Workshop", "Issues", "GhPullRequests.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		string[] parts = code.Split(Asked);
		parts.Should().HaveCountGreaterThan(1, "GhPullRequests.cs asks for a page's size");
		parts.Skip(1).Should().OnlyContain(
			after => after.StartsWith(Size, StringComparison.Ordinal),
			"each per_page is followed by exactly {0}", Size);
	}

	// The codes of a list that can't be read whole are in the bullet that tells how GhPullRequests reads its lists.
	[Theory]
	[InlineData(
		"A list of more than one page is read again until two reads in a row hold the same items, and one that still "
		+ "changes after 5 reads fails with `GitHub.ListChanged`, naming the list.")]
	[InlineData(
		"Check runs on a commit with 1000 check suites or more, the most GitHub gives runs for, fail with "
		+ "`GitHub.TooManyCheckSuites`.")]
	[InlineData(
		"The suites are the commit's own, asked for once after its check runs are read, as the `total_count` of "
		+ "`commits/<sha>/check-suites`, and a count GitHub doesn't give fails the list.")]
	public void FactoryNotes_ListsNotReadWhole_NameTheirCodes(string sentence)
	{
		// Arrange
		const string From = "- `job.cs new`, which labels";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "CLAUDE.md");

		// Act
		string notes = File.ReadAllText(path).ReplaceLineEndings("\n");

		// Assert
		int start = notes.IndexOf(From, StringComparison.Ordinal);
		start.Should().BeGreaterThanOrEqualTo(0, $"factory/CLAUDE.md has the bullet that starts with {From}");
		int end = notes.IndexOf("\n- ", start + From.Length, StringComparison.Ordinal);
		end.Should().BePositive("another bullet follows it");
		string bullet = Whitespace().Replace(notes[start..end], " ");
		bullet.Should().Contain(sentence);
	}

	// factory/CLAUDE.md goes to every repository the Workshop is applied to, and this class doesn't: the note that names
	// its test has to say so, or it sends their readers to a test they don't have.
	[Fact]
	public void FactoryNotes_PushWiringTest_IsSaidToBeTheWorkshopsOwn()
	{
		// Arrange
		const string From = "- `gate.cs` runs the main checkout's";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "CLAUDE.md");

		// Act
		string notes = File.ReadAllText(path).ReplaceLineEndings("\n");

		// Assert
		int start = notes.IndexOf(From, StringComparison.Ordinal);
		start.Should().BeGreaterThanOrEqualTo(0, $"factory/CLAUDE.md has the bullet that starts with {From}");
		int end = notes.IndexOf("\n- ", start + From.Length, StringComparison.Ordinal);
		end.Should().BePositive("another bullet follows it");
		string bullet = Whitespace().Replace(notes[start..end], " ");
		bullet.Should().Contain(
			"`gate.cs` builds the push from `settings?.Repository` and that variable, which "
			+ "`ScriptWiringTests.GateScript_Gate_GetsThePushForTheTrustedRepository` pins, a test in the Workshop's own "
			+ "repository that the repositories it's applied to don't get.");
	}

	// A call's arguments, split at the commas outside every pair of brackets.
	private static List<string> Arguments(string list)
	{
		List<string> arguments = [];
		int depth = 0;
		int start = 0;
		for (int at = 0; at < list.Length; at++)
		{
			switch (list[at])
			{
				case '(':
					depth++;
					break;
				case ')':
					depth--;
					break;
				case ',' when depth == 0:
					arguments.Add(list[start..at]);
					start = at + 1;
					break;
				default:
					break;
			}
		}

		arguments.Add(list[start..]);
		return arguments;
	}

	// The code without its // and /* */ comments and with no whitespace at all.
	private static string Compact(string code) =>
		Whitespace().Replace(Comment().Replace(code, string.Empty), string.Empty);

	// Both kinds in one pattern: whichever opens first is removed whole, so a marker inside it opens or closes nothing.
	[GeneratedRegex(@"//[^\n]*|/\*[\s\S]*?\*/")]
	private static partial Regex Comment();

	[GeneratedRegex(@"\s+")]
	private static partial Regex Whitespace();

	// GitHubOriginCheck <name> = new(git, gh, settings.Repository, TrustedRepositories.Parse(...Variable)): the
	// repository is the argument just before the trusted repositories, the last one.
	[GeneratedRegex(
		@"GitHubOriginCheck(?<name>\w+)=new\([^;]*?,settings\.Repository,"
		+ @"TrustedRepositories\.Parse\(Environment\.GetEnvironmentVariable\(TrustedRepositories\.Variable\)\)\);")]
	private static partial Regex OriginCheck();

	// ICommandRunner <name> = CleanCli.Gh(gh, settings.Repository, TrustedRepositories.Parse(...Variable)).
	[GeneratedRegex(
		@"ICommandRunner(?<name>\w+)=CleanCli\.Gh\(gh,settings\.Repository,"
		+ @"TrustedRepositories\.Parse\(Environment\.GetEnvironmentVariable\(TrustedRepositories\.Variable\)\)\);")]
	private static partial Regex NamingRunner();

	// ICommandRunner <name> = CleanCli.Gh(new ProcessCommandRunner("gh"), settings.Repository,
	// TrustedRepositories.Parse(...Variable)): the gh runner is made inside the call, so nothing else can use it.
	[GeneratedRegex(
		@"ICommandRunner(?<name>\w+)=CleanCli\.Gh\(newProcessCommandRunner\(""gh""\),settings\.Repository,"
		+ @"TrustedRepositories\.Parse\(Environment\.GetEnvironmentVariable\(TrustedRepositories\.Variable\)\)\);")]
	private static partial Regex DashboardRunner();

	[GeneratedRegex(@"Pipeline\w+=new\((?<arguments>[^;]*)\);")]
	private static partial Regex PipelineConstruction();

	// origin: <name> as one whole argument, so origin: new X(...) or origin: a.B doesn't match.
	[GeneratedRegex(@"(?:^|,)origin:(?<name>\w+)(?:,|$)")]
	private static partial Regex OriginArgument();
}
