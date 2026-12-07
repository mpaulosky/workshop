using System.Net;
using System.Net.Sockets;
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
		(await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken)).Should().Contain("Add User search")
			.And.Contain("""<span data-cost="42">$1.25</span>""");
		_output.ToString().Should().Contain($"DASHBOARD {page}");
	}

	[Fact]
	public async Task LoadAsync_JobFolder_ReadsItsAnswersButNotTheDiffLogShotsOrJobFile()
	{
		// Arrange
		new JobStore(Jobs).Save(Job.Start(42, "Add User search"));
		string folder = Path.Combine(Jobs, "42");
		CancellationToken token = TestContext.Current.CancellationToken;
		await File.WriteAllTextAsync(Path.Combine(folder, "spec.md"), "# Spec", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "gate.json"), "{}", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "review.diff"), "diff", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "gate.log"), "log", token);
		Directory.CreateDirectory(Path.Combine(folder, "shots"));
		await File.WriteAllTextAsync(Path.Combine(folder, "shots", "home.json"), "{}", token);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error);

		// Act
		IReadOnlyList<DashboardJob> jobs = await cli.LoadAsync(token);

		// Assert
		jobs.Should().ContainSingle().Which.Files.Select(file => file.Name).Should().BeEquivalentTo("gate.json", "spec.md");
		jobs[0].Files.Single(file => file.Name == "spec.md").Text.Should().Be("# Spec");
	}

	[Fact]
	public async Task LoadAsync_UnreadableCost_LeavesTheJobWithoutOne()
	{
		// Arrange
		new JobStore(Jobs).Save(Job.Start(42, "Add User search"));
		await File.WriteAllTextAsync(Path.Combine(Jobs, "42", "cost.json"), "not json", TestContext.Current.CancellationToken);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error);

		// Act
		IReadOnlyList<DashboardJob> jobs = await cli.LoadAsync(TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().ContainSingle().Which.Cost.Should().BeNull();
	}

	[Theory]
	[InlineData("42")]
	[InlineData("--serve", "0")]
	[InlineData("--serve", "70000")]
	[InlineData("--serve", "port")]
	[InlineData("--serve", "5090", "extra")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error);

		// Act
		int exitCode = await cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: dashboard [--serve [port]]");
	}

	[Fact]
	public async Task RunAsync_Serve_AnswersTheRootWithAFreshLivePageUntilStopped()
	{
		// Arrange
		int port = FreePort();
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", port.ToString(System.Globalization.CultureInfo.InvariantCulture)], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
		new JobStore(Jobs).Save(Job.Start(42, "Added after the server started"));

		// Act
		string page = await client.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		using HttpResponseMessage missing = await client.GetAsync(new Uri("/jobs/42/job.json", UriKind.Relative), TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		int exitCode = await serving;

		// Assert
		page.Should().Contain("Added after the server started").And.Contain("http-equiv=\"refresh\"");
		missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
		exitCode.Should().Be(0);
		_output.ToString().Should().Contain($"SERVING http://127.0.0.1:{port}/");
	}

	private static int FreePort()
	{
		using TcpListener listener = new(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}
}
