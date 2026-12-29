// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProcessDocsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using Workshop.Tests.Repository.Agents;

namespace Workshop.Tests.Repository.Docs;

// The documents that say how the Workshop works, held to what it does. Texts are compared with each run of whitespace
// as one space, and as whole sentences, bullets or paragraphs: an exception added after a matched opening would pass.
public sealed class ProcessDocsTests
{
	private const string Marker = "<!-- Rules only this repository follows go below. -->";

	private const string RoundDefinition =
		"One attempt at a Job, by the builder or, on the manual track, by a person. Each move to Build starts the next "
		+ "one, except after a conflict with `main`, a send-back for tests or a widening that gives no extra Rounds, "
		+ "which keep the Round. A Job gets three Rounds, and two extra ones, once, when review findings or the "
		+ "approver's changes need more: five in all. A Job on the manual track gets no extra ones. A failure with no "
		+ "Round left escalates the Job instead of sending it back, and a failed Gate never takes the extra Rounds. A "
		+ "person who sends an escalated Job back gives it one more Round.";

	private const string GateDefinition =
		"The Checks plus the Workshop's own rules for a Job (protected paths, test-first, coverage, test count and its "
		+ "Kind), run on the Job's commits before anything is pushed.";

	private const string SharedProtectedPathsRule =
		"- **Protected paths:** an issue that names protected files is labelled `workshop` like any other, and isn't "
		+ "split or sent to `manual-run`, as long as its author has write access to the repository. The builder changes "
		+ "them. A person reads the diff before anything is pushed only where `personReviewsProtected` in "
		+ "`factory/config.json` is `true`, as it is when left out; with `false`, the reviewers and the approver judge "
		+ "it instead. Only the issue body names protected files: a comment can't add one, so a person with write access "
		+ "edits the body or files a new issue.";

	private const string WorkshopDoc = "factory/docs/workshop.md";

	private const string EngineNotes = "factory/CLAUDE.md";

	private const string QuestionParagraph = "The terminal scrolls, so a question about a job";

	private const string AskBullet = "- `job.cs ask <issue>`";

	// Every term seed/CONTEXT.md defines, in its order: the glossary takes each over.
	private static readonly string[] _seedTerms =
	[
		"Workshop", "Job", "Kind", "Risk", "Surface", "Pipeline", "Stage", "Round", "Escalated", "Checks", "Gate",
		"Merge Gate", "Manual track", "Manual Gate",
	];

	// The by-hand lint commands that take their files from git: how each starts and how it ends.
	private static readonly (string Start, string End)[] _listingCommands =
	[
		("git ls-files -z '*.html' | ", " | xargs -0 pnpm exec html-validate"),
		("git ls-files -z '*.sh' | ", " | xargs -0 shellcheck"),
		("git ls-files -z '*.sh' | ", " | xargs -0 shfmt -d"),
	];

	// Names a command can split, expand, quote or read as an option, without their extension. Scratch adds the one that
	// isn't UTF-8.
	private static readonly string[] _oddNames =
	[
		"plain", "two words", " leading space", "-option", "*", "quote\"mark", "café", "line\nbreak",
		"sub folder/inner file",
	];

	private static readonly string[] _workflowFolders = [".github/workflows", "templates/.github/workflows"];

	private static readonly string[][] _environments =
	[
		["Environment", "Secrets", "Read by", "Deployment branches", "Added when"],
		[
			"`ci`", "Auth0 settings and E2E test users (`TEST_ENV`)", "The CI test jobs",
			"`main` and `refs/pull/*/merge`", "After going public, with the CI workflow in place",
		],
		[
			"`review`", "`CLAUDE_CODE_OAUTH_TOKEN`", "A GitHub Claude Review workflow, if one is added",
			"`refs/pull/*/merge` (and `main` under `pull_request_target`)",
			"After going public, with that workflow in place",
		],
		[
			"`release`", "`RELEASE_PR_PAT` (fine-grained), and the token for release posts",
			"Release workflows and Update Branches", "`main` (and tags `v*` if releases are tag-triggered)",
			"After going public, with a release workflow in place",
		],
		[
			"`triage`", "`ANTHROPIC_API_KEY`", "`triage.yml`, for the proposal on each new issue", "`main`",
			"With `triage.yml` in place",
		],
		[
			"`security-audit`", "`SECURITY_AUDIT_TOKEN`", "No workflow in the Workshop's own repository", "`main`",
			"2026-12-21, before any workflow reads it",
		],
	];

	private static readonly string[][] _findingLevels =
	[
		[
			"Level", "What it means", "At Review", "At Approve", "What becomes a follow-up",
			"When the Rounds run out",
		],
		[
			"`critical`",
			"The change is wrong as it stands: a bug in code that runs, a criterion with no real test, an exploitable "
			+ "hole, or a page or flow the spec asks for that doesn't work",
			"The job goes to Build; to Spec when only tests are missing; or to Approve for a ruling when the spec "
			+ "forbids the fix, the fix needs the spec, or the builder disputed a finding",
			"While it's open, the approver rules it `build` or `spec` and answers `changes`; it escalates instead when "
			+ "the fix needs a protected file the issue doesn't name, or a product choice the issue doesn't settle",
			"Never",
			"The job takes its two extra Rounds, once, and then escalates",
		],
		[
			"`warning`",
			"A security weakness, such as one that needs another mistake to be exploited",
			"The same as `critical`",
			"The same as `critical`",
			"Never",
			"The same as `critical`",
		],
		[
			"`advisory`",
			"Anything else worth fixing, such as naming, docs, spacing or hardening",
			"Alone, it sends no job back: it waits for the approver's ruling. When another finding sends the job back, "
			+ "the builder gets it too",
			"The approver rules it `build`, `spec`, `follow-up` or `drop`; `build` and `spec` send the job back. One "
			+ "that's really a gap counts as an open `warning`",
			"Only when it's ruled `follow-up`: separate work, or a fix in a protected file the issue doesn't name",
			"Ruled `build` or `spec`, the same as `critical`; otherwise the job goes on without it",
		],
	];

