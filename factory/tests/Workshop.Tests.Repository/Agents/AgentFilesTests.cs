// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AgentFilesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Text.RegularExpressions;

using Workshop.Jobs;

namespace Workshop.Tests.Repository.Agents;

// The agents are prompts, so their wording isn't tested; their privileges are. Intake and the spec-writer read untrusted
// issue text, and the reviewers and approver read a diff built from it, so none of them may gain a shell or a way to
// write files: the orchestrator saves their answers. The spec-writer runs in the main checkout, whose checks.sh the Gate
// runs, so a Write there could change the checks a job is judged by.
public sealed partial class AgentFilesTests
{
	[Theory]
	[InlineData("workshop-intake", "opus", "Read, Grep, Glob")]
	[InlineData("workshop-spec-writer", "opus", "Read, Grep, Glob")]
	[InlineData("workshop-builder", "opus", "Read, Grep, Glob, Edit, Write, Bash")]
	[InlineData("workshop-reviewer-code", "sonnet", "Read, Grep, Glob")]
	[InlineData("workshop-reviewer-security", "opus", "Read, Grep, Glob")]
	[InlineData("workshop-reviewer-ui", "haiku", "Read, Grep, Glob")]
	[InlineData("workshop-approver", "opus", "Read, Grep, Glob")]
	public void Frontmatter_Agent_HasItsModelAndOnlyItsTools(string name, string model, string tools)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", $"{name}.md");

		// Act
		Dictionary<string, string> frontmatter = Frontmatter.Read(path);

