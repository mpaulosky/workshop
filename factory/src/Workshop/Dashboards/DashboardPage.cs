// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardPage.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   Renders the Workshop's dashboard: one self-contained HTML page, with nothing fetched. It shows a board with a
///   column per step of the pipeline and a card per job; a card's link opens the job's panel (CSS <c>:target</c>) with
///   its history and files. Above the board are the totals and, while a job waits on its person with a question, the
///   <c>Needs you</c> panel: each question, oldest first, with a Copy button for each option's exact words. Below the
///   board is the cost by agent role. It follows the OS's light or dark setting.
/// </summary>
/// <remarks>
///   The page has one script, and only while the panel shows: inline, the same text whatever the jobs hold, it writes
///   a clicked button's <c>data-copy</c> to the clipboard. Every value of a question is HTML-encoded, in text and in
///   that attribute, since agents can write the file it's read from. The panel only shows and copies: an answer counts
///   only when the person types it in the lead's session.
/// </remarks>
public static class DashboardPage
{
	private const string AgentPrefix = "workshop-";
	private const string None = "—";
	private const string DoneKey = "done";
	private const int DonePageSize = 10;

	private static readonly Column[] s_columns =
	[
		new("intake", "Intake", "intake", [JobStage.Intake, JobStage.NeedsInfo]),
		new("spec", "Spec", "spec-writer", [JobStage.Spec]),
		new("build", "Build", "builder · gate", [JobStage.Build, JobStage.Gate]),
		new("review", "Review", "routed reviewers", [JobStage.Review]),
		new("approve", "Approve", "approver · merge", [JobStage.Approve]),
		new("human", "Needs a person", "you", [JobStage.Escalated]),
		new(DoneKey, "Done", "merged · rejected · delivered", [JobStage.Merged, JobStage.Rejected, JobStage.Delivered]),
	];

	// The page's only script, written as it stands: nothing of a job goes into it. A click on a Copy button writes that
	// button's data-copy to the clipboard, and does nothing where the browser gives the page no clipboard.
	private const string CopyScript = """
		<script>
		document.addEventListener("click", event => {
		  const button = event.target.closest("button[data-copy]");
		  if (button) { navigator.clipboard?.writeText(button.dataset.copy); }
		});
		</script>
		""";

