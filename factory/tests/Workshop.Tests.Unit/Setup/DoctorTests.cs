// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DoctorTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text;

using Workshop.Gates;
using Workshop.Setup;
using Workshop.Tests.Unit.Jobs;

namespace Workshop.Tests.Unit.Setup;

// A repository's files in a temp folder, with git and gh scripted: every case starts from one that has everything,
// and takes away the one thing it's about.
public sealed class DoctorTests : IDisposable
{
	private const string Repo = "owner/app";

	internal const string ConfigJson = """
		{
			"repository": "owner/app",
			"concurrency": 1,
			"maxBuildRounds": 3,
			"labels": { "queue": "build-me", "inProgress": "workshop:in-progress", "needsInfo": "workshop:needs-info", "needsHuman": "workshop:needs-human" },
			"protectedPaths": [ "factory/**" ],
			"humanPaths": [ "src/Security/**" ],
			"routing": {
				"code": { "low": "haiku", "medium": "sonnet", "high": "sonnet" },
				"security": "opus",
				"ux": "sonnet",
				"ui": "haiku",
				"spec": { "default": "opus", "overrides": [] }
			},
			"browser": { "portBase": 5100, "portStride": 10, "palettes": [ "blue" ] }
		}
		""";

	private const string RulesJson = """
		[
			{ "type": "deletion" },
			{ "type": "required_linear_history" },
			{ "type": "pull_request", "parameters": { "required_approving_review_count": 0 } },
			{ "type": "required_status_checks", "parameters": {
				"strict_required_status_checks_policy": true,
				"required_status_checks": [ { "context": "Checks" }, { "context": "Milestone" } ] } }
		]
		""";

	private readonly TempDirectory _folder = new();
	private readonly ScriptedCommands _git = new();
	private readonly ScriptedCommands _gh = new();

	public DoctorTests()
	{
		Write("factory/config.json", ConfigJson);
		Write("factory/labels.tsv", "# name\tcolor\tdescription\nlabels.queue\t5319E7\tBuild this\nmanual-run\ta65883\tRun it by hand\n");
		Write(".github/workflows/ci.yml", "name: CI\njobs:\n  checks:\n    name: Checks\n    runs-on: ubuntu-latest\n");
		Write(".github/workflows/milestone.yml", "name: Milestone\njobs:\n  milestone:\n    name: Milestone\n");
		Write("factory/tests/Workshop.Tests.Repository/packages.lock.json", "{}");
		Write("factory/jobs/main-tests.json", """{ "head": "abc", "tests": 12 }""");
		Write("CONTEXT.md", "# App\n\nWhat the app is.\n");

		_git.Answer($"-C {Root} remote get-url origin", "git@github.com:owner/app.git\n");
		_git.Answer($"-C {Root} config --get core.hooksPath", ".github/hooks\n");

		_gh.Answer($"label list --repo {Repo} --limit 500 --json name --jq .[].name", "build-me\nmanual-run\nbug\n");
		_gh.Answer($"api repos/{Repo}", """{ "allow_squash_merge": true, "allow_auto_merge": true }""");
		_gh.Answer($"api repos/{Repo}/rules/branches/main", RulesJson);
		_gh.Answer($"api repos/{Repo}/code-scanning/default-setup", """{ "state": "not-configured" }""");
		_gh.Answer($"api repos/{Repo}/environments/release/secrets", """{ "secrets": [ { "name": "RELEASE_PR_PAT" } ] }""");
	}

