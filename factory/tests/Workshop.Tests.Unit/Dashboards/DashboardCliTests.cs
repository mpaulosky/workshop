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
}
