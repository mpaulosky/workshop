// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestingRulesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Text.RegularExpressions;

using Workshop.Tests.Repository.Agents;

namespace Workshop.Tests.Repository.Docs;

// This repository's own test conventions and the seed's, which owned.txt doesn't copy: each keeps its own rules and
// points to the lists every repository shares.
public sealed class TestingRulesTests
{
	// The agents write and grade tests by this file, and it starts from the seed, so it has the seed's rules whole and
	// none of the comments that ask a repository to fill something in.
	[Theory]
	[InlineData(
		"---",
		"- \"tests/**\"")]
	[InlineData(
		"---",
		"- \"factory/tests/**\"")]
	[InlineData(
		null,
		"- `factory/tests/Workshop.Tests.Unit`: tests of the engine in `factory/src`, the same bytes in every "
		+ "repository, so none names one repository or reads this repository's own files.")]
	[InlineData(
		null,
		"- `factory/tests/Workshop.Tests.Repository`: tests of this repository's own files, such as its config, "
		+ "agents, skills, hooks, workflows and documents.")]
	[InlineData(
		null,
		"- `tests/`: the shell tests, `apply.test.sh`, `release.test.sh` and `personal.test.sh`. `CLAUDE.md` says "
		+ "when to run each.")]
	[InlineData(
		null,
		"- Indent C# with tabs, in test fixtures too.")]
	[InlineData(
		null,
		"## What a test proves")]
	[InlineData(
		"## Conventions",
		"- Place each test in the test project that mirrors the code it covers, in the folder and namespace that "
		+ "mirror the code's.")]
	[InlineData(
		"## Conventions",
		"- Name tests `MethodUnderTest_Scenario_ExpectedResult`.")]
	[InlineData(
		"## Conventions",
		"- Mark every test with `// Arrange`, `// Act` and `// Assert`, even when a section is empty.")]
	[InlineData(
		"## Conventions",
		"- One behavior per test. Use a parameterized test instead of near-identical ones.")]
	[InlineData(
		"## Conventions",
		"- Write the failing test first for new behavior and bug fixes.")]
	[InlineData(
		"## Conventions",
		"- Keep tests deterministic: no sleeps, an injected clock instead of the system's, and no dependence on test "
		+ "order.")]
	[InlineData(
		"## Conventions",
		"- Aim for at least 80% line coverage, and treat any untested new behavior as unfinished whatever the number "
		+ "says.")]
	[InlineData(
		"## What a test proves",
		"A test proves its criterion only if it fails when that behavior breaks. Before committing one, break the "
		+ "code it covers and watch it fail.")]
	[InlineData(
		"## What a test proves",
		"- **The expected value comes from outside the code**: a literal, a worked example or the spec, never "
		+ "recomputed the way the code computes it.")]
	[InlineData(
		"## What a test proves",
		"- **Assert the exact value**: not a substring, not a pattern something else on the page also matches, and "
		+ "not just \"not null\".")]
	[InlineData(
		"## What a test proves",
		"- **Verify through the public interface**: ask the way a caller would, never through private state, "
		+ "reflection or a side channel.")]
	[InlineData(
		"## What a test proves",
		"- **Test doubles only at the system's edges**: substitute the outside services and the clock. The app's own "
		+ "types (handlers, validators, caches) run for real.")]
	[InlineData(
		"## What a test proves",
		"- **A fake honours every input the criterion is about**: a fake that ignores an input can't prove the code "
		+ "sends it.")]
	[InlineData(
		"## What a test proves",
		"- **Assert outcomes, not calls**, unless the call is the behavior: an outside call made, or never made.")]
	public void TestingRules_ThisRepository_NameItsTestsAndHoldNoSeedComment(string? place, string part)
	{
		// Arrange
		string text = Read(".claude/rules/testing.md");

		// Act
		string within = place switch
		{
			null => text,
			"---" => SkillText.Between(text, "---\n", "\n---\n"),
			_ => AgentFilesTests.Section(text, place),
		};

		// Assert
		AgentFilesTests.Blocks(within).Should().ContainSingle(entry => entry == part);
		Regex.Count(Regex.Replace(text, @"\s+", " "), Regex.Escape(part)).Should().Be(1);
		text.Should().NotContain("<!--");
	}

