// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ResearchQuestionsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

// The spec-writer reads untrusted issue text, and its questions are all the researcher, which holds the network, ever
// sees. So only a small, checked set gets through: a few short one-line questions about packages the repository itself
// names, saved from the typed records and never as the text that came in.
public sealed class ResearchQuestionsTests
{
	private static readonly HashSet<string> s_packages = new(StringComparer.Ordinal) { "FluentAssertions", "xunit.v3" };

	[Fact]
	public void Read_FiveWellFormedQuestions_AcceptsThemInOrder()
	{
		// Arrange
		string longest = new('q', 200);
		string json = $$"""
			{ "questions": [
			  { "package": "FluentAssertions", "version": "8.11.0", "question": "Does BeEquivalentTo compare order?" },
			  { "package": "xunit.v3", "version": "3.2.2", "question": "How is a Theory row skipped?" },
			  { "package": "FluentAssertions", "version": "^8.0.0-rc.1+build", "question": "{{longest}}" },
			  { "package": "xunit.v3", "version": "3.*", "question": "What does TestContext.Current hold?" },
			  { "package": "FluentAssertions", "version": "~8", "question": "Is Should() on a null string allowed?" }
			] }
			""";

		// Act
		Outcome<ResearchQuestionSet> read = ResearchQuestions.Read(json, s_packages);

		// Assert
		read.ErrorCode.Should().BeNull(read.Message);
		read.Value!.Questions.Should().Equal(
			new ResearchQuestion("FluentAssertions", "8.11.0", "Does BeEquivalentTo compare order?"),
			new ResearchQuestion("xunit.v3", "3.2.2", "How is a Theory row skipped?"),
			new ResearchQuestion("FluentAssertions", "^8.0.0-rc.1+build", new string('q', 200)),
			new ResearchQuestion("xunit.v3", "3.*", "What does TestContext.Current hold?"),
			new ResearchQuestion("FluentAssertions", "~8", "Is Should() on a null string allowed?"));
	}

	[Fact]
	public void Read_QuestionWithAnotherField_SavesOnlyItsThreeFields()
	{
		// Arrange
		const string Json = """
			{ "extra": "ROOT-VALUE", "questions": [
			  { "package": "FluentAssertions", "version": "8.11.0", "question": "Does BeEquivalentTo compare order?",
			    "note": "NOTE-VALUE" } ] }
			""";

		// Act
		Outcome<ResearchQuestionSet> read = ResearchQuestions.Read(Json, s_packages);
		string saved = ResearchQuestions.Write(read.Value!);

		// Assert
		saved.Should().NotContain("note").And.NotContain("NOTE-VALUE").And.NotContain("extra").And.NotContain("ROOT-VALUE");
		using JsonDocument document = JsonDocument.Parse(saved);
		document.RootElement.EnumerateObject().Select(property => property.Name).Should().Equal("questions");
		JsonElement question =
			document.RootElement.GetProperty("questions").EnumerateArray().Should().ContainSingle().Subject;
		question.EnumerateObject().Select(property => property.Name).Should().Equal("package", "version", "question");
		question.GetProperty("package").GetString().Should().Be("FluentAssertions");
		question.GetProperty("version").GetString().Should().Be("8.11.0");
		question.GetProperty("question").GetString().Should().Be("Does BeEquivalentTo compare order?");
	}

	[Theory]
	[MemberData(nameof(BadQuestions))]
	public void Read_BadQuestions_RefusesWithItsCode(string json, string errorCode)
	{
		// Arrange

		// Act
		Outcome<ResearchQuestionSet> read = ResearchQuestions.Read(json, s_packages);

		// Assert
		read.ErrorCode.Should().Be(errorCode);
		read.Value.Should().BeNull();
	}

