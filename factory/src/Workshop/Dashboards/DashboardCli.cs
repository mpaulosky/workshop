// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using Workshop.Costs;
using Workshop.Gates;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   The command of <c>factory/bin/dashboard.cs</c>. With no arguments it writes <c>factory/jobs/dashboard.html</c>
///   from every job's folder; with <c>--serve [port]</c> it serves the page on <c>http://127.0.0.1:&lt;port&gt;/</c>,
///   reading the folders afresh on each request, until stopped. <c>--open</c> also opens the page in the default
///   browser, which is how <c>/workshop run</c> shows the board moving; where a dashboard already serves the port, it
///   opens the page only if no tab has loaded it lately.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="time">The clock for the page's date and the running jobs' elapsed time.</param>
/// <param name="output">Where the page's path or address goes.</param>
/// <param name="error">Where usage and a failed request go.</param>
/// <param name="browser">Opens the page for <c>--open</c>.</param>
public sealed class DashboardCli(
	string repositoryRoot, TimeProvider time, TextWriter output, TextWriter error, IBrowserLauncher browser)
{
	/// <summary>The port <c>--serve</c> uses when given none: below the jobs' ports in <c>browser</c>.</summary>
	public const int DefaultPort = 5090;

	private const string Usage = "usage: dashboard [--serve [port] [--open]]";

	// The page shows a job's answers, not what's too big to read there: the diff, the gate's log and the screenshots
	// stay files, and a file past this many characters is cut.
	private const int MaxFileLength = 100_000;

	// Where a running dashboard says whether a tab is showing its page, so a second run doesn't open another.
	private const string ViewingPath = "/viewing";

	// The page reloads every 5 seconds, but a browser may slow a hidden tab to about once a minute.
	private static readonly TimeSpan TabWindow = TimeSpan.FromSeconds(90);

	private DateTimeOffset? _lastPageLoad;

	/// <summary>
	///   Writes or serves the page.
	/// </summary>
	/// <param name="args">None, or <c>--serve</c>, an optional port and an optional <c>--open</c>.</param>
	/// <param name="cancellationToken">Stops the run, and the server.</param>
	/// <returns>
	///   0 when it wrote the page, the server stopped, or <c>--open</c> found the port already serving; 1 when the port is
	///   taken without <c>--open</c>; 2 on bad arguments.
	/// </returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args.Count == 0)
		{
			return await WriteAsync(cancellationToken).ConfigureAwait(false);
		}

		if (args[0] != "--serve" || args.Count > 3)
		{
			return await UsageAsync(cancellationToken).ConfigureAwait(false);
		}

		int? port = null;
		bool open = false;
		foreach (string arg in args.Skip(1))
		{
			if (arg == "--open" && !open)
			{
				open = true;
			}
			else if (port is null
				&& int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value is >= 1 and <= 65535)
			{
				port = value;
			}
			else
			{
				return await UsageAsync(cancellationToken).ConfigureAwait(false);
			}
		}

		return await ServeAsync(port ?? DefaultPort, open, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///   Reads every job's <c>job.json</c>, its <c>cost.json</c> and its other Markdown and JSON files.
	/// </summary>
	/// <param name="cancellationToken">Stops the reads.</param>
	/// <returns>The jobs, as <see cref="JobFolders.ListJobs" /> orders them.</returns>
	public async Task<IReadOnlyList<DashboardJob>> LoadAsync(CancellationToken cancellationToken)
	{
		List<DashboardJob> jobs = [];
		JobFolders folders = new(repositoryRoot);
		foreach (Job job in folders.ListJobs())
		{
			JobFolder folder = folders.For(job.Issue);
			List<JobFile> files = [];
			foreach (string path in Directory.EnumerateFiles(folder.Path).Order(StringComparer.Ordinal))
			{
				string name = Path.GetFileName(path);
				if (name == "job.json" || Path.GetExtension(name) is not (".json" or ".md"))
				{
					continue;
				}

				string text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
				files.Add(new JobFile(name, text.Length > MaxFileLength ? $"{text[..MaxFileLength]}\n… (cut)" : text));
			}

			Outcome<JobCost> cost = folder.ReadCost();
			jobs.Add(new DashboardJob(job, cost.Value, files, Answers(folder, cost)));
		}

		return jobs;
	}

	private async Task<int> WriteAsync(CancellationToken cancellationToken)
	{
		IReadOnlyList<DashboardJob> jobs = await LoadAsync(cancellationToken).ConfigureAwait(false);
		JobFolders folders = new(repositoryRoot);
		Directory.CreateDirectory(folders.Root);
		string page = folders.DashboardPath;
		await File.WriteAllTextAsync(page, DashboardPage.Render(jobs, time.GetUtcNow(), live: false), cancellationToken)
			.ConfigureAwait(false);
		await output.WriteLineAsync($"DASHBOARD {page}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return 0;
	}

	// Loopback only: the page shows the jobs' files, which nobody else on the network should read.
	private async Task<int> ServeAsync(int port, bool open, CancellationToken cancellationToken)
	{
		string address = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/");
		using HttpListener listener = new();
		listener.Prefixes.Add(address);
		try
		{
			listener.Start();
		}
		catch (HttpListenerException exception)
		{
			// Most often an earlier run's dashboard, still serving: show that one rather than fail the run.
			if (open)
			{
				await output.WriteLineAsync($"ALREADY SERVING {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
				if (await HasOpenTabAsync(address, cancellationToken).ConfigureAwait(false))
				{
					await output.WriteLineAsync($"ALREADY OPEN {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
				}
				else
				{
					await OpenAsync(address).ConfigureAwait(false);
				}

				return 0;
			}

			await error.WriteLineAsync($"dashboard: can't serve {address}: {exception.Message}".AsMemory(), CancellationToken.None)
				.ConfigureAwait(false);
			return 1;
		}

		// Close, not Stop: disposing a stopped listener binds the port again to remove its prefix, and fails if anything
		// has taken the port since. A closed listener's disposal does nothing.
		CancellationTokenRegistration stop = cancellationToken.Register(listener.Close);
		await using ConfiguredAsyncDisposable stopping = stop.ConfigureAwait(false);
		await output.WriteLineAsync($"SERVING {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
		if (open)
		{
			await OpenAsync(address).ConfigureAwait(false);
		}

		while (!cancellationToken.IsCancellationRequested)
		{
			HttpListenerContext context;
			try
			{
				context = await listener.GetContextAsync().ConfigureAwait(false);
			}
			catch (HttpListenerException) when (cancellationToken.IsCancellationRequested)
			{
				break;
			}
			catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
			{
				break;
			}

			await AnswerAsync(context, cancellationToken).ConfigureAwait(false);
		}

		return 0;
	}

	private async Task AnswerAsync(HttpListenerContext context, CancellationToken cancellationToken)
	{
		using HttpListenerResponse response = context.Response;
		response.Headers["Cache-Control"] = "no-store";
		if (context.Request.Url?.AbsolutePath == ViewingPath)
		{
			bool viewing = time.GetUtcNow() - _lastPageLoad <= TabWindow;
			await RespondAsync(response, HttpStatusCode.OK, "text/plain", viewing ? "yes" : "no", cancellationToken)
				.ConfigureAwait(false);
			return;
		}

		if (context.Request.Url?.AbsolutePath != "/")
		{
			await RespondAsync(response, HttpStatusCode.NotFound, "text/plain", "Not found", cancellationToken).ConfigureAwait(false);
			return;
		}

		string page;
		try
		{
			page = DashboardPage.Render(await LoadAsync(cancellationToken).ConfigureAwait(false), time.GetUtcNow(), live: true);
		}
		catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
		{
			// A job file half-written by a running /workshop reads as broken for a moment; the page's next reload gets it.
			await error.WriteLineAsync($"dashboard: {exception.Message}".AsMemory(), cancellationToken).ConfigureAwait(false);
			await RespondAsync(response, HttpStatusCode.InternalServerError, "text/plain", exception.Message, cancellationToken)
				.ConfigureAwait(false);
			return;
		}

		_lastPageLoad = time.GetUtcNow();
		await RespondAsync(response, HttpStatusCode.OK, "text/html", page, cancellationToken).ConfigureAwait(false);
	}

	// Anything but a clear yes opens a tab: an older dashboard answers 404, and whatever else holds the port may not
	// answer at all.
	private static async Task<bool> HasOpenTabAsync(string address, CancellationToken cancellationToken)
	{
		using SocketsHttpHandler handler = new() { UseProxy = false };
		using HttpClient client = new(handler) { Timeout = TimeSpan.FromSeconds(2) };
		try
		{
			return await client.GetStringAsync(new Uri(new Uri(address), ViewingPath), cancellationToken).ConfigureAwait(false)
				== "yes";
		}
		catch (HttpRequestException)
		{
			return false;
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return false;
		}
	}

	private static async Task RespondAsync(
		HttpListenerResponse response, HttpStatusCode status, string contentType, string body, CancellationToken cancellationToken)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(body);
		response.StatusCode = (int)status;
		response.ContentType = $"{contentType}; charset=utf-8";
		response.ContentLength64 = bytes.Length;
		await response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
	}

	private async Task OpenAsync(string address)
	{
		if (browser.Open(new Uri(address)))
		{
			await output.WriteLineAsync($"OPENED {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
			return;
		}

		await error.WriteLineAsync($"dashboard: no browser to open here; browse to {address}".AsMemory(), CancellationToken.None)
			.ConfigureAwait(false);
	}

	private async Task<int> UsageAsync(CancellationToken cancellationToken)
	{
		await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
		return 2;
	}

	// Each saved answer in Pipeline order, then the cost. A file that isn't there yet has no answer; one that can't be
	// read is an answer without a verdict, so the board shows it instead of hiding it.
	private static List<JobAnswer> Answers(JobFolder folder, Outcome<JobCost> cost)
	{
		List<JobAnswer> answers = [];
		Outcome<GateReport> gate = folder.ReadGate();
		if (gate.ErrorCode != "JobFile.Missing")
		{
			answers.Add(new JobAnswer("gate", "gate", gate.Value is GateReport report ? report.Passed ? "pass" : "fail" : null));
		}

		foreach (ReviewAnswer review in folder.ReadReviews())
		{
			answers.Add(new JobAnswer($"review-{review.Reviewer}", review.Reviewer, review.Review.Value?.Verdict));
		}

		Outcome<Approval> approval = folder.ReadApproval();
		if (approval.ErrorCode != "JobFile.Missing")
		{
			answers.Add(new JobAnswer("approval", "approver", approval.Value?.Decision));
		}

		if (cost.ErrorCode is string code && code != "JobFile.Missing")
		{
			answers.Add(new JobAnswer("cost", "cost", null));
		}

		return answers;
	}
}
