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

	// The runner refuses each GitHub call for a repository that isn't trusted, and the script itself refuses nothing:
	// once the config is read, every command reaches JobCli, so a stop, a list and an answer work with no trusted
	// repository.
	[Fact]
	public void JobScript_NoTrustedRepository_StillRunsItsCommands()
	{
		// Arrange
		const string Refusal =
			"if(config.ValueisnotWorkshopConfigsettings)"
			+ "{awaitConsole.Error.WriteLineAsync($\"{config.ErrorCode}:{config.Message}\").ConfigureAwait(false);return1;}";
		const string Run = "returnawaitnewJobCli(";
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "bin", "job.cs");

		// Act
		string code = Compact(File.ReadAllText(path));

		// Assert
		int refused = code.IndexOf(Refusal, StringComparison.Ordinal);
		refused.Should().BePositive("job.cs refuses a config it can't read");
		int run = code.IndexOf(Run, refused, StringComparison.Ordinal);
		run.Should().BePositive("job.cs runs JobCli after it read the config");
		string between = code[(refused + Refusal.Length)..run];
		between.Should().NotContain("return").And.NotContain("throw").And.NotContain("Environment.Exit");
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

	[GeneratedRegex(@"Pipeline\w+=new\((?<arguments>[^;]*)\);")]
	private static partial Regex PipelineConstruction();

	// origin: <name> as one whole argument, so origin: new X(...) or origin: a.B doesn't match.
	[GeneratedRegex(@"(?:^|,)origin:(?<name>\w+)(?:,|$)")]
	private static partial Regex OriginArgument();
}