	// Dark follows the palette of the board this page was modelled on; light is its counterpart. Every accent keeps
	// 3:1 contrast against its card in both.
	private const string Style = """
		:root { color-scheme: light dark; --bg: #f5f6f8; --panel: #ffffff; --card: #ffffff; --line: #dcdfe6;
		  --text: #1d1f27; --muted: #5d6273; --faint: #868ba0; --active: #0b7a99; --good: #1b7f3b; --warn: #a65b00;
		  --stop: #c62828; --done: #6f42c1; --bar: #257de0;
		  --mono: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; font: 14px/1.5 system-ui, sans-serif; }
		@media (prefers-color-scheme: dark) {
		  :root { --bg: #14151b; --panel: #1a1c24; --card: #20222c; --line: #2b2e3b; --text: #e4e5ea; --muted: #868ba0;
		    --faint: #5b6075; --active: #8be9fd; --good: #50fa7b; --warn: #ffb86c; --stop: #ff5555; --done: #bd93f9;
		    --bar: #338ced; }
		}
		* { box-sizing: border-box; }
		body { background: var(--bg); color: var(--text); margin: 0; }
		header.top { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 1rem;
		  padding: 1.75rem 2rem 0.5rem; }
		h1 { margin: 0; font-size: 1.15rem; } h2 { font-size: 1rem; margin: 2rem 0 0.75rem; }
		.muted, .empty { color: var(--muted); } .empty { font-size: 0.85rem; }
		.status { font-family: var(--mono); font-size: 0.75rem; color: var(--muted); }
		dl.totals { display: flex; flex-wrap: wrap; gap: 0.75rem; margin: 0.75rem 2rem 0; }
		dl.totals div { background: var(--card); border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.9rem; }
		dl.totals dt { color: var(--muted); font-size: 0.75rem; } dl.totals dd { font-size: 1.25rem; margin: 0.1rem 0 0; }
		section.needs-you { margin: 1.25rem 2rem 0; padding: 0.9rem 1rem; background: var(--panel);
		  border: 1px solid var(--stop); border-radius: 10px; }
		section.needs-you h2 { margin: 0 0 0.6rem; font-size: 0.9rem; color: var(--stop); }
		.ask { border-top: 1px solid var(--line); padding: 0.75rem 0 0.25rem; }
		.ask h3 { margin: 0; font-size: 0.85rem; font-weight: 600; overflow-wrap: anywhere; }
		.ask h3 a { color: var(--active); margin-right: 0.4rem; }
		.ask p { margin: 0.3rem 0 0.5rem; font-size: 0.9rem; overflow-wrap: anywhere; }
		.ask ol { margin: 0; padding-left: 1.4rem; }
		.ask li { margin: 0.4rem 0; font-size: 0.85rem; overflow-wrap: anywhere; }
		.ask li > * { margin-right: 0.5rem; }
		.ask code { font: 0.8rem var(--mono); background: var(--card); border: 1px solid var(--line); border-radius: 4px;
		  padding: 0.1rem 0.35rem; user-select: all; }
		.ask button { font: inherit; font-size: 0.75rem; color: var(--text); background: var(--card);
		  border: 1px solid var(--muted); border-radius: 6px; padding: 0.15rem 0.6rem; cursor: pointer; }
		.ask button:hover { border-color: var(--active); }
		.ask h3 a:focus-visible, .ask button:focus-visible { outline: 2px solid var(--active); outline-offset: 2px; }
		.ask button:active { background: var(--line); }
		.ask [data-ask="suggested"] { font-size: 0.65rem; font-weight: 600; letter-spacing: 0.06em;
		  text-transform: uppercase; color: var(--good); }
		.ask [data-ask="why"] { color: var(--muted); }
		.board { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 0.75rem; padding: 1.25rem 2rem;
		  align-items: start; }
		.col-head { display: flex; align-items: center; gap: 0.5rem; padding-bottom: 0.6rem; margin-bottom: 0.75rem;
		  border-bottom: 1px solid var(--line); }
		.col-head h2 { margin: 0; font-size: 0.8rem; }
		.col-head .who { font: 0.7rem var(--mono); color: var(--faint); white-space: nowrap; overflow: hidden;
		  text-overflow: ellipsis; }
		.col-head .count { margin-left: auto; font: 0.7rem var(--mono); color: var(--muted); }
		.col.human h2 { color: var(--stop); } .col.human .col-head { border-bottom-color: var(--stop); }
		.col.done h2 { color: var(--done); }
		a.card { display: block; color: inherit; text-decoration: none; background: var(--card);
		  border: 1px solid var(--line); border-radius: 10px; padding: 0.75rem; margin-bottom: 0.6rem; }
		a.card:hover { border-color: var(--muted); }
		a.card:focus-visible { outline: 2px solid var(--active); outline-offset: 2px; }
		a.card.live { border-color: var(--active); } a.card.human { border-color: var(--stop); }
		a.card.finished { opacity: 0.75; }
		.card-top { display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem; }
		.num { font: 0.75rem var(--mono); color: var(--muted); }
		.card-top .num { font-size: 0.875rem; font-weight: 600; color: var(--text); }
		.track { margin-left: 0.4rem; font-size: 0.65rem; font-weight: 600; letter-spacing: 0.06em;
		  text-transform: uppercase; color: var(--muted); }
		.go-ahead { margin-left: 0.4rem; font-size: 0.65rem; font-weight: 600; letter-spacing: 0.06em;
		  text-transform: uppercase; color: var(--good); }
		.flag { margin-left: auto; font-size: 0.65rem; font-weight: 600; letter-spacing: 0.06em; text-transform: uppercase;
		  color: var(--warn); } .human .flag { color: var(--stop); }
		.feature { display: block; font-size: 0.85rem; margin: 0.25rem 0 0.4rem; }
		.chips { display: flex; flex-wrap: wrap; gap: 0.25rem; }
		.chip { font: 0.65rem var(--mono); padding: 0.1rem 0.35rem; border-radius: 4px; border: 1px solid currentColor; }
		.chip.good { color: var(--good); } .chip.warn { color: var(--warn); } .chip.stop { color: var(--stop); }
		.incomplete { color: var(--warn); }
		.meta { display: flex; flex-wrap: wrap; gap: 0.1rem 0.6rem; margin-top: 0.5rem; font: 0.68rem var(--mono);
		  color: var(--muted); }
		.drawer { display: none; } .drawer:target { display: block; }
		.scrim { position: fixed; inset: 0; background: rgb(5 6 10 / 0.55); }
		.panel { position: fixed; top: 0; right: 0; bottom: 0; width: min(920px, 100vw); overflow-y: auto;
		  background: var(--panel); border-left: 1px solid var(--line); padding: 1.25rem 1.5rem 3rem; }
		.panel h3 { margin: 0.25rem 2.5rem 0.75rem 0; font-size: 1rem; }
		.close { position: absolute; top: 1rem; right: 1rem; width: 2rem; height: 2rem; border: 1px solid var(--line);
		  border-radius: 8px; color: var(--muted); text-align: center; line-height: 1.9rem; text-decoration: none; }
		.panel a[data-pull] { color: var(--active); }
		.panel h4 { font-size: 0.8rem; color: var(--muted); margin: 1.25rem 0 0.5rem; }
		ol.history { margin: 0; padding-left: 1.2rem; font: 0.75rem var(--mono); }
		ol.history .note { color: var(--muted); }
		ul.risks, ul.unpriced { margin: 0; padding-left: 1.2rem; font-size: 0.85rem; overflow-wrap: anywhere; }
		details { border: 1px solid var(--line); border-radius: 8px; margin: 0.5rem 0; background: var(--card); }
		summary { cursor: pointer; padding: 0.4rem 0.75rem; font: 0.8rem var(--mono); }
		pre { margin: 0; padding: 0.75rem; border-top: 1px solid var(--line); white-space: pre-wrap;
		  overflow-wrap: anywhere; font: 0.75rem/1.55 var(--mono); }
		section.costs { padding: 0 2rem 2rem; max-width: 60rem; }
		.bars { display: grid; grid-template-columns: max-content 1fr max-content; gap: 0.5rem 0.75rem; align-items: center; }
		.track { height: 0.9rem; }
		.pager { display: flex; gap: 0.5rem; justify-content: space-between; align-items: center; font: 0.75rem var(--mono);
		  color: var(--muted); padding: 0.25rem 0.1rem; }
		.pager a { color: var(--active); }
		.more { font-size: 0.75rem; color: var(--muted); margin: 0.25rem 0.1rem; }
		.bar { height: 100%; background: var(--bar); border-radius: 0 4px 4px 0; min-width: 2px; }
		@media (max-width: 1100px) { .board { grid-template-columns: repeat(4, minmax(0, 1fr)); } }
		@media (max-width: 640px) { .board { grid-template-columns: 1fr; padding: 1rem; }
		  section.needs-you { margin: 1rem 1rem 0; } }
		""";