	// These two comments are the engine's, the same in every repository, so they hold for both values of the setting.
	[Theory]
	[InlineData(
		"factory/src/Workshop/Gates/ProtectedPaths.cs",
		"public static class ProtectedPaths",
		"<summary> Matches changed paths against <c>protectedPaths</c> in <c>factory/config.json</c>: the paths a job "
		+ "changes only when intake names the file or <c>gate.jobsMayAddFiles</c> lets the job add it, and then only after "
		+ "a person's review where <c>personReviewsProtected</c> is <c>true</c>. </summary>")]
	[InlineData(
		"factory/src/Workshop/Dashboards/StageIndicators.cs",
		"private static List<JobIndicator> Intake(JobFolder folder)",
		"The protected files wait on a person, who reads every change to them before the push, only where "
		+ "personReviewsProtected is true; elsewhere the reviewers and the approver judge them.")]
	public void Comments_EngineOnProtectedFiles_SayAPersonReviewsOnlyWhereTheSettingIsTrue(
		string file, string declaration, string expected)
	{
		// Arrange
		string[] lines = [.. Raw(file).Split('\n').Select(line => line.Trim())];

		// Act
		int at = Array.IndexOf(lines, declaration);
		at.Should().BeGreaterThan(0, $"{file} should declare {declaration}");
		IEnumerable<string> comment = lines[..at]
			.Reverse()
			.TakeWhile(line => line.StartsWith("//", StringComparison.Ordinal))
			.Reverse()
			.Select(line => line.TrimStart('/'));

		// Assert
		OneSpaced(string.Join(' ', comment)).Should().Be(expected);
	}

	[Fact]
	public void PullRequestTemplate_AutoMerge_IsArmedOnEveryPullRequest()
	{
		// Arrange
		string template = OneSpaced(Raw(".github/pull_request_template.md"));

		// Act
		string danger = SkillText.Between(template, "## Merge Danger", "A revert doesn't undo");

		// Assert
		danger.Trim().Should().Be(
			"## Merge Danger <!-- What a repository that reapplies this must know or do, and whether it changes what runs "
			+ "outside the sandbox or decides what passes. Auto-merge is armed all the same, as on every pull request here "
			+ "(CLAUDE.md). Leave the section empty when there's none.");
		Regex.Count(template, @"auto[-\s]?merge", RegexOptions.IgnoreCase).Should().Be(1);
		Bullet(Raw("CLAUDE.md"), "- Open every pull request here").Should().Be(
			"- Open every pull request here with auto-merge armed (`gh pr merge <n> --auto --squash`) and a milestone, "
			+ "which `Milestone` asks for: the `main` ruleset merges it once `Checks`, `Milestone` and `Targets` pass on "
			+ "an up-to-date branch, and the milestone's close publishes its Release (`RELEASE_CADENCE` is `milestone` "
			+ "here). `Targets` reapplies the branch to each repository in `ci.yml`'s `target` matrix and builds it, when "
			+ "the change touches what a reapply copies. Review the branch before the push.");
	}

	// The row says no workflow reads the token, so the workflows are read too: this repository's and the templates'.
	[Fact]
	public void EnvironmentsTable_SecurityAudit_NamesItsSecretItsBranchAndThatNoWorkflowReadsIt()
	{
		// Arrange
		string docs = Raw("factory/docs/workshop.md");
		string[] names = ["security-audit", "SECURITY_AUDIT_TOKEN"];

		// Act
		string[][][] tables = Tables(Section(docs, "## GitHub environments").Body);
		string[][] workflows =
		[
			.. _workflowFolders.Select(folder =>
				Directory.GetFiles(Path.Combine(RepositoryRoot.Find(), folder), "*", SearchOption.AllDirectories)),
		];

		// Assert
		tables.Should().ContainSingle();
		tables[0].Should().BeEquivalentTo(_environments, options => options.WithStrictOrdering());
		workflows.Should().AllSatisfy(files => files.Should().NotBeEmpty());
		foreach (string name in names)
		{
			Regex.Count(docs, Regex.Escape(name), RegexOptions.IgnoreCase).Should().Be(1, $"only the row names {name}");
			workflows.SelectMany(files => files)
				.Where(file => File.ReadAllText(file).Contains(name, StringComparison.OrdinalIgnoreCase))
				.Should().BeEmpty($"the row says no workflow reads {name}");
		}
	}

	[Fact]
	public void FindingsTable_ThreeLevels_AgreeWithTheApproverOnWhatSendsAJobBack()
	{
		// Arrange
		string docs = Raw("factory/docs/workshop.md");

		// Act
		(string body, string next) = Section(docs, "## What a finding leads to");
		string[][][] tables = Tables(body);
		string below = OneSpaced(body[(body.LastIndexOf("|\n", StringComparison.Ordinal) + 1)..]);
		string[] approver = Blocks(Raw(".claude/agents/workshop-approver.md"));

		// Assert
		next.Should().Be("## Escalate to a human");
		tables.Should().ContainSingle();
		tables[0].Should().BeEquivalentTo(_findingLevels, options => options.WithStrictOrdering());
		below.Should().Be("A manual job never takes the extra Rounds: its person gets the rulings and decides.");
		approver.Should()
			.Contain(
				"An open `critical` or `warning` finding is never only filed or dropped: rule it `build` or `spec`. One "
				+ "whose fix needs a protected file the issue doesn't name is escalated, with the ruling `spec`.")
			.And.Contain(
				"When any leftover is ruled `build` or `spec`, the decision is `changes`, and `mustFix` lists all of them "
				+ "together, whatever their severity, each with its file and what the fix has to do. A fix in a file the "
				+ "diff doesn't change is no follow-up for that alone. Set `\"needsSpec\": true` when any ruling is "
				+ "`spec`. Both hold unless you escalate: the decision is then `escalate`, the rulings stay as they are, "
				+ "and `needsSpec` is left out or `false`, since it's `true` only on `changes`.");
	}

	[Fact]
	public void SeedContext_Round_CountsTheExtraRounds()
	{
		// Arrange
		string text = OneSpaced(Raw("seed/CONTEXT.md"));

		// Act
		string entry = SkillText.Between(text, "**Round**:", "**Escalated**:");

		// Assert
		entry.Trim().Should().Be($"**Round**: {RoundDefinition} _Avoid_: Iteration, retry");
	}

