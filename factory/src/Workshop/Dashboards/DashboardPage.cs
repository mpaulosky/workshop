using System.Globalization;
using System.Net;
using System.Text;

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Renders the Workshop's dashboard: one self-contained HTML page, with no scripts and nothing fetched, of the jobs and
///   what their agents cost. It follows the OS's light or dark setting.
/// </summary>
public static class DashboardPage
{
	private const string AgentPrefix = "workshop-";
	private const string None = "—";

	// The reference data-visualization palette's first series blue and its surfaces, checked for 3:1 contrast on both.
	private const string Style = """
		:root { color-scheme: light dark; --surface: #ffffff; --text: #191919; --muted: #666666; --rule: #e7e7e7;
		  --bar: #257de0; font-family: system-ui, sans-serif; }
		@media (prefers-color-scheme: dark) {
		  :root { --surface: #191919; --text: #efefef; --muted: #9c9c9c; --rule: #303030; --bar: #338ced; }
		}
		body { background: var(--surface); color: var(--text); margin: 2rem; max-width: 72rem; }
		h1 { font-size: 1.5rem; margin: 0 0 0.25rem; } h2 { font-size: 1.1rem; margin: 2rem 0 0.75rem; }
		.muted { color: var(--muted); }
		dl.totals { display: flex; flex-wrap: wrap; gap: 1rem; margin: 1.5rem 0 0; }
		dl.totals div { border: 1px solid var(--rule); border-radius: 8px; padding: 0.75rem 1rem; min-width: 9rem; }
		dl.totals dt { color: var(--muted); font-size: 0.85rem; } dl.totals dd { font-size: 1.6rem; margin: 0.25rem 0 0; }
		table { border-collapse: collapse; width: 100%; font-variant-numeric: tabular-nums; }
		th, td { text-align: left; padding: 0.4rem 0.6rem; border-bottom: 1px solid var(--rule); }
		th { color: var(--muted); font-weight: 500; } td.number, th.number { text-align: right; }
		.bars { display: grid; grid-template-columns: max-content 1fr max-content; gap: 0.5rem 0.75rem; align-items: center; }
		.track { height: 0.9rem; }
		.bar { height: 100%; background: var(--bar); border-radius: 0 4px 4px 0; min-width: 2px; }
		""";

	/// <summary>
	///   Renders the page.
	/// </summary>
	/// <param name="jobs">Every job, in the order to list them.</param>
	/// <param name="costs">Each job's <c>cost.json</c>, by issue; a job without one has no cost yet.</param>
	/// <param name="generatedAt">When the page was made, shown on it.</param>
	/// <returns>The HTML.</returns>
	public static string Render(IReadOnlyList<Job> jobs, IReadOnlyDictionary<int, JobCost> costs, DateTimeOffset generatedAt)
	{
		ArgumentNullException.ThrowIfNull(jobs);
		ArgumentNullException.ThrowIfNull(costs);
		StringBuilder html = new();
		html.Append(CultureInfo.InvariantCulture, $"""
			<!DOCTYPE html>
			<html lang="en">
			<head>
			<meta charset="utf-8">
			<meta name="viewport" content="width=device-width, initial-scale=1">
			<title>Workshop dashboard</title>
			<style>
			{Style}</style>
			</head>
			<body>
			<h1>Workshop dashboard</h1>
			<p class="muted">Made {generatedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC. Costs count the agents' runs only, not the orchestrator.</p>

			""");
		AppendTotals(html, jobs, costs);
		AppendJobs(html, jobs, costs);
		AppendRoles(html, costs);
		html.Append("</body>\n</html>\n");
		return html.ToString();
	}