	/// <summary>
	///   Renders the page.
	/// </summary>
	/// <param name="repository">
	///   The repository's name, shown in the title and heading so two boards can be told apart.
	/// </param>
	/// <param name="jobs">Every job, with its cost and files.</param>
	/// <param name="now">When the page is made: shown on it, and the end of a running job's elapsed time.</param>
	/// <param name="live">
	///   Whether <c>dashboard.cs --serve</c> serves the page, which then reloads itself every few seconds. A reload keeps
	///   the address's <c>#job-&lt;issue&gt;</c>, so an open panel stays open.
	/// </param>
	/// <param name="donePage">
	///   Which ten of the Done column's jobs to show, latest finished first: 1 is the newest ten. One before the first or
	///   past the last shows that end. Only the live page links to the others; a written one says how many more there
	///   are. The totals and the cost by role always count every job.
	/// </param>
	/// <param name="gitHubRepository">
	///   The repository on GitHub, <c>&lt;owner&gt;/&lt;repo&gt;</c> (<c>repository</c> in <c>factory/config.json</c>): a
	///   job's panel links its pull request there. With none, the panel names the pull request as plain text. A card
	///   always does, since the card is itself a link.
	/// </param>
	/// <returns>The HTML.</returns>
	public static string Render(
		string repository,
		IReadOnlyList<DashboardJob> jobs,
		DateTimeOffset now,
		bool live,
		int donePage = 1,
		string? gitHubRepository = null)
	{
		ArgumentNullException.ThrowIfNull(jobs);
		DonePage done = Done(jobs, donePage);
		StringBuilder html = new();
		// Only the name is encoded: WebUtility.HtmlEncode would also turn the "·" into an entity.
		string title = $"Workshop · {Encode(repository)}";
		string refresh = live ? "<meta http-equiv=\"refresh\" content=\"5\">\n" : string.Empty;
		html.Append(CultureInfo.InvariantCulture, $"""
			<!DOCTYPE html>
			<html lang="en">
			<head>
			<meta charset="utf-8">
			<meta name="viewport" content="width=device-width, initial-scale=1">
			{refresh}<title>{title}</title>
			<style>
			{Style}</style>
			</head>
			<body>
			<header class="top">
			<h1>{title}</h1>
			<span class="status">{(live ? "live · " : string.Empty)}{Time(now)} UTC · costs count the agents' runs, not the orchestrator</span>
			</header>

			""");
		AppendTotals(html, jobs);
		AppendQuestions(html, jobs);
		AppendBoard(html, jobs, done, live, now);
		// Only the cards shown get a panel, so the page stays small however many jobs have finished.
		foreach (DashboardJob job in jobs.Where(job => !IsDone(job) || done.Shown.Contains(job)))
		{
			AppendDrawer(html, job, now, gitHubRepository);
		}

		AppendRoles(html, jobs);
		html.Append("</body>\n</html>\n");
		return html.ToString();
	}