	[Fact]
	public void Readme_Queueing_SaysWhenTriageAddsTheLabelAndWhatTurnsItOn()
	{
		// Arrange
		string text = Raw("README.md");

		// Act
		string section = SkillText.Between(text, "## Changing the Workshop", "A person's change, on a branch:");
		string queueing = Bullet(section, "- A person adds the label");

		// Assert
		queueing.Should().Be(
			"- A person adds the label, with one exception: while the repository variable `TRIAGE_QUEUES` is `true`, "
			+ "`.github/workflows/triage.yml` adds `workshop` by itself to a new issue whose author has write access and "
			+ "that it finds clean, after its blockers and its milestone (`factory/docs/workshop.md`, \"The triage "
			+ "proposal\"). With the variable unset or any other value, only a person adds it.");
	}

	// The note below the marker in factory/triage.md says the same, so the two can't name different files.
	[Fact]
	public void Readme_ProtectedFiles_SaysWhichOnesAnIssueStillHasToName()
	{
		// Arrange
		const string start = "An issue whose author";
		const string stillNamed =
			"It still has to name `.claude/settings.json`, `.claude/settings.local.json`, `personal/settings.json`, "
			+ "`factory/config.json`, `factory/workshop.json` and any file under `.claude/hooks/`, "
			+ "`.github/hooks/` or `.github/workflows/`.";
		string readme = Raw("README.md");
		string triage = Raw("factory/triage.md");

		// Act
		string section = SkillText.Between(readme, "## Changing the Workshop", "A person's change, on a branch:");
		string bullet = Bullet(section, "- When the job changes a protected path");
		string note = Bullet(triage[Shared(triage).Length..], "- **Protected paths:**");

		// Assert
		bullet.Should().Contain(start).And.NotContain("The issue still has to name each protected file");
		bullet[bullet.IndexOf(start, StringComparison.Ordinal)..].Should().Be(
			"An issue whose author has write access needn't name each protected file, since `gate.jobsMayAddFiles` is "
			+ "`true` here: a job adds the ones its work needs. " + stillNamed
			+ " A manual Job still merges only on a person's go-ahead.");
		note.Should().Contain(stillNamed);
	}

	// Gate and Round are compared whole in both files, since the glossary must give them as seed/CONTEXT.md does. The
	// seed's other terms start with the seed's whole definition, read from the seed, and may go on after it. "Protected
	// path" is compared whole too, in the glossary only, since the seed doesn't define it.
	[Theory]
	[InlineData("Workshop", "The software factory in `factory/` that builds the app: how work moves from an issue to a "
		+ "merged change, and the checks and agents that do it.", false)]
	[InlineData("Job", "The Workshop's work on one issue, from Intake until it's Merged or Rejected.", false)]
	[InlineData("Kind", "What a Job sets out to do, which decides what it may change: a feature (new behavior), a change "
		+ "(to shipped behavior), a fix (a bug in shipped code), a refactor (same behavior, cleaner code) or a test-fix "
		+ "(a wrong test, with no app change).", false)]
	[InlineData("Risk", "How much a Job could break if it's wrong: low for a contained change with no security or data "
		+ "impact, medium for one with some reach, high for one that could break much or expose data.", false)]
	[InlineData("Surface", "A part of the app a Job touches that needs its own review: ui (pages and components a person "
		+ "sees) or security (sign-in, authorization, tokens and secrets).", false)]
	[InlineData("Pipeline", "The Stages a Job moves through in order: Intake, Spec, Build, Gate, Review, Approve and "
		+ "Merged.", false)]
	[InlineData("Stage", "Where a Job is: one step of the Pipeline, or NeedsInfo, Rejected or Escalated.", false)]
	[InlineData("Round", RoundDefinition, true)]
	[InlineData("Escalated", "The Stage of a Job that waits on a person's go-ahead or feedback.", false)]
	[InlineData("Checks", "The lints, build and tests every change must pass (`factory/checks.sh`), the same on this "
		+ "machine and in CI: a fast tier on every push and a slow tier before a merge.", false)]
	[InlineData("Gate", GateDefinition, true)]
	[InlineData("Merge Gate", "The Gate with the Checks' slow tier, run just before a Job merges.", false)]
	[InlineData("Manual track", "How a Job a person builds goes through the Pipeline, for work a person wants to write "
		+ "by hand.", false)]
	[InlineData("Manual Gate", "The Gate on a Job on the manual track: every rule but protected paths, whose changed "
		+ "files it lists for the person who decides the merge instead of failing them.", false)]
	[InlineData("Finding", "A problem a reviewer reports on a Job's change, graded `critical`, `warning` or "
		+ "`advisory`.", false)]
	[InlineData("Follow-up", "Work left for later: a leftover of a Job that the approver ruled `follow-up`, or what a "
		+ "person asked for in their own words, kept as a comment on the standing `Follow-ups` issue.", false)]
	[InlineData("Go-ahead", "A person's word, given at one head of a Job's branch, that the escalated Job may go on to "
		+ "its push or its merge.", false)]
	[InlineData("Protected path", "A path that `protectedPaths` in `factory/config.json` matches. Where "
		+ "`gate.jobsMayAddFiles` there is `false` or left out, a Job the Workshop builds changes one only when its issue "
		+ "names the file and the issue's author has write access. Where it's `true`, the author still needs write access, "
		+ "but the issue has to name only `.claude/settings.json`, `.claude/settings.local.json`, `factory/workshop.json`, "
		+ "and any path that `.claude/hooks/**` or `gate.issueMustName` matches.", true)]
	public void Glossary_WorkshopTerms_DefinesEachOnce(string term, string expected, bool whole)
	{
		// Arrange
		string text = Raw("GLOSSARY.md");
		string seed = Raw("seed/CONTEXT.md");

		// Act
		string definition = Definition(text, term);
		IEnumerable<string> seedTerms = Regex.Matches(seed, @"^\*\*(.+)\*\*:", RegexOptions.Multiline)
			.Select(match => match.Groups[1].Value);

		// Assert
		definition.Should().StartWith(expected);
		if (whole)
		{
			definition.Should().Be(expected);
		}

		seedTerms.Should().Equal(_seedTerms);
		if (_seedTerms.Contains(term))
		{
			string seeded = Definition(seed, term);
			seeded.Should().StartWith(expected);
			definition.Should().StartWith(seeded);
			if (whole)
			{
				seeded.Should().Be(expected);
			}
		}

		text.Should().NotContain("<!-- Seeded by");
	}