	private static void AppendTotals(StringBuilder html, IReadOnlyList<Job> jobs, IReadOnlyDictionary<int, JobCost> costs)
	{
		decimal[] mergedCosts =
		[
			.. jobs.Where(job => job.Stage == JobStage.Merged && costs.ContainsKey(job.Issue))
				.Select(job => costs[job.Issue].TotalUsd),
		];
		int waiting = jobs.Count(job => job.Stage is JobStage.Escalated or JobStage.NeedsInfo);
		string average = mergedCosts.Length == 0 ? None : Usd(mergedCosts.Average());
		html.Append("<dl class=\"totals\">\n");
		Total(html, "jobs", "Jobs", jobs.Count.ToString(CultureInfo.InvariantCulture));
		Total(html, "merged", "Merged", jobs.Count(job => job.Stage == JobStage.Merged).ToString(CultureInfo.InvariantCulture));
		Total(html, "waiting", "Waiting on a person", waiting.ToString(CultureInfo.InvariantCulture));
		Total(html, "cost", "Total cost", Usd(costs.Values.Sum(cost => cost.TotalUsd)));
		Total(html, "average", "Average per merged job", average);
		html.Append("</dl>\n");
	}

	private static void Total(StringBuilder html, string key, string label, string value)
	{
		html.Append(CultureInfo.InvariantCulture, $"<div><dt>{label}</dt><dd data-total=\"{key}\">{value}</dd></div>\n");
	}

	private static void AppendJobs(StringBuilder html, IReadOnlyList<Job> jobs, IReadOnlyDictionary<int, JobCost> costs)
	{
		html.Append("<h2>Jobs</h2>\n");
		if (jobs.Count == 0)
		{
			html.Append("<p class=\"muted\">No jobs yet. <code>/workshop run</code> starts one from an issue labelled workshop.</p>\n");
			return;
		}

		html.Append("<table>\n<thead><tr><th>Issue</th><th>Title</th><th>Stage</th><th class=\"number\">Rounds</th>"
			+ "<th>Started</th><th>Last move</th><th class=\"number\">Cost</th></tr></thead>\n<tbody>\n");
		foreach (Job job in jobs)
		{
			string started = job.History.Count == 0 ? None : Time(job.History[0].At);
			string moved = job.History.Count == 0 ? None : Time(job.History[^1].At);
			string cost = costs.TryGetValue(job.Issue, out JobCost? found) ? Usd(found.TotalUsd) : None;
			html.Append(CultureInfo.InvariantCulture, $"""
				<tr><td>#{job.Issue}</td><td>{WebUtility.HtmlEncode(job.Title)}</td><td>{job.Stage}</td><td class="number">{job.Round}</td><td>{started}</td><td>{moved}</td><td data-cost="{job.Issue}">{cost}</td></tr>

				""");
		}

		html.Append("</tbody>\n</table>\n");
	}

	// One series, so one hue and no legend: each bar is labelled with its role and value.
	private static void AppendRoles(StringBuilder html, IReadOnlyDictionary<int, JobCost> costs)
	{
		html.Append("<h2>Cost by agent role</h2>\n");
		(string Role, decimal Usd)[] roles =
		[
			.. costs.Values.SelectMany(cost => cost.Runs)
				.GroupBy(run => run.Agent.StartsWith(AgentPrefix, StringComparison.Ordinal) ? run.Agent[AgentPrefix.Length..] : run.Agent)
				.Select(group => (group.Key, group.Sum(run => run.Usd)))
				.OrderByDescending(role => role.Item2)
				.ThenBy(role => role.Key, StringComparer.Ordinal),
		];
		decimal largest = roles.Length == 0 ? 0 : roles[0].Usd;
		if (largest <= 0)
		{
			html.Append("<p class=\"muted\">No costs yet. <code>cost.cs &lt;issue&gt;</code> writes a job's.</p>\n");
			return;
		}

		html.Append("<div class=\"bars\">\n");
		foreach ((string role, decimal usd) in roles)
		{
			string name = WebUtility.HtmlEncode(role);
			string width = (100m * usd / largest).ToString("0.0", CultureInfo.InvariantCulture);
			html.Append(CultureInfo.InvariantCulture, $"""
				<span>{name}</span><div class="track"><div class="bar" data-role="{name}" style="width: {width}%" title="{name}: {Usd(usd)}"></div></div><span>{Usd(usd)}</span>

				""");
		}

		html.Append("</div>\n");
	}

	private static string Usd(decimal amount)
	{
		return amount.ToString("$0.00", CultureInfo.InvariantCulture);
	}

	private static string Time(DateTimeOffset at)
	{
		return at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
	}
}