	private static void AppendTotals(StringBuilder html, IReadOnlyList<DashboardJob> jobs)
	{
		JobCost[] costs = [.. jobs.Select(job => job.Cost).OfType<JobCost>()];
		JobCost[] mergedCosts =
		[
			.. jobs.Where(job => job.Job.Stage == JobStage.Merged).Select(job => job.Cost).OfType<JobCost>(),
		];
		// A stopped job waits on its person at any Stage, and counts once when it's also escalated or asked its author.
		int waiting = jobs.Count(job => job.Job.IsStopped || job.Job.Stage is JobStage.Escalated or JobStage.NeedsInfo);
		string average = mergedCosts.Length == 0
			? None
			: Marked(mergedCosts.Average(cost => cost.TotalUsd), mergedCosts.Any(IsIncomplete));
		html.Append("<dl class=\"totals\">\n");
		Total(html, "jobs", "Jobs", Count(jobs.Count));
		Total(html, "merged", "Merged", Count(jobs.Count(job => job.Job.Stage == JobStage.Merged)));
		Total(html, "waiting", "Waiting on a person", Count(waiting));
		Total(html, "cost", "Total cost", Marked(costs.Sum(cost => cost.TotalUsd), costs.Any(IsIncomplete)));
		Total(html, "average", "Average per merged job", average);
		html.Append("</dl>\n");
	}

	private static void Total(StringBuilder html, string key, string label, string value)
	{
		html.Append(CultureInfo.InvariantCulture, $"<div><dt>{label}</dt><dd data-total=\"{key}\">{value}</dd></div>\n");
	}

	// The questions that wait on the person, oldest first and the lower issue first on a tie, so the one that has waited
	// longest is read first. With none there's no panel, and so no script. A label or a reason that's missing or blank
	// gets no element.
	private static void AppendQuestions(StringBuilder html, IReadOnlyList<DashboardJob> jobs)
	{
		DashboardJob[] asking =
		[
			.. jobs.Where(job => job.Question is not null)
				.OrderBy(job => job.AskedAt ?? DateTimeOffset.MaxValue)
				.ThenBy(job => job.Job.Issue),
		];
		if (asking.Length == 0)
		{
			return;
		}

		html.Append("<section class=\"needs-you\" aria-labelledby=\"needs-you-title\">\n")
			.Append("<h2 id=\"needs-you-title\">Needs you</h2>\n");
		foreach (DashboardJob job in asking)
		{
			JobQuestion question = job.Question!; // Only jobs with a question are listed.
			int issue = job.Job.Issue;
			html.Append(CultureInfo.InvariantCulture, $"""
				<article class="ask" data-question="{issue}">
				<h3><a href="#job-{issue}">#{issue}</a> <span data-ask="title">{Encode(job.Job.Title)}</span></h3>
				<p data-ask="question">{Encode(question.Question)}</p>
				<ol>

				""");
			for (int place = 0; place < question.Options.Count; place++)
			{
				QuestionOption option = question.Options[place];
				string say = Encode(option.Say);
				html.Append("<li>");
				if (!string.IsNullOrWhiteSpace(option.Label))
				{
					html.Append(CultureInfo.InvariantCulture, $"<span data-ask=\"label\">{Encode(option.Label)}</span>");
				}

				html.Append(CultureInfo.InvariantCulture, $"<code data-ask=\"say\">{say}</code>")
					.Append(CultureInfo.InvariantCulture, $"<button type=\"button\" data-copy=\"{say}\">Copy</button>");
				if (place == question.Suggested)
				{
					html.Append("<span data-ask=\"suggested\">Suggested</span>");
					if (!string.IsNullOrWhiteSpace(question.Why))
					{
						html.Append(CultureInfo.InvariantCulture, $"<span data-ask=\"why\">{Encode(question.Why)}</span>");
					}
				}

				html.Append("</li>\n");
			}

			html.Append("</ol>\n</article>\n");
		}

		html.Append(CopyScript).Append("\n</section>\n");
	}

