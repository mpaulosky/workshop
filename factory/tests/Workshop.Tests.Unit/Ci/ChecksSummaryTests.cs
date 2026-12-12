// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksSummaryTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Security;

using Workshop.Ci;

namespace Workshop.Tests.Unit.Ci;

// checks.sh records each step in TestResults/steps.tsv and runs each test project with xUnit's TRX report;
// ChecksSummary turns that folder into the Markdown CI shows on the run's page.
public sealed class ChecksSummaryTests : IDisposable
{
	private readonly TempDirectory _results = new();

	public void Dispose()
	{
		_results.Dispose();
	}

	[Fact]
	public void Build_Steps_ListsEachWithItsOutcomeAndTime()
	{
		// Arrange
		Steps(
			"passed\t2140\tMarkdown",
			"skipped\t\tHTML (none)",
			"passed\t65000\tdotnet build",
			"failed\t800\tdotnet format",
			"notrun\t\tThe checks after dotnet format");

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().Be(
			"""
			## Checks

			| | Check | Time |
			| --- | --- | ---: |
			| ✅ | Markdown | 2.1 s |
			| ⏭️ | HTML (none) | |
			| ✅ | dotnet build | 1 m 05 s |
			| ❌ | dotnet format | 0.8 s |
			| ⏸️ | The checks after dotnet format | |

			""".ReplaceLineEndings("\n"));
	}

	[Fact]
	public void Build_TrxReports_ListsEachProjectWithItsCountsAndATotal()
	{
		// Arrange
		Steps("passed\t1000\tdotnet test UI.Tests.Unit");
		Trx(
			"UI.Tests.Unit",
			"2026-12-10T10:00:00.0000000+00:00",
			"2026-12-10T10:00:01.2400000+00:00",
			Result("UI.ATest", "Passed"),
			Result("UI.BTest", "Failed", "Expected 1, found 2.", "   at UI.BTest()"),
			Result("UI.CTest", "Timeout"));
		Trx(
			"Domain.Tests.Unit",
			"2026-12-10T10:00:00.0000000+00:00",
			"2026-12-10T10:00:00.6000000+00:00",
			Result("Domain.ATest", "Passed"),
			Result("Domain.BTest", "Passed"),
			Result("Domain.CTest", "NotExecuted"));

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().Contain(
			"""
			## Tests

			| | Project | Passed | Failed | Skipped | Time |
			| --- | --- | ---: | ---: | ---: | ---: |
			| ✅ | Domain.Tests.Unit | 2 | 0 | 1 | 0.6 s |
			| ❌ | UI.Tests.Unit | 1 | 2 | 0 | 1.2 s |
			| | **Total** | **3** | **2** | **1** | **1.8 s** |

			""".ReplaceLineEndings("\n"));
	}

	[Fact]
	public void Build_FailedTest_ShowsItsNameMessageAndFirstFiveStackLines()
	{
		// Arrange
		Steps("failed\t1000\tdotnet test UI.Tests.Unit");
		Trx(
			"UI.Tests.Unit",
			"2026-12-10T10:00:00.0000000+00:00",
			"2026-12-10T10:00:01.0000000+00:00",
			Result("UI.ATest", "Passed"),
			Result(
				"UI.BTest(name: \"<b>\")",
				"Failed",
				"Expected 1,\nfound 2.",
				"   at L1\n   at L2\n   at L3\n   at L4\n   at L5\n   at L6"));

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().EndWith(
			"""
			### Failed tests

			<details>
			<summary>1 failed test</summary>

			**UI.Tests.Unit** <code>UI.BTest(name: &quot;&lt;b&gt;&quot;)</code>

			<pre>
			Expected 1,
			found 2.
			   at L1
			   at L2
			   at L3
			   at L4
			   at L5
			</pre>

			</details>

			""".ReplaceLineEndings("\n"));
	}

	[Fact]
	public void Build_FlakyStep_ShowsAWarning()
	{
		// Arrange
		Steps("flaky\t1000\tdotnet test UI.Tests.Unit");

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().Contain("| ⚠️ | dotnet test UI.Tests.Unit | 1.0 s |\n");
	}

