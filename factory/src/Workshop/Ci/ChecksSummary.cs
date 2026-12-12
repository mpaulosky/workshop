// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksSummary.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace Workshop.Ci;

/// <summary>
///   The summary of a <c>factory/checks.sh</c> run, which CI shows on the run's page. <c>checks.sh</c> records each
///   step in <c>steps.tsv</c> (outcome, milliseconds and name, tab-separated).
/// </summary>
public static class ChecksSummary
{
	// Enough to see what broke without the summary outgrowing the page; the TRX reports have the rest.
	private const int MaxFailures = 30;
	private const int MaxStackLines = 5;

	/// <summary>
	///   Writes the Markdown summary of the run whose output is in <paramref name="resultsFolder" />.
	/// </summary>
	/// <param name="resultsFolder">The run's <c>TestResults</c> folder.</param>
	/// <returns>The summary's Markdown.</returns>
	public static string Build(string resultsFolder)
	{
		StringBuilder summary = new();
		AppendChecks(summary, Path.Combine(resultsFolder, "steps.tsv"));
		IReadOnlyList<FlakyTest> flaky = FlakyTests.Read(resultsFolder);
		IReadOnlyList<TestProject> projects = Directory.GetFiles(resultsFolder, "*.trx")
			.Order(StringComparer.Ordinal)
			.Select(path => TestProject.Read(path, flaky))
			.ToList();
		if (projects.Count > 0)
		{
			summary.Append('\n');
			AppendTests(summary, projects);
			AppendFlaky(summary, projects);
			AppendFailures(summary, projects);
		}

		string coverage = Path.Combine(resultsFolder, "coverage", "SummaryGithub.md");
		if (File.Exists(coverage))
		{
			AppendCoverage(summary, File.ReadAllText(coverage));
		}

		return summary.ToString();
	}