	private static void AppendBoard(
		StringBuilder html, IReadOnlyList<DashboardJob> jobs, DonePage done, bool live, DateTimeOffset now)
	{
		if (jobs.Count == 0)
		{
			html.Append("<p class=\"muted\" style=\"padding: 0 2rem\">No jobs yet. <code>/workshop run</code> starts one from an issue labelled workshop.</p>\n");
		}

		html.Append("<main class=\"board\">\n");
		foreach (Column column in s_columns)
		{
			bool isDone = column.Key == DoneKey;
			DashboardJob[] cards = isDone
				? [.. done.Shown]
				: [.. jobs.Where(job => column.Stages.Contains(job.Job.Stage)).OrderByDescending(job => job.Job.Issue)];
			int total = isDone ? done.Total : cards.Length;
			string count = total == 0 ? string.Empty : Count(total);
			html.Append(CultureInfo.InvariantCulture, $"""
				<section class="col {column.Key}" data-column="{column.Key}" >
				<div class="col-head"><h2>{column.Label}</h2><span class="who">{column.Who}</span><span class="count">{count}</span></div>

				""");
			if (cards.Length == 0)
			{
				html.Append("<p class=\"empty\">—</p>\n");
			}

			foreach (DashboardJob job in cards)
			{
				AppendCard(html, job, now);
			}

			if (isDone)
			{
				AppendPager(html, done, live);
			}

			html.Append("</section>\n");
		}

		html.Append("</main>\n");
	}

	// Finished jobs, latest first: the last move is when a job finished, and the higher issue goes first on a tie.
	private static DonePage Done(IReadOnlyList<DashboardJob> jobs, int asked)
	{
		DashboardJob[] finished =
		[
			.. jobs.Where(IsDone)
				.OrderByDescending(job => job.Job.History.Count == 0 ? DateTimeOffset.MinValue : job.Job.History[^1].At)
				.ThenByDescending(job => job.Job.Issue),
		];
		int pages = Math.Max(1, (finished.Length + DonePageSize - 1) / DonePageSize);
		int page = Math.Clamp(asked, 1, pages);
		return new DonePage(page, pages, finished.Length, [.. finished.Skip((page - 1) * DonePageSize).Take(DonePageSize)]);
	}

	private static bool IsDone(DashboardJob job)
	{
		return job.Job.Stage is JobStage.Merged or JobStage.Rejected or JobStage.Delivered;
	}

	// The live page links to the newer and older tens; a written page has no server to answer them, so it says how many
	// it leaves out and how to see them.
	private static void AppendPager(StringBuilder html, DonePage done, bool live)
	{
		if (done.Total <= DonePageSize)
		{
			return;
		}

		if (!live)
		{
			int more = done.Total - done.Shown.Length;
			html.Append(CultureInfo.InvariantCulture, $"<p class=\"more\" data-more=\"{more}\">and {more} more: ")
				.Append("serve the dashboard (<code>dashboard.cs --serve</code>) to page through them</p>\n");
			return;
		}

		int first = ((done.Page - 1) * DonePageSize) + 1;
		int last = first + done.Shown.Length - 1;
		string newer = done.Page > 1 ? PageLink(done.Page - 1, "newer") : "<span></span>";
		string older = done.Page < done.Pages ? PageLink(done.Page + 1, "older") : "<span></span>";
		string range = string.Create(
			CultureInfo.InvariantCulture, $"<span class=\"range\">{first}–{last} of {done.Total}</span>");
		html.Append(CultureInfo.InvariantCulture, $"<nav class=\"pager\" data-pager=\"{DoneKey}\">")
			.Append(newer).Append(range).Append(older).Append("</nav>\n");
	}

	private static string PageLink(int page, string rel)
	{
		return string.Create(CultureInfo.InvariantCulture, $"<a href=\"?{DoneKey}={page}\" data-page=\"{rel}\">{rel}</a>");
	}

