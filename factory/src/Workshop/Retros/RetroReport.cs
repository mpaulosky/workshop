// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RetroReport.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Retros;

/// <summary>
///   Turns the jobs' records into the retro's Markdown: counts, each with the jobs behind it, and no judgement; the
///   suggestions are <c>/workshop retro</c>'s to make.
/// </summary>
public static partial class RetroReport
{
	private static readonly JobStage[] s_sentBackFrom = [JobStage.Gate, JobStage.Review, JobStage.Approve];

	/// <summary>
	///   Writes the report.
	/// </summary>
	/// <param name="jobs">The jobs to count, in issue order.</param>
	/// <param name="listing">
	///   git's answer to <c>ls-files -z</c>: the repository's tracked files, or why it couldn't list them.
	/// </param>
	/// <returns>The Markdown.</returns>
	public static string Write(IReadOnlyList<RetroJob> jobs, CommandResult listing)
	{
		ArgumentNullException.ThrowIfNull(jobs);
		ArgumentNullException.ThrowIfNull(listing);
		StringBuilder report = new();
		report.AppendLine("# Workshop retro").AppendLine();
		// A person builds a manual job, so its Rounds and findings say nothing about the builder: it's counted on its own.
		RetroJob[] manual = [.. jobs.Where(job => job.Job.Track == JobTrack.Manual)];
		RetroJob[] built = [.. jobs.Where(job => job.Job.Track != JobTrack.Manual)];
		string range = Invariant(
			$"{Plural(jobs.Count, "job")}, #{jobs.Min(job => job.Job.Issue)} to #{jobs.Max(job => job.Job.Issue)}");
		string verb = manual.Length == 1 ? "is" : "are";
		report.AppendLine(manual.Length == 0
			? $"{range}."
			: $"{range}; {Plural(manual.Length, "manual job")}, built by a person, {verb} counted on its own "
				+ "under Manual jobs.");

		WriteEndings(report, built);
		WriteRounds(report, built);
		WriteEscalations(report, built);
		WriteCost(report, built);
		WriteFindings(report, built);
		WriteFollowUps(report, built);
		// A file is as much worth a closer look when a person built the job, so manual jobs count here.
		WriteFollowUpsByFile(report, jobs, listing);
		WriteManual(report, manual);
		WriteUnreadable(report, jobs);
		return report.ToString();
	}

	private static void WriteManual(StringBuilder report, RetroJob[] jobs)
	{
		if (jobs.Length == 0)
		{
			return;
		}

		Heading(report, "## Manual jobs");
		foreach (RetroJob job in jobs)
		{
			ReviewFinding[] findings = [.. job.Answers.Findings];
			int critical = Count(findings, "critical");
			int warning = Count(findings, "warning");
			int advisory = Count(findings, "advisory");
			string rounds = Plural(job.Job.Round, "round");
			// A delivered job's change merged elsewhere, so say what delivered it.
			string why = job.Job.Stage == JobStage.Delivered ? Invariant($" ({job.Job.History[^1].Note})") : string.Empty;
			string ending = Invariant($"- #{job.Job.Issue} {KindName(job.Kind)}: {job.Job.Stage} after {rounds}{why}; ");
			report.Append(ending)
				.AppendLine(Invariant($"{critical} critical, {warning} warning, {advisory} advisory findings"));
		}
	}

	private static void WriteEndings(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		Heading(report, "## How jobs ended");
		foreach (IGrouping<JobStage, RetroJob> stage in jobs.GroupBy(job => job.Job.Stage)
			.OrderByDescending(group => group.Count()).ThenBy(group => group.Key.ToString(), StringComparer.Ordinal))
		{
			string kinds = string.Join(", ", stage.GroupBy(job => KindName(job.Kind))
				.OrderBy(group => group.Key, StringComparer.Ordinal)
				.Select(group => Invariant($"{group.Key} {group.Count()}")));
			report.AppendLine(Invariant($"- {stage.Key}: {stage.Count()} ({kinds})"));
		}
	}

	private static void WriteRounds(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		Heading(report, "## Rounds");
		foreach (IGrouping<int, RetroJob> rounds in jobs.Where(job => job.Job.Round > 0).GroupBy(job => job.Job.Round)
			.OrderBy(group => group.Key))
		{
			report.AppendLine(Invariant(
				$"- {Plural(rounds.Key, "round")}: {Plural(rounds.Count(), "job")} ({Issues(rounds.Select(job => job.Job.Issue))})"));
		}

		Heading(report, "### Sent back to the builder");
		WriteNotes(report, jobs, move => move.To == JobStage.Build && s_sentBackFrom.Contains(move.From));

		// A send-back for tests keeps the Round, so the Rounds above don't show it.
		Heading(report, "### Sent back for tests");
		WriteNotes(report, jobs, move => move.Tests);
	}

