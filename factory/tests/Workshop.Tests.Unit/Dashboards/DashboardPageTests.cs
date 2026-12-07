using Workshop.Costs;
using Workshop.Dashboards;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardPageTests
{
	private static readonly DateTimeOffset s_start = new(2026, 12, 7, 1, 0, 0, TimeSpan.Zero);

	[Fact]
	public void Render_IssueTitle_IsEncodedBecauseSomeoneElseWroteIt()
	{
		// Arrange
		Job job = Job.Start(7, """<script>alert("x")</script> & co""");

		// Act
		string html = DashboardPage.Render([job], new Dictionary<int, JobCost>(), s_start);

		// Assert
		html.Should().Contain("&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt; &amp; co").And.NotContain("<script>");
	}

	[Fact]
	public void Render_Jobs_TotalsTheirCountsAndCosts()
	{
		// Arrange
		Job merged = Moved(Job.Start(1, "one"), JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review,
			JobStage.Approve, JobStage.Merged);
		Job escalated = Moved(Job.Start(2, "two"), JobStage.Spec, JobStage.Escalated);
		Job waiting = Moved(Job.Start(3, "three"), JobStage.NeedsInfo);
		Dictionary<int, JobCost> costs = new()
		{
			[1] = Cost(1, ("workshop-builder", 1.5m)),
			[2] = Cost(2, ("workshop-spec-writer", 0.5m)),
		};

		// Act
		string html = DashboardPage.Render([merged, escalated, waiting], costs, s_start);

		// Assert
		html.Should().Contain("""<dd data-total="jobs">3</dd>""")
			.And.Contain("""<dd data-total="merged">1</dd>""")
			.And.Contain("""<dd data-total="waiting">2</dd>""")
			.And.Contain("""<dd data-total="cost">$2.00</dd>""")
			.And.Contain("""<dd data-total="average">$1.50</dd>""");
	}

	[Fact]
	public void Render_JobWithoutCost_ShowsNoneYet()
	{
		// Arrange
		Job priced = Job.Start(1, "one");
		Job unpriced = Job.Start(2, "two");

		// Act
		string html = DashboardPage.Render([priced, unpriced], new Dictionary<int, JobCost> { [1] = Cost(1, ("workshop-builder", 0.25m)) }, s_start);

		// Assert
		html.Should().Contain("""<td data-cost="1">$0.25</td>""").And.Contain("""<td data-cost="2">—</td>""");
	}

	[Fact]
	public void Render_Costs_BarsEachRoleAcrossJobsLargestFirst()
	{
		// Arrange
		Dictionary<int, JobCost> costs = new()
		{
			[1] = Cost(1, ("workshop-builder", 3m), ("workshop-reviewer-code", 0.5m)),
			[2] = Cost(2, ("workshop-builder", 1m), ("workshop-spec-writer", 2m)),
		};

		// Act
		string html = DashboardPage.Render([Job.Start(1, "one"), Job.Start(2, "two")], costs, s_start);

		// Assert
		int builder = html.IndexOf("""data-role="builder" style="width: 100.0%" title="builder: $4.00""", StringComparison.Ordinal);
		int specWriter = html.IndexOf("""data-role="spec-writer" style="width: 50.0%" title="spec-writer: $2.00""", StringComparison.Ordinal);
		int reviewer = html.IndexOf("""data-role="reviewer-code" style="width: 12.5%" title="reviewer-code: $0.50""", StringComparison.Ordinal);
		builder.Should().BePositive();
		specWriter.Should().BeGreaterThan(builder);
		reviewer.Should().BeGreaterThan(specWriter);
	}

	[Fact]
	public void Render_NoJobs_SaysSo()
	{
		// Arrange

		// Act
		string html = DashboardPage.Render([], new Dictionary<int, JobCost>(), s_start);

		// Assert
		html.Should().Contain("No jobs yet").And.Contain("""<dd data-total="average">—</dd>""");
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
