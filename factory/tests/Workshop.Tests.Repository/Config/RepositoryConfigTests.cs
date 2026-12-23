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

	// The files that run outside the sandbox or decide what passes stop a job at Approve for a person, after CI and the
	// reviews. The rest of the engine, the agents and the skills don't, or every engine job would wait there.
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
	public void Load_TheRepositorysConfig_StopsJobsThatChangeTheSandboxOrTheChecksAtApprove(string path, bool matches)
	{
		// Arrange
		WorkshopConfig config = WorkshopConfig.Load(Path.Combine(RepositoryRoot.Find(), "factory", "config.json")).Value!;

		// Act
		IReadOnlyList<string> touched = ProtectedPaths.Touched(config.HumanPaths, [path]);

		// Assert
		touched.Should().BeEquivalentTo(matches ? [path] : Array.Empty<string>());
	}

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
}
