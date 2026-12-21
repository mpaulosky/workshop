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

	// The file's text with each run of whitespace as one space, so a pinned phrase holds however it's wrapped.
	private static string Normalized(string path) => Regex.Replace(File.ReadAllText(path), @"\s+", " ");
}
