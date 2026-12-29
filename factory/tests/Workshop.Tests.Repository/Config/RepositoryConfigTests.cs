// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RepositoryConfigTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Diagnostics;
using System.Text;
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
	// word, and hold for both values of personReviewsProtected.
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

	// The whole last bullet of the "Security" section: the four sentences from the three constants above and nothing
	// else.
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

	// The message hook's general reason, which every refusal of a call it judged ends with.
	private const string TeamGeneralReason =
		"SendMessage reaches only a team's members: the lead may message a job's teammate (job-<n>), and anyone the "
		+ "team's lead (team-lead). To have another agent go on, start a fresh agent with a prompt that says what to do, "
		+ "as the Workshop does for a reviewer whose answer was cut off.\n";

	private const string UnrecordedSender =
		"SendMessage to \"job-6\" refused: the sender isn't a recorded lead, and only the lead messages a job. "
		+ TeamGeneralReason;

	private const string TeammateSender =
		"SendMessage to \"job-6\" from a teammate refused: only the lead messages a job. " + TeamGeneralReason;

	// The boot id every fake tree holds, unless a row says otherwise, and the one of another boot.
	private const string BootId = "3f2b8c1e-9d47-4a60-b5e2-7c1d0f9a8b36";
	private const string OtherBootId = "a81c5d02-6e3f-4b97-8c14-e05b2f7d9a63";

	// Why --record made no record.
	private const string NoHome = "The lead isn't recorded: HOME is blank or isn't a full path.\n";
	private const string NoStartTime =
		"The lead isn't recorded: the start time of process 200 can't be read.\n";
	private const string NoBootId = "The lead isn't recorded: the machine's boot id can't be read.\n";

	// The bug: a Claude counted as the lead for carrying neither of two flags, so a release that renames them would
	// let a teammate message another job's.
	[Theory]
	[InlineData("a teammate with renamed flags")]
	[InlineData("no records folder")]
	[InlineData("an empty records folder")]
	[InlineData("another live Claude's record")]
	[InlineData("a recorded lead above it")]
	[InlineData("a blank HOME")]
	[InlineData("a relative HOME")]
	public async Task TeamMessageHook_SendersClaudeHasNoRecord_RefusesAMessageToAJob(string row)
	{
		// Arrange
		using TeamMessageHook hook = new();
		string[] arguments = row == "a teammate with renamed flags"
			? ["claude", "--member-name", "job-5", "--lead-session-id", "abc"]
			: ["claude"];
		hook.AddClaude(200, 12345, arguments);
		switch (row)
		{
			case "an empty records folder":
				Directory.CreateDirectory(hook.Records);
				break;
			case "another live Claude's record":
				hook.AddProcess(400, 1, 12345, "claude");
				hook.WriteRecord("400", $"400 12345 {BootId}\n");
				break;
			case "a recorded lead above it":
				hook.AddProcess(100, 1, 5000, "claude");
				hook.AddProcess(200, 100, 12345, "claude");
				hook.WriteRecord("100", $"100 5000 {BootId}\n");
				break;
			case "a blank HOME":
				string below = Path.Combine(hook.Scratch, ".cache", "workshop-team-leads", "sample-repo");
				Directory.CreateDirectory(below); // the hook runs in Scratch, so a blank home may lead here
				TeamMessageHook.WriteText(Path.Combine(below, "200"), $"200 12345 {BootId}\n");
				hook.HomeVariable = "";
				break;
			case "a relative HOME":
				hook.WriteRecord("200", $"200 12345 {BootId}\n");
				hook.HomeVariable = "home"; // the hook runs in the folder above it, so the name leads to the record
				break;
		}

		// Act
		HookResult result = await hook.MessageAsync("job-6");

		// Assert
		result.Should().Be(new HookResult(2, "", UnrecordedSender));
	}

	[Theory]
	[InlineData("a record that can't be opened")]
	[InlineData("a folder")]
	[InlineData("an empty file")]
	[InlineData("whitespace only")]
	[InlineData("text that isn't numbers")]
	[InlineData("bytes that aren't UTF-8")]
	[InlineData("no start time")]
	[InlineData("a second line")]
	[InlineData("a link to a valid record")]
	[InlineData("a named pipe")]
	[InlineData("a named pipe whose writer has put a valid record in it")]
	[InlineData("a start time that begins the process's")]
	[InlineData("a start time the process's begins")]
	[InlineData("a reused process id")]
	[InlineData("another process id inside")]
	[InlineData("stat: missing")]
	[InlineData("stat: missing", "")]
	[InlineData("stat: cut off")]
	[InlineData("stat: no closing bracket")]
	[InlineData("stat: a start that isn't digits", "200 12x45 " + BootId + "\n")]
	[InlineData("another boot id")]
	[InlineData("the boot id of the machine that runs the test")]
	[InlineData("a boot id without its last character")]
	[InlineData("a boot id with one more character")]
	[InlineData("a boot id in upper case")]
	[InlineData("no boot id")]
	[InlineData("boot id: missing")]
	[InlineData("boot id: empty")]
	[InlineData("boot id: whitespace only")]
	[InlineData("boot id: two lines")]
	[InlineData("boot id: a space inside")]
	[InlineData("boot id: a folder")]
	[InlineData("boot id: missing", "200 12345\n")]
	[InlineData("boot id: empty", "200 12345 \n")]
	public async Task TeamMessageHook_RecordThatDoesNotCount_RefusesAMessageToAJob(string row, string? recorded = null)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		using TeamMessageHook hook = new();
		hook.AddClaude(200, 12345, "claude");
		string record = Path.Combine(hook.Records, "200");
		const string Valid = "200 12345 " + BootId + "\n";
		hook.WriteRecord("200", recorded ?? row switch
		{
			"an empty file" => "",
			"whitespace only" => " \n",
			"text that isn't numbers" => "lead now today\n",
			"no start time" => $"200 {BootId}\n",
			"a second line" => Valid + Valid,
			"a start time that begins the process's" => $"200 1234 {BootId}\n",
			"a start time the process's begins" => $"200 123456 {BootId}\n",
			"a reused process id" => $"200 99999 {BootId}\n",
			"another process id inside" => $"400 12345 {BootId}\n",
			"another boot id" => $"200 12345 {OtherBootId}\n",
			"the boot id of the machine that runs the test" => $"200 12345 {BootIdOfThisMachine()}\n",
			"a boot id without its last character" => $"200 12345 {BootId[..^1]}\n",
			"a boot id with one more character" => $"200 12345 {BootId}0\n",
			"a boot id in upper case" => $"200 12345 {BootId.ToUpperInvariant()}\n",
			"no boot id" => "200 12345\n",
			_ => Valid,
		});
		FileStream? writer = null;
		switch (row)
		{
			case "a record that can't be opened":
				TeamMessageHook.DenyOpening(record);
				break;
			case "a folder":
				File.Delete(record);
				Directory.CreateDirectory(record);
				break;
			case "bytes that aren't UTF-8":
				await File.WriteAllBytesAsync(record, [0xff, 0xfe, 0xc3], TestContext.Current.CancellationToken);
				break;
			case "a link to a valid record":
				string target = Path.Combine(hook.Scratch, "valid-record");
				File.Move(record, target);
				File.CreateSymbolicLink(record, target);
				break;
			case "a named pipe":
				await TeamMessageHook.MakePipeAsync(record);
				break;
			case "a named pipe whose writer has put a valid record in it":
				await TeamMessageHook.MakePipeAsync(record);
				// Opened for reading and writing, so it waits for no other end.
				writer = new FileStream(record, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 0);
				await writer.WriteAsync(Encoding.ASCII.GetBytes(Valid), TestContext.Current.CancellationToken);
				break;
			default:
				hook.BreakProcessTree(200, row);
				break;
		}

		// Act
		HookResult result;
		await using (writer)
		{
			result = await hook.MessageAsync("job-6");
		}

		// Assert
		result.Should().Be(new HookResult(2, "", UnrecordedSender));
	}

	[Theory]
	[InlineData("--agent-name", "job-5")]
	[InlineData("--parent-session-id", "abc")]
	[InlineData("--agent-name=job-5")]
	[InlineData("--parent-session-id=abc")]
	public async Task TeamMessageHook_RecordedClaudeWithATeammateFlag_RefusesAMessageToAJob(params string[] flag)
	{
		// Arrange
		using TeamMessageHook hook = new();
		hook.AddClaude(200, 12345, ["claude", .. flag]);
		hook.WriteRecord("200", $"200 12345 {BootId}\n");

		// Act
		HookResult result = await hook.MessageAsync("job-6");

		// Assert
		result.Should().Be(new HookResult(2, "", TeammateSender));
	}

	[Theory]
	[InlineData(".cache is missing")]
	[InlineData("the folder is there")]
	[InlineData("recorded twice")]
	[InlineData("an earlier record with another start time")]
	[InlineData("an earlier record with another boot id")]
	[InlineData("an earlier record without a boot id")]
	[InlineData("a link at the record's name")]
	[InlineData("a program name with spaces and brackets")]
	[InlineData("XDG_CACHE_HOME set elsewhere")]
	[InlineData("run through a link with another name")]
	[InlineData("stdin held open")]
	[InlineData("stdin that isn't JSON")]
	public async Task TeamMessageHook_Record_WritesTheLeadsProcessIdAndStartTime(string row)
	{
		// Arrange
		using TeamMessageHook hook = new();
		hook.AddClaude(200, 12345, "claude");
		string elsewhere = Path.Combine(hook.Scratch, "elsewhere");
		string? stdin = "";
		switch (row)
		{
			case "the folder is there":
				Directory.CreateDirectory(hook.Records);
				break;
			case "an earlier record with another start time":
				hook.WriteRecord("200", $"200 99999 {BootId}\n");
				break;
			case "an earlier record with another boot id":
				hook.WriteRecord("200", $"200 12345 {OtherBootId}\n");
				break;
			case "an earlier record without a boot id":
				hook.WriteRecord("200", "200 12345\n");
				break;
			case "a link at the record's name":
				TeamMessageHook.WriteText(elsewhere, "kept\n");
				Directory.CreateDirectory(hook.Records);
				File.CreateSymbolicLink(Path.Combine(hook.Records, "200"), elsewhere);
				break;
			case "a program name with spaces and brackets":
				hook.WriteStat(200, "(cla) ude (1)", 12345);
				break;
			case "XDG_CACHE_HOME set elsewhere":
				Directory.CreateDirectory(elsewhere);
				hook.CacheVariable = elsewhere;
				break;
			case "run through a link with another name":
				hook.Checkout = hook.LinkToTheCheckout();
				break;
			case "stdin held open":
				stdin = null;
				break;
			case "stdin that isn't JSON":
				stdin = "not json";
				break;
		}

		string[] made = [.. hook.RecordFolders.Where(folder => !Directory.Exists(folder))];

		// Act
		List<HookResult> results = [await hook.RunAsync(["--record"], stdin)];
		if (row == "recorded twice")
		{
			results.Add(await hook.RunAsync(["--record"], stdin));
		}

		// Assert
		results.Should().AllBeEquivalentTo(new HookResult(0, "RECORDED 200\n", ""));
		string record = Path.Combine(hook.Scratch, "home", ".cache", "workshop-team-leads", "sample-repo", "200");
		TeamMessageHook.EntriesOf(hook.Records).Should().Equal("200");
		new FileInfo(record).LinkTarget.Should().BeNull("the record is a plain file, never a link");
		TeamMessageHook.TextOf(record).Should().Be("200 12345 3f2b8c1e-9d47-4a60-b5e2-7c1d0f9a8b36\n");
		foreach (string folder in made)
		{
			ModeOf(folder).Should().Be(
				UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, $"only its user opens {folder}");
		}

		if (row == "a link at the record's name")
		{
			TeamMessageHook.TextOf(elsewhere).Should().Be("kept\n");
		}
		else if (row == "XDG_CACHE_HOME set elsewhere")
		{
			TeamMessageHook.EntriesOf(elsewhere).Should().BeEmpty();
		}
	}

	[Theory]
	[InlineData("nothing")]
	[InlineData("one gone record")]
	[InlineData("several gone records")]
	[InlineData("a reused process id's record")]
	[InlineData("a live process's record of another boot")]
	[InlineData("a live process's record with the boot id cut short")]
	[InlineData("a live process's record with a longer boot id")]
	[InlineData("a live process's record with the boot id in upper case")]
	[InlineData("a live process's record with the start time cut short")]
	[InlineData("a live process's record with a longer start time")]
	[InlineData("a live process's record without a boot id")]
	[InlineData("a record of another boot and stat: missing")]
	[InlineData("a file named notes", "notes")]
	[InlineData("names that hold a gone process id", "7000.bak", "x7000")]
	[InlineData("a name that isn't UTF-8")]
	[InlineData("a folder named by a gone process id", "6000")]
	[InlineData("stat: missing", "600")]
	[InlineData("stat: cut off", "600")]
	[InlineData("stat: no closing bracket", "600")]
	[InlineData("stat: a start that isn't digits", "600")]
	[InlineData("odd: an empty file")]
	[InlineData("odd: bytes that aren't UTF-8")]
	[InlineData("odd: a record that can't be opened")]
	[InlineData("odd: a named pipe")]
	[InlineData("a record that vanishes before it's read")]
	[InlineData("a record that vanishes before it's removed")]
	[InlineData("a dangling link named by a gone process id")]
	[InlineData("a folder that can't be listed", "7000")]
	[InlineData("2000 gone records and both at once")]
	[InlineData(SecondRecordsMeanwhile)]
	public async Task TeamMessageHook_TwoLeadsRecord_BothPassAndRecordsOfGoneProcessesGo(
		string row, params string[] kept)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		using TeamMessageHook hook = new();
		hook.AddClaude(200, 12345, "claude");
		hook.AddProcess(400, 1, 23456, "claude");
		hook.AddProcess(500, 400, 23499, "/bin/sh", "-c", "the hook");
		await AddOtherEntriesAsync(hook, row);
		Interference? interference = row switch
		{
			"a record that vanishes before it's read" => new("listdir", "600"),
			"a record that vanishes before it's removed" => new("unlink", "6000"),
			SecondRecordsMeanwhile => new("unlink and wait", "400"),
			_ => null,
		};
		Dictionary<string, string> before = kept.Where(name => name != "6000")
			.ToDictionary(name => name, name => TeamMessageHook.TextOf(Path.Combine(hook.Records, name)));
		if (row == "a folder that can't be listed")
		{
			TeamMessageHook.DenyListing(hook.Records);
		}

		// Act
		Task<HookResult> firstRun = hook.RunAsync(["--record"], "", 300, interference);
		if (row == SecondRecordsMeanwhile)
		{
			await hook.WaitForTheMarkAsync(firstRun);
		}
		else if (row != "2000 gone records and both at once")
		{
			await firstRun;
		}

		Task<HookResult> secondRun = hook.RunAsync(["--record"], "", 500);
		if (row == SecondRecordsMeanwhile)
		{
			// The second lead waits for the first one, so it can't be awaited: it only gets the time it would need.
			await Task.WhenAny(secondRun, Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
			hook.EndTheWait();
		}

		HookResult second = await secondRun;
		HookResult first = await firstRun;
		HookResult firstMessage = await hook.MessageAsync("job-6", 300);
		HookResult secondMessage = await hook.MessageAsync("job-6", 500);

		// Assert
		first.Should().Be(new HookResult(0, "RECORDED 200\n", ""));
		second.Should().Be(new HookResult(0, "RECORDED 400\n", ""));
		firstMessage.Should().Be(new HookResult(0, "", ""));
		secondMessage.Should().Be(new HookResult(0, "", ""));
		hook.AllowListing();
		hook.TakeNameThatIsNotUtf8().Should().Be(row == "a name that isn't UTF-8", "a name that is no process id stays");
		File.Exists(hook.InterferenceMark).Should().Be(interference is not null, "the hook makes the call the row wraps");
		string[] leftOpen = row.StartsWith("odd: ", StringComparison.Ordinal) ? ["600", "6000"]
			: row == "a dangling link named by a gone process id" ? ["6000"] : [];
		TeamMessageHook.EntriesOf(hook.Records).Except(leftOpen).Should().BeEquivalentTo(["200", "400", .. kept]);
		foreach ((string name, string text) in before)
		{
			TeamMessageHook.TextOf(Path.Combine(hook.Records, name)).Should().Be(text);
		}

		if (row == "a folder named by a gone process id")
		{
			TeamMessageHook.TextOf(Path.Combine(hook.Records, "6000", "inside")).Should().Be("mine\n");
		}
	}

	// Another process has the lock on the records before the hook starts, and never lets go while it runs.
	private const string LockHeldElsewhere = "a lock another process never lets go";

	// The second lead's process id has a stale record, and that lead records itself right before the first one's cleanup
	// removes the stale record.
	private const string SecondRecordsMeanwhile = "a stale record its lead replaces before it's removed";

	// What a row has in the records folder beside the two leads' own records. Process 600 is live, and 6000 to 9999 are
	// gone.
	private static async Task AddOtherEntriesAsync(TeamMessageHook hook, string row)
	{
		string gone = Path.Combine(hook.Records, "6000");
		string live = Path.Combine(hook.Records, "600");
		hook.AddProcess(600, 1, 777, "claude");
		switch (row)
		{
			case "nothing":
				return;
			case "one gone record" or "a folder that can't be listed":
				hook.WriteGoneRecords(1);
				return;
			case "2000 gone records and both at once":
				hook.WriteGoneRecords(2000);
				return;
			case "a reused process id's record":
				hook.WriteRecord("600", $"600 778 {BootId}\n");
				return;
			case "a live process's record of another boot":
				hook.WriteRecord("600", $"600 777 {OtherBootId}\n");
				return;
			case "a live process's record with the boot id cut short":
				hook.WriteRecord("600", $"600 777 {BootId[..^1]}\n");
				return;
			case "a live process's record with a longer boot id":
				hook.WriteRecord("600", $"600 777 {BootId}0\n");
				return;
			case "a live process's record with the boot id in upper case":
				hook.WriteRecord("600", $"600 777 {BootId.ToUpperInvariant()}\n");
				return;
			case "a live process's record with the start time cut short":
				hook.WriteRecord("600", $"600 77 {BootId}\n");
				return;
			case "a live process's record with a longer start time":
				hook.WriteRecord("600", $"600 7770 {BootId}\n");
				return;
			case SecondRecordsMeanwhile:
				hook.WriteRecord("400", $"400 1 {BootId}\n");
				return;
			case "a live process's record without a boot id":
				hook.WriteRecord("600", "600 777\n");
				return;
			case "a record of another boot and stat: missing":
				hook.WriteRecord("600", $"600 777 {OtherBootId}\n");
				File.Delete(hook.StatOf(600));
				return;
			case "a file named notes":
				hook.WriteRecord("notes", "mine\n");
				return;
			case "names that hold a gone process id":
				hook.WriteRecord("7000.bak", $"7000 1 {BootId}\n");
				hook.WriteRecord("x7000", $"7000 1 {BootId}\n");
				return;
		}

		if (row.StartsWith("stat: ", StringComparison.Ordinal))
		{
			hook.WriteRecord("600", $"600 777 {BootId}\n");
			hook.BreakProcessTree(600, row);
			return;
		}

		// The odd entries are made in the middle, so gone records come after them whichever way the folder is listed.
		hook.WriteGoneRecords(10);
		switch (row)
		{
			case "a name that isn't UTF-8":
				hook.MakeNameThatIsNotUtf8();
				break;
			case "a folder named by a gone process id":
				Directory.CreateDirectory(gone);
				TeamMessageHook.WriteText(Path.Combine(gone, "inside"), "mine\n");
				break;
			case "a dangling link named by a gone process id":
				File.CreateSymbolicLink(gone, Path.Combine(hook.Scratch, "nowhere"));
				break;
			case "a record that vanishes before it's read":
				hook.WriteRecord("600", $"600 778 {BootId}\n");
				break;
			case "a record that vanishes before it's removed":
				hook.WriteRecord("6000", $"6000 1 {BootId}\n");
				break;
			case "odd: an empty file":
				hook.WriteRecord("600", "");
				hook.WriteRecord("6000", "");
				break;
			case "odd: bytes that aren't UTF-8":
				await File.WriteAllBytesAsync(live, [0xff, 0xfe, 0xc3], TestContext.Current.CancellationToken);
				await File.WriteAllBytesAsync(gone, [0xff, 0xfe, 0xc3], TestContext.Current.CancellationToken);
				break;
			case "odd: a record that can't be opened":
				hook.WriteRecord("600", $"600 777 {BootId}\n");
				hook.WriteRecord("6000", $"6000 1 {BootId}\n");
				TeamMessageHook.DenyOpening(live);
				TeamMessageHook.DenyOpening(gone);
				break;
			case "odd: a named pipe":
				await TeamMessageHook.MakePipeAsync(live);
				await TeamMessageHook.MakePipeAsync(gone);
				break;
		}

		hook.WriteGoneRecords(10, 8000);
	}

	[Theory]
	[InlineData("a Claude with --agent-name")]
	[InlineData("a Claude with --parent-session-id")]
	[InlineData("no Claude up to the top of the tree")]
	[InlineData("a plain file in the place of .cache", null, false)]
	[InlineData("a folder that can't be opened for the lock")]
	[InlineData("a lock the system refuses", "The lead isn't recorded: OSError: [Errno 37] No locks available\n")]
	[InlineData(LockHeldElsewhere, "The lead isn't recorded: another process holds the lock on the records.\n")]
	[InlineData("a blank HOME", NoHome)]
	[InlineData("a relative HOME", NoHome)]
	[InlineData("stat: missing", NoStartTime)]
	[InlineData("stat: cut off", NoStartTime)]
	[InlineData("stat: no closing bracket", NoStartTime)]
	[InlineData("stat: a start that isn't digits", NoStartTime)]
	[InlineData("boot id: missing", NoBootId)]
	[InlineData("boot id: empty", NoBootId)]
	[InlineData("boot id: whitespace only", NoBootId)]
	[InlineData("boot id: two lines", NoBootId)]
	[InlineData("boot id: a space inside", NoBootId)]
	[InlineData("boot id: a folder", NoBootId)]
	[InlineData("a Claude with --agent-name", null, false)]
	[InlineData("no Claude up to the top of the tree", null, false)]
	[InlineData("stat: missing", NoStartTime, false)]
	[InlineData("boot id: missing", NoBootId, false)]
	public async Task TeamMessageHook_RecordThatCannotBeMade_ExitsOneAndLeavesTheRecordsAsTheyWere(
		string row, string? reason = null, bool withRecords = true)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		using TeamMessageHook hook = new();
		string[] arguments = row switch
		{
			"a Claude with --agent-name" => ["claude", "--agent-name", "job-5"],
			"a Claude with --parent-session-id" => ["claude", "--parent-session-id", "abc"],
			"no Claude up to the top of the tree" => ["/usr/bin/tmux", "new-session"],
			_ => ["claude"],
		};
		hook.AddClaude(200, 12345, arguments);
		Dictionary<string, string> records = [];
		if (withRecords)
		{
			records["7000"] = $"7000 1 {BootId}\n";
		}

		if (withRecords && row.StartsWith("boot id: ", StringComparison.Ordinal))
		{
			hook.AddProcess(600, 1, 777, "claude");
			records["600"] = $"600 777 {OtherBootId}\n";
		}

		foreach ((string name, string text) in records)
		{
			hook.WriteRecord(name, text);
		}

		string home = Path.Combine(hook.Scratch, "home");
		string cache = Path.Combine(home, ".cache");
		switch (row)
		{
			case "a plain file in the place of .cache":
				TeamMessageHook.WriteText(cache, "mine\n");
				break;
			case "a folder that can't be opened for the lock":
				TeamMessageHook.DenyListing(Path.GetDirectoryName(hook.Records)!);
				break;
			case "a blank HOME":
				hook.HomeVariable = "";
				break;
			case "a relative HOME":
				hook.HomeVariable = "home";
				break;
			case LockHeldElsewhere:
				await hook.HoldTheLockAsync();
				break;
			default:
				hook.BreakProcessTree(200, row);
				break;
		}

		Interference? interference = row == "a lock the system refuses" ? new("flock", "") : null;

		// Act
		HookResult result = await hook.RunAsync(["--record"], "", 300, interference);

		// Assert
		ShouldHaveFailedWithAReason(result);
		hook.HoldsTheLock.Should().Be(row == LockHeldElsewhere, "the other process lets go only after the hook has exited");
		hook.AllowListing();
		if (reason is not null)
		{
			result.StandardError.Should().Be(reason);
		}

		TeamMessageHook.EntriesOf(hook.Records).Should().BeEquivalentTo(records.Keys);
		foreach ((string name, string text) in records)
		{
			TeamMessageHook.TextOf(Path.Combine(hook.Records, name)).Should().Be(text);
		}

		if (row == "a plain file in the place of .cache")
		{
			TeamMessageHook.TextOf(cache).Should().Be("mine\n");
		}
		else if (!withRecords)
		{
			TeamMessageHook.EntriesOf(home).Should().BeEmpty("a refusal makes no folder");
		}
	}

	[Fact]
	public async Task TeamMessageHook_RecordWhoseWriteFails_ExitsOneAndRemovesNothing()
	{
		// Arrange
		using TeamMessageHook hook = new();
		hook.AddClaude(200, 12345, "claude");
		hook.WriteRecord("7000", $"7000 1 {BootId}\n");
		string inTheWay = Path.Combine(hook.Records, "200");
		Directory.CreateDirectory(inTheWay);
		TeamMessageHook.WriteText(Path.Combine(inTheWay, "inside"), "mine\n");

		// Act
		HookResult result = await hook.RunAsync(["--record"], "");

		// Assert
		ShouldHaveFailedWithAReason(result);
		TeamMessageHook.EntriesOf(hook.Records).Should().Equal("200", "7000");
		TeamMessageHook.TextOf(Path.Combine(hook.Records, "7000")).Should().Be($"7000 1 {BootId}\n");
		TeamMessageHook.TextOf(Path.Combine(inTheWay, "inside")).Should().Be("mine\n");
	}

	// The stand-in lead is a link named claude to bash, which runs --record and the settings' own command, each through a
	// shell, on the machine's own processes.
	[Theory]
	[InlineData("job-1", false)]
	[InlineData("job-1234", false)]
	[InlineData("job-6", true)]
	public async Task TeamMessageHook_LeadRecordedOnTheRealProcessTree_ReachesAJob(string to, bool byAnEarlierLead)
	{
		// Arrange
		Assert.SkipUnless(File.Exists("/proc/self/stat"), "The hook reads the processes from /proc.");
		using TeamMessageHook hook = new();
		string record = hook.RecordCommand(hook.Checkout);
		string message = hook.MessageCommand(to);

		// Act
		HookResult recorded;
		HookResult result;
		if (byAnEarlierLead)
		{
			recorded = await hook.RunAsLeadAsync(hook.Checkout, record);
			result = await hook.RunAsLeadAsync(hook.Checkout, message);
		}
		else
		{
			recorded = result = await hook.RunAsLeadAsync(hook.Checkout, record, message);
		}

		// Assert
		string pid = TeamMessageHook.EntriesOf(hook.Records).Should().ContainSingle().Subject;
		recorded.StandardOutput.Should().Be($"RECORDED {pid}\n");
		result.ExitCode.Should().Be(byAnEarlierLead ? 2 : 0);
		result.StandardError.Should().Be(byAnEarlierLead ? UnrecordedSender : "");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task TeamMessageHook_RecordedAndCheckedThroughDifferentPaths_ReachesAJob(bool recordThroughTheLink)
	{
		// Arrange
		Assert.SkipUnless(File.Exists("/proc/self/stat"), "The hook reads the processes from /proc.");
		using TeamMessageHook hook = new();
		string link = hook.LinkToTheCheckout();
		string recordPath = recordThroughTheLink ? link : hook.Checkout;
		string messagePath = recordThroughTheLink ? hook.Checkout : link;

		// Act
		HookResult result = await hook.RunAsLeadAsync(
			messagePath, hook.RecordCommand(recordPath), hook.MessageCommand("job-6"));

		// Assert
		string pid = TeamMessageHook.EntriesOf(hook.Records).Should().ContainSingle().Subject;
		result.Should().Be(new HookResult(0, $"RECORDED {pid}\n", ""));
	}

	[Theory]
	[InlineData("a teammate's Claude")]
	[InlineData("a plain unrecorded Claude")]
	[InlineData("an input that names an agent")]
	[InlineData("a process tree that can't be read")]
	[InlineData("a blank HOME")]
	public async Task TeamMessageHook_MessageToTheLeadWithNoRecord_Runs(string row)
	{
		// Arrange
		using TeamMessageHook hook = new();
		if (row == "a teammate's Claude")
		{
			hook.AddClaude(200, 12345, "claude", "--agent-name", "job-5");
		}
		else if (row != "a process tree that can't be read")
		{
			hook.AddClaude(200, 12345, "claude");
		}

		if (row == "a blank HOME")
		{
			hook.HomeVariable = "";
		}

		string agent = row == "an input that names an agent" ? ", \"agent_type\": \"workshop-builder\"" : "";

		// Act
		HookResult result = await hook.RunAsync([], TeamMessageHook.Event("team-lead", agent));

		// Assert
		result.Should().Be(new HookResult(0, "", ""));
	}

	[Theory]
	[InlineData("--record", "extra")]
	[InlineData("extra", "--record")]
	[InlineData("--record", "--record")]
	[InlineData("--recorder")]
	[InlineData("--record=1")]
	[InlineData("--RECORD")]
	[InlineData("")]
	public async Task TeamMessageHook_ArgumentsOtherThanRecordAlone_RecordsNothingAndJudgesTheMessage(
		params string[] arguments)
	{
		// Arrange
		using TeamMessageHook hook = new();
		hook.AddClaude(200, 12345, "claude");

		// Act
		HookResult result = await hook.RunAsync(arguments, TeamMessageHook.Event("job-6"));

		// Assert
		result.Should().Be(new HookResult(2, "", UnrecordedSender));
		TeamMessageHook.EntriesOf(Path.Combine(hook.Scratch, "home")).Should().BeEmpty();
	}

	[Theory]
	[InlineData(".claude/hooks/team-message.py")]
	[InlineData("factory/docs/workshop.md")]
	[InlineData("factory/CLAUDE.md")]
	public void Docs_TeamMessageHook_SayTheLeadIsRecognisedByItsRecord(string file)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(file);

		// Act
		string text = ReadCollapsed(file);
		if (file.EndsWith(".py", StringComparison.Ordinal))
		{
			text = text.Split("\"\"\"")[1]; // the docstring alone
		}

		// Assert
		text.Should().Contain(
				"The lead is recognised by its own record: for a message to a `job-<n>` whose input names no agent, the "
				+ "nearest Claude above the hook must match a record by its process id, its start time from `/proc` and "
				+ "the machine's current boot id from `/proc/sys/kernel/random/boot_id`.")
			.And.Contain(
				"A record is one line, `<process id> <start time> <boot id>`, so one from before a restart doesn't "
				+ "count, and the next recording removes it.")
			.And.Contain(
				"The flags `--agent-name` and `--parent-session-id` stay as a second refusal, so a release that renames "
				+ "them doesn't make a teammate the lead.")
			.And.Contain(
				"The records guard against mistakes and aren't a hard boundary, since a Claude allowed to run a command "
				+ "outside the sandbox could record itself.")
			.And.NotContain("brings the gap back")
			.And.NotContain("One thing is left of the gap")
			.And.NotContain("the walk stops there and the message runs, whatever runs above it")
			.And.NotContain("must match a record by its process id and its start time from `/proc`.")
			.And.NotContain("<process id> <start time>`");
	}

	// The hook takes the boot id from its tree, so the machine's own never matches there.
	private static string BootIdOfThisMachine()
	{
		const string OnThisMachine = "/proc/sys/kernel/random/boot_id";
		Assert.SkipUnless(File.Exists(OnThisMachine), "This machine has no boot id in /proc.");
		return File.ReadAllText(OnThisMachine).Trim();
	}

	private static void ShouldHaveFailedWithAReason(HookResult result)
	{
		result.ExitCode.Should().Be(1);
		result.StandardOutput.Should().BeEmpty();
		result.StandardError.Should().NotBeNullOrWhiteSpace().And.NotContain("Traceback");
	}

	private static UnixFileMode ModeOf(string folder)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The hook's folders have Unix modes.");
		return OperatingSystem.IsWindows() ? UnixFileMode.None : File.GetUnixFileMode(folder);
	}

	private sealed record HookResult(int ExitCode, string StandardOutput, string StandardError);

	// What happens to a record while the hook runs, at one call of its own. It's removed as another lead's cleanup would,
	// right after the hook lists the folder (listdir) or right before it removes that file (unlink), or the hook waits
	// right before it removes that file (unlink and wait). With flock, the system refuses every lock.
	private sealed record Interference(string Call, string Name);

	// The real message hook, copied into a checkout named sample-repo, with a home folder of its own and a fake process
	// tree laid out as /proc has it. Process 300 is the shell that runs the hook, as Claude Code runs one.
	private sealed class TeamMessageHook : IDisposable
	{
		// Loads the hook as a module and sets its tree, since it takes that from nothing a caller could set.
		private const string OnAFakeTree = """
			import errno
			import importlib.util
			import os
			import sys
			import time

			sys.dont_write_bytecode = True
			spec = importlib.util.spec_from_file_location("team_message", sys.argv[1])
			hook = importlib.util.module_from_spec(spec)
			spec.loader.exec_module(hook)
			hook.ROOT, hook.START = sys.argv[2], int(sys.argv[3])
			call, record, mark = sys.argv[4:7]
			sys.argv = [sys.argv[1], *sys.argv[7:]]
			if call:
			    listdir, unlink = os.listdir, os.unlink

			    def vanish():
			        unlink(record)
			        open(mark, "x").close()

			    def listdir_then_vanish(folder):
			        names = listdir(folder)
			        if folder == os.path.dirname(record):
			            vanish()
			        return names

			    def vanish_then_unlink(path):
			        if path == record:
			            vanish()
			        unlink(path)

			    def wait_then_unlink(path):
			        if path == record:
			            open(mark, "x").close()
			            while not os.path.exists(mark + "-over"):
			                time.sleep(0.01)
			        unlink(path)

			    def refuse_the_lock(*_):
			        raise OSError(errno.ENOLCK, "No locks available")

			    if call == "listdir":
			        os.listdir = listdir_then_vanish
			    elif call == "unlink":
			        os.unlink = vanish_then_unlink
			    elif call == "unlink and wait":
			        os.unlink = wait_then_unlink
			    else:
			        import fcntl
			        fcntl.flock = refuse_the_lock
			sys.exit(hook.main())
			""";

		// Holds the lock on a folder until it's ended, and says when it has it.
		private const string LockHolder = """
			import fcntl
			import os
			import sys
			import time

			fcntl.flock(os.open(sys.argv[1], os.O_RDONLY | os.O_DIRECTORY), fcntl.LOCK_EX)
			print("held", flush=True)
			while True:
			    time.sleep(60)
			""";

		private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

		private Process? _lockHolder;

		public TeamMessageHook()
		{
			Scratch = Directory.CreateTempSubdirectory("team-message-test-").FullName;
			HomeVariable = Path.Combine(Scratch, "home");
			Checkout = Path.Combine(Scratch, "sample-repo");
			Directory.CreateDirectory(HomeVariable);
			Directory.CreateDirectory(Path.Combine(Checkout, ".claude", "hooks"));
			File.Copy(Path.Combine(RepositoryRoot.Find(), ".claude", "hooks", "team-message.py"), HookIn(Checkout));
			Directory.CreateDirectory(Path.GetDirectoryName(BootIdFile)!);
			WriteText(BootIdFile, BootId + "\n");
		}

		public string Scratch { get; }

		// The path the hook is run through.
		public string Checkout { get; set; }

		public string HomeVariable { get; set; }

		public string? CacheVariable { get; set; }

		// Each folder down to the records, outermost first.
		public string[] RecordFolders =>
		[
			Path.Combine(Scratch, "home", ".cache"),
			Path.Combine(Scratch, "home", ".cache", "workshop-team-leads"),
			Records,
		];

		public string Records => Path.Combine(Scratch, "home", ".cache", "workshop-team-leads", "sample-repo");

		// There once the hook made the call a row interferes with, at that row's record.
		public string InterferenceMark => Path.Combine(Scratch, "interfered");

		private string Tree => Path.Combine(Scratch, "proc");

		private string BootIdFile => Path.Combine(Tree, "sys", "kernel", "random", "boot_id");

		public static string Event(string to, string more = "") =>
			$$$"""
			{"tool_name": "SendMessage", "tool_input": {"to": "{{{to}}}", "summary": "s", "message": "m"}{{{more}}}}
			""";

		// The names in a folder, none when it's missing.
		public static string[] EntriesOf(string folder) => !Directory.Exists(folder)
			? []
			: [.. Directory.GetFileSystemEntries(folder)
				.Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];

		public static string TextOf(string file) => File.ReadAllText(file);

		public static void WriteText(string file, string text) => File.WriteAllText(file, text);

		// Puts a named pipe at a path, in the place of any file there.
		public static async Task MakePipeAsync(string path)
		{
			File.Delete(path);
			using Process mkfifo = Process.Start("mkfifo", [path]);
			await mkfifo.WaitForExitAsync(TestContext.Current.CancellationToken);
			mkfifo.ExitCode.Should().Be(0, "mkfifo makes the named pipe");
		}

		// Gives a file mode 0000, and skips the test for a user the mode doesn't stop, such as root.
		public static void DenyOpening(string file)
		{
			SetMode(file, UnixFileMode.None);
			Assert.SkipWhen(Opens(() => File.OpenRead(file).Dispose()), "A file's mode doesn't stop this user.");
		}

		// The command the workshop skill gives the lead, for the checkout at a path, run by a shell of its own as the Bash
		// tool runs it: that shell stands between the lead and the hook, since the `exit` keeps it from becoming the hook.
		public string RecordCommand(string checkout)
		{
			string script = Path.Combine(Scratch, "record-command.sh");
			File.WriteAllText(script, $"python3 -I '{HookIn(checkout)}' --record\nexit $?\n");
			return $"/bin/sh '{script}' </dev/null";
		}

		// The settings' own command for the hook, run by a shell of its own as Claude Code runs it.
		public string MessageCommand(string to)
		{
			using JsonDocument settings = JsonDocument.Parse(
				File.ReadAllText(Path.Combine(RepositoryRoot.Find(), ".claude", "settings.json")));
			string command = settings.RootElement.GetProperty("hooks").GetProperty("PreToolUse").EnumerateArray()
				.Single(entry => entry.GetProperty("matcher").GetString() == "SendMessage")
				.GetProperty("hooks").EnumerateArray().Single().GetProperty("command").GetString()!;
			string script = Path.Combine(Scratch, "settings-command.sh");
			string input = Path.Combine(Scratch, "event.json");
			File.WriteAllText(script, command + "\n");
			File.WriteAllText(input, Event(to));
			return $"/bin/sh '{script}' <'{input}'";
		}

		public string LinkToTheCheckout()
		{
			string link = Path.Combine(Scratch, "another-name");
			Directory.CreateSymbolicLink(link, Checkout);
			return link;
		}

		// A tree of init, this process and the hook's shell under it.
		public void AddClaude(int pid, int start, params string[] arguments)
		{
			AddProcess(1, 0, 1, "/sbin/init");
			AddProcess(pid, 1, start, arguments);
			AddProcess(300, pid, start + 7, "/bin/sh", "-c", "the hook");
		}

		// Mode 0300: files can be made and removed there, and not listed.
		public static void DenyListing(string folder)
		{
			SetMode(folder, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			Assert.SkipWhen(Opens(() => EntriesOf(folder)), "A folder's mode doesn't stop this user.");
		}

		// Gives every folder down to the records its owner's full mode back.
		public void AllowListing()
		{
			foreach (string folder in RecordFolders.Where(Directory.Exists))
			{
				SetMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}

		// Waits until a run that interferes with "unlink and wait" stands right before it removes the record.
		public async Task WaitForTheMarkAsync(Task run)
		{
			while (!File.Exists(InterferenceMark) && !run.IsCompleted)
			{
				await Task.Delay(TimeSpan.FromMilliseconds(10), TestContext.Current.CancellationToken);
			}
		}

		public void EndTheWait() => WriteText(InterferenceMark + "-over", "");

		public bool HoldsTheLock => _lockHolder is { HasExited: false };

		// Has a process of its own hold the lock on the records' parent folder, until the test's folder is disposed of.
		public async Task HoldTheLockAsync()
		{
			ProcessStartInfo start = new("python3", ["-I", "-c", LockHolder, Path.GetDirectoryName(Records)!]);
			start.RedirectStandardOutput = true;
			_lockHolder = Process.Start(start)!;
			string? said = await _lockHolder.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken)
				.AsTask().WaitAsync(Limit, TestContext.Current.CancellationToken);
			said.Should().Be("held", "the other process has the lock before the hook starts");
		}

		// .NET can neither make nor remove a name that isn't UTF-8, so bash does both.
		public void MakeNameThatIsNotUtf8() => Assert.SkipUnless(
			RunBash("printf x >\"$1/\"$'7000\\xff'"), "This file system refuses a name that isn't UTF-8.");

		// Whether the file with that name is still there. It's removed, so the test's folder can be deleted.
		public bool TakeNameThatIsNotUtf8() => RunBash("rm \"$1/\"$'7000\\xff'");

		public void AddProcess(int pid, int parent, int start, params string[] arguments)
		{
			string folder = Path.Combine(Tree, $"{pid}");
			Directory.CreateDirectory(folder);
			File.WriteAllText(Path.Combine(folder, "cmdline"), string.Concat(arguments.Select(argument => argument + "\0")));
			File.WriteAllText(Path.Combine(folder, "status"), $"Name:\tx\nPid:\t{pid}\nPPid:\t{parent}\nTracerPid:\t0\n");
			WriteStat(pid, "x", start);
		}

		public string StatOf(int pid) => Path.Combine(Tree, $"{pid}", "stat");

		// A line as /proc has it: the program's name in brackets is the second field, the start time the 22nd.
		public void WriteStat(int pid, string name, int start) => WriteStat(pid, $"({name})", $"{start}");

		// What a row named `stat: <fault>` or `boot id: <fault>` breaks. Any other row breaks nothing.
		public void BreakProcessTree(int pid, string row)
		{
			switch (row)
			{
				case "stat: missing":
					File.Delete(StatOf(pid));
					break;
				case "stat: cut off":
					WriteText(StatOf(pid), $"{pid} (claude) S 1 {pid} {pid} 0 -1 4194304\n");
					break;
				case "stat: no closing bracket":
					WriteStat(pid, "(claude", "12345");
					break;
				case "stat: a start that isn't digits":
					WriteStat(pid, "(claude)", "12x45");
					break;
				case "boot id: missing":
					File.Delete(BootIdFile);
					break;
				case "boot id: empty":
					WriteText(BootIdFile, "");
					break;
				case "boot id: whitespace only":
					WriteText(BootIdFile, " \n");
					break;
				case "boot id: two lines":
					WriteText(BootIdFile, $"{BootId}\n{BootId}\n");
					break;
				case "boot id: a space inside":
					WriteText(BootIdFile, $"{BootId} {BootId}\n");
					break;
				case "boot id: a folder":
					File.Delete(BootIdFile);
					Directory.CreateDirectory(BootIdFile);
					break;
				default:
					row.Should().NotStartWith("stat: ").And.NotStartWith("boot id: ");
					break;
			}
		}

		public void WriteRecord(string name, string content)
		{
			Directory.CreateDirectory(Records);
			File.WriteAllText(Path.Combine(Records, name), content);
		}

		// Records of processes the tree doesn't have.
		public void WriteGoneRecords(int count, int from = 7000)
		{
			for (int pid = from; pid < from + count; pid++)
			{
				WriteRecord($"{pid}", $"{pid} 1 {BootId}\n");
			}
		}

		public Task<HookResult> MessageAsync(string to, int start = 300) => RunAsync([], Event(to), start);

		// Runs the hook on the fake tree as the child of process <start>. A null stdin is held open, with nothing written
		// to it, until the hook has exited.
		public Task<HookResult> RunAsync(
			string[] arguments, string? stdin, int start = 300, Interference? interference = null)
		{
			string[] interfere = interference is null
				? ["", "", ""]
				: [interference.Call, Path.Combine(Records, interference.Name), InterferenceMark];
			return RunAsync(
				new ProcessStartInfo(
					"python3", ["-I", "-c", OnAFakeTree, HookIn(Checkout), Tree, $"{start}", .. interfere, .. arguments]),
				stdin);
		}

		// Runs the commands, each a child of one stand-in lead on the machine's own processes, until one fails. The last
		// `exit` keeps the shell from becoming the last command.
		public Task<HookResult> RunAsLeadAsync(string projectFolder, params string[] commands)
		{
			string claude = Path.Combine(Scratch, "claude");
			if (!File.Exists(claude))
			{
				File.CreateSymbolicLink(claude, "/bin/bash");
			}

			string script = string.Concat(commands.Select(command => command + " || exit\n")) + "exit 0\n";
			ProcessStartInfo start = new(claude, ["-c", script]);
			start.Environment["CLAUDE_PROJECT_DIR"] = projectFolder;
			return RunAsync(start, "");
		}

		public void Dispose()
		{
			if (_lockHolder is not null)
			{
				_lockHolder.Kill();
				_lockHolder.WaitForExit();
				_lockHolder.Dispose();
			}

			AllowListing();
			TakeNameThatIsNotUtf8();
			Directory.Delete(Scratch, recursive: true);
		}

		private static void SetMode(string path, UnixFileMode mode)
		{
			Assert.SkipWhen(OperatingSystem.IsWindows(), "The row needs Unix modes.");
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(path, mode);
			}
		}

		private static bool Opens(Action open)
		{
			try
			{
				open();
				return true;
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
		}

		// Whether a script exits 0, with the records folder as its first argument.
		private bool RunBash(string script)
		{
			using Process bash = Process.Start(
				new ProcessStartInfo("bash", ["-c", script, "bash", Records]) { RedirectStandardError = true })!;
			bash.StandardError.ReadToEnd();
			bash.WaitForExit();
			return bash.ExitCode == 0;
		}

		private void WriteStat(int pid, string name, string start) => File.WriteAllText(
			StatOf(pid),
			$"{pid} {name} S 1 {pid} {pid} 0 -1 4194304 389 635 0 0 11 12 13 14 20 0 1 0 {start} 9302016 1197 "
			+ "18446744073709551615 1 1 0 0 0 0 2 4 65536 1 0 0 17 8 0 0 0 0 0 0 0 0 0 0 0 0 0\n");

		private static string HookIn(string checkout) =>
			Path.Combine(checkout, ".claude", "hooks", "team-message.py");

		private async Task<HookResult> RunAsync(ProcessStartInfo start, string? stdin)
		{
			start.WorkingDirectory = Scratch;
			start.RedirectStandardInput = true;
			start.RedirectStandardOutput = true;
			start.RedirectStandardError = true;
			start.Environment["HOME"] = HomeVariable;
			start.Environment.Remove("XDG_CACHE_HOME");
			if (CacheVariable is not null)
			{
				start.Environment["XDG_CACHE_HOME"] = CacheVariable;
			}

			using CancellationTokenSource limit =
				CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
			limit.CancelAfter(Limit);
			using Process process = Process.Start(start) ?? throw new InvalidOperationException("The hook didn't start.");
			try
			{
				Task<string> output = process.StandardOutput.ReadToEndAsync(limit.Token);
				Task<string> error = process.StandardError.ReadToEndAsync(limit.Token);
				if (stdin is not null)
				{
					await WriteAndCloseAsync(process.StandardInput, stdin);
				}

				await process.WaitForExitAsync(limit.Token);
				return new HookResult(process.ExitCode, await output, await error);
			}
			catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
			{
				throw new TimeoutException($"The hook hadn't exited after {Limit.TotalSeconds} seconds.");
			}
			finally
			{
				if (!process.HasExited)
				{
					process.Kill(entireProcessTree: true);
				}
			}
		}

		// The hook needn't read its stdin, so it may have exited before this is written.
		private static async Task WriteAndCloseAsync(StreamWriter input, string text)
		{
			try
			{
				await input.WriteAsync(text);
				input.Close();
			}
			catch (IOException)
			{
				// Its exit code and output say what it did.
			}
		}
	}
}