	// The whole file, so no definition can be repeated in it and go out of date.
	[Fact]
	public void Context_Root_OnlyPointsToTheGlossary()
	{
		// Arrange
		string root = RepositoryRoot.Find();

		// Act
		string[] blocks = Blocks(Raw("CONTEXT.md"));

		// Assert
		blocks.Should().Equal(
			"# The Workshop",
			"The Workshop's terms are in [GLOSSARY.md](GLOSSARY.md), and only there. This file points to it because the "
			+ "Workshop's agents read a repository's words from its root `CONTEXT.md`.");
		File.Exists(Path.Combine(root, "GLOSSARY.md")).Should().BeTrue();
	}

	[Fact]
	public void DomainDocs_Glossary_SaysBothFilesExist()
	{
		// Arrange
		string raw = Raw("docs/agents/domain.md");

		// Act
		string[] blocks = Blocks(raw);
		int at = Array.FindIndex(
			blocks,
			block => block.StartsWith("The Workshop's own agents", StringComparison.Ordinal));

		// Assert
		at.Should().BeGreaterThanOrEqualTo(0, "the page should say what the Workshop's own agents read");
		blocks[at].Should().Be(
			"The Workshop's own agents (the spec-writer, builder and reviewers) read domain words from a root "
			+ "`CONTEXT.md`, the name `seed/` gives the repositories the Workshop is applied to. Here the terms are in "
			+ "`GLOSSARY.md`, and the root `CONTEXT.md` only points to it, so the Workshop's agents find them too.");
		blocks[at + 1].Should().Be("## Before exploring, read these");
		OneSpaced(raw).Should()
			.NotContain("has neither file yet")
			.And.NotContain("once it exists, give the root");
	}

	[Fact]
	public void FactoryClaude_WorktreeGitNote_SaysNoSubmoduleSettingHidesAChange()
	{
		// Arrange
		string text = Raw("factory/CLAUDE.md");

		// Act
		string note = Bullet(text, "- `WorktreeGit` (", "- The scripts in `factory/bin/` ");

		// Assert
		note.Should()
			.Contain(
				". Neither `submodule.<name>.ignore` nor `diff.ignoreSubmodules` hides a submodule's changes from that "
				+ "status.")
			.And.Contain(
				" Then it runs `status --porcelain --ignore-submodules=dirty` with each filter's `clean`, `smudge` and "
				+ "`process` set to nothing and its `required` to `false`, through `GIT_CONFIG_COUNT` and its keys and "
				+ "values, since a filter's name can hold `=`.")
			.And.Contain(
				". git starts no status in a submodule: the status lists them (`ls-files --stage -z`, mode 160000) and, "
				+ "before it runs `git status`, looks at each one's place.");
	}

	// The skill tells the Workshop's own comments from a person's by how they start, so the note names both sides.
	[Fact]
	public void FactoryClaude_CommentsNote_SaysTheFormatAndTheSkillsRuleChangeTogether()
	{
		// Arrange
		string text = Raw("factory/CLAUDE.md");

		// Act
		string note = Bullet(
			text,
			"- `job.cs new`, `next`, `move`, `merge` and `sync` also call GitHub to comment",
			"- `job.cs move <issue> rejected` ");

		// Assert
		note.Should().EndWith(
			". Steps 1.2 and 7.1 of `/workshop` recognize these comments by how they start, `Workshop: <Stage> (Round` or "
			+ "`Workshop: <Stage> →`, so a change to the comments' format in `factory/src/Workshop/Jobs/Pipeline.cs` "
			+ "changes that rule in `.claude/skills/workshop/SKILL.md` too.");
	}

	// The sentence after the passage is asserted too, so one added between them fails.
	[Fact]
	public void FactoryClaude_RetroNote_SaysWhatFollowUpsByFileCounts()
	{
		// Arrange
		string text = Raw(EngineNotes);

		// Act
		string note = Bullet(text, "- `retro.cs ");

		// Assert
		note.Should().EndWith(
			". Under `## Follow-ups by file` it lists, for each file git tracks, the number of jobs, manual ones "
			+ "included, whose last approval approves and has a follow-up that names it, by its full path or by a file "
			+ "name only one file has. A job counts once per file. The files are listed through `WorktreeGit`, and a "
			+ "listing that fails is said there instead of a count. It only reads; an answer it can't read is listed "
			+ "under \"Not counted\".");
	}

	[Fact]
	public void WorkshopDoc_ReleaseStep_SaysAPersonDecidesTheListFromTheCounts()
	{
		// Arrange
		string text = Raw(WorkshopDoc);

		// Act
		string step = Bullet(text, "At each Release, a person runs `retro.cs` ");

		// Assert
		step.Should().Be(
			"At each Release, a person runs `retro.cs` and reads `## Follow-ups by file`, the number of jobs whose "
			+ "follow-ups name each file. From those counts the person decides which files join or leave the list of "
			+ "files jobs keep coming back to. No script changes that list.");
	}

	// The builder's own instructions let a teammate run the line-width check, the one form of the gate that decides
	// nothing.
	[Fact]
	public void WorkshopDoc_PanePerJob_NamesTheOneFormOfTheGateATeammateRuns()
	{
		// Arrange
		string text = Raw(WorkshopDoc);

		// Act
		string bullet = Bullet(text, "- **A pane per job, as a trial**");

		// Assert
		bullet.Should().Contain(
			"so no verdict passes through a teammate. That it runs no `job.cs` or `gate.cs` but `gate.cs -- --long-lines` "
			+ "is a rule in its instructions, not a limit anything holds it to. A teammate lasts one builder run:");
		Regex.Count(bullet, Regex.Escape("gate.cs")).Should().Be(2, "the bullet names no other form of the gate");
	}