	private static void AppendCard(StringBuilder html, DashboardJob dashboardJob, DateTimeOffset now)
	{
		Job job = dashboardJob.Job;
		string state = job.Stage switch
		{
			JobStage.Escalated => " human",
			JobStage.Merged or JobStage.Rejected or JobStage.Delivered => " finished",
			JobStage.NeedsInfo => string.Empty,
			// A stopped job waits on its person, so its card doesn't look like one at work.
			_ when job.IsStopped => string.Empty,
			_ => " live",
		};
		string flag = job.Stage switch
		{
			JobStage.Escalated => $"<span class=\"flag\">your call{Risks(dashboardJob.Risks.Count)}</span>",
			JobStage.NeedsInfo => "<span class=\"flag\">asked author</span>",
			JobStage.Rejected => "<span class=\"flag\">rejected</span>",
			JobStage.Delivered => "<span class=\"flag\">delivered</span>",
			// Build and Gate share a column; the flag tells the builder's turn from the checks'.
			JobStage.Gate when !job.IsStopped => "<span class=\"flag\">in the gate</span>",
			_ => string.Empty,
		};
		// A person builds a manual job, so its card says so: it parks at Build without the builder.
		string track = job.Track == JobTrack.Manual ? "<span class=\"track\">manual</span>" : string.Empty;
		// A go-ahead that holds lets the job merge once it's green without asking its person again.
		if (job.GoAhead is not null && job.IsActive)
		{
			track += "<span class=\"go-ahead\">merge when green</span>";
		}

		html.Append(CultureInfo.InvariantCulture, $"""
			<a class="card{state}" data-job="{job.Issue}" href="#job-{job.Issue}">
			<span class="card-top"><span class="num">{Number(dashboardJob)}</span>{PullText(job)}{track}{flag}</span>
			<span class="feature">{Encode(job.Title)}</span>

			""");
		string[] chips = [.. Verdicts(dashboardJob.Answers), .. Indicators(dashboardJob.Indicators)];
		if (chips.Length > 0)
		{
			html.Append("<span class=\"chips\">").AppendJoin(string.Empty, chips).Append("</span>\n");
		}

		html.Append(CultureInfo.InvariantCulture, $"""
			<span class="meta"><span data-cost="{job.Issue}">{Cost(dashboardJob)}</span><span data-elapsed="{job.Issue}">{Elapsed(job, now)}</span></span>
			</a>

			""");
	}

	// How many open findings the approver left the person, so a card that needs a careful look says so.
	private static string Risks(int count)
	{
		return count switch
		{
			0 => string.Empty,
			1 => " · 1 risk",
			_ => string.Create(CultureInfo.InvariantCulture, $" · {count} risks"),
		};
	}

	// The loader lists the shown Stage's answers: each reviewer's at Review, the approver's at Approve, and the cost.
	private static IEnumerable<string> Verdicts(IReadOnlyList<JobAnswer> answers)
	{
		return answers.Select(answer =>
		{
			string tone = answer.Verdict switch
			{
				"pass" or "approve" => "good",
				"changes" => "warn",
				_ => "stop",
			};
			return $"<span class=\"chip {tone}\" data-verdict=\"{Encode(answer.Key)}\">{Encode($"{answer.Label} {answer.Verdict ?? "unreadable"}")}</span>";
		});
	}

	// The shown Stage's chips, after the answers: yellow while waiting, green once done, red on a failure.
	private static IEnumerable<string> Indicators(IReadOnlyList<JobIndicator> indicators)
	{
		return indicators.Select(indicator =>
		{
			string tone = indicator.Tone switch
			{
				IndicatorTone.Done => "good",
				IndicatorTone.Waiting => "warn",
				_ => "stop",
			};
			return $"<span class=\"chip {tone}\" data-indicator=\"{Encode(indicator.Key)}\">{Encode(indicator.Text)}</span>";
		});
	}