	public static TheoryData<string, string> BadQuestions()
	{
		return new TheoryData<string, string>
		{
			{ Set(Enumerable.Repeat(Question(), 6).ToArray()), "Research.TooMany" },
			{ Set(Question(question: new string('q', 201))), "Research.QuestionTooLong" },
			{ Set(Question(question: "one\\ntwo")), "Research.QuestionNotOneLine" },
			{ Set(Question(question: "one\\rtwo")), "Research.QuestionNotOneLine" },
			{ Set(Question(question: "one\\u2028two")), "Research.QuestionNotOneLine" },
			{ Set(Question(question: "one\\u2029two")), "Research.QuestionNotOneLine" },
			{ Set(Question(question: "one\\ttwo")), "Research.QuestionNotOneLine" },
			{ Set(Question(question: "one\\u0085two")), "Research.QuestionNotOneLine" },
			{ Set(Question(package: "Unknown.Package")), "Research.UnknownPackage" },
			{ Set(Question(package: "fluentassertions")), "Research.UnknownPackage" },
			{ Set(Question(), Question(package: "Unknown.Package")), "Research.UnknownPackage" },
			{ "these are not questions", "Research.Unparseable" },
			{ $"[ {Question()} ]", "Research.Unparseable" },
			{ $$"""{ "questions": [], "questions": [ {{Question()}} ] }""", "Research.Unparseable" },
			{ """{ "question": [] }""", "Research.Unparseable" },
			{ """{ "questions": { "package": "FluentAssertions" } }""", "Research.Unparseable" },
			{ """{ "questions": [ "Does BeEquivalentTo compare order?" ] }""", "Research.MalformedQuestion" },
			{
				"""{ "questions": [ { "package": "FluentAssertions", "question": "Does it?" } ] }""",
				"Research.MalformedQuestion"
			},
			{
				"""{ "questions": [ { "version": "8.11.0", "question": "Does it?" } ] }""",
				"Research.MalformedQuestion"
			},
			{
				"""{ "questions": [ { "package": "FluentAssertions", "version": "8.11.0" } ] }""",
				"Research.MalformedQuestion"
			},
			{
				"""{ "questions": [ { "package": "FluentAssertions", "version": 8, "question": "Does it?" } ] }""",
				"Research.MalformedQuestion"
			},
			{ Set(Question(question: "   ")), "Research.MalformedQuestion" },
			{ Set(Question(version: "8.11 .0")), "Research.MalformedQuestion" },
			{ Set(Question(version: "")), "Research.MalformedQuestion" },
			{ Set(Question(version: "8.11.0;x")), "Research.MalformedQuestion" },
			{ Set(Question(version: new string('1', 33))), "Research.MalformedQuestion" },
		};
	}

	[Fact]
	public void Packages_RepositoryTree_ReadsItsDependencyFilesButNotWorktreesOrBuildOutput()
	{
		// Arrange
		using TempDirectory root = new();
		Write(
			root, "factory/Directory.Packages.props",
			"""<Project><ItemGroup><PackageVersion Include="FluentAssertions" Version="8.11.0" /></ItemGroup></Project>""");
		Write(root, "src/App/App.csproj", Project("Serilog"));
		Write(
			root, "package.json",
			"""{ "devDependencies": { "markdownlint-cli2": "0.18.1" }, "dependencies": { "left-pad": "1.3.0" } }""");
		Write(root, ".worktrees/9/App.csproj", Project("Planted.Worktree"));
		Write(root, "obj/x.csproj", Project("Planted.Obj"));
		Write(root, "node_modules/x/package.json", """{ "dependencies": { "planted-module": "1.0.0" } }""");
		Write(root, ".claude/worktrees/w/x.csproj", Project("Planted.Claude"));
		Write(root, "broken/Broken.csproj", "<Project><ItemGroup><PackageReference Include=\"Planted.Broken\" /> not XML");

		// Act
		IReadOnlySet<string> packages = ResearchQuestions.Packages(root.Path);

		// Assert
		packages.Should().BeEquivalentTo("FluentAssertions", "Serilog", "markdownlint-cli2", "left-pad");
	}

	private static string Project(string package)
	{
		return $"""
			<Project Sdk="Microsoft.NET.Sdk">
			  <ItemGroup>
			    <PackageReference Include="{package}" />
			  </ItemGroup>
			</Project>
			""";
	}

	private static void Write(TempDirectory root, string path, string text)
	{
		string file = Path.Combine(root.Path, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, text);
	}

	// A question's JSON, its values written as JSON string contents so a row can hold an escape.
	private static string Question(
		string package = "FluentAssertions", string version = "8.11.0", string question = "Does it compare order?")
	{
		return $$"""{ "package": "{{package}}", "version": "{{version}}", "question": "{{question}}" }""";
	}

	private static string Set(params string[] questions)
	{
		return $$"""{ "questions": [ {{string.Join(", ", questions)}} ] }""";
	}
}