	[Theory]
	[InlineData(
		"seed/CLAUDE.md",
		"- A Workshop job changes a protected path",
		"- A Workshop job changes a protected path (`protectedPaths` in `factory/config.json`) only when an author with "
		+ "write access names the file in the issue body. A person reads the diff before anything is pushed only where "
		+ "`personReviewsProtected` in `factory/config.json` is `true`, as it is when left out; with `false`, the "
		+ "reviewers and the approver judge it instead (`factory/triage.md`). A reapply of the Workshop is worked "
		+ "outside the pipeline (`factory/docs/workshop.md`).")]
	[InlineData("seed/factory/triage.md", "- **Protected paths:**", SharedProtectedPathsRule)]
	[InlineData("factory/triage.md", "- **Protected paths:**", SharedProtectedPathsRule)]
	public void ProtectedPathsRule_SeedAndTriage_SaysAPersonReadsOnlyWhereTheSettingIsTrue(
		string file, string start, string expected)
	{
		// Arrange
		string text = Raw(file);
		string rules = text.Contains(Marker, StringComparison.Ordinal) ? Shared(text) : text;

		// Act
		string rule = Bullet(rules, start);

		// Assert
		rule.Should().Be(expected);
		OneSpaced(text).Should().NotContain("and a person reads the diff before anything is pushed");
	}

	[Theory]
	[InlineData("seed/factory/triage.md")]
	[InlineData("factory/triage.md")]
	public void HumanPathsRule_TriageFiles_StopsAtApproveOnlyWhereTheSettingIsTrue(string file)
	{
		// Arrange
		string text = Raw(file);

		// Act
		string rule = Bullet(Shared(text), "- **Human paths**");

		// Assert
		rule.Should().Be(
			"- **Human paths** (`humanPaths` in `factory/config.json`): when the work changes one of these sign-in, "
			+ "access or settings files, the issue body says so, since the job stops at Approve for a person where "
			+ "`personReviewsProtected` is `true`; with `false`, the approver judges the change instead.");
	}

	[Fact]
	public void TriageOwnNote_ProtectedPaths_AgreesWithTheSharedRules()
	{
		// Arrange
		string text = Raw("factory/triage.md");

		// Act
		string own = text[Shared(text).Length..];
		string note = Bullet(own, "- **Protected paths:**");

		// Assert
		note.Should().Be(
			"- **Protected paths:** `personReviewsProtected` is `false` in this repository's `factory/config.json`, so "
			+ "here no person reads a protected diff before the push and a `humanPaths` change doesn't stop at Approve: "
			+ "the reviewers, always with the security reviewer, and the approver judge it. `gate.jobsMayAddFiles` "
			+ "is `true` here too, so an issue whose author has write access needn't name each protected file, whatever the "
			+ "rule above the marker says: a job adds the ones its work needs. It still has to name "
			+ "`.claude/settings.json`, `.claude/settings.local.json`, `personal/settings.json`, "
			+ "`factory/config.json`, `factory/workshop.json` and any file under `.claude/hooks/`, "
			+ "`.github/hooks/` or `.github/workflows/`.");
	}

	[Theory]
	[InlineData(
		WorkshopDoc,
		QuestionParagraph,
		"It also limits the size, so one question can't fill the board: a `question` takes at most 2000 characters, a "
		+ "`why` and each `say` 1000, and each `label` 200 (`Question.TooLong`), and a question has at most 10 options "
		+ "(`Question.TooManyOptions`).")]
	[InlineData(
		EngineNotes,
		AskBullet,
		"`Question.TooLong` refuses a `question` over 2000 characters, a `why` or a `say` over 1000, or a `label` over "
		+ "200, never cutting it, and `Question.TooManyOptions` more than 10 options.")]
	public void QuestionLimits_BothDocuments_GiveEachFieldsLimitAndItsCode(string file, string start, string sentence)
	{
		// Arrange
		string text = Raw(file);

		// Act
		string block = Bullet(text, start);

		// Assert
		block.Should().Contain(AfterASentence(sentence));
	}

	[Theory]
	[InlineData(
		WorkshopDoc,
		QuestionParagraph,
		"`job.cs ask` checks it (it has text, at least one option, a `say` for each option, which is the exact words "
		+ "that choose it, and a `suggested` that names one of them), refuses a line break or a hidden character in any "
		+ "of the texts (`Question.HiddenText`), since the Copy button would copy what the person can't see, and saves "
		+ "the typed record as `factory/jobs/<n>/question.json`.")]
	[InlineData(
		EngineNotes,
		AskBullet,
		"It goes through `Pipeline.SaveQuestion`, which refuses an issue with no job (`Job.NotFound`), and "
		+ "`JobQuestion.Read` holds the rules, each refusal one fixed line that never quotes the text: "
		+ "`Question.Unparseable` (not JSON, not an object, a key given twice, a field of the wrong type, or half a "
		+ "character such as `\\ud800`, which no text can hold), `Question.HiddenText` (a character that breaks the "
		+ "line or hides, the set `HiddenText` holds for a move's note too, in the `question`, the `why` or any "
		+ "option's `label` or `say`; never stripped, and a blank text that holds one is refused rather than counted as "
		+ "missing), `Question.NoText` (no `question`), `Question.NoOptions` (no `options`, or none in it), "
		+ "`Question.NoSay` (an option without `say`, named by its place from 1) and `Question.SuggestedOutOfRange` "
		+ "(`suggested` missing or not an option's place from 0).")]
	public void HiddenTextRefusal_BothDocuments_NamesItsCode(string file, string start, string sentence)
	{
		// Arrange
		string text = Raw(file);

		// Act
		string block = Bullet(text, start);

		// Assert
		block.Should().Contain(AfterASentence(sentence));
	}

