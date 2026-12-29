// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using Workshop.Config;
using Workshop.Costs;
using Workshop.Dashboards;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Tests.Unit.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

// Runs alone. These tests pick a free port and then serve on it, and a process another test is starting holds a copy of
// every open socket until its program takes over, so a port that was just free can still be taken.
[Collection(typeof(NeedsAFreePort))]
public sealed class DashboardCliTests : IDisposable
{
	private const string Repository = "Auth0-Management";

	// More than the socket buffers of both ends hold, so a client that sends it whole waits for the server to read it.
	private const int LargeBody = 32 * 1024 * 1024;

	// Ends a chunked body.
	private static ReadOnlySpan<byte> LastChunk => "0\r\n\r\n"u8;

	// Turns a hang into a failure: long enough that a slow machine doesn't reach it.
	private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly IBrowserLauncher _browser = Substitute.For<IBrowserLauncher>();

	// The dashboard under test: this repository's, writing to the test's output and error.
	private DashboardCli Cli(int port)
	{
		return new DashboardCli(
			new JobFolders(_root.Path), Repository, port, new FixedTime(FixedTime.Noon), _output, _error, _browser);
	}

	// A dashboard already serving the port, whose own output the test doesn't read.
	private DashboardCli Holder(string repository, int port)
	{
		return new DashboardCli(
			new JobFolders(_root.Path), repository, port, new FixedTime(FixedTime.Noon), TextWriter.Null, TextWriter.Null,
			Substitute.For<IBrowserLauncher>());
	}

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
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		string page = Path.Combine(Jobs, "dashboard.html");
		(await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken)).Should().Contain("Add User search")
			.And.Contain("""<span data-cost="42">$1.25</span>""");
		_output.ToString().Should().Contain($"DASHBOARD {page}");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task RunAsync_LinkAtThePagesName_ReplacesTheLinkAndLeavesItsTarget(bool targetExists)
	{
		// Arrange
		JobFolder folder = new JobFolders(_root.Path).For(42);
		folder.WriteJob(Job.Start(42, "Add User search"));
		folder.WriteCost(new JobCost(42, 1.25m, [new AgentRunCost("workshop-builder", "#42 builder", 1, 1, 1.25m)], []));
		string page = Path.Combine(Jobs, "dashboard.html");
		PlantedLink link = new(page, Path.Combine(_root.Path, "other.txt"), targetExists);
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		link.ShouldBeReplacedAndItsTargetLeft();
		(await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken))
			.Should().Contain("""<span data-cost="42">$1.25</span>""");
	}

	[Theory]
	[InlineData("factory", true)]
	[InlineData("factory/jobs", true)]
	[InlineData("factory/jobs", false)]
	public async Task RunAsync_LinkedFolderAboveThePage_ExitsOneAndWritesNothing(string linked, bool targetExists)
	{
		// Arrange
		if (targetExists)
		{
			new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		}

		string folder = Path.Combine(_root.Path, linked);
		LinkedFolder link = new(folder, Path.Combine(_root.Path, "elsewhere"), targetExists);
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().StartWith($"dashboard: {folder} is a link, ");
		_output.ToString().Should().BeEmpty();
		link.ShouldBeLeftWithItsTarget();
	}

	[Fact]
	public async Task RunAsync_AlreadyCancelled_LeavesTheEarlierPage()
	{
		// Arrange
		Directory.CreateDirectory(Jobs);
		string page = Path.Combine(Jobs, "dashboard.html");
		await File.WriteAllTextAsync(page, "the earlier page", TestContext.Current.CancellationToken);
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		Func<Task> run = () => cli.RunAsync([], new CancellationToken(canceled: true));

		// Assert
		await run.Should().ThrowAsync<OperationCanceledException>();
		(await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken)).Should().Be("the earlier page");
		Directory.GetFileSystemEntries(Jobs).Should().Equal(page);
	}

	[Fact]
	public async Task RunAsync_ProbeGiven_ShowsTheSignalsOfAJobAtApprove()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search");
		JobStage[] stages = [JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review, JobStage.Approve];
		foreach (JobStage stage in stages)
		{
			job = job.MoveTo(stage, 3, FixedTime.Noon, null).Value!;
		}

		new JobFolders(_root.Path).For(42).WriteJob(job);
		IApproveProbe probe = Substitute.For<IApproveProbe>();
		probe.ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
			.Returns(new ApproveSignals(true, ChecksState.Pending));
		DashboardCli cli = new(
			new JobFolders(_root.Path), Repository, WorkshopConfig.DefaultDashboardPort, new FixedTime(FixedTime.Noon),
			_output,
			_error, _browser, probe);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(Path.Combine(Jobs, "dashboard.html"), TestContext.Current.CancellationToken))
			.Should().Contain("""<span class="chip good" data-indicator="sync">synced</span>""")
			.And.Contain("""<span class="chip warn" data-indicator="checks">awaiting checks</span>""");
	}

	[Fact]
	public async Task RunAsync_BuildProbeGiven_ShowsTheBuildSignalsOfAJobAtBuild()
	{
		// Arrange
		Job job = Job.Start(42, "Add User search");
		job = job.MoveTo(JobStage.Spec, 3, FixedTime.Noon, null).Value!;
		job = job.MoveTo(JobStage.Build, 3, FixedTime.Noon, null).Value!;
		new JobFolders(_root.Path).For(42).WriteJob(job);
		IBuildProbe probe = Substitute.For<IBuildProbe>();
		probe.ReadAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>()).Returns(new BuildSignals(true, true));
		DashboardCli cli = new(
			new JobFolders(_root.Path), Repository, WorkshopConfig.DefaultDashboardPort, new FixedTime(FixedTime.Noon),
			_output, _error, _browser, buildProbe: probe);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(Path.Combine(Jobs, "dashboard.html"), TestContext.Current.CancellationToken))
			.Should().Contain("""<span class="chip good" data-indicator="tests">tests</span>""")
			.And.Contain("""<span class="chip good" data-indicator="code">code</span>""");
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
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: dashboard [--serve [port] [--open]]");
	}

	[Fact]
	public async Task RunAsync_ServeDonePage_AnswersThatPageOfTheDoneColumn()
	{
		// Arrange
		int port = FreePort();
		for (int issue = 1; issue <= 12; issue++)
		{
			Job job = Job.Start(issue, $"Finished {issue}")
				.MoveTo(JobStage.Rejected, 3, FixedTime.Noon.AddMinutes(issue), null).Value!;
			new JobFolders(_root.Path).For(issue).WriteJob(job);
		}

		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", port.ToString(CultureInfo.InvariantCulture)], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

		// Act
		string page =
			await client.GetStringAsync(new Uri("/?done=2", UriKind.Relative), TestContext.Current.CancellationToken);
		using HttpResponseMessage missing =
			await client.GetAsync(new Uri("/older?done=2", UriKind.Relative), TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		page.Should().Contain("Finished 2").And.Contain("Finished 1").And.Contain("11–12 of 12")
			.And.NotContain("Finished 3<");
		missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
	}

	[Theory]
	[InlineData("POST")]
	[InlineData("PUT")]
	[InlineData("DELETE")]
	public async Task RunAsync_ServeAMethodThatIsntARead_IsRefusedAndChangesNothing(string method)
	{
		// Arrange
		int port = FreePort();
		JobFolder folder = new JobFolders(_root.Path).For(42);
		folder.WriteJob(new Job(42, "Add User search", JobStage.Escalated, 1, []));
		folder.WriteQuestion(new JobQuestion("Merge it now?", [new QuestionOption("Go ahead", "go ahead")], 0, "Green."));
		string[] files = [Path.Combine(folder.Path, "question.json"), Path.Combine(folder.Path, "job.json")];
		byte[][] before = [.. files.Select(File.ReadAllBytes)];
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", port.ToString(CultureInfo.InvariantCulture)], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
		List<(string Path, HttpStatusCode Status, string Allow)> answers = [];

		// Act
		foreach (string path in new[] { "/", "/viewing", "/ask", "/jobs/42/question.json" })
		{
			using HttpRequestMessage request = new(new HttpMethod(method), new Uri(path, UriKind.Relative));
			if (method != "DELETE")
			{
				request.Content = new StringContent("""{ "answer": "go ahead" }""");
			}

			using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
			answers.Add((path, response.StatusCode, string.Join(", ", response.Content.Headers.Allow)));
		}

		await stop.CancelAsync();
		await serving;

		// Assert
		answers.Should().Equal(
			("/", HttpStatusCode.MethodNotAllowed, "GET, HEAD"),
			("/viewing", HttpStatusCode.MethodNotAllowed, "GET, HEAD"),
			("/ask", HttpStatusCode.MethodNotAllowed, "GET, HEAD"),
			("/jobs/42/question.json", HttpStatusCode.MethodNotAllowed, "GET, HEAD"));
		files.Select(File.ReadAllBytes).Should().BeEquivalentTo(before, options => options.WithStrictOrdering());
	}

	[Fact]
	public async Task RunAsync_ServeHead_IsAnsweredAndTheServerKeepsServing()
	{
		// Arrange
		int port = FreePort();
		new JobFolders(_root.Path).For(42).WriteJob(Job.Start(42, "Add User search"));
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", port.ToString(CultureInfo.InvariantCulture)], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

		// Act
		using HttpRequestMessage request = new(HttpMethod.Head, new Uri("/", UriKind.Relative));
		using HttpResponseMessage head = await client.SendAsync(request, TestContext.Current.CancellationToken);
		using HttpResponseMessage get =
			await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		string page = await get.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		int exitCode = await serving;

		// Assert
		head.StatusCode.Should().Be(HttpStatusCode.OK);
		get.StatusCode.Should().Be(HttpStatusCode.OK);
		page.Should().Contain("Add User search").And.EndWith("</html>\n");
		exitCode.Should().Be(0);
		_error.ToString().Should().BeEmpty();
	}

	[Theory]
	[InlineData(null, 1)]
	[InlineData("", 1)]
	[InlineData("two", 1)]
	[InlineData("2", 2)]
	[InlineData("-3", 1)]
	[InlineData("99999999999", int.MaxValue)]
	public void DonePage_QueryValue_ReadsThePageAsked(string? value, int page)
	{
		// Act
		int read = DashboardCli.DonePage(value);

		// Assert
		read.Should().Be(page);
	}

	[Fact]
	public async Task RunAsync_Serve_AnswersTheRootWithAFreshLivePageUntilStopped()
	{
		// Arrange
		int port = FreePort();
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", port.ToString(CultureInfo.InvariantCulture)], stop.Token);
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
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve", "--open", port.ToString(CultureInfo.InvariantCulture)], stop.Token);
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
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		using TcpListener next = new(IPAddress.Loopback, port);
		// Stops the server, then takes its port before the command returns, as any other process could.
		_browser.Open(new Uri($"http://127.0.0.1:{port}/")).Returns(_ =>
		{
			stop.Cancel();
			// The socket can take a moment to be released after the server stops.
			SpinWait.SpinUntil(() => TryStart(next), TimeSpan.FromSeconds(10));
			return true;
		});
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync(["--serve", "--open", port.ToString(CultureInfo.InvariantCulture)], stop.Token);

		// Assert
		next.Server.IsBound.Should().BeTrue("the test only proves something while it holds the port");
		exitCode.Should().Be(0);
	}

	[Fact]
	public async Task RunAsync_ServeOnATakenPortWithoutOpen_ExitsOneWithoutABrowser()
	{
		// Arrange
		int port = FreePort();
		using HttpListener taken = new();
		taken.Prefixes.Add($"http://127.0.0.1:{port}/");
		taken.Start();
		DashboardCli cli = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync(
			["--serve", port.ToString(CultureInfo.InvariantCulture)], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_browser.DidNotReceiveWithAnyArgs().Open(default!);
		_error.ToString().Should().Contain($"can't serve http://127.0.0.1:{port}/");
	}

	[Fact]
	public async Task RunAsync_ServeOpenOnADashboardATabLoaded_LeavesTheTabAndExitsZero()
	{
		// Arrange
		int port = FreePort();
		string portArgument = port.ToString(CultureInfo.InvariantCulture);
		Uri address = new($"http://127.0.0.1:{port}/");
		DashboardCli first = Holder(Repository, WorkshopConfig.DefaultDashboardPort);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = first.RunAsync(["--serve", portArgument], stop.Token);
		using HttpClient tab = new() { BaseAddress = address };
		await tab.GetStringAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		DashboardCli second = Cli(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await second.RunAsync(["--serve", portArgument, "--open"], TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		exitCode.Should().Be(0);
		_browser.DidNotReceiveWithAnyArgs().Open(default!);
		_output.ToString().Should().Contain($"ALREADY OPEN {address}");
	}

	[Fact]
	public async Task RunAsync_ServeWithoutAPort_ServesOnItsConfiguredPortNamingItsRepository()
	{
		// Arrange
		int port = FreePort();
		DashboardCli cli = Cli(port);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve"], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

		// Act
		using HttpResponseMessage page =
			await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		int exitCode = await serving;

		// Assert
		page.StatusCode.Should().Be(HttpStatusCode.OK);
		page.Headers.GetValues("X-Workshop-Repository").Should().Equal("Auth0-Management");
		exitCode.Should().Be(0);
		_output.ToString().Should().Contain($"SERVING http://127.0.0.1:{port}/");
	}

	[Fact]
	public async Task RunAsync_ServeOpenOnThisRepositorysDashboard_OpensItAndExitsZero()
	{
		// Arrange
		int port = FreePort();
		string portArgument = port.ToString(CultureInfo.InvariantCulture);
		Uri address = new($"http://127.0.0.1:{port}/");
		DashboardCli first = Holder(Repository, port);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = first.RunAsync(["--serve"], stop.Token);
		using HttpClient probe = new() { BaseAddress = address };
		await probe.GetAsync(new Uri("/viewing", UriKind.Relative), TestContext.Current.CancellationToken);
		_browser.Open(address).Returns(true);
		DashboardCli second = Cli(port);

		// Act
		int exitCode = await second.RunAsync(["--serve", portArgument, "--open"], TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		exitCode.Should().Be(0);
		_browser.Received(1).Open(address);
		_output.ToString().Should().Contain($"ALREADY SERVING {address}");
	}

	[Fact]
	public async Task RunAsync_ServeOpenOnAnotherRepositorysDashboard_ExitsOneNamingItAndOpensNothing()
	{
		// Arrange
		int port = FreePort();
		Uri address = new($"http://127.0.0.1:{port}/");
		DashboardCli other = Holder("Articles", port);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = other.RunAsync(["--serve"], stop.Token);
		using HttpClient probe = new() { BaseAddress = address };
		await probe.GetAsync(new Uri("/viewing", UriKind.Relative), TestContext.Current.CancellationToken);
		DashboardCli cli = Cli(port);

		// Act
		int exitCode = await cli.RunAsync(["--serve", "--open"], TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		exitCode.Should().Be(1);
		_browser.DidNotReceiveWithAnyArgs().Open(default!);
		_error.ToString().Trim().Should().Be(
			$"dashboard: can't serve {address}: the Workshop board of Articles holds it. "
			+ "Give this repository its own dashboard.port in factory/config.json.");
	}

	[Fact]
	public async Task RunAsync_ServeOpenOnAPortThatNamesNoRepository_ExitsOneAndOpensNothing()
	{
		// Arrange
		int port = FreePort();
		Uri address = new($"http://127.0.0.1:{port}/");
		using HttpListener older = new();
		older.Prefixes.Add(address.AbsoluteUri);
		older.Start();
		// Answers as a dashboard from before the repository header does, or as any other server might: 404.
		async Task<string?> AnswerNotFoundAsync()
		{
			HttpListenerContext context = await older.GetContextAsync();
			context.Response.StatusCode = (int)HttpStatusCode.NotFound;
			context.Response.Close();
			return context.Request.Url?.AbsolutePath;
		}

		Task<string?> answered = AnswerNotFoundAsync();
		DashboardCli cli = Cli(port);

		// Act
		int exitCode = await cli.RunAsync(["--serve", "--open"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		(await answered.WaitAsync(TestContext.Current.CancellationToken)).Should().Be("/viewing");
		_browser.DidNotReceiveWithAnyArgs().Open(default!);
		_error.ToString().Trim().Should().Be(
			$"dashboard: can't serve {address}: something that isn't a Workshop board holds it. "
			+ "Set dashboard.port in factory/config.json, or pass --serve <port>.");
	}

	[Fact]
	public async Task RunAsync_GitHubRepositoryGiven_LinksThePullRequestOnTheWrittenPage()
	{
		// Arrange
		WithAPullRequest();
		DashboardCli cli = Linked(WorkshopConfig.DefaultDashboardPort);

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(Path.Combine(Jobs, "dashboard.html"), TestContext.Current.CancellationToken))
			.Should().Contain("href=\"https://github.com/acme/auth0-management/pull/7\"")
			.And.Contain("<title>Workshop · Auth0-Management</title>");
	}

	[Fact]
	public async Task RunAsync_ServeWithAGitHubRepository_LinksThePullRequestAndKeepsTheHeader()
	{
		// Arrange
		int port = FreePort();
		WithAPullRequest();
		DashboardCli cli = Linked(port);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve"], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

		// Act
		using HttpResponseMessage response =
			await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
		string page = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		response.StatusCode.Should().Be(HttpStatusCode.OK);
		page.Should().Contain("href=\"https://github.com/acme/auth0-management/pull/7\"");
		response.Headers.GetValues("X-Workshop-Repository").Should().Equal("Auth0-Management");
	}

	[Fact]
	public async Task RunAsync_StallSettingsGiven_ShowsTheStalledChipOnTheWrittenPage()
	{
		// Arrange
		JobFolders folders = new(_root.Path);
		folders.For(42).WriteJob(Job.Start(42, "Add User search"));
		File.SetLastWriteTimeUtc(Path.Combine(Jobs, "42", "job.json"), FixedTime.Noon.AddHours(-1).UtcDateTime);
		DashboardCli cli = new(
			folders, Repository, WorkshopConfig.DefaultDashboardPort, new FixedTime(FixedTime.Noon), _output, _error,
			_browser, stall: new StallSettings(MarginPercent: 20, FloorMinutes: 5));

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		(await File.ReadAllTextAsync(Path.Combine(Jobs, "dashboard.html"), TestContext.Current.CancellationToken))
			.Should().Contain("""<span class="chip warn" data-indicator="stalled">stalled?</span>""");
	}

	[Fact]
	public async Task RunAsync_WrittenAgainAfterALongerRun_ReadsTheStageLimitsAfresh()
	{
		// Arrange
		JobFolders folders = new(_root.Path);
		SaveAtBuild(folders, 42, "Add User search", FixedTime.Noon.AddMinutes(-10), null);
		DashboardCli cli = new(
			folders, Repository, WorkshopConfig.DefaultDashboardPort, new FixedTime(FixedTime.Noon), _output, _error,
			_browser, stall: new StallSettings(MarginPercent: 20, FloorMinutes: 5));
		const string Chip = """<span class="chip warn" data-indicator="stalled">stalled?</span>""";
		string page = Path.Combine(Jobs, "dashboard.html");
		await cli.RunAsync([], TestContext.Current.CancellationToken);
		string first = await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken);
		// Job 7's Build ran 60 minutes, so with a 20% margin the Build limit becomes 72 minutes.
		SaveAtBuild(folders, 7, "Fix sign-out", FixedTime.Noon.AddHours(-3), FixedTime.Noon.AddHours(-2));

		// Act
		int exitCode = await cli.RunAsync([], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		first.Should().Contain(Chip);
		(await File.ReadAllTextAsync(page, TestContext.Current.CancellationToken)).Should().NotContain(Chip);
	}

	[Fact]
	public async Task RunAsync_ServeViewingAfterAHeadThenAGet_CountsOnlyTheGetAsATab()
	{
		// Arrange
		int port = FreePort();
		DashboardCli cli = Cli(port);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve"], stop.Token);
		using HttpClient client = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
		Uri page = new("/", UriKind.Relative);
		Uri viewing = new("/viewing", UriKind.Relative);

		// Act
		using HttpRequestMessage head = new(HttpMethod.Head, page);
		using HttpResponseMessage headers = await client.SendAsync(head, TestContext.Current.CancellationToken);
		string afterTheHead = await client.GetStringAsync(viewing, TestContext.Current.CancellationToken);
		await client.GetStringAsync(page, TestContext.Current.CancellationToken);
		string afterTheGet = await client.GetStringAsync(viewing, TestContext.Current.CancellationToken);
		await stop.CancelAsync();
		await serving;

		// Assert
		headers.StatusCode.Should().Be(HttpStatusCode.OK);
		afterTheHead.Should().Be("no");
		afterTheGet.Should().Be("yes");
	}

	// Asks as an HTTP client does, over one connection until an answer says it closes. The server closes a connection
	// after a request with a body, so an answer that doesn't say so has the client send its next request into nothing.
	[Fact]
	public async Task RunAsync_ServeARefusedRequestWithABody_SendsItsWholeAnswer()
	{
		// Arrange
		int port = FreePort();
		DashboardCli cli = Cli(port);
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = cli.RunAsync(["--serve"], stop.Token);
		byte[] request = Encoding.ASCII.GetBytes(
			$"POST /ask HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 9\r\n\r\ngo ahead!");
		List<string> answers = [];

		// Act
		TcpClient? connection = null;
		try
		{
			for (int asked = 0; asked < 2; asked++)
			{
				if (connection is null)
				{
					connection = new TcpClient();
					await connection.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
				}

				string answer = await AskAsync(connection.GetStream(), request);
				answers.Add(answer);
				if (answer.Contains("\r\nConnection: close\r\n", StringComparison.OrdinalIgnoreCase))
				{
					connection.Dispose();
					connection = null;
				}
			}
		}
		finally
		{
			connection?.Dispose();
		}

		await stop.CancelAsync();
		await serving;

		// Assert
		answers.Should().HaveCount(2).And.OnlyContain(answer =>
			answer.StartsWith("HTTP/1.1 405 ") && answer.EndsWith("\r\n\r\nMethod not allowed"));
	}

	// Sends the request and gives the answer as far as it came: to the end of the refusal's text, or to where the server
	// closed the connection.
	private static async Task<string> AskAsync(NetworkStream stream, byte[] request)
	{
		StringBuilder answer = new();
		byte[] buffer = new byte[4096];
		try
		{
			await stream.WriteAsync(request, TestContext.Current.CancellationToken);
			int read;
			while (!answer.ToString().EndsWith("Method not allowed", StringComparison.Ordinal)
				&& (read = await stream.ReadAsync(buffer, TestContext.Current.CancellationToken)) > 0)
			{
				answer.Append(Encoding.ASCII.GetString(buffer, 0, read));
			}
		}
		catch (IOException)
		{
			// A closed connection refuses the write or the read, so what came is the answer.
		}

		return answer.ToString();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RunAsync_ServeARefusedRequestWithALargeBody_SendsItsWholeAnswer(bool chunked)
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = Timed(port, clock).RunAsync(["--serve"], stop.Token);
		using TcpClient client = await ConnectAsync(port);
		byte[] request = chunked ? LargeChunked(port) : LargeWithLength(port);

		// Act
		// The socket buffers hide a server that stops reading near the end, so the end is held back: until it's sent, no
		// answer may come. A server that reads to the end never answers here, however slow the machine.
		await SendAsync(client.GetStream(), request[..^LastChunk.Length]);
		bool answeredEarly = client.Client.Poll(TimeSpan.FromMilliseconds(250), SelectMode.SelectRead);
		string answer = await ExchangeAsync(client.GetStream(), request[^LastChunk.Length..]);
		await StopAsync(stop, serving);

		// Assert
		answeredEarly.Should().BeFalse("the body is read to its end");
		answer.Should().StartWith("HTTP/1.1 405 ")
			.And.Contain("\r\nAllow: GET, HEAD\r\n")
			.And.Contain("\r\nConnection: close\r\n")
			.And.EndWith("\r\n\r\nMethod not allowed");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RunAsync_ServeARefusedBodyThatDoesntEnd_AnswersTheNextRequestAtTheLimit(bool keepsSending)
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = Timed(port, clock).RunAsync(["--serve"], stop.Token);
		using TcpClient refused = await ConnectAsync(port);
		using EndlessBody body = new(refused.GetStream());
		using TcpClient next = await ConnectAsync(port);

		// Act
		await refused.GetStream().WriteAsync(
			keepsSending ? ChunkedHeaders(port) : StalledWithLength(port), TestContext.Current.CancellationToken);
		Task sending = keepsSending ? body.SendAsync() : Task.CompletedTask;
		bool limited = await clock.WaitForTimerAsync() && (!keepsSending || await body.WaitForLargeBodyAsync());
		await next.GetStream().WriteAsync(Get(port), TestContext.Current.CancellationToken);
		await clock.FireLatestAsync();
		string answer = await ReadToEndAsync(next.GetStream());
		await body.StopAsync();
		await sending;
		await StopAsync(stop, serving);

		// Assert
		limited.Should().BeTrue("reading a refused body has a limit");
		answer.Should().StartWith("HTTP/1.1 200 ");
		clock.Made.Should().Equal(TimeSpan.FromSeconds(1));
		clock.Rearmed.Should().Be(0);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RunAsync_ServeARefusedBodyThatStalls_SendsItsWholeAnswer(bool chunked)
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = Timed(port, clock).RunAsync(["--serve"], stop.Token);
		using TcpClient client = await ConnectAsync(port);

		// Act
		await client.GetStream().WriteAsync(
			chunked ? StalledChunk(port) : StalledWithLength(port), TestContext.Current.CancellationToken);
		bool limited = await clock.WaitForTimerAsync();
		await clock.FireLatestAsync();
		string answer = await ReadToEndAsync(client.GetStream());
		await StopAsync(stop, serving);

		// Assert
		limited.Should().BeTrue("reading a refused body has a limit");
		answer.Should().StartWith("HTTP/1.1 405 ").And.EndWith("\r\n\r\nMethod not allowed");
	}

	[Theory]
	[InlineData("closed")]
	[InlineData("reset")]
	[InlineData("malformed")]
	public async Task RunAsync_ServeARefusedBodyThatFails_KeepsServing(string failure)
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = Timed(port, clock).RunAsync(["--serve"], stop.Token);
		using TcpClient refused = await ConnectAsync(port);
		byte[] request = failure == "malformed"
			? [.. ChunkedHeaders(port), .. "zz\r\ngo ahead!"u8]
			: StalledWithLength(port);

		// Act
		await refused.GetStream().WriteAsync(request, TestContext.Current.CancellationToken);
		bool reading = await clock.WaitForTimerAsync();
		if (failure == "reset")
		{
			refused.LingerState = new LingerOption(true, 0);
		}

		if (failure != "malformed")
		{
			refused.Close();
		}

		using TcpClient next = await ConnectAsync(port);
		string answer = await ExchangeAsync(next.GetStream(), Get(port));
		int exitCode = await StopAsync(stop, serving);

		// Assert
		reading.Should().BeTrue("the body is read, up to its limit");
		answer.Should().StartWith("HTTP/1.1 200 ");
		exitCode.Should().Be(0);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RunAsync_ServeStoppedWhileReadingARefusedBody_ExitsZero(bool keepsSending)
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = Timed(port, clock).RunAsync(["--serve"], stop.Token);
		using TcpClient refused = await ConnectAsync(port);
		using EndlessBody body = new(refused.GetStream());

		// Act
		await refused.GetStream().WriteAsync(
			keepsSending ? ChunkedHeaders(port) : StalledWithLength(port), TestContext.Current.CancellationToken);
		Task sending = keepsSending ? body.SendAsync() : Task.CompletedTask;
		bool reading = await clock.WaitForTimerAsync() && (!keepsSending || await body.WaitForLargeBodyAsync());
		int exitCode = await StopAsync(stop, serving);
		await body.StopAsync();
		await sending;

		// Assert
		reading.Should().BeTrue("the stop has to come while the body is read");
		exitCode.Should().Be(0);
	}

	[Fact]
	public async Task RunAsync_ServeARefusedRequestAfterAnothersLimit_GetsItsOwnLimitAndAnswer()
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		Task<int> serving = Timed(port, clock).RunAsync(["--serve"], stop.Token);
		using TcpClient first = await ConnectAsync(port);
		await first.GetStream().WriteAsync(StalledWithLength(port), TestContext.Current.CancellationToken);
		bool limited = await clock.WaitForTimerAsync();
		await clock.FireLatestAsync();
		using TcpClient second = await ConnectAsync(port);

		// Act
		string answer = await ExchangeAsync(second.GetStream(), LargeWithLength(port));
		await StopAsync(stop, serving);

		// Assert
		limited.Should().BeTrue("reading a refused body has a limit");
		answer.Should().StartWith("HTTP/1.1 405 ").And.EndWith("\r\n\r\nMethod not allowed");
		clock.Made.Should().Equal(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
	}

	// These three ask the discard itself, with a body whose reads all complete at once: a real listener's reads mostly
	// wait, and closing it ends them, which hides a missing check between reads.
	[Fact]
	public async Task DiscardBodyAsync_LimitPassesWhileBytesAreAlwaysReady_StopsReading()
	{
		// Arrange
		using HandTime clock = new();
		using ReadyBody body = new(eventAt: 3, () =>
		{
			clock.FireLatest();
			return 1;
		});

		// Act
		await Timed(FreePort(), clock).DiscardBodyAsync(body, TestContext.Current.CancellationToken);

		// Assert
		body.Reads.Should().Be(3);
	}

	[Fact]
	public async Task DiscardBodyAsync_StoppedWhileBytesAreAlwaysReady_StopsReading()
	{
		// Arrange
		using HandTime clock = new();
		using CancellationTokenSource stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
		using ReadyBody body = new(eventAt: 3, () =>
		{
			stop.Cancel();
			return 1;
		});

		// Act
		Func<Task> discarding = async () => await Timed(FreePort(), clock).DiscardBodyAsync(body, stop.Token);

		// Assert
		await discarding.Should().ThrowAsync<OperationCanceledException>("a stop leaves nobody to answer");
		body.Reads.Should().Be(3);
	}

	[Fact]
	public async Task DiscardBodyAsync_ReadFailsWithAnIOException_EndsWithoutThrowing()
	{
		// Arrange
		using HandTime clock = new();
		using ReadyBody body = new(eventAt: 2, () => throw new IOException("The connection broke."));

		// Act
		Func<Task> discarding =
			async () => await Timed(FreePort(), clock).DiscardBodyAsync(body, TestContext.Current.CancellationToken);

		// Assert
		await discarding.Should().NotThrowAsync("the client may still be there for the answer");
		body.Reads.Should().Be(2);
	}

	// HttpListener answers a malformed chunk itself, on a thread of its own, and nothing outside it can hold that answer
	// halfway. So the test starts the other answer in its place, while the body is read, and then lets the limit pass.
	[Fact]
	public async Task RefuseAsync_AnotherAnswerStartedBeforeTheLimit_LeavesThatAnswer()
	{
		// Arrange
		int port = FreePort();
		using HandTime clock = new();
		using HttpListener listener = new();
		listener.Prefixes.Add($"http://127.0.0.1:{port}/");
		listener.Start();
		using TcpClient client = await ConnectAsync(port);
		await client.GetStream().WriteAsync(StalledChunk(port), TestContext.Current.CancellationToken);
		HttpListenerContext context =
			await listener.GetContextAsync().WaitAsync(_patience, TestContext.Current.CancellationToken);
		context.Response.KeepAlive = false;
		Task refusing = Timed(port, clock).RefuseAsync(context, TestContext.Current.CancellationToken);
		bool limited = await clock.WaitForTimerAsync();
		context.Response.StatusCode = 400;
		context.Response.ContentLength64 = 9;
		await context.Response.OutputStream.WriteAsync("Bad chunk"u8.ToArray(), TestContext.Current.CancellationToken);

		// Act
		await clock.FireLatestAsync();
		Func<Task> refused = () => refusing.WaitAsync(_patience, TestContext.Current.CancellationToken);

		// Assert
		limited.Should().BeTrue("reading a refused body has a limit");
		await refused.Should().NotThrowAsync("the client has an answer, and the dashboard goes on serving");
		string answer = await ReadToEndAsync(client.GetStream());
		answer.Should().StartWith("HTTP/1.1 400 ").And.EndWith("\r\n\r\nBad chunk");
	}

	// What a refusal met when it raced HttpListener's own answer. Only the first can be brought about by hand, above.
	[Theory]
	[InlineData(typeof(InvalidOperationException), true)]
	[InlineData(typeof(ArgumentException), true)]
	[InlineData(typeof(NullReferenceException), true)]
	[InlineData(typeof(NotSupportedException), false)]
	public void IsAnswerRace_AnException_SaysWhetherTwoAnswersMet(Type type, bool expected)
	{
		// Arrange
		Exception exception = (Exception)Activator.CreateInstance(type)!;

		// Act
		bool race = DashboardCli.IsAnswerRace(exception);

		// Assert
		race.Should().Be(expected);
	}

	// Stops the dashboard and gives its exit code.
	private static async Task<int> StopAsync(CancellationTokenSource stop, Task<int> serving)
	{
		await stop.CancelAsync();
		return await serving.WaitAsync(_patience, TestContext.Current.CancellationToken);
	}

	private static async Task<TcpClient> ConnectAsync(int port)
	{
		TcpClient client = new();
		await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
		return client;
	}

	// Sends the whole request before it reads, and gives the answer up to where the server closed the connection. A
	// connection that breaks fails the test with the client's own error.
	private static async Task<string> ExchangeAsync(NetworkStream stream, byte[] request)
	{
		await SendAsync(stream, request);
		return await ReadToEndAsync(stream);
	}

	private static Task SendAsync(NetworkStream stream, byte[] bytes)
	{
		return stream.WriteAsync(bytes, TestContext.Current.CancellationToken).AsTask()
			.WaitAsync(_patience, TestContext.Current.CancellationToken);
	}

	private static async Task<string> ReadToEndAsync(NetworkStream stream)
	{
		using StreamReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
		return await reader.ReadToEndAsync(TestContext.Current.CancellationToken)
			.WaitAsync(_patience, TestContext.Current.CancellationToken);
	}

	private static byte[] Get(int port)
	{
		return Encoding.ASCII.GetBytes($"GET / HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n");
	}

	private static byte[] LengthHeaders(int port)
	{
		return Encoding.ASCII.GetBytes(
			$"POST /ask HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: {LargeBody}\r\n\r\n");
	}

	private static byte[] ChunkedHeaders(int port)
	{
		return Encoding.ASCII.GetBytes(
			$"POST /ask HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nTransfer-Encoding: chunked\r\n\r\n");
	}

	private static byte[] LargeWithLength(int port)
	{
		return [.. LengthHeaders(port), .. new byte[LargeBody]];
	}

	private static byte[] LargeChunked(int port)
	{
		IEnumerable<byte> chunks = Enumerable.Repeat(EndlessBody.Chunk, LargeBody / EndlessBody.ChunkSize)
			.SelectMany(chunk => chunk);
		return [.. ChunkedHeaders(port), .. chunks, .. LastChunk];
	}

	// The headers and the first 9 bytes of a larger body, or of a larger chunk, for a client that then sends no more.
	private static byte[] StalledWithLength(int port)
	{
		return [.. LengthHeaders(port), .. "go ahead!"u8];
	}

	private static byte[] StalledChunk(int port)
	{
		return [.. ChunkedHeaders(port), .. "10000\r\ngo ahead!"u8];
	}

	// Saves a Workshop job moved to Build at the given time, then on to Gate when given one, with its job.json last
	// written when it moved to Build.
	private static void SaveAtBuild(
		JobFolders folders, int issue, string title, DateTimeOffset movedAt, DateTimeOffset? finishedAt)
	{
		Job job = Job.Start(issue, title).MoveTo(JobStage.Spec, 3, movedAt.AddMinutes(-2), null).Value!
			.MoveTo(JobStage.Build, 3, movedAt, null).Value!;
		if (finishedAt is DateTimeOffset finished)
		{
			job = job.MoveTo(JobStage.Gate, 3, finished, null).Value!;
		}

		JobFolder folder = folders.For(issue);
		folder.WriteJob(job);
		File.SetLastWriteTimeUtc(Path.Combine(folder.Path, "job.json"), movedAt.UtcDateTime);
	}

	// This repository's dashboard on the given clock.
	private DashboardCli Timed(int port, TimeProvider time)
	{
		return new DashboardCli(new JobFolders(_root.Path), Repository, port, time, _output, _error, _browser);
	}

	// This repository's dashboard, told the GitHub repository its pull requests are in.
	private DashboardCli Linked(int port)
	{
		return new DashboardCli(
			new JobFolders(_root.Path), Repository, port, new FixedTime(FixedTime.Noon), _output, _error, _browser,
			gitHubRepository: "acme/auth0-management");
	}

	// Job 42 at Review, with its pull request 7 open.
	private void WithAPullRequest()
	{
		Job job = Job.Start(42, "Add User search");
		JobStage[] stages = [JobStage.Spec, JobStage.Build, JobStage.Gate, JobStage.Review];
		foreach (JobStage stage in stages)
		{
			job = job.MoveTo(stage, 3, FixedTime.Noon, null).Value!;
		}

		new JobFolders(_root.Path).For(42).WriteJob(job with { PullRequest = 7 });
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

	// A chunked body sent without end, until the server refuses a write or the test stops it.
	private sealed class EndlessBody(NetworkStream stream) : IDisposable
	{
		public const int ChunkSize = 0x10000;

		private readonly CancellationTokenSource _stop =
			CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

		private readonly TaskCompletionSource _large = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public static byte[] Chunk { get; } = [.. "10000\r\n"u8, .. new byte[ChunkSize], .. "\r\n"u8];

		// Off the test's own thread, since writes that never wait would keep it.
		public Task SendAsync()
		{
			return Task.Run(SendUntilRefusedAsync, CancellationToken.None);
		}

		private async Task SendUntilRefusedAsync()
		{
			try
			{
				for (long sent = 0; ; sent += ChunkSize)
				{
					if (sent > LargeBody)
					{
						_large.TrySetResult();
					}

					await stream.WriteAsync(Chunk, _stop.Token);
				}
			}
			catch (Exception exception)
				when (exception is IOException or OperationCanceledException or ObjectDisposedException)
			{
				// The server closed the connection, or the test is done with it.
			}
		}

		// Whether more than a large body was sent, which the server has to be reading for.
		public async Task<bool> WaitForLargeBodyAsync()
		{
			await Task.WhenAny(_large.Task, Task.Delay(_patience, TestContext.Current.CancellationToken));
			return _large.Task.IsCompleted;
		}

		public Task StopAsync()
		{
			return _stop.CancelAsync();
		}

		public void Dispose()
		{
			_stop.Dispose();
		}
	}

	// A body whose reads all complete at once, whatever their token says. One read does what the test gives it, and the
	// body ends after 100, so a reader that should have stopped fails the test and doesn't hang it.
	private sealed class ReadyBody(int eventAt, Func<int> happens) : MemoryStream
	{
		private const int MostReads = 100;

		public int Reads { get; private set; }

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			Reads++;
			if (Reads != eventAt)
			{
				return ValueTask.FromResult(Reads < MostReads ? 1 : 0);
			}

			try
			{
				return ValueTask.FromResult(happens());
			}
			catch (IOException exception)
			{
				return ValueTask.FromException<int>(exception);
			}
		}
	}

	// A clock that stands at noon, keeps the due time of each timer it's asked for, and fires one only when a test says
	// so.
	private sealed class HandTime : TimeProvider, IDisposable
	{
		private readonly Lock _lock = new();
		private readonly List<Timer> _timers = [];
		private readonly SemaphoreSlim _made = new(0);
		private int _rearmed;

		public IReadOnlyList<TimeSpan> Made
		{
			get
			{
				lock (_lock)
				{
					return [.. _timers.Select(timer => timer.Due)];
				}
			}
		}

		// How often a timer was given a new due time after it was made.
		public int Rearmed => Volatile.Read(ref _rearmed);

		public override DateTimeOffset GetUtcNow()
		{
			return FixedTime.Noon;
		}

		public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
		{
			Timer timer = new(this, callback, state, dueTime);
			lock (_lock)
			{
				_timers.Add(timer);
			}

			_made.Release();
			return timer;
		}

		// Whether a timer not waited for yet was made.
		public Task<bool> WaitForTimerAsync()
		{
			return _made.WaitAsync(_patience, TestContext.Current.CancellationToken);
		}

		// On a thread of its own, as a real timer fires, so what it sets off never runs inside the test.
		public Task FireLatestAsync()
		{
			return Task.Run(FireLatest, TestContext.Current.CancellationToken)
				.WaitAsync(_patience, TestContext.Current.CancellationToken);
		}

		public void FireLatest()
		{
			Timer? latest;
			lock (_lock)
			{
				latest = _timers.LastOrDefault();
			}

			latest?.Fire();
		}

		public void Dispose()
		{
			_made.Dispose();
		}

		private sealed class Timer(HandTime clock, TimerCallback callback, object? state, TimeSpan due) : ITimer
		{
			private volatile bool _disposed;

			public TimeSpan Due => due;

			public void Fire()
			{
				if (!_disposed)
				{
					callback(state);
				}
			}

			public bool Change(TimeSpan dueTime, TimeSpan period)
			{
				Interlocked.Increment(ref clock._rearmed);
				return !_disposed;
			}

			public void Dispose()
			{
				_disposed = true;
			}

			public ValueTask DisposeAsync()
			{
				_disposed = true;
				return ValueTask.CompletedTask;
			}
		}
	}
}
