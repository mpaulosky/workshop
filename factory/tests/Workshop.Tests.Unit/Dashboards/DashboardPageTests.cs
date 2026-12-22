// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardPageTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Text.RegularExpressions;

using Workshop.Costs;
using Workshop.Dashboards;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardPageTests
{
	private const string GoAheadHead = "0123456789abcdef0123456789abcdef01234567";

	private const string Repository = "Auth0-Management";

	private static readonly string[] s_pipelineOrder = ["intake.json", "spec.md", "gate.json", "gate.md", "review-code.json", "cost.json"];
	private static readonly JobStage[] s_happyPath =
		[JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve, JobStage.Merged];

	private static readonly DateTimeOffset s_start = new(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);

	[Fact]
	public void Render_IssueTitle_IsEncodedBecauseSomeoneElseWroteIt()
	{
		// Arrange
		Job job = Job.Start(7, """<script>alert("x")</script> & co""");

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start, live: false);

		// Assert
		html.Should().Contain("&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt; &amp; co").And.NotContain("<script>");
	}

	[Theory]
	[InlineData("Articles", "Workshop · Articles")]
	[InlineData("<a> & b", "Workshop · &lt;a&gt; &amp; b")]
	public void Render_Repository_NamesItInTheTitleAndHeading(string repository, string named)
	{
		// Arrange
		Job job = Job.Start(7, "Add User search");

		// Act
		string html = DashboardPage.Render(repository, [Dashboard(job)], s_start, live: true);

		// Assert
		html.Should().Contain($"<title>{named}</title>").And.Contain($"<h1>{named}</h1>");
	}

	[Theory]
	[InlineData("spec", JobStage.Spec)]
	[InlineData("intake", JobStage.NeedsInfo)]
	[InlineData("build", JobStage.Gate)]
	[InlineData("review", JobStage.Review)]
	[InlineData("approve", JobStage.Approve)]
	[InlineData("human", JobStage.Escalated)]
	[InlineData("done", JobStage.Rejected)]
	[InlineData("done", JobStage.Merged)]
	public void Render_Job_LandsInItsStagesColumn(string column, JobStage stage)
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), stage);

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start, live: false);

		// Assert
		Column(html, column).Should().Contain("""data-job="42" """);
	}

	[Theory]
	[InlineData("your call", JobStage.Escalated)]
	[InlineData("asked author", JobStage.NeedsInfo)]
	[InlineData("rejected", JobStage.Rejected)]
	[InlineData("in the gate", JobStage.Gate)]
	public void Render_JobWaitingOrRejected_CarriesItsFlag(string flag, JobStage stage)
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), stage);

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start, live: false);

		// Assert
		html.Should().Contain($"""<span class="flag">{flag}</span>""");
	}

	[Fact]
	public void Render_EscalatedJobWithRisks_CountsThemOnItsCardAndListsThemInItsDrawer()
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), JobStage.Escalated);
		string[] risks = ["src/A.cs: a removed Admin keeps access", "tests/B.cs: <criterion 2> unproven"];

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job, risks: risks)], s_start, live: false);

		// Assert
		html.Should().Contain("""<span class="flag">your call · 2 risks</span>""")
			.And.Contain("<h4>Risks the approver escalated</h4>")
			.And.Contain("<li>src/A.cs: a removed Admin keeps access</li>")
			.And.Contain("<li>tests/B.cs: &lt;criterion 2&gt; unproven</li>");
	}

	[Fact]
	public void Render_JobWithoutRisks_ShowsNoRisksHeading()
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), JobStage.Escalated);

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start, live: false);

		// Assert
		html.Should().NotContain("Risks the approver escalated");
	}

	[Fact]
	public void Render_DeliveredJob_IsDoneFlaggedDeliveredWithItsClockStopped()
	{
		// Arrange
		Job built = Reached(Job.Start(42, "Rotate the release token", JobTrack.Manual), JobStage.Build);
		Job job = built.MoveTo(JobStage.Delivered, 3, built.History[^1].At, "delivered by the reapply").Value!;

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start.AddDays(3), live: false);

		// Assert
		Column(html, "done").Should().Contain("""data-job="42" """)
			.And.Contain("""<span class="flag">delivered</span>""")
			.And.Contain("""<span data-elapsed="42">5m</span>""");
	}

	[Fact]
	public void Render_ManualJob_TagsItsCardAsManual()
	{
		// Arrange
		Job manual = Reached(Job.Start(42, "Rotate the release token", JobTrack.Manual), JobStage.Build);
		Job workshop = Reached(Job.Start(7, "Add User search"), JobStage.Build);

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(manual), Dashboard(workshop)], s_start, live: false);

		// Assert
		html.Should().Contain("""<span class="num">#42 · round 1</span><span class="track">manual</span>""");
		html.Split("class=\"track\"").Should().HaveCount(2, "only the manual job's card is tagged");
	}

	[Fact]
	public void Render_JobWithAGoAhead_SaysItMergesWhenGreen()
	{
		// Arrange
		Job escalated = Reached(Job.Start(42, "Rotate the release token", JobTrack.Manual), JobStage.Escalated);
		Job held = escalated.MoveTo(JobStage.Approve, 3, s_start, "go ahead", goAhead: GoAheadHead).Value!;
		Job other = Reached(Job.Start(7, "Add User search"), JobStage.Approve);
		Job merged = Reached(Job.Start(9, "Rotate the signing key", JobTrack.Manual), JobStage.Escalated);
		merged = merged.MoveTo(JobStage.Approve, 3, s_start, "go ahead", goAhead: GoAheadHead).Value!;
		merged = merged.MoveTo(JobStage.Merged, 3, s_start, null).Value!;

		// Act
		string html = DashboardPage.Render(
			Repository, [Dashboard(held), Dashboard(other), Dashboard(merged)], s_start, live: false);

		// Assert
		html.Should().Contain("""<span class="track">manual</span><span class="go-ahead">merge when green</span>""");
		html.Split("class=\"go-ahead\"").Should().HaveCount(2, "only the job with a go-ahead says so");
	}

	[Fact]
	public void Render_Answers_ShowTheGateAndEachReviewersVerdict()
	{
		// Arrange
		Job job = Moved(Job.Start(42, "Add User search"), JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review,
			JobStage.Approve);
		JobAnswer[] answers =
		[
			new("gate", "gate", "pass"),
			new("review-code", "code", "pass"),
			new("review-security", "security", "changes"),
			new("approval", "approver", "escalate"),
		];

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job, answers: answers)], s_start, live: false);

		// Assert
		html.Should().Contain("""<span class="chip good" data-verdict="gate">gate pass</span>""")
			.And.Contain("""<span class="chip good" data-verdict="review-code">code pass</span>""")
			.And.Contain("""<span class="chip warn" data-verdict="review-security">security changes</span>""")
			.And.Contain("""<span class="chip stop" data-verdict="approval">approver escalate</span>""");
	}

	[Fact]
	public void Render_FailedGateOrUnreadableFile_ShowsAsAStop()
	{
		// Arrange
		JobAnswer[] answers =
		[
			new("gate", "gate", "fail"),
			new("review-code", "code", null),
			new("cost", "cost", null),
		];

		// Act
		string html =
			DashboardPage.Render(Repository, [Dashboard(Job.Start(42, "x"), answers: answers)], s_start, live: false);

		// Assert
		html.Should().Contain("""<span class="chip stop" data-verdict="gate">gate fail</span>""")
			.And.Contain("""<span class="chip stop" data-verdict="review-code">code unreadable</span>""")
			.And.Contain("""<span class="chip stop" data-verdict="cost">cost unreadable</span>""");
	}

	[Fact]
	public void Render_JobWithoutAnswersYet_ShowsNoVerdicts()
	{
		// Arrange
		JobFile[] files = [new("intake.json", """{ "issue": 42, "decision": "accept" }""")];

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(Job.Start(42, "x"), files: files)], s_start, live: false);

		// Assert
		html.Should().NotContain("data-verdict=");
	}

	[Fact]
	public void Render_JobFiles_ArePanelSectionsInPipelineOrderAndEncoded()
	{
		// Arrange
		JobFile[] files =
		[
			new("cost.json", "{}"),
			new("gate.md", "## Checks"),
			new("review-code.json", "{}"),
			new("spec.md", "# Spec <b>bold</b>"),
			new("intake.json", "{}"),
			new("gate.json", "{}"),
		];

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(Job.Start(42, "x"), files: files)], s_start, live: false);

		// Assert
		int[] positions =
		[
			.. s_pipelineOrder.Select(name => html.IndexOf($"""data-file="{name}" """, StringComparison.Ordinal)),
		];
		positions.Should().AllSatisfy(position => position.Should().BePositive()).And.BeInAscendingOrder();
		html.Should().Contain("# Spec &lt;b&gt;bold&lt;/b&gt;").And.Contain("""<section class="drawer" id="job-42" """);
	}

	[Fact]
	public void Render_JobHistory_ListsEachMoveWithItsNote()
	{
		// Arrange
		Job job = Job.Start(42, "x").MoveTo(JobStage.Spec, 3, s_start, "accepted <low>").Value!;

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start, live: false);

		// Assert
		html.Should().Contain("Intake → Spec").And.Contain("accepted &lt;low&gt;");
	}

	[Fact]
	public void Render_Card_ShowsRoundCostAndElapsedTime()
	{
		// Arrange
		Job job = Moved(Job.Start(42, "x"), JobStage.Spec, JobStage.Build);
		DateTimeOffset now = job.History[0].At.AddMinutes(75);

		// Act
		string html =
			DashboardPage.Render(Repository, [Dashboard(job, Cost(42, ("workshop-builder", 1.25m)))], now, live: false);

		// Assert
		html.Should().Contain("#42 · round 1").And.Contain("""<span data-cost="42">$1.25</span>""")
			.And.Contain("""<span data-elapsed="42">1h15m</span>""");
	}

	[Fact]
	public void Render_FinishedJob_StopsItsClockAtTheLastMove()
	{
		// Arrange
		Job job = Moved(Job.Start(42, "x"), JobStage.Rejected);

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start.AddDays(3), live: false);

		// Assert
		html.Should().Contain("""<span data-elapsed="42">0m</span>""");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void Render_Live_RefreshesItselfOnlyWhenServed(bool live)
	{
		// Arrange

		// Act
		string html = DashboardPage.Render(Repository, [], s_start, live);

		// Assert
		html.Contains("http-equiv=\"refresh\"", StringComparison.Ordinal).Should().Be(live);
		html.Should().NotContain("<script");
	}

	[Fact]
	public void Render_Jobs_TotalsTheirCountsAndCosts()
	{
		// Arrange
		Job merged = Moved(Job.Start(1, "one"), JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review,
			JobStage.Approve, JobStage.Merged);
		Job escalated = Moved(Job.Start(2, "two"), JobStage.Spec, JobStage.Escalated);
		Job waiting = Moved(Job.Start(3, "three"), JobStage.NeedsInfo);

		// Act
		string html = DashboardPage.Render(
			Repository,
			[
				Dashboard(merged, Cost(1, ("workshop-builder", 1.5m))),
				Dashboard(escalated, Cost(2, ("workshop-spec-writer", 0.5m))),
				Dashboard(waiting),
			],
			s_start,
			live: false);

		// Assert
		html.Should().Contain("""<dd data-total="jobs">3</dd>""")
			.And.Contain("""<dd data-total="merged">1</dd>""")
			.And.Contain("""<dd data-total="waiting">2</dd>""")
			.And.Contain("""<dd data-total="cost">$2.00</dd>""")
			.And.Contain("""<dd data-total="average">$1.50</dd>""");
	}

	[Fact]
	public void Render_Costs_BarsEachRoleAcrossJobsLargestFirst()
	{
		// Arrange
		DashboardJob[] jobs =
		[
			Dashboard(Job.Start(1, "one"), Cost(1, ("workshop-builder", 3m), ("workshop-reviewer-code", 0.5m))),
			Dashboard(Job.Start(2, "two"), Cost(2, ("workshop-builder", 1m), ("workshop-spec-writer", 2m))),
		];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start, live: false);

		// Assert
		int builder = html.IndexOf("""data-role="builder" style="width: 100.0%" title="builder: $4.00""", StringComparison.Ordinal);
		int specWriter = html.IndexOf("""data-role="spec-writer" style="width: 50.0%" title="spec-writer: $2.00""", StringComparison.Ordinal);
		int reviewer = html.IndexOf("""data-role="reviewer-code" style="width: 12.5%" title="reviewer-code: $0.50""", StringComparison.Ordinal);
		builder.Should().BePositive();
		specWriter.Should().BeGreaterThan(builder);
		reviewer.Should().BeGreaterThan(specWriter);
	}

	[Fact]
	public void Render_Indicators_ShowAfterTheVerdictsInTheirTones()
	{
		// Arrange
		Job job = Reached(Job.Start(7, "x"), JobStage.Approve);
		JobIndicator[] indicators =
		[
			new("sync", "awaiting sync", IndicatorTone.Waiting),
			new("approval", "manual approved", IndicatorTone.Done),
			new("checks", "checks failed", IndicatorTone.Failed),
		];

		// Act
		string html = DashboardPage.Render(
			Repository,
			[Dashboard(job, answers: [new("gate", "gate", "pass")], indicators: indicators)],
			s_start,
			live: false);

		// Assert
		html.Should().Contain(
			"""<span class="chips"><span class="chip good" data-verdict="gate">gate pass</span>"""
			+ """<span class="chip warn" data-indicator="sync">awaiting sync</span>"""
			+ """<span class="chip good" data-indicator="approval">manual approved</span>"""
			+ """<span class="chip stop" data-indicator="checks">checks failed</span></span>""");
	}

	[Fact]
	public void Render_StageIndicators_ShowInTheirTonesWithTheirKeys()
	{
		// Arrange
		Job build = Moved(Job.Start(7, "x"), JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Build);
		Job gate = Reached(Job.Start(8, "y"), JobStage.Gate);
		JobIndicator[] built = [new("round", "round 2", IndicatorTone.Waiting), new("built", "built", IndicatorTone.Done)];
		JobIndicator[] failed = [new("gate", "gate failed: Gate.LongLine", IndicatorTone.Failed)];

		// Act
		string html = DashboardPage.Render(
			Repository,
			[Dashboard(build, indicators: built), Dashboard(gate, indicators: failed)],
			s_start,
			live: false);

		// Assert
		html.Split('\n').Should().Contain(
			"""<span class="chips"><span class="chip warn" data-indicator="round">round 2</span>"""
			+ """<span class="chip good" data-indicator="built">built</span></span>""");
		html.Should().Contain(
			"""<span class="chip stop" data-indicator="gate">gate failed: Gate.LongLine</span>""");
	}

	[Fact]
	public void Render_JobWithoutIndicators_ShowsNone()
	{
		// Arrange
		Job job = Reached(Job.Start(7, "x"), JobStage.Review);

		// Act
		string html = DashboardPage.Render(Repository, [Dashboard(job)], s_start, live: false);

		// Assert
		html.Should().NotContain("data-indicator=");
	}

	[Fact]
	public void Render_NoJobs_SaysSo()
	{
		// Arrange

		// Act
		string html = DashboardPage.Render(Repository, [], s_start, live: false);

		// Assert
		html.Should().Contain("No jobs yet").And.Contain("""<dd data-total="average">—</dd>""");
	}

	[Fact]
	public void Render_Done_ListsTheLatestFinishedFirstAndTiesByIssue()
	{
		// Arrange
		DashboardJob[] jobs = [Finished(1, 30), Finished(9, 10), Finished(5, 20), Finished(6, 20)];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: false);

		// Assert
		Cards(Column(html, "done")).Should().Equal(1, 6, 5, 9);
	}

	[Theory]
	[InlineData(1, 25, 16, "1–10 of 25", null, 2)]
	[InlineData(2, 15, 6, "11–20 of 25", 1, 3)]
	[InlineData(3, 5, 1, "21–25 of 25", 2, null)]
	public void Render_DonePage_ShowsItsTenWithNewerAndOlderLinks(
		int page, int newest, int oldest, string range, int? newer, int? older)
	{
		// Arrange
		DashboardJob[] jobs = [.. FinishedJobs(25)];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true, donePage: page);

		// Assert
		string done = Column(html, "done");
		Cards(done).Should().Equal(Enumerable.Range(oldest, newest - oldest + 1).Reverse());
		done.Should().Contain($"""<span class="range">{range}</span>""").And.Contain("""<span class="count">25</span>""");
		Link(done, "newer").Should().Be(newer is null ? null : $"?done={newer}");
		Link(done, "older").Should().Be(older is null ? null : $"?done={older}");
	}

	[Theory]
	[InlineData(0, 1)]
	[InlineData(-4, 1)]
	[InlineData(4, 3)]
	[InlineData(int.MaxValue, 3)]
	public void Render_DonePageOutOfRange_ShowsTheNearestPage(int asked, int shown)
	{
		// Arrange
		DashboardJob[] jobs = [.. FinishedJobs(25)];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true, donePage: asked);

		// Assert
		string expected = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true, donePage: shown);
		html.Should().Be(expected);
	}

	[Fact]
	public void Render_TenOrFewerDone_HasNoPager()
	{
		// Arrange
		DashboardJob[] jobs = [.. FinishedJobs(10)];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true);

		// Assert
		Cards(Column(html, "done")).Should().HaveCount(10);
		html.Should().NotContain("data-pager").And.NotContain("data-more");
	}

	[Fact]
	public void Render_AnyDonePage_CountsEveryJobInTheTotalsAndCosts()
	{
		// Arrange
		DashboardJob[] jobs =
		[
			.. FinishedJobs(25).Select(job => job with { Cost = Cost(job.Job.Issue, ("workshop-builder", 1m)) }),
			Dashboard(Reached(Job.Start(40, "Still building"), JobStage.Build)),
		];

		// Act
		string first = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true, donePage: 1);
		string last = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true, donePage: 3);

		// Assert
		Between(first, "<dl class=\"totals\">", "</dl>").Should().Be(Between(last, "<dl class=\"totals\">", "</dl>"))
			.And.Contain("""<dd data-total="jobs">26</dd>""").And.Contain("""<dd data-total="cost">$25.00</dd>""");
		Between(first, "<section class=\"costs\"", "</section>")
			.Should().Be(Between(last, "<section class=\"costs\"", "</section>"));
	}

	[Fact]
	public void Render_DonePage_RendersOnlyTheDrawersOfCardsShown()
	{
		// Arrange
		DashboardJob[] jobs = [.. FinishedJobs(25), Dashboard(Reached(Job.Start(40, "Still building"), JobStage.Build))];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: true, donePage: 2);

		// Assert
		html.Should().Contain("id=\"job-15\"").And.Contain("id=\"job-6\"").And.Contain("id=\"job-40\"")
			.And.NotContain("id=\"job-25\"").And.NotContain("id=\"job-5\"");
	}

	[Fact]
	public void Render_StaticPageWithMoreThanTenDone_SaysHowManyMoreAndHowToPage()
	{
		// Arrange
		DashboardJob[] jobs = [.. FinishedJobs(25)];

		// Act
		string html = DashboardPage.Render(Repository, jobs, s_start.AddDays(1), live: false);

		// Assert
		string done = Column(html, "done");
		Cards(done).Should().Equal(Enumerable.Range(16, 10).Reverse());
		done.Should().Contain("""<p class="more" data-more="15">and 15 more: """)
			.And.Contain("serve the dashboard (<code>dashboard.cs --serve</code>) to page through them</p>")
			.And.NotContain("?done=");
	}

	[Fact]
	public void Render_JobWithAPullRequest_ShowsItsNumberOnItsCardAsText()
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), JobStage.Review) with { PullRequest = 7 };

		// Act
		string html = DashboardPage.Render(
			Repository, [Dashboard(job)], s_start, live: false, gitHubRepository: "acme/auth0-management");

		// Assert
		string card = Between(html, """data-job="42" """, "</a>");
		card.Should().NotContain("<a");
		Between(card, """<span class="card-top">""", """<span class="feature">""").Should().Contain("PR #7");
	}

	[Theory]
	[InlineData("acme/auth0-management")]
	[InlineData(null)]
	public void Render_JobWithAPullRequest_ShowsItInItsPanelLinkedWhenTheRepositoryIsKnown(string? gitHubRepository)
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), JobStage.Review) with { PullRequest = 7 };

		// Act
		string html = DashboardPage.Render(
			Repository, [Dashboard(job)], s_start, live: false, gitHubRepository: gitHubRepository);

		// Assert
		string drawer = Between(html, """<section class="drawer" id="job-42" """, "</section>");
		drawer.Should().Contain("PR #7");
		if (gitHubRepository is null)
		{
			html.Should().NotContain("""href="https://github.com""");
			drawer.Should().NotContain("/pull/");
		}
		else
		{
			Match link = Regex.Match(drawer, "<a [^>]*href=\"(https://github\\.com/[^\"]*)\"[^>]*>([^<]*)</a>");
			link.Success.Should().BeTrue("the panel links the pull request");
			link.Groups[1].Value.Should().Be("https://github.com/acme/auth0-management/pull/7");
			link.Groups[2].Value.Should().Be("PR #7");
		}
	}

	[Fact]
	public void Render_JobWithoutAPullRequest_ShowsNoPullRequest()
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), JobStage.Review);

		// Act
		string html = DashboardPage.Render(
			Repository, [Dashboard(job)], s_start, live: false, gitHubRepository: "acme/auth0-management");

		// Assert
		html.Should().NotContain("PR #").And.NotContain("/pull/");
	}

	[Fact]
	public void Render_JobWithAPullRequest_ColoursThePanelsLinkFromTheTheme()
	{
		// Arrange
		Job job = Reached(Job.Start(42, "Add User search"), JobStage.Review) with { PullRequest = 7 };

		// Act
		string html = DashboardPage.Render(
			Repository, [Dashboard(job)], s_start, live: false, gitHubRepository: "acme/auth0-management");

		// Assert
		Between(Between(html, """<section class="drawer" id="job-42" """, "</section>"), "<a href=\"https://", ">")
			.Should().Contain("data-pull=\"7\"");
		string style = Between(html, "<style>", "</style>");
		Regex.IsMatch(style, @"(^|[\s,}])\.panel a\[data-pull\]\s*(,[^{]*)?\{[^}]*\bcolor:\s*var\(--active\)")
			.Should().BeTrue("the panel's pull request link takes the Theme's accent, not the browser's blue");
	}

	[Fact]
	public void Render_CardTop_WrapsWhenItsRowIsFull()
	{
		// Arrange

		// Act
		string html = DashboardPage.Render(Repository, [], s_start, live: false);

		// Assert
		Regex.IsMatch(Between(html, "<style>", "</style>"), @"\.card-top\s*\{[^}]*\bflex-wrap:\s*wrap")
			.Should().BeTrue("the card's top line holds the number, PR #<n>, the track and the flag");
	}

	[Fact]
	public void Render_CardNumber_TakesTheTextColourAtALargerSize()
	{
		// Arrange

		// Act
		string html = DashboardPage.Render(Repository, [], s_start, live: false);

		// Assert
		string rule = Regex.Match(Between(html, "<style>", "</style>"), @"\.card-top \.num\s*\{([^}]*)\}").Groups[1].Value;
		rule.Should().Contain("color: var(--text)", "the card's number reads at a glance, not in the muted grey");
		rule.Should().Contain("font-size: 0.875rem", "the card's number is a size up from the 0.75rem meta line");
	}

	// Each job finishes a minute after the one before, so the highest issue finished last.
	private static IEnumerable<DashboardJob> FinishedJobs(int count)
	{
		return Enumerable.Range(1, count).Select(issue => Finished(issue, issue));
	}

	private static DashboardJob Finished(int issue, int minutes)
	{
		Job job = Job.Start(issue, $"Job {issue}").MoveTo(JobStage.Rejected, 3, s_start.AddMinutes(minutes), null).Value!;
		return Dashboard(job);
	}

	private static int[] Cards(string column)
	{
		return
		[
			.. Regex.Matches(column, "data-job=\"(\\d+)\"")
				.Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)),
		];
	}

	private static string? Link(string column, string rel)
	{
		Match link =
			Regex.Match(column, $"<a href=\"([^\"]*)\" data-page=\"{rel}\">");
		return link.Success ? link.Groups[1].Value : null;
	}

	private static string Between(string html, string start, string end)
	{
		int from = html.IndexOf(start, StringComparison.Ordinal);
		from.Should().BeGreaterThanOrEqualTo(0, $"the page has {start}");
		return html[from..html.IndexOf(end, from, StringComparison.Ordinal)];
	}

	private static DashboardJob Dashboard(
		Job job, JobCost? cost = null, IReadOnlyList<JobFile>? files = null, IReadOnlyList<JobAnswer>? answers = null,
		IReadOnlyList<string>? risks = null, IReadOnlyList<JobIndicator>? indicators = null)
	{
		return new DashboardJob(job, cost, files ?? [], answers ?? [], risks ?? [], indicators ?? []);
	}

	// The column's markup, from its opening tag to the next column's.
	private static string Column(string html, string column)
	{
		int start = html.IndexOf($"""data-column="{column}" """, StringComparison.Ordinal);
		start.Should().BePositive($"the page has a {column} column");
		int end = html.IndexOf("data-column=", start + 1, StringComparison.Ordinal);
		return end < 0 ? html[start..] : html[start..end];
	}

	// The job moved along the usual path to the stage.
	private static Job Reached(Job job, JobStage stage)
	{
		JobStage[] path = stage switch
		{
			JobStage.NeedsInfo or JobStage.Rejected => [stage],
			JobStage.Spec => [JobStage.Spec],
			JobStage.Escalated => [JobStage.Spec, JobStage.Escalated],
			_ => [.. s_happyPath.TakeWhile(step => step != stage), stage],
		};
		return Moved(job, path);
	}

	private static Job Moved(Job job, params JobStage[] stages)
	{
		DateTimeOffset at = s_start;
		foreach (JobStage stage in stages)
		{
			at = at.AddMinutes(5);
			job = job.MoveTo(stage, 3, at, null).Value!;
		}

		return job;
	}

	private static JobCost Cost(int issue, params (string Agent, decimal Usd)[] runs)
	{
		AgentRunCost[] costs = [.. runs.Select(run => new AgentRunCost(run.Agent, $"#{issue} x", 0, 0, run.Usd))];
		return new JobCost(issue, costs.Sum(run => run.Usd), costs, []);
	}
}