	// The seed's code examples come along with its rules. Their line breaks matter, so each is compared line for line,
	// under the bullet it explains, in both files.
	[Theory]
	[InlineData(
		"- **The expected value comes from outside the code**",
		"  ```csharp\n"
		+ "  // Bad: repeats the code's sum, so a wrong sum passes too\n"
		+ "  decimal expected = order.Lines.Sum(line => line.Price * line.Quantity);\n"
		+ "  order.Total.Should().Be(expected);\n"
		+ "  // Good: the spec's number\n"
		+ "  order.Total.Should().Be(42.50m);\n"
		+ "  ```")]
	[InlineData(
		"- **Assert the exact value**",
		"  ```csharp\n"
		+ "  // Bad: any \"Paid\" on the page passes\n"
		+ "  cut.Markup.Should().Contain(\"Paid\");\n"
		+ "  // Good: the one cell\n"
		+ "  cut.Find(\"tr[data-order-id='1001'] [data-column='status']\").TextContent.Should().Be(\"Paid\");\n"
		+ "  ```")]
	[InlineData(
		"- **Assert outcomes, not calls**",
		"  ```csharp\n"
		+ "  // Bad: proves a call happened, not that the order is now paid\n"
		+ "  await payments.Received(1).ChargeAsync(OrderId, Arg.Any<CancellationToken>());\n"
		+ "  // Good: what a caller sees afterwards\n"
		+ "  (await orders.FindAsync(OrderId, TestContext.Current.CancellationToken)).Status.Should()"
		+ ".Be(OrderStatus.Paid);\n"
		+ "  ```")]
	public void TestingRules_SeedAndThisRepository_ShowEachExampleUnderItsBullet(string bullet, string example)
	{
		// Arrange
		string seed = Read("seed/.claude/rules/testing.md");
		string own = Read(".claude/rules/testing.md");

		// Act
		string[] seedExamples = ExamplesUnder(seed, bullet);
		string[] ownExamples = ExamplesUnder(own, bullet);

		// Assert
		seedExamples.Should().Equal(example);
		ownExamples.Should().Equal(example);
		Regex.Count(own, Regex.Escape(example)).Should().Be(1);
	}

	// A repository deletes the seed's comments, so the pointer stands outside them. The doctor looks for the seed's own.
	[Theory]
	[InlineData("seed/.claude/rules/testing.md", true)]
	[InlineData(".claude/rules/testing.md", false)]
	public void TestingRules_SeedAndThisRepository_PointToTheSharedLists(string file, bool seeded)
	{
		// Arrange
		string text = Read(file);

		// Act
		string shown = Regex.Replace(text, "<!--.*?-->", " ", RegexOptions.Singleline);

		// Assert
		Regex.Replace(shown, @"\s+", " ").Should().Contain(
			"The edge cases to cover and the kinds of test are in `factory/docs/testing.md`; this file wins on which test "
			+ "project and which tools to use.");
		text.Contains("<!-- Seeded by", StringComparison.Ordinal).Should().Be(seeded);
	}

	[Fact]
	public void RootClaude_TestingFiles_AreBothNamedInOneBullet()
	{
		// Arrange
		string text = Read("CLAUDE.md");

		// Act
		string[] parts = AgentFilesTests.Blocks(text);

		// Assert
		parts.Should().ContainSingle(
			part => part == "- `factory/docs/testing.md` lists the edge cases to cover and the kinds of test, the same in "
				+ "every repository. `.claude/rules/testing.md` has this repository's own test conventions, and wins on "
				+ "which test project and which tools to use.");
	}

	// The fenced blocks, fences and indentation included, between one bullet on what a test proves and the next.
	private static string[] ExamplesUnder(string text, string bullet)
	{
		string section = AgentFilesTests.Section(text, "## What a test proves");
		string item = Regex.Split(section, @"\n(?=- )").Single(
			part => part.StartsWith(bullet, StringComparison.Ordinal));
		return [.. Regex.Matches(item, @"^ *```.*?^ *```$", RegexOptions.Multiline | RegexOptions.Singleline)
			.Select(match => match.Value)];
	}

	private static string Read(string file)
	{
		return File.ReadAllText(Path.Combine(RepositoryRoot.Find(), file)).ReplaceLineEndings("\n");
	}
}