	[Theory]
	[InlineData(
		WorkshopDoc,
		"A damaged `question.json`",
		true,
		"A damaged `question.json`, a folder in its place or a file that can't be opened, never stops a job. A read of "
		+ "it is `JobFile.Unreadable`, so the board shows the job without a question. `job.cs ask` refuses to write over "
		+ "it with `JobFile.Unwritable` and leaves it as it was, though it replaces a file that opens but isn't a valid "
		+ "question. A move, a resume, a merge or a sync that can't delete it finishes all the same and warns in one "
		+ "line that names the file, which the person then removes by hand. A `question.json` that isn't a plain file, "
		+ "such as a named pipe or a link to one, counts as one that can't be opened, and is never waited on. So does an "
		+ "empty one its user may not write, which can't be told from a named pipe: `job.cs ask` refuses it and doesn't "
		+ "replace it.")]
	[InlineData(
		EngineNotes,
		AskBullet,
		false,
		"A `question.json` that is a folder or can't be opened ends no command: a read gives `JobFile.Unreadable`, so "
		+ "the board shows the job without a question and leaves the file out of the job's files; `job.cs ask` is "
		+ "refused with `JobFile.Unwritable` (`<path> can't be written: <why>`) and leaves it as it was, while a file "
		+ "that opens but isn't a valid question is replaced; and a move, resume, merge or sync that can't delete it "
		+ "still finishes and exits 0, with one line in `Pipeline.CommentWarning` (`Job <issue> is at <stage>, but its "
		+ "question.json wasn't deleted: JobFile.Unwritable: <path> can't be deleted: <why>`), so the person removes it "
		+ "by hand.")]
	public void UnopenableQuestion_BothDocuments_SayWhatAReadAnAskAndADeleteDo(
		string file, string start, bool wholeBlock, string expected)
	{
		// Arrange
		string text = Raw(file);

		// Act
		string block = Bullet(text, start);

		// Assert
		if (wholeBlock)
		{
			block.Should().Be(expected);
		}
		else
		{
			block.Should().Contain(AfterASentence(expected));
		}
	}

	[Theory]
	[InlineData(
		"One that isn't a plain file, such as a named pipe or a link to one, counts as one that can't be opened, and is "
		+ "never waited on.")]
	[InlineData(
		"An empty one its user may not write can't be told from a named pipe, so it's refused too: `job.cs ask` leaves it "
		+ "as it was and doesn't replace it.")]
	[InlineData(
		"`gate.log`, `gate.md`, `factory/jobs/main-tests.log` and `factory/jobs/dashboard.html` are written through "
		+ "`JobJson.WriteText` too.")]
	[InlineData("Every other file of a job is read the same way: a named pipe in its place is never waited on.")]
	[InlineData(
		"`JobFolder.ReadTextFiles` leaves out every file that is a link, so the board never shows the text of a file "
		+ "outside the job's folder.")]
	[InlineData(
		"`gate.log`, `gate.md`, `gate.json`, `factory/jobs/main-tests.log` and `factory/jobs/dashboard.html` aren't "
		+ "written when a folder between the repository root and the file is a link.")]
	[InlineData(
		"`job.lock` and `factory/jobs/test-lessons.lock` are never opened through a link: one at either name is refused "
		+ "at once with `Job.LockDenied` or `Lessons.LockDenied`.")]
	[InlineData(
		"Every other write, move, delete and lock under `factory/jobs/` makes the same check first "
		+ "(`JobFolders.CheckFolder`) and is refused with `JobFile.Unwritable`, naming the folder, with nothing changed "
		+ "where the link leads.")]
	[InlineData(
		"`JobFolder.ReadTextFiles` gives nothing when the job's folder, or one between the repository root and it, is a "
		+ "link.")]
	[InlineData(
		"A link at `gate.log`, `TestResults/summary.md` or `TestResults/flaky.tsv`, or a linked folder above one of them, "
		+ "counts as no file, so the checks run again and no outside file's text is copied into `gate.log`, `gate.md` or "
		+ "`gate.json`.")]
	[InlineData(
		"`TestResults/summary.md`, `TestResults/flaky.tsv` and the `main-tests.json` that `doctor.cs` reads are read the "
		+ "same way, and one that isn't a plain file counts as none.")]
	[InlineData(
		"A file its user may not write that is swapped for a named pipe after the look is refused, and never waited on for "
		+ "ever.")]
	public void GuardedJobFiles_FactoryClaude_SaysHowTheyAreReadAndWritten(string sentence)
	{
		// Arrange
		string text = Raw(EngineNotes);

		// Act
		string block = Bullet(text, AskBullet);

		// Assert
		block.Should().Contain(AfterASentence(sentence));
	}

	[Theory]
	[InlineData(
		"- `job.cs lessons`",
		"With `factory` or `factory/jobs` a link, `job.cs lessons --remove` is refused at once with `JobFile.Unwritable`, "
		+ "naming the folder, and neither the list nor the lock is touched.")]
	[InlineData(
		"- `job.cs turn take <issue>`",
		"With `factory` or `factory/jobs` a link, `take` and `release`, forced or not, are refused with "
		+ "`JobFile.Unwritable`, naming the folder, and `turn.json` is neither made nor deleted.")]
	[InlineData(
		"- `job.cs stop <issue> --note <text>`",
		"With the job's folder, or one between the repository root and it, a link, such a save is refused at once with "
		+ "`JobFile.Unwritable`, naming the folder, makes no lock and takes the same paths as `Job.Busy`.")]
	[InlineData(
		"- `gate.cs` runs the main checkout's `checks.sh",
		"A number that anything in `gates/` has, a link that leads nowhere or a plain file included, is never used again: "
		+ "the copy goes under the number after the highest one.")]
	[InlineData(
		"- `gate.cs` runs the main checkout's `checks.sh",
		"With `factory` or `factory/jobs` a link, a count that passed or is reused isn't saved, and `gate.cs --baseline` "
		+ "is refused with `JobFile.Unwritable`, naming the folder.")]
	[InlineData(
		"- `route.cs <issue>`",
		"With the job's folder, or one between the repository root and it, a link, it writes nothing, prints no route and "
		+ "exits 1 with `JobFile.Unwritable`.")]
	[InlineData(
		"- `shoot.cs` runs the job's preview host",
		"With `shots/`, or a folder between the repository root and it, a link, it deletes nothing, starts no app and "
		+ "exits 1 with `JobFile.Unwritable`.")]
	[InlineData(
		"- `cost.cs` prices the transcripts",
		"With the job's folder, or one between the repository root and it, a link, `cost.json` isn't written, and the cost "
		+ "fails with `JobFile.Unwritable`, naming the folder.")]
	[InlineData(
		"- `doctor.cs [--fix] [--repo <path>]`",
		"A `main-tests.json` that isn't a plain file, such as a named pipe, counts as no test baseline and is never waited "
		+ "on.")]
	public void LinkedJobFolders_FactoryClaude_SaysWhatEachScriptRefuses(string bullet, string sentence)
	{
		// Arrange
		string text = Raw(EngineNotes);

		// Act
		string block = Bullet(text, bullet);

		// Assert
		block.Should().Contain(AfterASentence(sentence));
	}