	private string Root => _folder.Path;

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public async Task ExamineAsync_EverythingInPlace_FindsNothingMissingAndChangesNothing()
	{
		// Arrange

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine(fix: true);

		// Assert
		findings.Should().OnlyContain(finding => finding.Status == DoctorStatus.Ok);
		findings.Select(finding => finding.Check).Should().Equal(
			"config", "repository", "trusted repository", "humanPaths", "Checks job", "lock file", "seeds",
			"pre-push hook", "test baseline", "labels", "merging", "main rules", "CodeQL", "RELEASE_PR_PAT");
		_gh.Calls.Should().NotContain(call => call.Contains("-X", StringComparison.Ordinal) || call.StartsWith("label create", StringComparison.Ordinal));
		_git.Ran($"-C {Root} config core.hooksPath").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_ConfigInvalid_IsMissingAndLabelsCantBeChecked()
	{
		// Arrange
		Write("factory/config.json", "{ not json");

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine();

		// Assert
		Finding(findings, "config").Status.Should().Be(DoctorStatus.Missing);
		findings.Should().NotContain(finding => finding.Check == "humanPaths");
		Finding(findings, "labels").Status.Should().Be(DoctorStatus.Unknown);
	}

	[Fact]
	public async Task ExamineAsync_NoRepository_IsMissingSayingTheGateRefusesEveryJob()
	{
		// Arrange
		Write(
			"factory/config.json",
			ConfigJson.Replace("\"repository\": \"owner/app\",", string.Empty, StringComparison.Ordinal));

		// Act
		DoctorFinding finding = Finding(await Examine(), "repository");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("refuses every job");
		finding.Fix.Should().Contain("\"repository\"").And.Contain("apply.sh");
	}

	[Fact]
	public async Task ExamineAsync_RepositoryNotTheOrigins_IsMissingNamingBoth()
	{
		// Arrange
		string templates = ConfigJson.Replace("\"owner/app\"", "\"a/Template\"", StringComparison.Ordinal);
		Write("factory/config.json", templates);

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine();

		// Assert
		DoctorFinding finding = Finding(findings, "repository");
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("a/Template").And.Contain("owner/app");
		finding.Fix.Should().Contain("--fix");
		Finding(findings, "trusted repository").Detail.Should().Contain("a/Template", "the Gate reads the config's name");
		(await ReadConfig()).Should().Be(templates);
	}

	[Fact]
	public async Task ExamineAsync_RepositoryNotTheOriginsWithFix_RewritesOnlyThatValue()
	{
		// Arrange
		string templates = ConfigJson.Replace("\"owner/app\"", "\"a/Template\"", StringComparison.Ordinal);
		Write("factory/config.json", templates);

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine(fix: true);

		// Assert
		DoctorFinding finding = Finding(findings, "repository");
		finding.Status.Should().Be(DoctorStatus.Fixed);
		finding.Detail.Should().Contain("a/Template").And.Contain("owner/app");
		(await ReadConfig()).Should().Be(ConfigJson);
		DoctorFinding trusted = Finding(findings, "trusted repository");
		trusted.Status.Should().Be(DoctorStatus.Ok, "it's checked against the name --fix wrote");
		trusted.Detail.Should().Contain("owner/app");
	}

	[Fact]
	public async Task ExamineAsync_OriginNotARepositoryNameTheConfigTakes_StaysMissingAndUnchanged()
	{
		// Arrange
		string templates = ConfigJson.Replace("\"owner/app\"", "\"a/Template\"", StringComparison.Ordinal);
		Write("factory/config.json", templates);
		_git.Answer($"-C {Root} remote get-url origin", "git@github.com:owner/a\"pp.git\n");

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine(fix: true);

		// Assert
		DoctorFinding finding = Finding(findings, "repository");
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("isn't an owner/name").And.NotContain("--fix");
		(await ReadConfig()).Should().Be(templates);
	}

	[Fact]
	public async Task ExamineAsync_RepositoryKeyInAnotherCaseWithFix_RewritesItsValue()
	{
		// Arrange
		Write("factory/config.json", ConfigJson.Replace("\"repository\": \"owner/app\"", "\"Repository\": \"a/Template\"",
			StringComparison.Ordinal));

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "repository");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Fixed);
		(await ReadConfig()).Should().Be(ConfigJson.Replace("\"repository\"", "\"Repository\"", StringComparison.Ordinal));
	}

	[Theory]
	[InlineData("\"a\\/Template\"", "")]
	[InlineData("\"a/Template\"", "\"repository\": \"a/Template\", ")]
	public async Task ExamineAsync_RepositoryValueNotWrittenOnceWithFix_StaysMissing(string value, string nested)
	{
		// Arrange
		string config = ConfigJson.Replace("\"owner/app\"", value, StringComparison.Ordinal)
			.Replace("\"portBase\"", nested + "\"portBase\"", StringComparison.Ordinal);
		Write("factory/config.json", config);

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "repository");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("by hand").And.Contain("owner/app").And.NotContain("--fix");
		(await ReadConfig()).Should().Be(config);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ExamineAsync_RepositoryRewritten_KeepsTheFilesByteOrderMarkOrItsLack(bool marked)
	{
		// Arrange
		string templates = ConfigJson.Replace("\"owner/app\"", "\"a/Template\"", StringComparison.Ordinal);
		string path = Path.Combine(Root, "factory/config.json");
		await File.WriteAllTextAsync(path, templates, new UTF8Encoding(marked), TestContext.Current.CancellationToken);

		// Act
		await Examine(fix: true);

		// Assert
		(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken)).Should()
			.Equal([.. new UTF8Encoding(marked).GetPreamble(), .. Encoding.UTF8.GetBytes(ConfigJson)]);
	}

	[Theory]
	[InlineData("https://notgithub.com/owner/app.git")]
	[InlineData("https://example.com/github.com/owner/app.git")]
	[InlineData("/srv/git/app.git")]
	public async Task ExamineAsync_OriginNotOnGitHubWithFix_LeavesTheRepository(string origin)
	{
		// Arrange
		string templates = ConfigJson.Replace("\"owner/app\"", "\"a/Template\"", StringComparison.Ordinal);
		Write("factory/config.json", templates);
		_git.Answer($"-C {Root} remote get-url origin", origin + "\n");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "repository");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Ok);
		(await ReadConfig()).Should().Be(templates);
	}

	[Fact]
	public async Task ExamineAsync_RepositoryTheOriginsButForCase_IsOkAndUnchanged()
	{
		// Arrange
		string cased = ConfigJson.Replace("\"owner/app\"", "\"Owner/App\"", StringComparison.Ordinal);
		Write("factory/config.json", cased);

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine(fix: true);

		// Assert
		Finding(findings, "repository").Status.Should().Be(DoctorStatus.Ok);
		(await ReadConfig()).Should().Be(cased);
	}

	[Fact]
	public async Task ExamineAsync_RepositoryNotTheOriginsOnCi_IsOkAsBefore()
	{
		// Arrange
		string templates = ConfigJson.Replace("\"owner/app\"", "\"a/Template\"", StringComparison.Ordinal);
		Write("factory/config.json", templates);

		// Act
		IReadOnlyList<DoctorFinding> findings = await new Doctor(Root, _git, _gh, cloneChecks: false)
			.ExamineAsync(fix: true, TestContext.Current.CancellationToken);

		// Assert
		Finding(findings, "repository").Status.Should().Be(DoctorStatus.Ok);
		(await ReadConfig()).Should().Be(templates);
	}

	[Theory]
	[InlineData("")]
	[InlineData("owner/other")]
	public async Task ExamineAsync_RepositoryNotTrusted_IsMissingNamingTheVariable(string trusted)
	{
		// Arrange

		// Act
		DoctorFinding finding = Finding(
			await new Doctor(Root, _git, _gh, cloneChecks: true, TrustedRepositories.Parse(trusted))
				.ExamineAsync(fix: false, TestContext.Current.CancellationToken),
			"trusted repository");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("refuses every job");
		finding.Fix.Should().Contain("WORKSHOP_TRUSTED_REPOSITORIES").And.Contain("owner/app");
	}

	[Fact]
	public async Task ExamineAsync_NoHumanPaths_IsMissingWithWhatToFill()
	{
		// Arrange
		Write("factory/config.json", ConfigJson.Replace("\"src/Security/**\"", string.Empty, StringComparison.Ordinal));

		// Act
		DoctorFinding finding = Finding(await Examine(), "humanPaths");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("humanPaths");
	}

	[Fact]
	public async Task ExamineAsync_NoChecksJob_IsMissingAndNoRulesetRequiresIt()
	{
		// Arrange
		Write(".github/workflows/ci.yml", "name: CI\njobs:\n  build:\n    name: Build\n");
		_gh.Answer($"api repos/{Repo}/rules/branches/main", "[]");
		_gh.Answer($"api repos/{Repo}/rulesets", "[]");

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine(fix: true);

		// Assert
		Finding(findings, "Checks job").Status.Should().Be(DoctorStatus.Missing);
		Finding(findings, "main rules").Status.Should().Be(DoctorStatus.Missing);
		Finding(findings, "main rules").Fix.Should().Contain("Checks job");
		_gh.Ran($"api -X POST repos/{Repo}/rulesets").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_NoLockFile_IsMissing()
	{
		// Arrange
		File.Delete(Path.Combine(Root, "factory/tests/Workshop.Tests.Repository/packages.lock.json"));

		// Act
		DoctorFinding finding = Finding(await Examine(), "lock file");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("checks.sh");
	}

	[Theory]
	[InlineData("CLAUDE.md")]
	[InlineData("CONTEXT.md")]
	[InlineData("docs/CODING_STANDARDS.md")]
	[InlineData(".claude/rules/testing.md")]
	[InlineData("factory/review.md")]
	public async Task ExamineAsync_SeedStillHoldsItsPlaceholders_IsMissingNamingIt(string seeded)
	{
		// Arrange
		Write(seeded, "# Title\n\n<!-- Seeded by the Workshop's apply.sh, and this repository's to edit. -->\n");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "seeds");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain(seeded);
		finding.Fix.Should().Contain("Seeded by");
	}

	[Fact]
	public async Task ExamineAsync_SeveralSeedsUnfilled_NamesEachOnce()
	{
		// Arrange
		Write("CLAUDE.md", "<!-- Seeded by apply.sh -->\n<!-- Seeded by apply.sh -->\n");
		Write("factory/review.md", "<!-- Seeded by apply.sh -->\n");

		// Act
		DoctorFinding finding = Finding(await Examine(), "seeds");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Be("still as seeded: CLAUDE.md, factory/review.md");
	}

	[Fact]
	public async Task ExamineAsync_SeedMarkerOutsideAComment_IsFilledIn()
	{
		// Arrange
		Write("CLAUDE.md", "# Notes\n\nThe files Seeded by apply.sh are ours to edit.\n");

		// Act
		DoctorFinding finding = Finding(await Examine(), "seeds");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Ok);
	}

	[Fact]
	public async Task ExamineAsync_NoHooksPath_IsMissingUntilFixed()
	{
		// Arrange
		_git.Fail($"-C {Root} config --get core.hooksPath", string.Empty);
		_git.Answer($"-C {Root} config core.hooksPath .github/hooks", string.Empty);

		// Act
		DoctorFinding reported = Finding(await Examine(), "pre-push hook");
		DoctorFinding fixedOne = Finding(await Examine(fix: true), "pre-push hook");

		// Assert
		reported.Status.Should().Be(DoctorStatus.Missing);
		fixedOne.Status.Should().Be(DoctorStatus.Fixed);
		_git.Calls.Count(call => call == $"-C {Root} config core.hooksPath .github/hooks").Should().Be(1);
	}

	[Fact]
	public async Task ExamineAsync_HooksPathElsewhere_IsMissingAndKept()
	{
		// Arrange
		_git.Answer($"-C {Root} config --get core.hooksPath", ".husky\n");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "pre-push hook");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain(".husky");
		_git.Ran($"-C {Root} config core.hooksPath").Should().BeFalse();
	}

	[Theory]
	[InlineData(null)]
	[InlineData("""{ "head": "abc", "tests": 0 }""")]
	public async Task ExamineAsync_NoBaselineOrZeroTests_IsMissing(string? baseline)
	{
		// Arrange
		string path = Path.Combine(Root, "factory/jobs/main-tests.json");
		if (baseline is null)
		{
			File.Delete(path);
		}
		else
		{
			await File.WriteAllTextAsync(path, baseline, TestContext.Current.CancellationToken);
		}

		// Act
		DoctorFinding finding = Finding(await Examine(), "test baseline");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("gate.cs -- --baseline").And.Contain("origin/main");
	}

	[Theory]
	[InlineData("pipe")]
	[InlineData("pipe of mode 0444")]
	[InlineData("link to a pipe")]
	[InlineData("socket")]
	[InlineData("link to itself")]
	public async Task ExamineAsync_NamedPipeAtTheBaseline_IsMissingWithoutWaiting(string what)
	{
		// Arrange
		await PlantedFiles.PipeAtAsync(Path.Combine(Root, "factory/jobs/main-tests.json"), what, Root);

		// Act
		IReadOnlyList<DoctorFinding> findings =
			await PlantedFiles.WithinPipeWaitAsync(() => Examine().GetAwaiter().GetResult());

		// Assert
		DoctorFinding finding = Finding(findings, "test baseline");
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Be("there's no test count for main, so the Gate can't see a branch drop tests");
	}

	[Fact]
	public async Task ExamineAsync_BaselineItsUserMayNotWrite_IsInPlace()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(
				Path.Combine(Root, "factory/jobs/main-tests.json"),
				UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
		}

		// Act
		DoctorFinding finding = Finding(await Examine(), "test baseline");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Ok);
		finding.Detail.Should().Be("12 tests on main");
	}

	[Fact]
	public async Task ExamineAsync_WithoutCloneChecks_SkipsTheHookAndBaseline()
	{
		// Arrange
		_git.Fail($"-C {Root} config --get core.hooksPath", string.Empty);
		File.Delete(Path.Combine(Root, "factory/jobs/main-tests.json"));

		// Act
		IReadOnlyList<DoctorFinding> findings = await new Doctor(Root, _git, _gh, cloneChecks: false)
			.ExamineAsync(fix: true, TestContext.Current.CancellationToken);

		// Assert
		Finding(findings, "pre-push hook").Status.Should().Be(DoctorStatus.Skipped);
		Finding(findings, "test baseline").Status.Should().Be(DoctorStatus.Skipped);
		Finding(findings, "trusted repository").Status.Should().Be(DoctorStatus.Skipped, "CI runs no gate");
		_git.Ran($"-C {Root} config core.hooksPath").Should().BeFalse();
	}

	[Theory]
	[InlineData("/srv/git/app.git")]
	[InlineData(null)]
	public async Task ExamineAsync_OriginNotOnGitHub_SkipsGitHub(string? origin)
	{
		// Arrange
		if (origin is null)
		{
			_git.Fail($"-C {Root} remote get-url origin", "error: No such remote 'origin'");
		}
		else
		{
			_git.Answer($"-C {Root} remote get-url origin", origin);
		}

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine(fix: true);

		// Assert
		findings.Where(finding => finding.Check is "labels" or "merging" or "main rules" or "CodeQL" or "RELEASE_PR_PAT")
			.Should().HaveCount(5).And.OnlyContain(finding => finding.Status == DoctorStatus.Skipped);
		_gh.Calls.Should().BeEmpty();
	}

	[Theory]
	[InlineData("https://github.com/owner/app.git")]
	[InlineData("https://github.com/owner/app")]
	[InlineData("ssh://git@github.com/owner/app.git")]
	[InlineData("git@ssh.github.com:owner/app.git")]
	[InlineData("ssh://git@ssh.github.com:443/owner/app.git")]
	[InlineData("https://www.github.com/owner/app")]
	[InlineData("git@GitHub.com:owner/app.git")]
	public async Task ExamineAsync_GitHubOrigin_ReadsTheRepositoryFromIt(string origin)
	{
		// Arrange
		_git.Answer($"-C {Root} remote get-url origin", origin + "\n");

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine();

		// Assert
		findings.Should().OnlyContain(finding => finding.Status == DoctorStatus.Ok);
	}

	[Fact]
	public async Task ExamineAsync_LabelMissing_NamesItByTheConfigsNameAndCreatesIt()
	{
		// Arrange
		_gh.Answer($"label list --repo {Repo} --limit 500 --json name --jq .[].name", "manual-run\n");
		_gh.Answer($"label create build-me --repo {Repo} --color 5319E7 --description Build this", string.Empty);

		// Act
		DoctorFinding reported = Finding(await Examine(), "labels");
		DoctorFinding fixedOne = Finding(await Examine(fix: true), "labels");

		// Assert
		reported.Status.Should().Be(DoctorStatus.Missing);
		reported.Detail.Should().Contain("build-me");
		fixedOne.Status.Should().Be(DoctorStatus.Fixed);
	}

	[Fact]
	public async Task ExamineAsync_LabelCantBeCreated_StaysMissing()
	{
		// Arrange
		_gh.Answer($"label list --repo {Repo} --limit 500 --json name --jq .[].name", "manual-run\n");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "labels");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("build-me");
	}

	[Fact]
	public async Task ExamineAsync_NoLabelsFile_CantCheckLabels()
	{
		// Arrange
		File.Delete(Path.Combine(Root, "factory/labels.tsv"));

		// Act
		DoctorFinding finding = Finding(await Examine(), "labels");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Unknown);
	}

	[Fact]
	public async Task ExamineAsync_MergeSettingsHidden_CantCheckThem()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}", """{ "name": "app" }""");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "merging");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Unknown);
		_gh.Ran($"api -X PATCH repos/{Repo} ").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_AutoMergeOff_IsMissingUntilTurnedOn()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}", """{ "allow_squash_merge": true, "allow_auto_merge": false }""");
		_gh.Answer($"api -X PATCH repos/{Repo} -F allow_squash_merge=true -F allow_auto_merge=true", "{}");

		// Act
		DoctorFinding reported = Finding(await Examine(), "merging");
		DoctorFinding fixedOne = Finding(await Examine(fix: true), "merging");

		// Assert
		reported.Status.Should().Be(DoctorStatus.Missing);
		reported.Detail.Should().Contain("auto-merge");
		fixedOne.Status.Should().Be(DoctorStatus.Fixed);
	}

	[Fact]
	public async Task ExamineAsync_RulesMissing_AddsTheWorkshopRuleset()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/rules/branches/main", """[ { "type": "deletion" } ]""");
		_gh.Answer($"api repos/{Repo}/rulesets", """[ { "id": 1, "name": "protect" } ]""");
		_gh.Answer($"api -X POST repos/{Repo}/rulesets", "{}");

		// Act
		DoctorFinding reported = Finding(await Examine(), "main rules");
		DoctorFinding fixedOne = Finding(await Examine(fix: true), "main rules");

		// Assert
		reported.Status.Should().Be(DoctorStatus.Missing);
		reported.Detail.Should().Contain("pull requests only").And.Contain("Checks");
		fixedOne.Status.Should().Be(DoctorStatus.Fixed);
		_gh.Inputs.Should().ContainSingle().Which.Should()
			.Contain("\"name\": \"Workshop\"")
			.And.Contain("\"context\": \"Checks\"")
			.And.Contain("\"context\": \"Milestone\"")
			.And.Contain("\"strict_required_status_checks_policy\": true")
			.And.Contain("required_linear_history")
			.And.Contain("~DEFAULT_BRANCH");
	}

	[Fact]
	public async Task ExamineAsync_MilestoneNotRequired_IsMissing()
	{
		// Arrange
		_gh.Answer(
			$"api repos/{Repo}/rules/branches/main",
			RulesJson.Replace(", { \"context\": \"Milestone\" }", string.Empty, StringComparison.Ordinal));

		// Act
		DoctorFinding finding = Finding(await Examine(), "main rules");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("Milestone required").And.NotContain("Checks required");
	}

	[Fact]
	public async Task ExamineAsync_RulesetFromBeforeTheMilestoneCheck_SaysToAddItByHand()
	{
		// Arrange
		_gh.Answer(
			$"api repos/{Repo}/rules/branches/main",
			RulesJson.Replace(", { \"context\": \"Milestone\" }", string.Empty, StringComparison.Ordinal));

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "main rules");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("Add Milestone").And.NotContain("--fix to add");
		_gh.Ran($"api -X POST repos/{Repo}/rulesets").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_OnlyTheWorkflowNamedMilestone_NoRulesetRequiresIt()
	{
		// Arrange
		Write(".github/workflows/milestone.yml", "name: Milestone\njobs:\n  check:\n    name: Check\n");
		_gh.Answer($"api repos/{Repo}/rules/branches/main", "[]");
		_gh.Answer($"api repos/{Repo}/rulesets", "[]");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "main rules");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("Milestone job");
		_gh.Ran($"api -X POST repos/{Repo}/rulesets").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_NoMilestoneJob_NoRulesetRequiresIt()
	{
		// Arrange
		File.Delete(Path.Combine(Root, ".github/workflows/milestone.yml"));
		_gh.Answer($"api repos/{Repo}/rules/branches/main", "[]");
		_gh.Answer($"api repos/{Repo}/rulesets", "[]");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "main rules");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("Milestone job");
		_gh.Ran($"api -X POST repos/{Repo}/rulesets").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_StatusCheckNotStrict_IsMissing()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/rules/branches/main", RulesJson.Replace("true", "false", StringComparison.Ordinal));

		// Act
		DoctorFinding finding = Finding(await Examine(), "main rules");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("up to date");
	}

	[Fact]
	public async Task ExamineAsync_WorkshopRulesetAlreadyThere_LeavesItForAPerson()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/rules/branches/main", "[]");
		_gh.Answer($"api repos/{Repo}/rulesets", """[ { "id": 1, "name": "Workshop" } ]""");

		// Act
		DoctorFinding finding = Finding(await Examine(fix: true), "main rules");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Fix.Should().Contain("Workshop");
		_gh.Ran($"api -X POST").Should().BeFalse();
	}

	[Fact]
	public async Task ExamineAsync_CodeQlDefaultSetupOn_TurnsItOff()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/code-scanning/default-setup", """{ "state": "configured" }""");
		_gh.Answer($"api -X PATCH repos/{Repo}/code-scanning/default-setup -f state=not-configured", "{}");

		// Act
		DoctorFinding reported = Finding(await Examine(), "CodeQL");
		DoctorFinding fixedOne = Finding(await Examine(fix: true), "CodeQL");

		// Assert
		reported.Status.Should().Be(DoctorStatus.Missing);
		fixedOne.Status.Should().Be(DoctorStatus.Fixed);
	}

	[Fact]
	public async Task ExamineAsync_GitHubRefuses_CantCheck()
	{
		// Arrange
		_gh.Fail($"api repos/{Repo}/code-scanning/default-setup", "gh: Resource not accessible by personal access token (HTTP 403)");

		// Act
		DoctorFinding finding = Finding(await Examine(), "CodeQL");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Unknown);
		finding.Detail.Should().Contain("HTTP 403");
	}

	[Fact]
	public async Task ExamineAsync_NoReleaseEnvironment_IsMissing()
	{
		// Arrange
		_gh.Fail($"api repos/{Repo}/environments/release/secrets", "gh: Not Found (HTTP 404)");

		// Act
		DoctorFinding finding = Finding(await Examine(), "RELEASE_PR_PAT");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
		finding.Detail.Should().Contain("release environment");
		finding.Fix.Should().Contain("gh secret set RELEASE_PR_PAT --env release");
	}

	[Fact]
	public async Task ExamineAsync_SecretNotSet_IsMissing()
	{
		// Arrange
		_gh.Answer($"api repos/{Repo}/environments/release/secrets", """{ "secrets": [] }""");

		// Act
		DoctorFinding finding = Finding(await Examine(), "RELEASE_PR_PAT");

		// Assert
		finding.Status.Should().Be(DoctorStatus.Missing);
	}

	[Fact]
	public async Task ExamineAsync_WorkflowUsesTestEnv_ChecksTheCiEnvironment()
	{
		// Arrange
		Write(".github/workflows/ci.yml", "jobs:\n  checks:\n    name: Checks\n    environment: ci\n    env:\n      TEST_ENV: ${{ secrets.TEST_ENV }}\n");
		_gh.Answer($"api repos/{Repo}/environments/ci/secrets", """{ "secrets": [ { "name": "OTHER" } ] }""");

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine();

		// Assert
		Finding(findings, "TEST_ENV").Status.Should().Be(DoctorStatus.Missing);
		Finding(findings, "TEST_ENV").Fix.Should().Contain("--env ci");
	}

	[Theory]
	[InlineData("\"ci\": { \"testEnv\": true },", true)]
	[InlineData("\"ci\": { },", false)]
	[InlineData("\"ci\": { \"testEnv\": false },", false)]
	public async Task ExamineAsync_CiSection_ChecksTestEnvOnlyWhenItSaysTheTestsNeedIt(string ci, bool checks)
	{
		// Arrange: the Workshop's ci.yml names TEST_ENV in every repository, needed or not.
		Write("factory/config.json", ConfigJson.Replace("\"browser\":", ci + "\n\"browser\":", StringComparison.Ordinal));
		Write(
			".github/workflows/ci.yml",
			"jobs:\n  checks:\n    name: Checks\n    environment: ci\n    env:\n      TEST_ENV: ${{ secrets.TEST_ENV }}\n");
		_gh.Answer($"api repos/{Repo}/environments/ci/secrets", """{ "secrets": [] }""");

		// Act
		IReadOnlyList<DoctorFinding> findings = await Examine();

		// Assert
		findings.Any(finding => finding.Check == "TEST_ENV").Should().Be(checks);
	}

	private Task<IReadOnlyList<DoctorFinding>> Examine(bool fix = false)
	{
		return new Doctor(Root, _git, _gh, cloneChecks: true, ["owner/app"])
			.ExamineAsync(fix, TestContext.Current.CancellationToken);
	}

	private Task<string> ReadConfig()
	{
		return File.ReadAllTextAsync(Path.Combine(Root, "factory/config.json"), TestContext.Current.CancellationToken);
	}

	private static DoctorFinding Finding(IReadOnlyList<DoctorFinding> findings, string check)
	{
		return findings.Should().ContainSingle(finding => finding.Check == check).Subject;
	}

	private void Write(string relative, string text)
	{
		string path = Path.Combine(Root, relative);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
	}
}
