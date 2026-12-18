// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobReport.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Workshop.Jobs;

namespace Workshop.Telemetry;

/// <summary>
///   Writes a job's <c>report.md</c>: which issue and pull request it worked, each step of its history with when it
///   ended, how long it took and how it came out, and, from Claude Code's telemetry, its agent runs and script calls.
///   The steps come from <c>job.json</c>, the record of what happened, so a report without telemetry still has them.
/// </summary>
public static partial class JobReport
{
	private const string None = "—";

	/// <summary>
	///   Writes the report.
	/// </summary>
	/// <param name="job">The job.</param>
	/// <param name="activity">What the telemetry shows of it, or <see langword="null" /> when there's none.</param>
	/// <param name="noTelemetry">Why there's no telemetry, when there's none.</param>
	/// <returns>The report's Markdown.</returns>
	public static string Write(Job job, JobActivity? activity, string? noTelemetry)
	{
		ArgumentNullException.ThrowIfNull(job);
		StringBuilder report = new();
		Line(report, $"# Issue #{job.Issue}: {Cell(job.Title)}");
		Line(report);
		Line(report, $"- Pull request: {PullRequest(job)}");
		Line(report, $"- Now: {job.Stage}, round {job.Round}, {job.Track} track");
		Line(report);
		Steps(report, job);
		if (activity is null)
		{
			Wrap(report, $"No session data: {noTelemetry}");
			return Ended(report);
		}

		Agents(report, activity.Agents);
		Scripts(report, activity.Scripts);
		return Ended(report);
	}

	private static string PullRequest(Job job)
	{
		string? number = job.History.Select(move => PullRequestNote().Match(move.Note ?? string.Empty))
			.LastOrDefault(match => match.Success)?.Groups["number"].Value;
		return number is null ? "none recorded in the job's history yet" : "#" + number;
	}

	private static void Steps(StringBuilder report, Job job)
	{
		Line(report, "## Steps");
		Line(report);
		Line(report, "| Ended (UTC) | Step | Took | Outcome | Round | Note |");
		Line(report, "| --- | --- | --- | --- | --- | --- |");
		DateTimeOffset? started = null;
		foreach (JobEvent move in job.History)
		{
			string took = started is DateTimeOffset since ? Duration(move.At - since) : None;
			string round = JobActivity.RoundAt(job, move.At.AddTicks(-1)).ToString(CultureInfo.InvariantCulture);
			Row(report, When(move.At), move.From.ToString(), took, Outcome(move), round, Cell(move.Note));
			started = move.At;
		}

		if (job.IsActive || job.Stage is JobStage.Intake or JobStage.NeedsInfo)
		{
			string since = started is DateTimeOffset at ? "since " + When(at) : None;
			Line(report, $"| {None} | {job.Stage} | {since} | in progress | {job.Round} | {None} |");
		}

		Line(report);
	}

	private static void Agents(StringBuilder report, IReadOnlyList<AgentActivity> agents)
	{
		Line(report, "## Agents");
		Line(report);
		if (agents.Count == 0)
		{
			Line(report, "No agent runs named this issue in the session data.");
			Line(report);
			return;
		}

		Row(report, "Started (UTC)", "Agent", "Round", "Took", "Model calls", "Tokens in / out", "Cost",
			"Tool calls (failed)", "Outcome");
		Line(report, "| --- | --- | --- | --- | --- | --- | --- | --- | --- |");
		foreach (AgentActivity run in agents)
		{
			string outcome = Said(run.Succeeded, "finished");
			CultureInfo invariant = CultureInfo.InvariantCulture;
			Row(
				report,
				When(run.Start),
				Cell(run.Role),
				run.Round.ToString(invariant),
				Duration(run.Took),
				run.ModelCalls.ToString(invariant),
				string.Create(invariant, $"{run.InputTokens:N0} / {run.OutputTokens:N0}"),
				Money(run.CostUsd),
				string.Create(invariant, $"{run.ToolCalls} ({run.FailedToolCalls})"),
				outcome);
		}

		Line(report);
		Line(report, $"Agents cost {Money(agents.Sum(run => run.CostUsd))} in all.");
		Line(report);
	}