	[Fact]
	public void ShownPaths_FactoryClaude_ListsTheLinkedFolderAboveAnyJobFile()
	{
		// Arrange
		const string Item = "- the refusal of a linked folder above any file under `factory/jobs/` (the folder), and those "
			+ "of a linked `job.lock` or `test-lessons.lock` (the lock);";

		// Act
		string text = OneSpaced(Raw(EngineNotes));

		// Assert
		text.Should().Contain(Item);
		Regex.Count(text, "the refusal of a linked folder above").Should().Be(1);
	}

	[Fact]
	public void ByHandLintCommands_ListedFiles_ArePassedNulSeparated()
	{
		// Arrange
		string text = Raw(WorkshopDoc);

		// Act
		string[] commands = GitCommands(text);
		int gitRuns = commands.Sum(command => Regex.Count(command, @"\bgit\b"));
		int mentions = Regex.Count(text, "ls-files");

		// Assert
		commands.Should().Equal(
			_listingCommands,
			(command, expected) => command.StartsWith(expected.Start, StringComparison.Ordinal)
				&& command.EndsWith(expected.End, StringComparison.Ordinal));
		gitRuns.Should().Be(_listingCommands.Length, "each of the three commands should run git once, for its listing");
		mentions.Should().Be(
			_listingCommands.Length, "only the three commands may name ls-files, however another would spell its listing");
	}

	[Theory]
	[InlineData("html-validate", "pnpm", new[] { "exec", "html-validate" }, ".html")]
	[InlineData("shellcheck", "shellcheck", new string[0], ".sh")]
	[InlineData("shfmt", "shfmt", new[] { "-d" }, ".sh")]
	public async Task ByHandLintCommands_OddFileNames_ReachTheLinterWhole(
		string linter, string program, string[] leading, string extension)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(leading);
		string command = GitCommands(Raw(WorkshopDoc))
			.Should().ContainSingle(line => line.Contains(linter, StringComparison.Ordinal)).Subject;
		await using Scratch scratch = new();
		string[] expected = [.. (await scratch.TrackAsync(extension)).Select(name => $"./{name}")];

		// Act
		await scratch.BashAsync(command);
		string[] arguments = await scratch.ArgumentsAsync(program);

