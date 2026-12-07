using System.Text.Json;

using Workshop.Costs;
using Workshop.Dashboards;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardCliTests : IDisposable
{
	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();

	private string Jobs => Path.Combine(_root.Path, "factory", "jobs");

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
	}

	[Fact]
	public async Task RunAsync_JobsAndCosts_WritesThePage()
	{
		// Arrange
		new JobStore(Jobs).Save(Job.Start(42, "Add User search"));
		await File.WriteAllTextAsync(
			Path.Combine(Jobs, "42", "cost.json"),
			JsonSerializer.Serialize(
				new JobCost(42, 1.25m, [new AgentRunCost("workshop-builder", "#42 builder", 1, 1, 1.25m)], []),
				WorkshopJson.Default.JobCost),
			TestContext.Current.CancellationToken);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		string page = Path.Combine(Jobs, "dashboard.html");
		(await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken)).Should().Contain("Add User search").And.Contain("""<td data-cost="42">$1.25</td>""");
		_output.ToString().Should().Contain($"DASHBOARD {page}");
	}

	[Fact]
	public async Task RunAsync_Arguments_PrintsUsageAndExitsTwo()
	{
		// Arrange
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error);

		// Act
		int exitCode = await cli.RunAsync(["42"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: dashboard");
	}
}