	private static void Scripts(StringBuilder report, IReadOnlyList<ScriptActivity> scripts)
	{
		Line(report, "## Scripts");
		Line(report);
		if (scripts.Count == 0)
		{
			Line(report, "No script calls named this issue in the session data.");
			Line(report);
			return;
		}

		Line(report, "| Started (UTC) | Script | Took | Outcome |");
		Line(report, "| --- | --- | --- | --- |");
		foreach (ScriptActivity call in scripts)
		{
			string outcome = Said(call.Succeeded, "passed");
			Line(report, $"| {When(call.Start)} | `{call.Call.Replace('`', '\'')}` | {Duration(call.Took)} | {outcome} |");
		}

		Line(report);
		Line(report, "A call that took 0 s was started in the background: its outcome is only that it started.");
		Line(report);
	}

	private static string Outcome(JobEvent move)
	{
		return (move.From, move.To) switch
		{
			(_, JobStage.Escalated) => "escalated to a person",
			(_, JobStage.Rejected) => "rejected",
			(_, JobStage.NeedsInfo) => "asked for more information",
			(_, JobStage.Merged) => "merged",
			(_, JobStage.Delivered) => "delivered",
			(JobStage.NeedsInfo, _) => "answered",
			(JobStage.Escalated, JobStage.Approve) => "go-ahead from a person",
			(JobStage.Escalated, JobStage.Build) => "sent back to Build by a person",
			(_, JobStage.Build) when move.Conflict => "sent back: conflicts with main",
			(JobStage.Gate or JobStage.Review or JobStage.Approve, JobStage.Build) => "sent back to Build",
			_ => "passed",
		};
	}

	internal static string Duration(TimeSpan took)
	{
		int seconds = (int)Math.Round(Math.Max(took.TotalSeconds, 0));
		TimeSpan span = TimeSpan.FromSeconds(seconds);
		return seconds switch
		{
			< 60 => string.Create(CultureInfo.InvariantCulture, $"{seconds} s"),
			< 3600 when span.Seconds == 0 => string.Create(CultureInfo.InvariantCulture, $"{span.Minutes} min"),
			< 3600 => string.Create(CultureInfo.InvariantCulture, $"{span.Minutes} min {span.Seconds} s"),
			< 86400 => string.Create(CultureInfo.InvariantCulture, $"{span.Hours} h {span.Minutes:00} min"),
			_ => string.Create(CultureInfo.InvariantCulture, $"{span.Days} d {span.Hours} h"),
		};
	}

	private static string When(DateTimeOffset at)
	{
		return at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
	}

	// Text in a table cell: one line, with its pipes escaped, and a dash for none, since the lint refuses an empty cell.
	private static string Cell(string? text)
	{
		string cell = (text ?? string.Empty).ReplaceLineEndings(" ").Replace("|", "\\|", StringComparison.Ordinal).Trim();
		return cell.Length > 0 ? cell : None;
	}

	// The file ends with one line ending, as the lint asks, not the blank line each section leaves after it.
	private static string Ended(StringBuilder report)
	{
		return report.ToString().TrimEnd('\n') + "\n";
	}

	private static string Said(bool? succeeded, string success)
	{
		return succeeded switch
		{
			true => success,
			false => "failed",
			null => "unknown",
		};
	}

	private static string Money(decimal usd)
	{
		return string.Create(CultureInfo.InvariantCulture, $"${usd:0.00}");
	}

	private static void Row(StringBuilder report, params string[] cells)
	{
		Line(report, "| " + string.Join(" | ", cells) + " |");
	}

	// Prose kept within Markdown's 120 columns, broken between words; tables may run longer.
	private static void Wrap(StringBuilder report, string text)
	{
		StringBuilder line = new();
		foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (line.Length > 0 && line.Length + 1 + word.Length > 120)
			{
				Line(report, line.ToString());
				line.Clear();
			}

			line.Append(line.Length > 0 ? " " : string.Empty).Append(word);
		}

		Line(report, line.ToString());
	}

	private static void Line(StringBuilder report, string text = "")
	{
		report.Append(text).Append('\n');
	}

	[GeneratedRegex(@"PR #(?<number>[0-9]+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex PullRequestNote();
}