		// Assert
		frontmatter.Should().Contain("name", name).And.Contain("model", model).And.Contain("tools", tools);
		frontmatter.Should().ContainKey("description").And.NotContainKey("disallowedTools").And.NotContainKey("mcpServers");
	}

	// The one piece of wording that is tested: shoot.cs writes its report beside the screenshots, and a UI reviewer sent
	// anywhere else reviews without knowing which routes were skipped.
	[Fact]
	public void Instructions_UiReviewer_ReadsTheShotReportFromTheShotsFolder()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-reviewer-ui.md");

		// Act
		string text = File.ReadAllText(path);

		// Assert
		text.Should().Contain("`factory/jobs/<issue>/shots/shots.json`");
	}

	// A loop waiting on `pgrep -f` matches its own command line and never ends, and a builder waiting on its own
	// background command often never wakes up, so the builder runs every build and test in the foreground, splits a
	// run too long for the timeout, and never answers while a command it started still runs.
	[Fact]
	public void Instructions_Builder_RunsInTheForegroundAndForbidsPollingLoops()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-builder.md");

		// Act
		string text = File.ReadAllText(path);

		// Assert
		text.Should().Contain("## Waiting for a command")
			.And.Contain("Run every build and test in the foreground").And.Contain("600000 ms")
			.And.Contain("Never run one in the").And.Contain("(Bash with `run_in_background`)")
			.And.Contain("one test project at a time").And.Contain("`factory/checks.sh --list`")
			.And.NotContain("may run in the background")
			.And.Contain("Never poll").And.Contain("`pgrep`").And.Contain("`sleep`")
			.And.Contain("Never write your `STATUS` line while a command you started is still running");
	}

	// Builders noted a test that still passed with its criterion's `Fails if:` change, or a variant of it, and stopped;
	// the code reviewer raised the gap and a second round closed it. The builder closes the gap in its first round, and
	// lists one the spec doesn't let it close in a section of its own, which doesn't count as disputed findings.
	[Fact]
	public void Instructions_Builder_ClosesAFailsIfGapBeforeStopping()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-builder.md");
		string approver = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-approver.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("When a test still passes with that change, or with a variant of it you find")
			.And.Contain("A note in `build.md` doesn't close a gap")
			.And.Contain("## Gaps the spec leaves open")
			.And.Contain("with the spec's line that keeps you from closing it")
			.And.Contain("So does a finding on a gap you listed under `## Gaps the spec leaves open`");
		Regex.Replace(File.ReadAllText(approver), @"\s+", " ")
			.Should().Contain("Its `## Gaps the spec leaves open` section lists")
			.And.Contain("treat one no finding covers as an open `warning`");
	}

	// A To-confirm fallback once dropped the only case that ran a bug's path, so the fix's test passed without proving
	// it; and a layout claim only the preview could check was left for the builder to find false after building.
	[Fact]
	public void Instructions_SpecWriter_KeepsTheBugsCaseAndMarksClaimsToCheckFirst()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-spec-writer.md");

		// Act
		string text = File.ReadAllText(path);

		// Assert
		text.Should().Contain("A To-confirm fallback never drops the case that reproduces the bug")
			.And.Contain("names the case that still covers that path, or says the job escalates")
			.And.Contain("**Check first:**");
	}

	// Write access decides whose issue text the Workshop trusts; GitHub's association would trust an organisation's
	// read-only members too. The skill may name author_association only to say it doesn't decide. A repository's own
	// files, such as its factory/triage.md, are its own to word: seed/ holds the Workshop's start of them.
	[Fact]
	public void AgentsSkillsAndDocs_TrustedText_IsNeverDecidedByAnAuthorAssociation()
	{
		// Arrange
		string root = RepositoryRoot.Find();
		IEnumerable<string> files = Directory.EnumerateFiles(Path.Combine(root, ".claude", "agents"), "*.md")
			.Concat(Directory.EnumerateFiles(
				Path.Combine(root, ".claude", "skills"), "SKILL.md", SearchOption.AllDirectories))
			.Concat(new[] { Path.Combine(root, "factory", "docs"), Path.Combine(root, "seed") }
				.Where(Directory.Exists)
				.SelectMany(folder => Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories)))
			.Append(Path.Combine(root, "factory", "CLAUDE.md"));

		string workshopSkill = Path.Combine(root, ".claude", "skills", "workshop", "SKILL.md");

		// Act
		string[] trusting = [.. files.Where(file =>
		{
			string text = File.ReadAllText(file);
			if (file == workshopSkill)
			{
				text = text.Replace("`author_association` doesn't decide it", string.Empty, StringComparison.Ordinal);
			}

			return text.Contains("author_association", StringComparison.OrdinalIgnoreCase)
				|| AssociationValue().IsMatch(text)
				|| text.Contains("owners, members", StringComparison.OrdinalIgnoreCase)
				|| text.Contains("owner, member", StringComparison.OrdinalIgnoreCase);
		}).Select(file => Path.GetRelativePath(root, file))];

		// Assert
		trusting.Should().BeEmpty();
	}

	// Intake decides which protected files the builder may change, so it takes them only from a trusted author's issue
	// body, by exact path, and lists them for the Gate as protectedFiles.
	[Fact]
	public void Instructions_Intake_AcceptsProtectedFilesOnlyByExactPathFromATrustedAuthorsBody()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-intake.md");

		// Act
		string text = File.ReadAllText(path);

		// Assert
		text.Should().Contain("Only the issue body names protected files")
			.And.Contain("`permission` isn't `admin` or `write`").And.NotContain("`MEMBER`")
			.And.Contain("Reject an issue whose change needs a protected path")
			.And.Contain("exact path").And.Contain("Ask (needs-info) when the body names only a folder")
			.And.Contain("\"protectedFiles\": [").And.Contain("`owned` in `factory/workshop.json`");
		text.Should().Contain("On a manual job (the orchestrator says so)");
	}

	// The spec carries intake's protected files to the builder, which may change those and no other protected path.
	[Theory]
	[InlineData("workshop-spec-writer", "`protectedFiles`, each marked `(protected)`, and no other protected path")]
	[InlineData("workshop-builder", "but the ones the\n  spec's Files mark `(protected)`")]
	public void Instructions_SpecAndBuild_ChangeOnlyTheProtectedFilesIntakeNamed(string name, string rule)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", $"{name}.md");

		// Act
		string text = File.ReadAllText(path).ReplaceLineEndings("\n");

		// Assert
		text.Should().Contain(rule);
	}

	// A person read the held job's protected changes before the push, so the approver doesn't escalate them again.
	[Fact]
	public void Instructions_Approver_TakesTheGoAheadOnProtectedChanges()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-approver.md");

		// Act
		string text = File.ReadAllText(path).ReplaceLineEndings("\n");

		// Assert
		text.Should().Contain("unless it's in `gate.json`'s `protectedChanged` and the")
			.And.Contain("orchestrator says a person gave the go-ahead on those changes");
	}

	// The UX reviewer clicks through the job's app, so it gets a browser and nothing else: its own pinned Playwright MCP
	// server, in an isolated profile so jobs never share cookies or storage.
	[Fact]
	public void Frontmatter_UxReviewer_HasOnlyAnIsolatedPinnedPlaywrightServer()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-reviewer-ux.md");

		// Act
		Dictionary<string, string> frontmatter = Frontmatter.Read(path);
		string text = File.ReadAllText(path);

		// Assert
		frontmatter.Should().Contain("name", "workshop-reviewer-ux").And.Contain("model", "sonnet")
			.And.Contain("tools", "Read, Grep, Glob, mcp__playwright__*");
		frontmatter.Should().ContainKey("description").And.ContainKey("mcpServers").And.NotContainKey("disallowedTools");
		text.Should().Contain("\"@playwright/mcp@0.0.86\"").And.Contain("\"--isolated\"").And.Contain("\"--headless\"");

		// Its default is Google Chrome, which a machine may not have; Chromium is the browser Playwright installs itself.
		text.Should().Contain("\"--browser\", \"chromium\"");
	}

	// A test that can't fail for its criterion's "Fails if" change proves nothing, so the spec says the criterion is
	// unproven instead of naming it, and proposes the follow-up that would prove it.
	[Fact]
	public void Instructions_SpecWriter_NamesNoExistingTestThatCantFailForItsCriterion()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-spec-writer.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("Before you name an existing test as a criterion's proof")
			.And.Contain("whether it would fail for the criterion's `Fails if:` change")
			.And.Contain("`Test: unproven by the tests this job may touch`")
			.And.Contain("propose under \"Out of scope\" a follow-up issue");
	}

	// A finding the spec doesn't let the builder fix is marked, so the orchestrator can send it to a person instead of
	// spending a round on it; the mark never lowers its grade.
	[Theory]
	[InlineData("workshop-reviewer-code")]
	[InlineData("workshop-reviewer-security")]
	[InlineData("workshop-reviewer-ui")]
	[InlineData("workshop-reviewer-ux")]
	public void Instructions_Reviewer_MarksAFindingTheSpecDoesntLetTheBuilderFix(string name)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", $"{name}.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("\"specForbidsFix\": false")
			.And.Contain("Set `specForbidsFix` to `true` on a `critical` or `warning` finding the spec doesn't let")
			.And.Contain("The mark never changes a finding's grade")
			.And.Contain("A gap `build.md` lists under `## Gaps the spec leaves open` is still a finding")
			.And.Contain("mark it `true` only when that line does forbid the fix");
	}

	[Theory]
	[InlineData("workshop-reviewer-code")]
	[InlineData("workshop-reviewer-security")]
	[InlineData("workshop-reviewer-ui")]
	[InlineData("workshop-reviewer-ux")]
	public void Instructions_Reviewer_BoundsEachFindingSoTheAnswerComesBackWhole(string name)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", $"{name}.md");

		// Act
		string text = File.ReadAllText(path);
		string answer = Regex.Replace(text[text.IndexOf("## Your answer", StringComparison.Ordinal)..], @"\s+", " ");

		// Assert
		answer.Should().Contain("Keep each finding short, so the whole answer comes back: `problem` and `fix` are one "
			+ "sentence each, a quote is at most 3 lines, and code is named by its `file` and `line`, not pasted.");
	}

	[Fact]
	public void Docs_KindTable_HasARowForEachKindNamingWhatTheGateRefuses()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "docs", "workshop.md");
		string[] rows = [.. File.ReadAllLines(path).Where(line => line.StartsWith("| `", StringComparison.Ordinal))];

		// Act
		string[] wrong = [.. Enum.GetValues<JobKind>()
			.Select(kind => (Name: JobKinds.Name(kind), Refuses: string.Join("; ", Refusals(kind))))
			.Where(kind => !rows.Any(row => row.StartsWith($"| `{kind.Name}` |", StringComparison.Ordinal)
				&& row.EndsWith($"| {kind.Refuses} |", StringComparison.Ordinal)))
			.Select(kind => kind.Name)];

		// Assert
		wrong.Should().BeEmpty("each kind's row in \"Tests follow the code\" ends with what the gate refuses for it");
	}

	// The last cell of a kind's row, from the rules the gate applies.
	private static IEnumerable<string> Refusals(JobKind kind)
	{
		if (JobKinds.CommitsTestsFirst(kind))
		{
			yield return "`Gate.NotTestFirst`: a `src/` change with no test commit before it";
		}

		if (JobKinds.ChangesNoTests(kind))
		{
			yield return "`Gate.KindViolation`: any changed test file";
		}

		if (JobKinds.ChangesNoCode(kind))
		{
			yield return "`Gate.KindViolation`: any changed `src/` file";
		}
	}

	[Theory]
	[InlineData("workshop-intake")]
	[InlineData("workshop-spec-writer")]
	public void Instructions_IntakeAndSpecWriter_PointAtWhatTheGateRefusesForEachKind(string name)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", $"{name}.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain(
			"what the gate refuses for each kind is in factory/docs/workshop.md, \"Tests follow the code\"");
	}

	[Fact]
	public void Instructions_Intake_MakesASeverityRaisingJobAChange()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-intake.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("A job that raises an analyzer rule's severity, or turns a rule on, is a `change`");
	}

	[Fact]
	public void Instructions_SpecWriter_AllowsTheAnalyzersOwnFixesAndProvesTheSeverityWithATest()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-spec-writer.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("its first criterion is a test that reads the rule's severity")
			.And.Contain("the analyzer's own code fix in any file the rule flags, tests included")
			.And.Contain("Any other fix in any flagged file, listed or not, such as a rename or a suppression,")
			.And.Contain("a suppression, is not allowed unless a criterion names it");
	}

	[Fact]
	public void Instructions_Builder_MakesOnlyTheAnalyzersOwnFixesAndListsThem()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-builder.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("make only the analyzer's own code fix")
			.And.Contain("the build flags lines the spec didn't list, tests included")
			.And.Contain("may also make the analyzer's own fixes in any file")
			.And.Contain("`## Analyzer fixes` in `build.md`")
			.And.Contain("any other fix it would need in any flagged file, listed or not, stop with `STATUS: BLOCKED`");
	}

	[Fact]
	public void Instructions_CodeReviewer_AllowsOnlyTheAnalyzersListedFixesOutsideTheSpec()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "agents", "workshop-reviewer-code.md");

		// Act
		string text = Regex.Replace(File.ReadAllText(path), @"\s+", " ");

		// Assert
		text.Should().Contain("a change to an unlisted file is allowed when it's the analyzer's own code fix for that rule")
			.And.Contain("`build.md` lists it under `## Analyzer fixes`; any other is a finding");
	}

	// GitHub's author_association values, as whole words.
	[GeneratedRegex(@"\b(OWNER|MEMBER|COLLABORATOR)\b")]
	private static partial Regex AssociationValue();
}
