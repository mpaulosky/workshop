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

	[GeneratedRegex(@"Pipeline\w+=new\((?<arguments>[^;]*)\);")]
	private static partial Regex PipelineConstruction();

	// origin: <name> as one whole argument, so origin: new X(...) or origin: a.B doesn't match.
	[GeneratedRegex(@"(?:^|,)origin:(?<name>\w+)(?:,|$)")]
	private static partial Regex OriginArgument();
}
