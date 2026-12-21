// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TriageDocsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Text.RegularExpressions;

using Workshop.Tests.Repository.Agents;

namespace Workshop.Tests.Repository.Docs;

// This repository's own triage rules and docs, which owned.txt doesn't copy: here the Workshop takes issues that name
// protected paths too, and the Gate holds each such push for a person's go-ahead.
public sealed class TriageDocsTests
{
	private const string Marker = "<!-- Rules only this repository follows go below. -->";

	private const string DuplicatesRule =
		"- **Duplicates:** before an issue goes to the queue, check that no other open issue asks for the same change: "
		+ "one with a near-identical title, or one that names the same files for the same purpose. Say which, and "
		+ "propose closing one of the two as a duplicate instead of adding `workshop`: keep the one whose author has "
		+ "write access; when both authors have it, the earlier one unless the later one is the more complete; and "
		+ "when neither has it, the earlier one.";

	// Only this repository's override goes: the general rule and the Milestone rule around it stay.
	[Fact]
	public void Rules_ThisRepository_KeepsTheProtectedPathsAndMilestoneRules()
	{
		// Arrange
		string root = RepositoryRoot.Find();
		Assert.SkipUnless(
			File.Exists(Path.Combine(root, "factory", "config.json")),
			"factory/triage.md is a target's own, seeded with its factory/config.json, which this checkout doesn't have.");

		// Act
		string rules = Normalized(Path.Combine(root, "factory", "triage.md"));

		// Assert
		rules.Should()
			.Contain("**Protected paths:** an issue that names protected files is labelled `workshop` like any other")
			.And.Contain("**Milestone:** this repository releases by milestone");
	}

	// manual-run now means only that a person chose to write the work by hand.
	[Theory]
	[InlineData("factory/triage.md", "Protected work stays with a person")]
	[InlineData("CLAUDE.md", "names no protected path")]
	[InlineData("CLAUDE.md", "`manual-run` when it names one")]
	[InlineData("docs/agents/issue-tracker.md", "names no protected path")]
	[InlineData("docs/agents/issue-tracker.md", "`manual-run` when it names one")]
	[InlineData("docs/agents/triage-labels.md", "names no protected path")]
	[InlineData("docs/agents/triage-labels.md", "it names a protected path, or")]
	[InlineData("README.md", "So for now")]
	[InlineData("README.md", "is labelled `manual-run`, and a person makes it")]
	public void Docs_IssueThatNamesAProtectedPath_IsNotSentToManualRun(string file, string removed)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), file);

		// Act
		string text = Normalized(path);

		// Assert
		text.Should().NotContain(removed);
	}

	[Fact]
	public void Docs_ChangingTheWorkshop_SaysAProtectedJobWaitsForAPersonsGoAhead()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "README.md");

		// Act
		string text = Normalized(path);

		// Assert
		SkillText.Between(text, "## Changing the Workshop", "A person's change, on a branch:").Should()
			.Contain("labelled `workshop`")
			.And.Contain("go-ahead");
	}

	// Two open issues asking for the same change would build it twice. The rule is shared, so the seed gives it to each
	// new repository, and it keeps the issue whose author has write access, so a padded copy can't close the real one.
	[Theory]
	[InlineData("factory/triage.md")]
	[InlineData("seed/factory/triage.md")]
	public void Rules_DuplicatesRule_IsTheSharedBulletAboveTheMarker(string file)
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), file);

		// Act
		string shared = SkillText.Between(Normalized(path), "## Rules", Marker);
		int from = shared.IndexOf("- **Duplicates:**", StringComparison.Ordinal);
		from.Should().BeGreaterThanOrEqualTo(0, $"the shared rules in {file} should have the Duplicates bullet");
		int to = shared.IndexOf(" - **", from, StringComparison.Ordinal);
		string bullet = (to < 0 ? shared[from..] : shared[from..to]).Trim();

		// Assert
		bullet.Should().Be(DuplicatesRule);
	}

	[Fact]
	public void Rules_ThisRepository_KeepsNoDuplicatesRuleBelowTheMarker()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "triage.md");

		// Act
		string own = SkillText.Between(Normalized(path), Marker, "## Commands");

		// Assert
		own.Should().NotContain("**Duplicates:**");
	}

	// The file's text with each run of whitespace as one space, so a pinned phrase holds however it's wrapped.
	private static string Normalized(string path) => Regex.Replace(File.ReadAllText(path), @"\s+", " ");
}