	private static void AppendDrawer(
		StringBuilder html, DashboardJob dashboardJob, DateTimeOffset now, string? gitHubRepository)
	{
		Job job = dashboardJob.Job;
		string pull = job.PullRequest is null ? string.Empty : $" · {PullLink(job.PullRequest.Value, gitHubRepository)}";
		html.Append(CultureInfo.InvariantCulture, $"""
			<section class="drawer" id="job-{job.Issue}" aria-label="Job {job.Issue}">
			<a class="scrim" href="#" aria-label="Close"></a>
			<div class="panel">
			<p class="num">{Number(dashboardJob)}{pull} · {job.Stage} · {Cost(dashboardJob)} · {Elapsed(job, now)}</p>
			<h3>{Encode(job.Title)}</h3>
			<a class="close" href="#" aria-label="Close">×</a>

			""");
		if (dashboardJob.Risks.Count > 0)
		{
			html.Append("<h4>Risks the approver escalated</h4>\n<ul class=\"risks\">\n");
			foreach (string risk in dashboardJob.Risks)
			{
				html.Append(CultureInfo.InvariantCulture, $"<li>{Encode(risk)}</li>\n");
			}

			html.Append("</ul>\n");
		}

		if (dashboardJob.Cost is { MayBeTooLow: true })
		{
			html.Append(
				"<p data-cost-note=\"links\">A link to an agent record leads to nothing, so this cost may be too low.</p>\n");
		}

		if (dashboardJob.Cost?.Unpriced is { Count: > 0 } unpriced)
		{
			html.Append("<h4>Models with no price, counted as $0</h4>\n<ul class=\"unpriced\">\n");
			foreach (string model in unpriced)
			{
				html.Append(CultureInfo.InvariantCulture, $"<li>{Encode(model)}</li>\n");
			}

			html.Append("</ul>\n");
		}

		html.Append("<h4>History</h4>\n");
		if (job.History.Count == 0)
		{
			html.Append("<p class=\"empty\">No moves yet.</p>\n");
		}
		else
		{
			html.Append("<ol class=\"history\">\n");
			foreach (JobEvent move in job.History)
			{
				string note = move.Note is null ? string.Empty : $" <span class=\"note\">{Encode(move.Note)}</span>";
				html.Append(CultureInfo.InvariantCulture, $"<li><time>{Time(move.At)}</time> {move.From} → {move.To}{note}</li>\n");
			}

			html.Append("</ol>\n");
		}

		html.Append("<h4>Files</h4>\n");
		if (dashboardJob.Files.Count == 0)
		{
			html.Append("<p class=\"empty\">No files yet.</p>\n");
		}

		foreach (JobFile file in dashboardJob.Files.OrderBy(file => Rank(file.Name)).ThenBy(file => file.Name, StringComparer.Ordinal))
		{
			string name = Encode(file.Name);
			html.Append(CultureInfo.InvariantCulture, $"<details data-file=\"{name}\" ><summary>{name}</summary><pre>{Encode(file.Text)}</pre></details>\n");
		}

		html.Append("</div>\n</section>\n");
	}

	// The order the pipeline writes them in.
	private static int Rank(string name)
	{
		return name switch
		{
			"intake.json" => 0,
			"spec.md" => 1,
			"gate.json" or "gate.md" => 2,
			_ when name.StartsWith("review-", StringComparison.Ordinal) => 3,
			"approval.json" => 4,
			"feedback.md" => 5,
			"cost.json" => 6,
			_ => 7,
		};
	}

	// One series, so one hue and no legend: each bar is labelled with its role and value. A job's cost names the models
	// it couldn't price but not whose runs they were, and a link to a missing agent record can't say whose run is missing,
	// so every role that ran in an incomplete job is marked.
	private static void AppendRoles(StringBuilder html, IReadOnlyList<DashboardJob> jobs)
	{
		html.Append("<section class=\"costs\">\n<h2>Cost by agent role</h2>\n");
		(string Role, decimal Usd, bool Incomplete)[] roles =
		[
			.. jobs.Select(job => job.Cost).OfType<JobCost>()
				.SelectMany(cost => cost.Runs, (cost, run) => (Role: RoleOf(run), run.Usd, Incomplete: IsIncomplete(cost)))
				.GroupBy(run => run.Role)
				.Select(group =>
					(Role: group.Key, Usd: group.Sum(run => run.Usd), Incomplete: group.Any(run => run.Incomplete)))
				.OrderByDescending(role => role.Usd)
				.ThenBy(role => role.Role, StringComparer.Ordinal),
		];
		decimal largest = roles.Length == 0 ? 0 : roles[0].Usd;
		if (largest <= 0 && !roles.Any(role => role.Incomplete))
		{
			html.Append("<p class=\"muted\">No costs yet. <code>cost.cs &lt;issue&gt;</code> writes a job's.</p>\n</section>\n");
			return;
		}

		html.Append("<div class=\"bars\">\n");
		foreach ((string role, decimal usd, bool incomplete) in roles)
		{
			string name = Encode(role);
			string mark = incomplete ? " incomplete" : string.Empty;
			string width = (largest <= 0 ? 0 : 100m * usd / largest).ToString("0.0", CultureInfo.InvariantCulture);
			html.Append(CultureInfo.InvariantCulture, $"<span>{name}</span><div class=\"track\">")
				.Append(CultureInfo.InvariantCulture, $"<div class=\"bar\" data-role=\"{name}\" style=\"width: {width}%\"")
				.Append(CultureInfo.InvariantCulture, $" title=\"{name}: {Usd(usd)}{mark}\"></div></div>")
				.Append(CultureInfo.InvariantCulture, $"<span>{Marked(usd, incomplete)}</span>\n");
		}

		html.Append("</div>\n</section>\n");
	}