	private static void AppendChecks(StringBuilder summary, string stepsFile)
	{
		summary.Append("## Checks\n\n");
		if (!File.Exists(stepsFile))
		{
			summary.Append("No checks were recorded.\n");
			return;
		}

		summary.Append("| | Check | Time |\n");
		summary.Append("| --- | --- | ---: |\n");
		foreach (string line in File.ReadAllLines(stepsFile))
		{
			string[] fields = line.Split('\t', 3);
			if (fields.Length < 3)
			{
				continue;
			}

			string icon = fields[0] switch
			{
				"passed" => "✅",
				"failed" => "❌",
				"flaky" => "⚠️",
				"skipped" => "⏭️",
				_ => "⏸️",
			};
			string time = long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out long milliseconds)
				? $" {Duration(TimeSpan.FromMilliseconds(milliseconds))}"
				: string.Empty;
			summary.Append(CultureInfo.InvariantCulture, $"| {icon} | {Cell(fields[2])} |{time} |\n");
		}
	}

	private static void AppendTests(StringBuilder summary, IReadOnlyList<TestProject> projects)
	{
		summary.Append("## Tests\n\n");
		summary.Append("| | Project | Passed | Failed | Skipped | Time |\n");
		summary.Append("| --- | --- | ---: | ---: | ---: | ---: |\n");
		foreach (TestProject project in projects)
		{
			string icon = project.Failed > 0 ? "❌" : project.Flaky.Count > 0 ? "⚠️" : "✅";
			summary.Append(
				CultureInfo.InvariantCulture,
				$"| {icon} | {Cell(project.Name)} | {project.Passed} | {project.Failed} | {project.Skipped} | {Duration(project.Time)} |\n");
		}

		TimeSpan total = projects.Aggregate(TimeSpan.Zero, (sum, project) => sum + project.Time);
		summary.Append(
			CultureInfo.InvariantCulture,
			$"| | **Total** | **{projects.Sum(project => project.Passed)}** | **{projects.Sum(project => project.Failed)}** | "
			+ $"**{projects.Sum(project => project.Skipped)}** | **{Duration(total)}** |\n");
	}

	// A flaky test failed and then passed when rerun, so it counts as passed and doesn't fail the checks; it's listed
	// for a person to fix.
	private static void AppendFlaky(StringBuilder summary, IReadOnlyList<TestProject> projects)
	{
		List<(string Project, string Name)> flaky = projects
			.SelectMany(project => project.Flaky.Select(name => (project.Name, name)))
			.ToList();
		if (flaky.Count == 0)
		{
			return;
		}

		summary.Append("\n### Flaky tests\n\nThese failed, then passed when rerun.\n");
		foreach ((string project, string name) in flaky)
		{
			summary.Append(
				CultureInfo.InvariantCulture, $"\n**{Cell(project)}** <code>{WebUtility.HtmlEncode(name)}</code>\n");
		}
	}

	private static void AppendFailures(StringBuilder summary, IReadOnlyList<TestProject> projects)
	{
		List<(string Project, Failure Failure)> failures = projects
			.SelectMany(project => project.Failures.Select(failure => (project.Name, failure)))
			.ToList();
		if (failures.Count == 0)
		{
			return;
		}

		summary.Append("\n### Failed tests\n\n<details>\n");
		summary.Append(
			CultureInfo.InvariantCulture,
			$"<summary>{failures.Count} failed test{(failures.Count == 1 ? string.Empty : "s")}</summary>\n");
		foreach ((string project, Failure failure) in failures.Take(MaxFailures))
		{
			// HTML, not Markdown, so a test name or message can't start a code span or a tag of its own.
			summary.Append(CultureInfo.InvariantCulture, $"\n**{Cell(project)}** <code>{WebUtility.HtmlEncode(failure.Name)}</code>\n");
			IEnumerable<string> lines = failure.Message.Split('\n')
				.Concat(failure.StackTrace.Split('\n').Take(MaxStackLines))
				.Where(line => line.Length > 0)
				.Select(line => WebUtility.HtmlEncode(line.TrimEnd('\r')));
			summary.Append(CultureInfo.InvariantCulture, $"\n<pre>\n{string.Join('\n', lines)}\n</pre>\n");
		}

		if (failures.Count > MaxFailures)
		{
			summary.Append(
				CultureInfo.InvariantCulture,
				$"\nAnd {failures.Count - MaxFailures} more failed tests: the test-results artifact has every TRX report.\n");
		}

		summary.Append("\n</details>\n");
	}

	// ReportGenerator's summary opens with its own "# Summary" title; the section's heading replaces it.
	private static void AppendCoverage(StringBuilder summary, string report)
	{
		string body = report.ReplaceLineEndings("\n");
		if (body.StartsWith("# Summary\n", StringComparison.Ordinal))
		{
			body = body["# Summary\n".Length..];
		}

		summary.Append("\n## Coverage\n\n");
		summary.Append(body.TrimEnd('\n'));
		summary.Append('\n');
	}

	private static string Duration(TimeSpan time)
	{
		return time.TotalSeconds < 60
			? string.Create(CultureInfo.InvariantCulture, $"{time.TotalSeconds:0.0} s")
			: string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes} m {time.Seconds:00} s");
	}

	// A pipe would end the table cell early.
	private static string Cell(string text)
	{
		return text.Replace("|", "\\|", StringComparison.Ordinal);
	}

	// One test project's TRX report, which xUnit writes as <project>.trx. A test that didn't pass and wasn't skipped
	// (failed, timed out, aborted) counts as failed, unless flaky.tsv lists its method for the project: it then passed
	// when rerun.
	private sealed record TestProject(
		string Name, int Passed, int Skipped, TimeSpan Time, IReadOnlyList<Failure> Failures, IReadOnlyList<string> Flaky)
	{
		public int Failed => Failures.Count;

		private static readonly XNamespace Trx = TrxMethods.Namespace;

		public static TestProject Read(string path, IReadOnlyList<FlakyTest> flakyTests)
		{
			XElement run = XDocument.Load(path).Root
				?? throw new InvalidDataException($"{path} has no root element.");
			string name = Path.GetFileNameWithoutExtension(path);
			HashSet<string> flakyMethods = flakyTests
				.Where(test => test.Project == name)
				.Select(test => test.Method)
				.ToHashSet(StringComparer.Ordinal);
			IReadOnlyDictionary<string, string> methods = TrxMethods.Read(run);
			List<XElement> results = run.Descendants(Trx + "UnitTestResult").ToList();
			List<XElement> flaky = results
				.Where(result => TrxMethods.Failed(result) && flakyMethods.Contains(TrxMethods.Of(result, methods)))
				.ToList();
			XElement? times = run.Element(Trx + "Times");
			TimeSpan time = times?.Attribute("start") is { } start && times.Attribute("finish") is { } finish
				? DateTimeOffset.Parse(finish.Value, CultureInfo.InvariantCulture)
					- DateTimeOffset.Parse(start.Value, CultureInfo.InvariantCulture)
				: TimeSpan.Zero;
			List<Failure> failures = results
				.Where(result => TrxMethods.Failed(result) && !flaky.Contains(result))
				.Select(result =>
				{
					XElement? error = result.Element(Trx + "Output")?.Element(Trx + "ErrorInfo");
					return new Failure(
						(string?)result.Attribute("testName") ?? string.Empty,
						(string?)error?.Element(Trx + "Message") ?? string.Empty,
						(string?)error?.Element(Trx + "StackTrace") ?? string.Empty);
				})
				.ToList();
			return new TestProject(
				name,
				results.Count(result => (string?)result.Attribute("outcome") == "Passed") + flaky.Count,
				results.Count(result => (string?)result.Attribute("outcome") == "NotExecuted"),
				time,
				failures,
				flaky.Select(result => (string?)result.Attribute("testName") ?? string.Empty).ToList());
		}
	}

	private sealed record Failure(string Name, string Message, string StackTrace);
}