	[Fact]
	public void Build_FlakyTests_CountsThemAsPassedAndListsThemApart()
	{
		// Arrange
		Steps("flaky\t1000\tdotnet test UI.Tests.Unit");
		Trx(
			"UI.Tests.Unit",
			"2026-12-10T10:00:00.0000000+00:00",
			"2026-12-10T10:00:01.0000000+00:00",
			Result("UI.ATest", "Passed"),
			Result("UI.BTest(n: 1)", "Failed", "Expected 1, found 2.", "   at UI.BTest()"));
		File.WriteAllText(Path.Combine(_results.Path, "flaky.tsv"), "UI.Tests.Unit\tUI.BTest\n");

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().Contain("| ⚠️ | UI.Tests.Unit | 2 | 0 | 0 | 1.0 s |\n");
		summary.Should().NotContain("Failed tests");
		summary.Should().EndWith(
			"""
			### Flaky tests

			These failed, then passed when rerun.

			**UI.Tests.Unit** <code>UI.BTest(n: 1)</code>

			""".ReplaceLineEndings("\n"));
	}

	[Fact]
	public void Build_MoreThanThirtyFailures_ShowsThirtyAndCountsTheRest()
	{
		// Arrange
		Steps("failed\t1000\tdotnet test UI.Tests.Unit");
		Trx(
			"UI.Tests.Unit",
			"2026-12-10T10:00:00.0000000+00:00",
			"2026-12-10T10:00:01.0000000+00:00",
			[.. Enumerable.Range(1, 32).Select(number => Result($"UI.Test{number:00}", "Failed", "Nope.", "   at X"))]);

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().Contain("<summary>32 failed tests</summary>");
		summary.Should().Contain("<code>UI.Test30</code>");
		summary.Should().NotContain("<code>UI.Test31</code>");
		summary.Should().Contain("And 2 more failed tests: the test-results artifact has every TRX report.");
	}

	[Fact]
	public void Build_CoverageReport_EndsWithItUnderACoverageHeading()
	{
		// Arrange
		Steps("passed\t1000\tCoverage (merged)");
		Directory.CreateDirectory(Path.Combine(_results.Path, "coverage"));
		File.WriteAllText(
			Path.Combine(_results.Path, "coverage", "SummaryGithub.md"),
			"# Summary\n<details open><summary>Summary</summary>\n\n| **Line coverage:** | 97.4% |\n</details>\n");

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().EndWith(
			"""
			| ✅ | Coverage (merged) | 1.0 s |

			## Coverage

			<details open><summary>Summary</summary>

			| **Line coverage:** | 97.4% |
			</details>

			""".ReplaceLineEndings("\n"));
	}

	[Fact]
	public void Build_NoStepsRecorded_SaysSo()
	{
		// Arrange

		// Act
		string summary = ChecksSummary.Build(_results.Path);

		// Assert
		summary.Should().Be("## Checks\n\nNo checks were recorded.\n");
	}

	private static string Result(string name, string outcome, string? message = null, string? stackTrace = null)
	{
		string errorInfo = message is null
			? string.Empty
			: $"<Output><ErrorInfo><Message>{SecurityElement.Escape(message)}</Message>"
				+ $"<StackTrace>{SecurityElement.Escape(stackTrace)}</StackTrace></ErrorInfo></Output>";
		return $"""<UnitTestResult testName="{SecurityElement.Escape(name)}" outcome="{outcome}">{errorInfo}</UnitTestResult>""";
	}

	private void Trx(string project, string start, string finish, params string[] results)
	{
		File.WriteAllText(
			Path.Combine(_results.Path, $"{project}.trx"),
			$"""
			<?xml version="1.0" encoding="utf-8"?>
			<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
				<Times creation="{start}" queuing="{start}" start="{start}" finish="{finish}" />
				<Results>{string.Concat(results)}</Results>
			</TestRun>
			""");
	}

	private void Steps(params string[] lines)
	{
		File.WriteAllLines(Path.Combine(_results.Path, "steps.tsv"), lines);
	}
}
