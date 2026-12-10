// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Workshop.Costs;
using Workshop.Dashboards;
using Workshop.Gates;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

// Runs alone. These tests pick a free port and then serve on it, and a process another test is starting holds a copy of
// every open socket until its program takes over, so a port that was just free can still be taken.
[Collection(typeof(NeedsAFreePort))]
public sealed class DashboardCliTests : IDisposable
{
	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly IBrowserLauncher _browser = Substitute.For<IBrowserLauncher>();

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
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		await File.WriteAllTextAsync(
			Path.Combine(Jobs, "42", "cost.json"),
			JsonSerializer.Serialize(
				new JobCost(42, 1.25m, [new AgentRunCost("workshop-builder", "#42 builder", 1, 1, 1.25m)], []),
				WorkshopJson.Default.JobCost),
			TestContext.Current.CancellationToken);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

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
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		string folder = Path.Combine(Jobs, "42");
		CancellationToken token = TestContext.Current.CancellationToken;
		await File.WriteAllTextAsync(Path.Combine(folder, "spec.md"), "# Spec", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "gate.json"), "{}", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "review.diff"), "diff", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "gate.log"), "log", token);
		Directory.CreateDirectory(Path.Combine(folder, "shots"));
		await File.WriteAllTextAsync(Path.Combine(folder, "shots", "home.json"), "{}", token);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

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
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		await File.WriteAllTextAsync(Path.Combine(Jobs, "42", "cost.json"), "not json", TestContext.Current.CancellationToken);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		IReadOnlyList<DashboardJob> jobs = await cli.LoadAsync(TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().ContainSingle().Which.Cost.Should().BeNull();
		jobs[0].Answers.Should().Equal(new JobAnswer("cost", "cost", null));
	}

	[Fact]
	public async Task LoadAsync_Answers_ReadsTheGateEachReviewerAndTheApproverInPipelineOrder()
	{
		// Arrange
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		string folder = Path.Combine(Jobs, "42");
		CancellationToken token = TestContext.Current.CancellationToken;
		await File.WriteAllTextAsync(Path.Combine(folder, "approval.json"), """{ "decision": "approve" }""", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "review-security.json"), """{ "verdict": "changes" }""", token);
		await File.WriteAllTextAsync(Path.Combine(folder, "review-code.json"), "not json", token);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "gate.json"),
			JsonSerializer.Serialize(new GateReport(42, "abc123", true, FixedTime.Noon, []), WorkshopJson.Default.GateReport),
			token);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		IReadOnlyList<DashboardJob> jobs = await cli.LoadAsync(token);

		// Assert
		jobs.Should().ContainSingle().Which.Answers.Should().Equal(
			new JobAnswer("gate", "gate", "pass"),
			new JobAnswer("review-code", "code", null),
			new JobAnswer("review-security", "security", "changes"),
			new JobAnswer("approval", "approver", "approve"));
	}

	[Fact]
	public async Task LoadAsync_UnreadableGate_IsAnAnswerWithoutAVerdict()
	{
		// Arrange
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		await File.WriteAllTextAsync(Path.Combine(Jobs, "42", "gate.json"), "not json", TestContext.Current.CancellationToken);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		IReadOnlyList<DashboardJob> jobs = await cli.LoadAsync(TestContext.Current.CancellationToken);

		// Assert
		jobs.Should().ContainSingle().Which.Answers.Should().Equal(new JobAnswer("gate", "gate", null));
	}

	[Theory]
	[InlineData("42")]
	[InlineData("--serve", "0")]
	[InlineData("--serve", "70000")]
	[InlineData("--serve", "port")]
	[InlineData("--serve", "5090", "extra")]
	[InlineData("--serve", "--open", "--open")]
	[InlineData("--serve", "5090", "5091")]
	[InlineData("--serve", "5090", "--open", "extra")]
	public async Task RunAsync_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		int exitCode = await cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: dashboard [--serve [port] [--open]]");
	}

	[Fact]
	public async Task RunAsync_Serve_AnswersTheRootWithAFreshLivePageUntilStopped()
	{
		// Arrange
		int port = FreePort();
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", port.ToString(System.Globalization.CultureInfo.InvariantCulture)], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Added after the server started"));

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
		_browser.DidNotReceiveWithAnyArgs().Open(default!);
	}

	[Theory]
	[InlineData(true, "OPENED")]
	[InlineData(false, "no browser to open here")]
	public async Task RunAsync_ServeOpen_OpensThePageInTheBrowserAndKeepsServing(bool launched, string said)
	{
		// Arrange
		int port = FreePort();
		Uri address = new($"http://127.0.0.1:{port}/");
		TaskCompletionSource opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
		_browser.Open(address).Returns(_ =>
		{
			opened.TrySetResult();
			return launched;
		});
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", "--open", port.ToString(System.Globalization.CultureInfo.InvariantCulture)], stop.Token);
		using HttpClient client = new() { BaseAddress = address };

		// Act
		await opened.Task.WaitAsync(TestContext.Current.CancellationToken);
		string page = await client.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		int exitCode = await serving;

		// Assert
		page.Should().Contain("http-equiv=\"refresh\"");
		exitCode.Should().Be(0);
		(_output.ToString() + _error.ToString()).Should().Contain(said);
	}

	[Fact]
	public async Task RunAsync_ServeStoppedWithItsPortAlreadyTakenAgain_ExitsZero()
	{
		// Arrange
		int port = FreePort();
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		using TcpListener next = new(IPAddress.Loopback, port);
		// Stops the server, then takes its port before the command returns, as any other process could.
		_browser.Open(new Uri($"http://127.0.0.1:{port}/")).Returns(_ =>
		{
			stop.Cancel();
			// The socket can take a moment to be released after the server stops.
			SpinWait.SpinUntil(() => TryStart(next), TimeSpan.FromSeconds(10));
			return true;
		});
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		int exitCode = await cli.RunAsync(["--serve", "--open", port.ToString(System.Globalization.CultureInfo.InvariantCulture)], stop.Token);

		// Assert
		next.Server.IsBound.Should().BeTrue("the test only proves something while it holds the port");
		exitCode.Should().Be(0);
	}

	[Fact]
	public async Task RunAsync_ServeOpenOnATakenPort_OpensTheRunningDashboardAndExitsZero()
	{
		// Arrange
		int port = FreePort();
		using HttpListener taken = new();
		taken.Prefixes.Add($"http://127.0.0.1:{port}/");
		taken.Start();
		_browser.Open(Arg.Any<Uri>()).Returns(true);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		int exitCode = await cli.RunAsync(
			["--serve", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--open"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_browser.Received(1).Open(new Uri($"http://127.0.0.1:{port}/"));
		_output.ToString().Should().Contain($"ALREADY SERVING http://127.0.0.1:{port}/");
	}

	[Fact]
	public async Task RunAsync_ServeOnATakenPortWithoutOpen_ExitsOneWithoutABrowser()
	{
		// Arrange
		int port = FreePort();
		using HttpListener taken = new();
		taken.Prefixes.Add($"http://127.0.0.1:{port}/");
		taken.Start();
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		int exitCode = await cli.RunAsync(
			["--serve", port.ToString(System.Globalization.CultureInfo.InvariantCulture)], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_browser.DidNotReceiveWithAnyArgs().Open(default!);
		_error.ToString().Should().Contain($"can't serve http://127.0.0.1:{port}/");
	}

	[Theory]
	[InlineData(true, 0, false)]
	[InlineData(true, 90, false)]
	[InlineData(true, 91, true)]
	[InlineData(false, 0, true)]
	public async Task RunAsync_ServeOpenOnARunningDashboard_OpensATabOnlyWhenNoneLoadedThePageLately(
		bool loaded, int secondsLater, bool opens)
	{
		// Arrange
		int port = FreePort();
		string portArgument = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
		Uri address = new($"http://127.0.0.1:{port}/");
		MovableTime time = new();
		DashboardCli first = new(_root.Path, time, TextWriter.Null, _error, Substitute.For<IBrowserLauncher>());
		using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = first.RunAsync(["--serve", portArgument], stop.Token);
		using HttpClient tab = new() { BaseAddress = address };
		if (loaded)
		{
			await tab.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		}

		time.Now = time.Now.AddSeconds(secondsLater);
		_browser.Open(address).Returns(true);
		DashboardCli second = new(_root.Path, time, _output, _error, _browser);

		// Act
		int exitCode = await second.RunAsync(["--serve", portArgument, "--open"], TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		exitCode.Should().Be(0);
		_browser.Received(opens ? 1 : 0).Open(address);
		_output.ToString().Should().Contain(opens ? $"OPENED {address}" : $"ALREADY OPEN {address}");
	}

	[Fact]
	public async Task RunAsync_ServeOpenOnADashboardWithoutViewing_OpensATabAndExitsZero()
	{
		// Arrange
		int port = FreePort();
		Uri address = new($"http://127.0.0.1:{port}/");
		using HttpListener older = new();
		older.Prefixes.Add(address.AbsoluteUri);
		older.Start();
		// Answers as a dashboard from before /viewing does: 404.
		async Task<string?> AnswerNotFoundAsync()
		{
			HttpListenerContext context = await older.GetContextAsync();
			context.Response.StatusCode = (int)HttpStatusCode.NotFound;
			context.Response.Close();
			return context.Request.Url?.AbsolutePath;
		}

		Task<string?> answered = AnswerNotFoundAsync();
		_browser.Open(address).Returns(true);
		DashboardCli cli = new(_root.Path, new FixedTime(FixedTime.Noon), _output, _error, _browser);

		// Act
		int exitCode = await cli.RunAsync(
			["--serve", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--open"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await answered.WaitAsync(TestContext.Current.CancellationToken)).Should().Be("/viewing");
		_browser.Received(1).Open(address);
	}

	private static bool TryStart(TcpListener listener)
	{
		try
		{
			listener.Start();
			return true;
		}
		catch (SocketException)
		{
			return false;
		}
	}

	private static int FreePort()
	{
		using TcpListener listener = new(IPAddress.Loopback, 0);
		listener.Start();
		return ((IPEndPoint)listener.LocalEndpoint).Port;
	}

	private sealed class MovableTime : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = FixedTime.Noon;

		public override DateTimeOffset GetUtcNow() => Now;
	}
}