	private static string RoleOf(AgentRunCost run)
	{
		return run.Agent.StartsWith(AgentPrefix, StringComparison.Ordinal) ? run.Agent[AgentPrefix.Length..] : run.Agent;
	}

	// The issue, its Round once it has one, and its Builds: more than its Rounds when one kept the Round.
	private static string Number(DashboardJob dashboardJob)
	{
		Job job = dashboardJob.Job;
		if (job.Round == 0)
		{
			return string.Create(CultureInfo.InvariantCulture, $"#{job.Issue}");
		}

		string builds = dashboardJob.Builds > 0
			? string.Create(CultureInfo.InvariantCulture, $", build {dashboardJob.Builds}")
			: string.Empty;
		return string.Create(CultureInfo.InvariantCulture, $"#{job.Issue} · round {job.Round}{builds}");
	}

	// The card's pull request, as text: the card is a link to the panel, and a link can't hold another.
	private static string PullText(Job job)
	{
		return job.PullRequest is int number
			? string.Create(CultureInfo.InvariantCulture, $"<span class=\"num\" data-pull=\"{number}\">PR #{number}</span>")
			: string.Empty;
	}

	// The panel's pull request: a link to it on GitHub when the repository is known, or plain text.
	private static string PullLink(int number, string? gitHubRepository)
	{
		string text = string.Create(CultureInfo.InvariantCulture, $"PR #{number}");
		if (string.IsNullOrWhiteSpace(gitHubRepository))
		{
			return text;
		}

		string path = string.Join('/', gitHubRepository.Split('/').Select(Uri.EscapeDataString));
		string href = string.Create(CultureInfo.InvariantCulture, $"https://github.com/{path}/pull/{number}");
		return $"<a href=\"{Encode(href)}\" data-pull=\"{number}\">{text}</a>";
	}

	private static string Cost(DashboardJob job)
	{
		return job.Cost is null ? None : Marked(job.Cost.TotalUsd, IsIncomplete(job.Cost));
	}

	// A model with no price counted as $0, or a link to an agent record led to nothing, so the cost may be only a part of
	// what the job spent. A cost.json from before the list was written has none, whatever its type says, and one from
	// before the mark isn't marked, so either reads as complete.
	private static bool IsIncomplete(JobCost? cost)
	{
		return cost is { MayBeTooLow: true } or { Unpriced.Count: > 0 };
	}

	// An amount as HTML, with a word after it when it's incomplete, so the mark isn't only a colour.
	private static string Marked(decimal amount, bool incomplete)
	{
		return incomplete ? $"{Usd(amount)} <span class=\"incomplete\">incomplete</span>" : Usd(amount);
	}

	// From the first move to now, or to the last move once the job is finished.
	private static string Elapsed(Job job, DateTimeOffset now)
	{
		if (job.History.Count == 0)
		{
			return None;
		}

		DateTimeOffset end = job.Stage is JobStage.Merged or JobStage.Rejected or JobStage.Delivered
			? job.History[^1].At
			: now;
		int minutes = Math.Max(0, (int)(end - job.History[0].At).TotalMinutes);
		return minutes >= 60
			? string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}h{minutes % 60:00}m")
			: string.Create(CultureInfo.InvariantCulture, $"{minutes}m");
	}

	private static string Count(int count)
	{
		return count.ToString(CultureInfo.InvariantCulture);
	}

	private static string Encode(string text)
	{
		return WebUtility.HtmlEncode(text);
	}

	private static string Usd(decimal amount)
	{
		return amount.ToString("$0.00", CultureInfo.InvariantCulture);
	}

	private static string Time(DateTimeOffset at)
	{
		return at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
	}

	private sealed record Column(string Key, string Label, string Who, JobStage[] Stages);

	private sealed record DonePage(int Page, int Pages, int Total, DashboardJob[] Shown);
}
