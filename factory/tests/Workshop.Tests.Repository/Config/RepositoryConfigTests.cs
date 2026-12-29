// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RepositoryConfigTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Diagnostics;
using System.Text.Json;

using Workshop.Config;
using Workshop.Gates;

namespace Workshop.Tests.Repository.Config;

// This repository's own factory/config.json: what it must say here, which another repository running the Workshop
// sets for itself.
public sealed class RepositoryConfigTests
{
	// A pattern that matches no file protects nothing, which a typo or a moved folder would do silently. A pattern that
	// starts with **/ guards files a job might add anywhere, so it needn't match one yet. Only git's files count, so a
	// pattern can't pass on build output under bin/ or obj/.
	[Fact]
	public void Load_TheRepositorysConfig_EveryProtectedAndHumanPathMatchesAFile()
	{
		// Arrange
		string root = RepositoryRoot.Find();
		string[] files = TrackedFiles(root);

		// Act
		WorkshopConfig config = WorkshopConfig.Load(Path.Combine(root, "factory", "config.json")).Value!;

		// Assert
		foreach (string pattern in config.ProtectedPaths.Concat(config.HumanPaths)
			.Where(pattern => !pattern.StartsWith("**/", StringComparison.Ordinal)))
		{
			ProtectedPaths.Touched([pattern], files).Should().NotBeEmpty($"{pattern} should match a file");
		}
	}

	// The tracked files and the new ones git doesn't ignore, as paths from the root with forward slashes.
	private static string[] TrackedFiles(string root)
	{
		ProcessStartInfo start = new("git", ["ls-files", "-z", "--cached", "--others", "--exclude-standard"])
		{
			WorkingDirectory = root,
			RedirectStandardOutput = true,
		};
		using Process git = Process.Start(start) ?? throw new InvalidOperationException("git didn't start.");
		string output = git.StandardOutput.ReadToEnd();
		git.WaitForExit();
		git.ExitCode.Should().Be(0, "git ls-files lists the tracked files");
		return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
	}