	private static void WriteEscalations(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		Heading(report, "## Escalations");
		WriteNotes(report, jobs, move => move.To == JobStage.Escalated);

		// Why a person ended an escalated job rather than send it on, such as a new issue with another approach.
		static bool Dropped(JobEvent move) => move.From == JobStage.Escalated && move.To == JobStage.Rejected;
		if (jobs.Any(job => job.Job.History.Any(Dropped)))
		{
			Heading(report, "### Dropped by a person");
			WriteNotes(report, jobs, Dropped);
		}

		// What each escalation left the person to weigh, so the retro can tell an access risk from a judgment call.
		(int Issue, RoundApproval Approval)[] escalated =
		[
			.. jobs.SelectMany(job => job.Answers.Approvals
				.Where(approval => approval.Decision == "escalate" && approval.Risks.Count > 0)
				.Select(approval => (job.Job.Issue, approval))),
		];
		if (escalated.Length == 0)
		{
			return;
		}

		Heading(report, "### Risks the approver escalated");
		foreach ((int issue, RoundApproval approval) in escalated)
		{
			foreach (string risk in approval.Risks)
			{
				report.AppendLine(Invariant($"- #{issue} round {approval.Round}: {OneLine(risk)}"));
			}
		}
	}

	private static void WriteNotes(StringBuilder report, IReadOnlyList<RetroJob> jobs, Func<JobEvent, bool> counts)
	{
		IEnumerable<(string Note, int Issue)> moves = jobs.SelectMany(job => job.Job.History
			.Where(counts)
			.Select(move => (Note: string.IsNullOrWhiteSpace(move.Note) ? "(no note)" : move.Note.Trim(), job.Job.Issue)));
		WriteCounts(report, moves.GroupBy(move => move.Note, move => move.Issue, StringComparer.Ordinal), OneLine);
	}

	private static void WriteCost(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		Heading(report, "## Cost");
		RetroJob[] costed = [.. jobs.Where(job => job.Cost is not null)];
		report.AppendLine(Invariant(
			$"{Usd(costed.Sum(job => job.Cost!.TotalUsd))} over the {Plural(costed.Length, "job")} with a cost.json."));

		// A cost.json from before the list was written has none.
		string[] unpriced =
		[
			.. costed.SelectMany(job => job.Cost!.Unpriced ?? []).Distinct(StringComparer.Ordinal)
				.Order(StringComparer.Ordinal),
		];
		List<string> reasons = [];
		if (unpriced.Length > 0)
		{
			string shown = string.Join(", ", unpriced.Select(WorktreeGit.Shown));
			reasons.Add($"Models with no price, counted as $0: {shown}.");
		}

		if (costed.Any(job => job.Cost!.MayBeTooLow))
		{
			reasons.Add("An agent record is missing or can't be read, so the total may be too low.");
		}

		if (reasons.Count > 0)
		{
			report.AppendLine("The total is incomplete. " + string.Join(' ', reasons));
		}

		Heading(report, "### By role");
		foreach (IGrouping<string, AgentRunCost> role in costed.SelectMany(job => job.Cost!.Runs).GroupBy(run => Role(run.Description))
			.OrderByDescending(group => group.Sum(run => run.Usd)).ThenBy(group => group.Key, StringComparer.Ordinal))
		{
			report.AppendLine(Invariant($"- {role.Key}: {Usd(role.Sum(run => run.Usd))} ({Plural(role.Count(), "run")})"));
		}

		Heading(report, "### By Kind");
		foreach (IGrouping<string, RetroJob> kind in costed.GroupBy(job => KindName(job.Kind))
			.OrderByDescending(group => group.Sum(job => job.Cost!.TotalUsd)).ThenBy(group => group.Key, StringComparer.Ordinal))
		{
			decimal total = kind.Sum(job => job.Cost!.TotalUsd);
			report.AppendLine(Invariant(
				$"- {kind.Key}: {Usd(total)} over {Plural(kind.Count(), "job")}, {Usd(total / kind.Count())} each"));
		}
	}