		// Assert
		arguments.Take(leading.Length).Should().Equal(leading);
		arguments.Skip(leading.Length).Should().BeEquivalentTo(expected);
	}

	// Each text starts with the end of what stands before it, so its place is held too.
	[Theory]
	[InlineData(
		WorkshopDoc,
		"write through, with `LINK IN GIT DIR`. "
		+ "A sandboxed command's placeholder at the main checkout's `.git/config.lock` makes each write to that git config "
		+ "fail while the command runs. These steps write it, or would: "
		+ "- `git worktree add -b <branch> origin/main`, by the builder and at the start of a manual job, would save the "
		+ "branch's upstream. Both give `--no-track`, so git writes no config and the lock doesn't stop them. "
		+ "- `git branch -D`, by `clean.cs`, removes the branch's section from the config. When git deletes the branch and "
		+ "can't write the config, `clean.cs` prints git's error as `WARNING local <branch>:` under the `DELETED local` "
		+ "line. When git doesn't delete the branch, it prints the error as `KEPT local <branch>:`. "
		+ "- `doctor.cs --fix` sets an unset `core.hooksPath`. When git can't, the pre-push hook stays `MISSING`, with the "
		+ "command to run. "
		+ "- `git config core.hooksPath .github/hooks`, which a person runs once per clone, fails with git's own error: "
		+ "run it again once the sandboxed command has ended. "
		+ "- `git worktree add <dir> -b <branch> origin/main`, as the main-checkout hook tells a session to run, still "
		+ "saves the branch's upstream: give it `--no-track` too.")]
	[InlineData(
		EngineNotes,
		"`git worktree remove` through `RemoveUnchangedAsync`, each with no hook (below). "
		+ "When `git branch -D` exits 0 and still writes an error, as when the config's lock keeps the branch's section in "
		+ "it, `clean.cs` prints `WARNING local <branch>:` with git's error under the `DELETED local` line.")]
	public void Docs_StepsThatWriteTheGitConfig_AreNamedWithWhatEachDoesAboutTheLock(string file, string expected)
	{
		// Arrange
		string raw = Raw(file);

		// Act
		string text = OneSpaced(raw);

		// Assert
		text.Should().Contain(expected);
	}

	private static string Raw(string file) => File.ReadAllText(Path.Combine(RepositoryRoot.Find(), file));

	private static string OneSpaced(string text) => Regex.Replace(text, @"\s+", " ").Trim();

	// A term's definition, up to its _Avoid_ line. The term stands once in the text, on a line of its own.
	private static string Definition(string text, string term)
	{
		string[] lines = text.Split('\n');
		string heading = $"**{term}**:";
		int at = Array.IndexOf(lines, heading);
		at.Should().BeGreaterThanOrEqualTo(0, $"the text should have {heading} on its own line");
		Regex.Count(text, Regex.Escape($"**{term}**"), RegexOptions.IgnoreCase).Should().Be(1);
		return OneSpaced(string.Join(
			'\n',
			lines[(at + 1)..].TakeWhile(line => !line.StartsWith("_Avoid_:", StringComparison.Ordinal))));
	}

	// The rules every repository shares: a triage file's text up to the marker.
	private static string Shared(string triage) => triage[..SkillText.Between(triage, "# ", Marker).Length];

	// A document's headings, top-level bullets and paragraphs, in order, each with its whitespace as one space.
	private static string[] Blocks(string text) =>
	[
		.. Regex.Split(text, @"\n\s*\n|\n(?=- |#)")
			.Select(OneSpaced)
			.Where(block => block.Length > 0),
	];

	// The sentence with the end of the one before it, so words added at its start don't match.
	private static string AfterASentence(string sentence) => $". {sentence}";

	// The one top-level bullet that starts so, whole, and the block after it when the caller names one.
	private static string Bullet(string text, string start, string? next = null)
	{
		string[] blocks = Blocks(text);
		blocks.Where(block => block.StartsWith(start, StringComparison.Ordinal)).Should().ContainSingle();
		int at = Array.FindIndex(blocks, block => block.StartsWith(start, StringComparison.Ordinal));
		if (next is not null)
		{
			blocks[at + 1].Should().StartWith(next);
		}

		return blocks[at];
	}

	// A section's text under its heading, which stands once, and the next heading of its level.
	private static (string Body, string Next) Section(string text, string heading)
	{
		string[] lines = text.Split('\n');
		lines.Where(line => line == heading).Should().ContainSingle();
		int from = Array.IndexOf(lines, heading) + 1;
		int to = Array.FindIndex(lines, from, line => line.StartsWith("## ", StringComparison.Ordinal));
		to.Should().BeGreaterThan(from, $"a section should follow {heading}");
		return (string.Join('\n', lines[from..to]), lines[to]);
	}

	// The lines of the Checks section's block, the only one the section has: any other fence in it fails, so no command
	// can stand in a second block unread.
	private static string[] ChecksBlock(string text)
	{
		string[] lines = Section(text, "## Checks").Body.Split('\n');
		int[] fences = [.. Enumerable.Range(0, lines.Length).Where(at => Regex.IsMatch(lines[at], "```|~~~"))];
		fences.Should().HaveCount(2, "the Checks section should have one fenced block");
		return lines[(fences[0] + 1)..fences[1]];
	}

	// The commands in the Checks section's block that run git, in order. Listing files is all the block uses git for, so
	// this finds a listing by any of git's commands.
	private static string[] GitCommands(string text) =>
		[.. ChecksBlock(text).Where(line => Regex.IsMatch(line, @"\bgit\b"))];

	// Each Markdown table's rows of cells, the header first and the line of dashes left out.
	private static string[][][] Tables(string text)
	{
		List<List<string[]>> tables = [];
		bool inside = false;
		foreach (string line in text.Split('\n').Select(line => line.Trim()))
		{
			bool row = line is ['|', ..];
			if (row && !inside)
			{
				tables.Add([]);
			}

			if (row && !Regex.IsMatch(line, @"^[|\s:-]+$"))
			{
				tables[^1].Add([.. line.Trim('|').Split('|').Select(cell => cell.Trim())]);
			}

			inside = row;
		}

		return [.. tables.Select(table => table.ToArray())];
	}

	// A folder of its own for one run, removed with it: a git repository in repo, and in bin, first on PATH, a stand-in
	// for each linter that records its arguments. Names and arguments are Latin-1 text, one character to a byte, so
	// comparing them compares their bytes, whatever their encoding.
	private sealed class Scratch : IAsyncDisposable
	{
		private const string StandIn = "#!/usr/bin/env bash\nprintf '%s\\0' \"$@\" >>\"$0.arguments\"\n";

		private readonly string _root = Directory.CreateTempSubdirectory("lint-command-test-").FullName;

		// Tracks a file with each odd name and one of another kind, and leaves one of the same kind untracked. It answers
		// the odd names, without the one that isn't UTF-8 where the file system refuses it.
		public async Task<string[]> TrackAsync(string extension)
		{
			foreach (string program in new[] { "pnpm", "shellcheck", "shfmt" })
			{
				await WriteAsync($"bin/{program}", StandIn);
			}

			string[] names = [.. _oddNames.Select(name => name + extension)];
			foreach (string name in names.Append("other.txt"))
			{
				await WriteAsync($"repo/{name}", "");
			}

			// .NET can't make this file: it has the byte 0xFF, which is no UTF-8, so a shell's printf does.
			bool made = (await RunAsync($": >\"li$(printf '\\377')b{extension}\"")).ExitCode == 0;
			await BashAsync("chmod +x ../bin/* && git init --quiet && git add --all");
			await WriteAsync($"repo/untracked{extension}", "");
			return
			[
				.. names.Select(name => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(name))),
				.. made ? [$"li\u00FFb{extension}"] : Array.Empty<string>(),
			];
		}

		// Runs a command in the repository with the options the document's block sets.
		public async Task BashAsync(string command)
		{
			(int exitCode, string errors) = await RunAsync($"set -euo pipefail\n{command}");
			exitCode.Should().Be(0, errors);
		}

		// What the program was handed, over all its runs.
		public async Task<string[]> ArgumentsAsync(string program)
		{
			byte[] record = await File.ReadAllBytesAsync(
				Path.Combine(_root, $"bin/{program}.arguments"), TestContext.Current.CancellationToken);
			return Encoding.Latin1.GetString(record).Split('\0')[..^1];
		}

		// .NET can't delete a file whose name isn't UTF-8 with its folder, so a shell removes it first.
		public async ValueTask DisposeAsync()
		{
			await RunAsync("rm -f -- \"li$(printf '\\377')b\"*", CancellationToken.None);
			Directory.Delete(_root, recursive: true);
		}

		private async Task WriteAsync(string path, string text)
		{
			string file = Path.Combine(_root, path);
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllTextAsync(file, text, TestContext.Current.CancellationToken);
		}

		private Task<(int ExitCode, string Errors)> RunAsync(string script) =>
			RunAsync(script, TestContext.Current.CancellationToken);

		private async Task<(int ExitCode, string Errors)> RunAsync(string script, CancellationToken cancellationToken)
		{
			ProcessStartInfo start = new("bash", ["-c", script])
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				WorkingDirectory = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName,
			};

			// The scratch repository is the only one the script may touch, and the person's own git settings, ignore file
			// and shell start file must not change what it does. Git reads the ignore file under XDG_CONFIG_HOME, or
			// under HOME without it, even with no config file, so it gets a folder that holds none.
			foreach (string name in start.Environment.Keys
				.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal)).ToList())
			{
				start.Environment.Remove(name);
			}

			start.Environment.Remove("BASH_ENV");
			start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
			start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
			start.Environment["XDG_CONFIG_HOME"] = Path.Combine(_root, "config");
			start.Environment["PATH"] =
				Path.Combine(_root, "bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
			using Process process =
				Process.Start(start) ?? throw new InvalidOperationException("bash didn't start.");
			Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			Task<string> errors = process.StandardError.ReadToEndAsync(cancellationToken);
			await process.WaitForExitAsync(cancellationToken);
			await output;
			return (process.ExitCode, await errors);
		}
	}
}