	[Fact]
	public void Load_TheRepositorysConfig_IsValid()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
	}

	// The files that run outside the sandbox or decide what passes are this repository's humanPaths, which the Gate
	// lists in gate.json and which always add the security reviewer. A job no longer stops at Approve for them, since
	// personReviewsProtected is false here. The rest of the engine, the agents and the skills stay out of the list.
	[Theory]
	[InlineData(".claude/hooks/on-stop.py", true)]
	[InlineData(".github/hooks/pre-push", true)]
	[InlineData(".claude/settings.json", true)]
	[InlineData(".github/workflows/ci.yml", true)]
	[InlineData("personal/settings.json", true)]
	[InlineData("factory/checks.sh", true)]
	[InlineData(".claude/skills/workshop/SKILL.md", false)]
	[InlineData("factory/triage.md", false)]
	[InlineData(".claude/agents/workshop-builder.md", false)]
	[InlineData("factory/bin/gate.cs", false)]
	[InlineData("factory/src/Workshop/Gates/Gate.cs", false)]
	public void Load_TheRepositorysConfig_ListsTheSandboxAndTheChecksAsHumanPaths(string path, bool matches)
	{
		// Arrange
		WorkshopConfig config = WorkshopConfig.Load(Path.Combine(RepositoryRoot.Find(), "factory", "config.json")).Value!;

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched(config.HumanPaths, [path]);

		// Assert
		touched.Should().BeEquivalentTo(matches ? [path] : Array.Empty<string>());
	}

	// Here the reviewers and the approver judge a job's protected changes, and no person reads them before the push.
	[Fact]
	public void Load_TheRepositorysConfig_LetsProtectedChangesGoWithoutAPersonsReview()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.PersonReviewsProtected.Should().BeFalse();
	}

	// These account for most of where the specs here fell short. An agent is handed each path as it's written, so a file
	// that moves without this list would leave every one of them a path with nothing there.
	[Fact]
	public void Load_TheRepositorysConfig_ListsTheFilesItsAgentsReadInFull()
	{
		// Arrange
		string root = RepositoryRoot.Find();

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(Path.Combine(root, "factory", "config.json"));

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.ReadInFullFiles.Should().Equal(
			".claude/skills/workshop/SKILL.md",
			"factory/src/Workshop/Gates/Gate.cs",
			"factory/src/Workshop/Jobs/Pipeline.cs",
			"factory/src/Workshop/Gates/GitBranchChanges.cs",
			"factory/src/Workshop/Gates/GitProtectedPatch.cs");
		outcome.Value.ReadInFullFiles.Should().OnlyContain(file => File.Exists(Path.Combine(root, file)));
	}

	// The issues here come from people who can write, so a job adds the files its work needs without asking.
	[Fact]
	public void Load_TheRepositorysConfig_LetsJobsAddFiles()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.GateRules.JobsMayAddFiles.Should().BeTrue();
	}

	// The pre-push hook and the person's own settings run outside the sandbox or say what agents may do, as the Claude
	// Code settings and hooks do, GitHub can run a workflow on the push, before any reviewer reads it, and this config
	// holds the list itself, so a job changes one only when the issue names it.
	[Fact]
	public void Load_TheRepositorysConfig_KeepsItsHooksWorkflowsSettingsAndConfigForTheIssueToName()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.GateRules.IssueMustName.Should()
			.BeEquivalentTo(
				".github/hooks/**", ".github/workflows/**", "personal/settings.json", "factory/config.json");
	}

	// Each of these says what a job does with a file the issue doesn't name, which the setting changes.
	[Theory]
	[InlineData(
		"factory/docs/workshop.md",
		"The builder works from issue text, so it changes one only when the issue of an author with write access names it, "
		+ "or when `gate.jobsMayAddFiles` lets the job add it, as the end of this section says, and a person reads the "
		+ "change before it's pushed, unless the repository says otherwise.")]
	[InlineData(
		"factory/docs/workshop.md",
		"With `false`, steps 1 to 3 below stay as they are, a file the issue didn't name included, unless "
		+ "`gate.jobsMayAddFiles` lets the job add it, but the Gate holds no push and steps 4 and 5 don't happen:")]
	[InlineData(
		"factory/CLAUDE.md",
		"a file intake didn't name still fails with `Gate.ProtectedPath`, unless `gate.jobsMayAddFiles` lets the job add "
		+ "it.")]
	public void Docs_FilesTheIssueDoesntName_SayTheSettingLetsAJobAddThem(string file, string sentence)
	{
		// Arrange

		// Act
		string text = ReadCollapsed(file);

		// Assert
		text.Should().Contain(sentence);
	}

	[Theory]
	[InlineData("factory/docs/workshop.md", " ## Protected paths ", " ## ")]
	[InlineData("factory/CLAUDE.md", " - `gate.cs` runs the main checkout's `checks.sh", " - `Gate` (")]
	public void Docs_JobsMayAddFiles_SayWhatItAllowsAndWhatItDoesnt(string file, string start, string end)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(start);
		string text = ReadCollapsed(file);

		// Act
		int from = text.IndexOf(start, StringComparison.Ordinal);
		from.Should().BeGreaterThanOrEqualTo(0, $"{file} should have {start}");
		int to = text.IndexOf(end, from + start.Length, StringComparison.Ordinal);
		to.Should().BeGreaterThan(from, $"{file} should have {end} after {start}");

		// Assert
		text[from..to].Should().Contain(
			"With `gate.jobsMayAddFiles` `true` in `factory/config.json`, `false` when left out, a Workshop job may also "
			+ "change or add a protected file the issue doesn't name. The Gate lists each in `gate.json` as `addedFiles` "
			+ "and in `protectedChanged`. `.claude/settings.json`, `.claude/settings.local.json`, `.claude/hooks/**`, "
			+ "`factory/workshop.json` and the paths `gate.issueMustName` lists still need the issue to name them, and a "
			+ "file the Workshop owns is always refused. While the main checkout's `factory/config.json` or the one GitHub's "
			+ "`main` holds says `true`, the Gate compares every path a Workshop job changed with all of these, with the "
			+ "protected paths and with `humanPaths`: in any letter case, with a look-alike character read as the letter it "
			+ "resembles, and with an entry in the place of a folder above such a file. So a path that only stands for a "
			+ "protected one is added or refused as that one would be, and one that only stands for a `humanPaths` file is "
			+ "listed in `humanPaths`. The issue's author needs write access: the Gate "
			+ "asks GitHub for it whenever a job would add a file, and the `JobEvent.AuthorCanWrite` the move to Spec saves "
			+ "is only a record. The setting counts only when the main checkout's `factory/config.json` "
			+ "is the file GitHub's `main` holds, and its "
			+ "`factory/workshop.json` is too, or GitHub's `main` has none: while that `factory/workshop.json` isn't, a "
			+ "protected file the issue names is refused too.");
	}

	// With the setting off, the repository's own docs would be wrong to say a person reads each protected change.
	[Theory]
	[InlineData("CLAUDE.md", "Don't arm auto-merge on a pull request that changes")]
	[InlineData("CLAUDE.md", "the Gate then holds the push for a person")]
	[InlineData("README.md", "the Gate holds its push")]
	public void Docs_ThisRepository_NoLongerSayAPersonReadsEachProtectedChange(string file, string removed)
	{
		// Arrange & Act
		string text = ReadCollapsed(file);

		// Assert
		text.Should().NotBeEmpty().And.NotContain(removed);
	}

	// The auto-merge rule went, but a branch is still reviewed before each push, by the Workshop's own reviewers too.
	[Fact]
	public void Docs_ThisRepository_KeepsTheReviewBeforeEachPush()
	{
		// Arrange
		const string review = "Review the branch before the push.";
		const string reviewers = "- That review includes the Workshop's own reviewers";
		const string end = "Fix or answer each finding before the push.";

		// Act
		string text = ReadCollapsed("CLAUDE.md");

		// Assert
		text.Should().Contain(review).And.Contain(reviewers);
		int bullet = text.IndexOf(reviewers, StringComparison.Ordinal);
		text.IndexOf(review, StringComparison.Ordinal).Should().BeLessThan(bullet, "\"That review\" refers to it");
		string rest = text[(bullet + 2)..];
		int next = rest.IndexOf(" - ", StringComparison.Ordinal);
		(next < 0 ? rest : rest[..next]).Should().Contain("`.claude/skills/branch-review/SKILL.md`").And.EndWith(end);
	}

	// The rule is this repository's own, so it stands below the marker: the bullets above it are the seed's, word for
	// word, and describe a repository where a person does review.
	[Fact]
	public void Triage_ThisRepositorysRules_SayNoPersonReadsAProtectedDiff()
	{
		// Arrange
		const string marker = "<!-- Rules only this repository follows go below. -->";

		// Act
		string text = ReadCollapsed("factory/triage.md");
		int from = text.IndexOf(marker, StringComparison.Ordinal);
		int to = text.IndexOf("## Commands", StringComparison.Ordinal);

		// Assert
		from.Should().BeGreaterThanOrEqualTo(0);
		to.Should().BeGreaterThan(from);
		text[from..to].Should().Contain("`personReviewsProtected`")
			.And.Contain("no person reads a protected diff before the push")
			.And.Contain("a `humanPaths` change doesn't stop at Approve")
			.And.Contain("needn't name each protected file");
	}

	// A file's text with each run of whitespace as one space, so a pinned sentence holds however its lines wrap.
	private static string ReadCollapsed(string file)
	{
		string text = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), file));
		return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}

	private const string EscalateFirst =
		"Escalate a change to the Gate, the checks, an agent's tools, the hooks, the settings' rules or a workflow's "
		+ "permissions only when it loosens one of them and the issue doesn't ask for that loosening, or when the "
		+ "approver can't tell whether it loosens one of them or whether the issue asks for it.";

	private const string LooseningMeans =
		"Loosening means that something refused, checked or asked about before no longer is.";

	private const string NoReasonToEscalate =
		"A change that tightens one of them, or that leaves what it refuses, checks or asks about as it was, is no "
		+ "reason to escalate by itself. Neither is a loosening the issue asks for.";

	// The whole last bullet of the "Security" section: the three sentences above and nothing else.
	private const string EscalateBullet = $"{EscalateFirst} {LooseningMeans} {NoReasonToEscalate}";

	// The section's first five bullets, as factory/review.md has them on main.
	private static readonly string[] KeptSecurityBullets =
	[
		"The Gate's own rules: protected paths, the trusted-repository check (`WORKSHOP_TRUSTED_REPOSITORIES`), and "
			+ "running the main checkout's `checks.sh` and `gate.cs`, never the job's. A change that lets a job choose "
			+ "the checks it's judged by, loosens a protected path, or skips a rule is a `critical` finding unless the "
			+ "spec asked for it.",
		"The agents' tools in `.claude/agents/`: intake, the spec-writer, the reviewers and the approver read "
			+ "untrusted text, so none of them gets a shell or Write. Adding one is a `critical` finding.",
		"Claude Code's controls in `.claude/settings.json` and `personal/settings.json`: the deny and ask rules, "
			+ "`sandbox.filesystem.denyWrite` and `autoMode`. Removing a rule or widening an allow is a `critical` "
			+ "finding unless the spec asked for it.",
		"Hooks (`.claude/hooks/`, `.github/hooks/`) run outside the sandbox: they run no program a checkout could "
			+ "change, and read files without following links.",
		"Workflows (`.github/workflows/`, `templates/`): least `permissions`, secrets such as `RELEASE_PR_PAT` only "
			+ "in the `release` environment, and no untrusted text (an issue or pull request's title or body) expanded "
			+ "into a `run:` line.",
	];

	// The approver escalates what this section says to. "Any change" to the Gate or the checks would stop most jobs
	// here for a person, so the old rule may not stay anywhere in the section: not as a bullet beside the new one, and
	// not as a paragraph above the list, which the bullets alone wouldn't show.
	[Fact]
	public void Review_TheSecuritySection_NoLongerEscalatesEveryChangeToTheGateOrTheChecks()
	{
		// Arrange
		string expected = "## Security - " + string.Join(" - ", [.. KeptSecurityBullets, EscalateBullet]);

		// Act
		string section = Collapse(string.Join('\n', SecurityLines()));
		string[] bullets = SecurityBullets();

		// Assert
		section.Should().NotBeEmpty().And.NotContain("Escalate any change");
		bullets.Count(bullet => bullet.StartsWith("Escalate", StringComparison.Ordinal)).Should().Be(1);
		section.Should().Be(expected);
	}

	[Fact]
	public void Review_TheSecuritySection_EscalatesALooseningTheIssueDoesNotAskForOrOneTheApproverCannotJudge()
	{
		// Arrange & Act
		string[] bullets = SecurityBullets();

		// Assert
		bullets.Should().NotBeEmpty();
		bullets[^1].Should().StartWith(EscalateFirst + " ");
	}

	[Fact]
	public void Review_TheSecuritySection_SaysWhatLooseningMeans()
	{
		// Arrange & Act
		string[] bullets = SecurityBullets();

		// Assert
		bullets.Should().NotBeEmpty();
		bullets[^1].Should().StartWith($"{EscalateFirst} {LooseningMeans} ");
	}

	// The whole bullet, not only its start and end: a sentence put between them could say to escalate after all.
	[Fact]
	public void Review_TheSecuritySection_DoesNotEscalateATighteningOrALooseningTheIssueAsksFor()
	{
		// Arrange & Act
		string[] bullets = SecurityBullets();

		// Assert
		bullets.Should().NotBeEmpty();
		bullets[^1].Should().Be(EscalateBullet);
	}

	// What counts as a critical finding is out of the change: only the last bullet, on when to escalate, is new.
	[Fact]
	public void Review_TheSecuritySection_KeepsItsOtherBulletsWordForWord()
	{
		// Arrange & Act
		string[] bullets = SecurityBullets();

		// Assert
		bullets.Should().HaveCount(6);
		bullets[..5].Should().Equal(KeptSecurityBullets);
	}

	// The lines of factory/review.md's "Security" section, from that heading up to "## Browser".
	private static string[] SecurityLines()
	{
		string[] lines = File.ReadAllLines(Path.Combine(RepositoryRoot.Find(), "factory", "review.md"));
		int from = Array.IndexOf(lines, "## Security");
		int to = Array.IndexOf(lines, "## Browser");
		from.Should().BeGreaterThanOrEqualTo(0);
		to.Should().BeGreaterThan(from);
		return lines[from..to];
	}

	// The bullets of that section, each with every run of whitespace as one space and without its "- ". Text above
	// the first bullet is no bullet, so only the test of the whole section sees it.
	private static string[] SecurityBullets()
	{
		List<string> bullets = [];
		foreach (string line in SecurityLines()[1..])
		{
			if (line.StartsWith("- ", StringComparison.Ordinal))
			{
				bullets.Add(line[2..]);
			}
			else if (bullets.Count > 0)
			{
				bullets[^1] += " " + line;
			}
		}

		return [.. bullets.Select(Collapse)];
	}

	private static string Collapse(string text) =>
		string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

	// A manual-run issue is one a person chose to write by hand, with /workshop manual. Excluding its label keeps
	// /workshop run from claiming it when it also carries the queue label.
	[Fact]
	public void Load_TheRepositorysConfig_KeepsManualRunIssuesOutOfTheQueue()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Labels.ExcludedLabels.Should().Contain("manual-run");
	}

	// Here an on-hold issue waits until a person takes the label off.
	[Fact]
	public void Load_TheRepositorysConfig_KeepsOnHoldIssuesOutOfTheQueue()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Labels.ExcludedLabels.Should().Contain("on-hold");
	}

	// This repository releases by milestone, and the Milestone check fails a pull request without one.
	[Fact]
	public void Load_TheRepositorysConfig_HoldsIssuesWithoutAMilestone()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.QueueRules.RequireMilestone.Should().BeTrue();
	}

	// Triage adds each issue it applies to the GitHub Project the config names. The engine doesn't read that key, so this
	// is the only place a typo in it fails before an issue is triaged.
	[Fact]
	public void Read_TheRepositorysConfig_NamesTheProjectTriageAddsIssuesTo()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));
		JsonElement project = config.RootElement.GetProperty("project");

		// Assert
		project.GetProperty("owner").GetString().Should().Be("mpaulosky");
		project.GetProperty("number").GetInt32().Should().Be(8);
	}

	// The prices are the Workshop's, in factory/prices.json, which a reapply brings. A section here would be ignored.
	[Theory]
	[InlineData("factory/config.json")]
	[InlineData("seed/factory/config.json")]
	public void Read_TheRepositorysAndTheSeedsConfig_HoldNoPrices(string file)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), file);

		// Act
		using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));

		// Assert
		config.RootElement.EnumerateObject().Select(property => property.Name).Should().Contain("concurrency")
			.And.NotContain("prices");
	}

	// factory/docs/workshop.md records this number as a decision, and the /workshop skill's steps are written for it.
	[Fact]
	public void Load_TheRepositorysConfig_AllowsFourJobsAtOnce()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Concurrency.Should().Be(4);
	}

	// 5090, 5091 and 5092 are other repositories' boards on this machine, so this repository's board serves on 5093.
	[Fact]
	public void Load_TheRepositorysConfig_ServesTheBoardOnItsOwnPort()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.DashboardPort.Should().Be(5093);
	}

	// factory/docs/workshop.md: low-risk test-fix and refactor jobs write their spec on Sonnet, every other job on Opus.
	[Fact]
	public void Load_TheRepositorysConfig_RoutesLowRiskTestFixAndRefactorSpecsToSonnet()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Routing.Spec.Should().BeEquivalentTo(new SpecRouting(
			"opus",
			[new SpecOverride("test-fix", "low", "sonnet"), new SpecOverride("refactor", "low", "sonnet")]));
	}

	// Without the key the engine's own default would route the review the same way, so the file is read for it too: a
	// person changes the models where they're written.
	[Theory]
	[InlineData("factory/config.json")]
	[InlineData("seed/factory/config.json")]
	public void Load_TheRepositorysAndTheSeedsConfig_NameTheSpecReviewModels(string file)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), file);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);
		using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));

		// Assert
		outcome.ErrorCode.Should().BeNull();
		config.RootElement.GetProperty("routing").TryGetProperty("specReview", out _).Should().BeTrue();
		outcome.Value!.Routing.SpecReview.Should().Be(new SpecReviewRouting("sonnet", "opus"));
	}

	// apply.sh and doctor.cs split a row of factory/labels.tsv on tabs, so a row written with spaces names no label, and
	// /workshop retro's `needs-triage` would be refused where the label is missing.
	[Fact]
	public void Read_TheLabelsFile_HasATabSeparatedNeedsTriageRow()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "labels.tsv");

		// Act
		string[][] rows = [.. File.ReadAllLines(path)
			.Select(line => line.Split('\t'))
			.Where(fields => fields[0] == "needs-triage")];

		// Assert
		rows.Should().ContainSingle()
			.Which.Should().Equal("needs-triage", "d4c5f9", "Maintainer needs to evaluate this issue");
	}

	// Without the key each builder would run on the model its agent file names, so the loaded models are compared whole:
	// a missing routing.builder fails here too.
	[Theory]
	[InlineData("factory/config.json")]
	[InlineData("seed/factory/config.json")]
	public void Load_TheRepositorysAndTheSeedsConfig_RouteEveryBuilderToOpus(string file)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), file);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.Routing.Builder.Should().Be(new BuilderModels("opus", "opus", "opus"));
	}

	private const string BuilderParagraph =
		"Intake and approver run on Opus. The builder runs on Opus too, for a high-risk job as for any other: in a "
		+ "blind replay of nine high-risk jobs, first builds on Opus had 12 critical findings against 14 on Fable, and "
		+ "cost $4.72 against $8.32 over the four pairs with a Fable cost. Each diff was graded once and the trial's "
		+ "decision rule wasn't fully checked, so the change is a person's choice. The spec-writer runs on Sonnet for a "
		+ "low-risk test-fix or refactor job, whose spec names tests that already exist or code whose behavior doesn't "
		+ "change, and on Opus for every other job.";

	// Fable may stand in the rest of the document only as an alias and in the price table: any other mention could say
	// a high-risk job's builder still runs on it.
	[Fact]
	public void WorkshopDoc_ModelsAndRouting_SaysHighRiskBuildersRunOnOpusAndWhy()
	{
		// Arrange
		const string file = "factory/docs/workshop.md";
		const string opening = "Intake and approver run on Opus.";
		const string next = "The table lives in `factory/config.json` under `routing`, as model aliases";
		const string aliases = "as model aliases (`haiku`, `sonnet`, `opus`, `fable`)";
		const string price = "| `claude-fable-5-2` | 8 | 40 | 10 | 16 | 0.20 |";

		// Act
		string[] lines = ReadLines(file);
		string document = Collapse(string.Join('\n', lines));
		string[] section = Paragraphs(SectionAt(lines, "## Models and routing"));
		string rest = document.Replace(BuilderParagraph, "", StringComparison.Ordinal);

		// Assert
		section.Where(paragraph => paragraph.StartsWith(opening, StringComparison.Ordinal))
			.Should().Equal(BuilderParagraph);
		CountOf(document, opening).Should().Be(1, "the paragraph stands once in the whole document");
		section.SkipWhile(paragraph => paragraph != BuilderParagraph).ElementAt(1)
			.Should().StartWith(next, "no exception to the paragraph follows it as one of its own");
		CountOf(rest, aliases).Should().Be(1);
		lines.Count(line => line == price).Should().Be(1);
		CountOf(rest, "fable", StringComparison.OrdinalIgnoreCase)
			.Should().Be(2, "only the alias and the price row may name it outside the paragraph");
	}

	private const string ProcessReview = "docs/process-review.md";

	private const string TrialHeading = "## Replay trial: Fable and Opus builders";

	private const string FirstResultsHeading = "### Results: #370 (2026-12-27)";

	private const string NinePairsHeading = "### Results: the nine pairs";

	private const string ReferencesHeading = "## References";

	private static readonly string[] NinePairsTable =
	[
		"| Over nine job pairs | Fable | Opus |",
		"| --- | --- | --- |",
		"| Critical findings | 14 | 12 |",
		"| Warnings | 13 | 12 |",
		"| Advisories | 17 | 13 |",
		"| `factory/checks.sh` first time | all pass | all pass |",
		"| Builder cost (the four pairs with a Fable cost) | $8.32 | $4.72 |",
	];

	// The #370 results, as they were written before the other nine pairs were graded.
	private const string FirstResults =
		"| | Fable | Opus | | --- | --- | --- | | Critical findings | 0 | 0 | | Security review | 1 warning | 1 advisory "
		+ "| | Code review | 1 advisory | none | | Unmet or untested criteria | not yet checked | not yet checked | "
		+ "| `checks.sh` and `apply.test.sh` (472) | pass | pass | | Build time | about 15 min | about 9 min | "
		+ "| Builder cost | $1.45 | $0.94 (about $0.72 with 5-minute cache writes) | Both builds share the same two "
		+ "points (step 6 doesn't wait for an answer; `ADOPTING.md` lacks `needs-triage`), so the grade differences are "
		+ "reviewer variation.";

	[Fact]
	public void ProcessReview_ReplayTrial_RecordsTheNinePairsResults()
	{
		// Arrange & Act
		string[] lines = ReadLines(ProcessReview);
		string[] trial = SectionAt(lines, TrialHeading);
		string[] results = Between(lines, NinePairsHeading, ReferencesHeading);

		// Assert
		trial.Should().Contain(NinePairsHeading, "the results belong to the trial");
		Collapse(string.Join('\n', Between(lines, FirstResultsHeading, NinePairsHeading))).Should().Be(FirstResults);
		results.SkipWhile(string.IsNullOrWhiteSpace).TakeWhile(IsTableRow).Should().Equal(NinePairsTable);
		results.Count(IsTableRow).Should().Be(NinePairsTable.Length, "the results are one table");
		lines.Count(line => line == NinePairsTable[0]).Should().Be(1);
	}

	// Everything after the table up to the next section, so a sentence that takes the decision back fails it.
	[Fact]
	public void ProcessReview_ReplayTrial_RecordsTheLimitsAndTheDecision()
	{
		// Arrange
		const string heading = "### Decision: Opus for high-risk builders";
		const string limits =
			"Limits: each diff was graded once, Opus did worse on #315 and #516, #303 dropped out, the triage screen and "
			+ "the test lessons were skipped, and unmet acceptance criteria weren't counted apart. So the decision rule "
			+ "above was not fully checked.";
		const string decision =
			"The person chose to make the change anyway: `routing.builder.high` is `opus` in `factory/config.json` and "
			+ "`seed/factory/config.json` (#619). The repositories the Workshop is applied to keep their own "
			+ "`factory/config.json`, so they don't change with this.";

		// Act
		string[] lines = ReadLines(ProcessReview);
		string[] afterTable = Between(lines, NinePairsTable[^1], ReferencesHeading);

		// Assert
		Paragraphs(afterTable).Should().Equal(limits, heading, decision);
		Between(lines, NinePairsHeading, ReferencesHeading).Should().ContainSingle(line => line == heading);
	}

	[Fact]
	public void ProcessReview_ReplayTrial_StatusSaysItIsGradedAndDecided()
	{
		// Arrange
		const string status =
			"**Status:** Done. Nine of the ten pairs were built, checked and graded. #303 dropped out: its build stopped "
			+ "before writing anything, since it needed GitHub, which a replay can't reach. The triage screen of Stage 1 "
			+ "was skipped, and no job was swapped out. The person decided to route high-risk builders to Opus.";

		// Act
		string[] lines = ReadLines(ProcessReview);

		// Assert
		Paragraphs(Between(lines, TrialHeading, "### Question")).Should().Equal(status);
		CountOf(string.Join('\n', lines), "**Status:**").Should().Be(1, "the document has one status");
	}

	private static string[] ReadLines(string file) =>
		File.ReadAllLines(Path.Combine(RepositoryRoot.Find(), file));

	private static bool IsTableRow(string line) => line.TrimStart() is ['|', ..];

	// The lines after the one line that is exactly this heading, up to the next "## " heading.
	private static string[] SectionAt(string[] lines, string heading) =>
		[.. lines[(IndexOfOnly(lines, heading) + 1)..]
			.TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))];

	// The lines between two lines that each stand once in the document, in this order.
	private static string[] Between(string[] lines, string from, string to)
	{
		int start = IndexOfOnly(lines, from);
		int end = IndexOfOnly(lines, to);
		end.Should().BeGreaterThan(start, $"\"{to}\" comes after \"{from}\"");
		return lines[(start + 1)..end];
	}

	private static int IndexOfOnly(string[] lines, string whole)
	{
		lines.Count(line => line == whole).Should().Be(1, $"\"{whole}\" stands once in the document");
		return Array.IndexOf(lines, whole);
	}

	// The blocks between blank lines, each with every run of whitespace as one space.
	private static string[] Paragraphs(string[] lines)
	{
		List<string> paragraphs = [];
		string current = "";
		foreach (string line in lines.Append(""))
		{
			if (!string.IsNullOrWhiteSpace(line))
			{
				current += "\n" + line;
			}
			else if (current.Length > 0)
			{
				paragraphs.Add(Collapse(current));
				current = "";
			}
		}

		return [.. paragraphs];
	}

	private static int CountOf(string text, string part, StringComparison comparison = StringComparison.Ordinal)
	{
		int count = 0;
		for (int at = text.IndexOf(part, comparison); at >= 0; at = text.IndexOf(part, at + part.Length, comparison))
		{
			count++;
		}

		return count;
	}
}