	private static void WriteFindings(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		Heading(report, "## Review findings");
		ReviewFinding[] findings = [.. jobs.SelectMany(job => job.Answers.Findings)];
		IEnumerable<string> reviewers = jobs.SelectMany(job => job.Answers.Reviewers).Distinct().Order(StringComparer.Ordinal);
		foreach (string reviewer in reviewers)
		{
			ReviewFinding[] own = [.. findings.Where(finding => finding.Reviewer == reviewer)];
			report.AppendLine(Invariant(
				$"- {reviewer}: {Count(own, "critical")} critical, {Count(own, "warning")} warning, {Count(own, "advisory")} advisory"));
		}

		Heading(report, "### By axis (code reviewer)");
		foreach (IGrouping<string, ReviewFinding> axis in findings.Where(finding => finding.Reviewer == "code")
			.GroupBy(finding => finding.Axis ?? "(none)").OrderBy(group => group.Key, StringComparer.Ordinal))
		{
			report.AppendLine(Invariant($"- {axis.Key}: {axis.Count()}"));
		}

		Heading(report, "### Critical and warning findings");
		IEnumerable<(int Issue, ReviewFinding Finding)> blocking = jobs
			.SelectMany(job => job.Answers.Findings.Select(finding => (job.Job.Issue, Finding: finding)))
			.Where(entry => entry.Finding.Severity is "critical" or "warning");
		foreach ((int issue, ReviewFinding finding) in blocking)
		{
			string axis = finding.Axis is null ? string.Empty : $" {finding.Axis}";
			report.AppendLine(Invariant(
				$"- #{issue} round {finding.Round} {finding.Reviewer} {finding.Severity}{axis} {finding.File ?? "(no file)"}: {OneLine(finding.Problem)}"));
		}

		// A finding that names an earlier Round's rule is a Round spent on what that Round should have closed.
		Heading(report, "### Repeated rules");
		foreach (RetroJob job in jobs)
		{
			int repeated = job.Answers.Findings.Count(finding => finding.Repeats is not null);
			if (repeated > 0)
			{
				string what = repeated == 1 ? "1 finding repeats" : Invariant($"{repeated} findings repeat");
				report.AppendLine(Invariant($"- #{job.Job.Issue}: {what} an earlier round's rule"));
			}
		}
	}

	private static void WriteFollowUps(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		Heading(report, "## Follow-ups");
		(int Issue, RoundApproval Approval)[] approved = Approved(jobs);
		int withFollowUps = approved.Count(entry => entry.Approval.FollowUps.Count > 0);
		int count = approved.Sum(entry => entry.Approval.FollowUps.Count);
		report.AppendLine(Invariant(
			$"{Plural(count, "follow-up")} from {withFollowUps} of {Plural(approved.Length, "approved job")}."));
		foreach ((int issue, RoundApproval approval) in approved)
		{
			foreach (string followUp in approval.FollowUps)
			{
				report.AppendLine(Invariant($"- #{issue}: {OneLine(followUp)}"));
			}
		}
	}

	private static void WriteFollowUpsByFile(
		StringBuilder report, IReadOnlyList<RetroJob> jobs, CommandResult listing)
	{
		Heading(report, "## Follow-ups by file");
		if (listing.ExitCode != 0)
		{
			string why = OneLine(listing.Error);
			report.Append(Invariant(
				$"The files weren't counted: git couldn't list them (exit code {listing.ExitCode})."))
				.AppendLine(why.Length == 0 ? string.Empty : $" {why}");
			return;
		}

		// git lists a path with a merge conflict once for each of its stages.
		string[] files =
		[
			.. listing.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal),
		];
		HashSet<string> unshared = files.GroupBy(FileName, StringComparer.Ordinal)
			.Where(sameName => sameName.Count() == 1).Select(sameName => sameName.Key).ToHashSet(StringComparer.Ordinal);
		// A shared file name counts for no file, but still keeps a shorter name inside it from counting.
		string[] names = [.. files.Concat(files.Select(FileName)).Distinct(StringComparer.Ordinal)];
		IEnumerable<(string File, int Issue)> named = Approved(jobs).SelectMany(entry =>
		{
			HashSet<string> inJob = entry.Approval.FollowUps.SelectMany(followUp => NamesIn(followUp, names))
				.ToHashSet(StringComparer.Ordinal);
			return files
				.Where(file => inJob.Contains(file)
					|| (unshared.Contains(FileName(file)) && inJob.Contains(FileName(file))))
				.Select(file => (file, entry.Issue));
		});
		WriteCounts(
			report, named.GroupBy(entry => entry.File, entry => entry.Issue, StringComparer.Ordinal), WorktreeGit.Shown);
	}

	// Each job whose last approval approves, with that approval.
	private static (int Issue, RoundApproval Approval)[] Approved(IReadOnlyList<RetroJob> jobs)
	{
		return
		[
			.. jobs.Select(job => (job.Job.Issue, Approval: job.Answers.Approvals is [.., RoundApproval last] ? last : null))
				.Where(entry => entry.Approval?.Decision == "approve")
				.Select(entry => (entry.Issue, entry.Approval!)), // Kept only when it has an approve decision.
		];
	}

	// The last part of a path as git prints it, whatever the platform's own separator is.
	private static string FileName(string path)
	{
		return path[(path.LastIndexOf('/', StringComparison.Ordinal) + 1)..];
	}

	// The paths and file names the text holds as whole names, but for a place inside a longer one of them.
	private static IEnumerable<string> NamesIn(string text, IReadOnlyList<string> names)
	{
		(string Name, int Start, int End)[] places =
		[
			.. names.SelectMany(name => WholePlaces(text, name).Select(at => (name, at, at + name.Length))),
		];
		return places
			.Where(place => !places.Any(other => other.Name.Length > place.Name.Length
				&& other.Start <= place.Start && other.End >= place.End))
			.Select(place => place.Name);
	}

	// Where the text holds the path or file name as a whole name, not as a part of a longer word or path.
	private static IEnumerable<int> WholePlaces(string text, string name)
	{
		for (int at = text.IndexOf(name, StringComparison.Ordinal);
			at >= 0;
			at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
		{
			if (StartsWhole(text.AsSpan(0, at)) && EndsWhole(text.AsSpan(at + name.Length)))
			{
				yield return at;
			}
		}
	}

	private static bool StartsWhole(ReadOnlySpan<char> before)
	{
		Rune.DecodeLastFromUtf16(before, out Rune last, out _);
		return !IsNamePart(last) && last.Value != '.';
	}

	// A full stop that ends a sentence ends the name too, while one before an extension goes on with it.
	private static bool EndsWhole(ReadOnlySpan<char> after)
	{
		Rune.DecodeFromUtf16(after, out Rune next, out _);
		if (next.Value != '.')
		{
			return !IsNamePart(next);
		}

		Rune.DecodeFromUtf16(after[1..], out Rune second, out _);
		return !Rune.IsLetterOrDigit(second) && second.Value != '_';
	}

	private static bool IsNamePart(Rune rune)
	{
		return Rune.IsLetterOrDigit(rune) || rune.Value is '_' or '-' or '/';
	}

	private static void WriteUnreadable(StringBuilder report, IReadOnlyList<RetroJob> jobs)
	{
		string[] unreadable =
		[
			.. jobs.SelectMany(job => job.Answers.Unreadable.Select(path => Invariant($"- #{job.Job.Issue} {path}"))),
		];
		if (unreadable.Length == 0)
		{
			return;
		}

		Heading(report, "## Not counted");
		foreach (string line in unreadable)
		{
			report.AppendLine(line);
		}
	}

	private static void WriteCounts(
		StringBuilder report, IEnumerable<IGrouping<string, int>> groups, Func<string, string> shown)
	{
		foreach (IGrouping<string, int> group in groups.OrderByDescending(group => group.Count())
			.ThenBy(group => group.Key, StringComparer.Ordinal))
		{
			report.AppendLine(Invariant($"- {shown(group.Key)}: {group.Count()} ({Issues(group.Distinct())})"));
		}
	}

	private static void Heading(StringBuilder report, string heading)
	{
		report.AppendLine().AppendLine(heading).AppendLine();
	}

	private static int Count(IEnumerable<ReviewFinding> findings, string severity)
	{
		return findings.Count(finding => finding.Severity == severity);
	}

	private static string Role(string description)
	{
		string role = description.StartsWith('#', StringComparison.Ordinal) && description.IndexOf(' ', StringComparison.Ordinal) is int space and > 0
			? description[(space + 1)..]
			: description;
		// Early jobs named the spec-writer "spec writer"; one name per role keeps their costs together.
		return string.Join('-', RoundSuffix().Replace(role, string.Empty)
			.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
	}

	private static string KindName(JobKind? kind)
	{
		return kind is { } known ? JobKinds.Name(known) : "unknown";
	}

	private static string Issues(IEnumerable<int> issues)
	{
		return string.Join(", ", issues.Order().Select(issue => Invariant($"#{issue}")));
	}

	private static string Plural(int count, string noun)
	{
		return Invariant($"{count} {noun}{(count == 1 ? string.Empty : "s")}");
	}

	private static string Usd(decimal usd)
	{
		return "$" + usd.ToString("0.00", CultureInfo.InvariantCulture);
	}

	private static string OneLine(string text)
	{
		return string.Join(' ', text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
	}

	private static string Invariant(FormattableString text)
	{
		return FormattableString.Invariant(text);
	}

	[GeneratedRegex(@"\s+round\s+\d+$", RegexOptions.CultureInvariant)]
	private static partial Regex RoundSuffix();
}
