// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using Workshop.Config;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   The command of <c>factory/bin/dashboard.cs</c>. With no arguments it writes <c>factory/jobs/dashboard.html</c>
///   from every job's folder; with <c>--serve [port]</c> it serves the page on <c>http://127.0.0.1:&lt;port&gt;/</c>,
///   reading the folders afresh on each request, until stopped. <c>--open</c> also opens the page in the default
///   browser, which is how <c>/workshop run</c> shows the board moving; where a dashboard already serves the port, it
///   opens the page only if no tab has loaded it lately.
/// </summary>
/// <param name="folders">The jobs' folders, which the page is read from and written to.</param>
/// <param name="repository">
///   The repository's name, which the page shows and a served page answers with, so a run never opens another
///   repository's board.
/// </param>
/// <param name="port">
///   The port <c>--serve</c> uses when given none: <c>dashboard.port</c> in <c>factory/config.json</c>.
/// </param>
/// <param name="time">The clock for the page's date and the running jobs' elapsed time.</param>
/// <param name="output">Where the page's path or address goes.</param>
/// <param name="error">Where usage and a failed request go.</param>
/// <param name="browser">Opens the page for <c>--open</c>.</param>
/// <param name="probe">
///   Asks git and GitHub whether a job at Approve is synced with <c>main</c> and how its checks stand; with none, its
///   card shows only its approval.
/// </param>
/// <param name="gitHubRepository">
///   The repository on GitHub, <c>&lt;owner&gt;/&lt;repo&gt;</c> (<c>repository</c> in <c>factory/config.json</c>),
///   which a job's panel links its pull request in; with none, the panel names it as plain text. The title and the
///   served page's header keep <paramref name="repository" />.
/// </param>
/// <param name="buildProbe">
///   Asks git whether a job at Build committed its tests and its code; with none, its card shows only what its files
///   tell.
/// </param>
/// <param name="stall">
///   The margin and the floor of each Stage's limit (<c>stall</c> in <c>factory/config.json</c>): each load, written
///   or served, asks a new <see cref="StallCheck" /> on them, so each reads the jobs' histories afresh, and a stalled
///   job's card gets the <c>stalled?</c> chip; with none, no card gets it.
/// </param>
public sealed class DashboardCli(
	JobFolders folders,
	string repository,
	int port,
	TimeProvider time,
	TextWriter output,
	TextWriter error,
	IBrowserLauncher browser,
	IApproveProbe? probe = null,
	string? gitHubRepository = null,
	IBuildProbe? buildProbe = null,
	StallSettings? stall = null)
{
	private const string Usage = "usage: dashboard [--serve [port] [--open]]";

	// Where a running dashboard says whether a tab is showing its page, so a second run doesn't open another.
	private const string ViewingPath = "/viewing";

	// Names the repository whose board answers, so a run can tell its own board from another repository's.
	private const string RepositoryHeader = "X-Workshop-Repository";

	// How long one refused request's body may hold up the others: under the 2 seconds AskHolderAsync waits for an answer.
	private static readonly TimeSpan _refusedBodyLimit = TimeSpan.FromSeconds(1);

	private readonly DashboardTabs _tabs = new(time);

	/// <summary>
	///   Writes or serves the page.
	/// </summary>
	/// <param name="args">None, or <c>--serve</c>, an optional port and an optional <c>--open</c>.</param>
	/// <param name="cancellationToken">Stops the run, and the server.</param>
	/// <returns>
	///   0 when it wrote the page, the server stopped, or <c>--open</c> found the port already serving; 1 when the port
	///   is taken without <c>--open</c>, or a folder above the page is a link, with nothing written; 2 on bad arguments.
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

		int? chosen = null;
		bool open = false;
		foreach (string arg in args.Skip(1))
		{
			if (arg == "--open" && !open)
			{
				open = true;
			}
			else if (chosen is null
				&& int.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value is >= 1 and <= 65535)
			{
				chosen = value;
			}
			else
			{
				return await UsageAsync(cancellationToken).ConfigureAwait(false);
			}
		}

		return await ServeAsync(chosen ?? port, open, cancellationToken).ConfigureAwait(false);
	}

	private async Task<int> WriteAsync(CancellationToken cancellationToken)
	{
		IReadOnlyList<DashboardJob> jobs = await LoadAsync(cancellationToken).ConfigureAwait(false);
		string page = folders.DashboardPath;
		string html = DashboardPage.Render(
			repository, jobs, time.GetUtcNow(), live: false, gitHubRepository: gitHubRepository);
		cancellationToken.ThrowIfCancellationRequested(); // WriteText takes no token.
		Outcome<bool> folder = folders.CheckFolder(folders.Root);
		if (folder.ErrorCode is not null)
		{
			await error.WriteLineAsync($"dashboard: {folder.Message}".AsMemory(), cancellationToken).ConfigureAwait(false);
			return 1;
		}

		Directory.CreateDirectory(folders.Root);
		JobJson.WriteText(page, html);
		await output.WriteLineAsync($"DASHBOARD {page}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return 0;
	}

	private async Task<IReadOnlyList<DashboardJob>> LoadAsync(CancellationToken cancellationToken)
	{
		// A new check each load: one StallCheck keeps the histories it first read, and so the Stages' limits.
		StallCheck? stalls = stall is null ? null : new StallCheck(folders, stall, time);
		return probe is null && buildProbe is null
			? DashboardJobs.Load(folders, stalls)
			: await DashboardJobs.LoadAsync(folders, probe, buildProbe, stalls, cancellationToken).ConfigureAwait(false);
	}

	// Loopback only: the page shows the jobs' files, which nobody else on the network should read.
	private async Task<int> ServeAsync(int serving, bool open, CancellationToken cancellationToken)
	{
		string address = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{serving}/");
		using HttpListener listener = new();
		listener.Prefixes.Add(address);
		try
		{
			listener.Start();
		}
		catch (HttpListenerException exception)
		{
			// Most often an earlier run's dashboard, still serving: with --open, show that one rather than fail the run. But
			// only this repository's: another repository's board, or anything else, isn't this run's to show.
			PortHolder holder = await AskHolderAsync(address, cancellationToken).ConfigureAwait(false);
			bool ours = string.Equals(holder.Repository, repository, StringComparison.Ordinal);
			TakenPort decision = DashboardTabs.WhenPortTaken(open, ours, holder.TabOpen);
			if (decision is TakenPort.Refuse or TakenPort.HeldByAnother)
			{
				string why = decision == TakenPort.Refuse
					? exception.Message
					: holder.Repository is null
						? "something that isn't a Workshop board holds it. "
							+ "Set dashboard.port in factory/config.json, or pass --serve <port>."
						: $"the Workshop board of {holder.Repository} holds it. "
							+ "Give this repository its own dashboard.port in factory/config.json.";
				await error.WriteLineAsync($"dashboard: can't serve {address}: {why}".AsMemory(), CancellationToken.None)
					.ConfigureAwait(false);
				return 1;
			}

			await output.WriteLineAsync($"ALREADY SERVING {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
			if (decision == TakenPort.LeaveTab)
			{
				await output.WriteLineAsync($"ALREADY OPEN {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
			}
			else
			{
				await OpenAsync(address).ConfigureAwait(false);
			}

			return 0;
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

	// The page of the Done column asked for in "?done=<page>": anything but a number, or one below 1, asks for the
	// first, and a number too big to read for the last; the page itself keeps the number in range.
	internal static int DonePage(string? value)
	{
		if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int page))
		{
			return Math.Max(page, 1);
		}

		return value is { Length: > 0 } && value.All(char.IsAsciiDigit) ? int.MaxValue : 1;
	}

	private async Task AnswerAsync(HttpListenerContext context, CancellationToken cancellationToken)
	{
		using HttpListenerResponse response = context.Response;
		response.Headers["Cache-Control"] = "no-store";
		response.Headers[RepositoryHeader] = Uri.EscapeDataString(repository);

		// HttpListener closes the connection after a request with a body, read or not, without saying so: a client that
		// isn't told may send its next request into the closing connection and get no answer.
		if (context.Request.HasEntityBody)
		{
			response.KeepAlive = false;
		}

		// The board only shows: whatever the address, nothing but a read is answered, so no request can change a job.
		string method = context.Request.HttpMethod;
		bool head = method == "HEAD";
		if (!head && method != "GET")
		{
			await RefuseAsync(context, cancellationToken).ConfigureAwait(false);
			return;
		}

		if (context.Request.Url?.AbsolutePath == ViewingPath)
		{
			await RespondAsync(
				response, HttpStatusCode.OK, "text/plain", _tabs.TabOpen ? "yes" : "no", head, cancellationToken)
				.ConfigureAwait(false);
			return;
		}

		if (context.Request.Url?.AbsolutePath != "/")
		{
			await RespondAsync(response, HttpStatusCode.NotFound, "text/plain", "Not found", head, cancellationToken)
				.ConfigureAwait(false);
			return;
		}

		string page;
		try
		{
			IReadOnlyList<DashboardJob> jobs = await LoadAsync(cancellationToken).ConfigureAwait(false);
			page = DashboardPage.Render(
				repository,
				jobs,
				time.GetUtcNow(),
				live: true,
				DonePage(context.Request.QueryString["done"]),
				gitHubRepository);
		}
		catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
		{
			// A job file half-written by a running /workshop reads as broken for a moment; the page's next reload gets it.
			await error.WriteLineAsync($"dashboard: {exception.Message}".AsMemory(), cancellationToken).ConfigureAwait(false);
			await RespondAsync(
				response, HttpStatusCode.InternalServerError, "text/plain", exception.Message, head, cancellationToken)
				.ConfigureAwait(false);
			return;
		}

		// A HEAD shows the page to nobody, so it doesn't count as a tab that has it open.
		if (!head)
		{
			_tabs.PageLoaded();
		}

		await RespondAsync(response, HttpStatusCode.OK, "text/html", page, head, cancellationToken).ConfigureAwait(false);
	}

	// Reads the body before it answers: closing a connection with bytes unread breaks it, and the answer is lost. Not the
	// other way round, since HttpListener gives no chunked body once the answer was written. Internal for the tests:
	// no real connection holds HttpListener's own answer halfway.
	internal async Task RefuseAsync(HttpListenerContext context, CancellationToken cancellationToken)
	{
		try
		{
			// Closed inside the try, since closing the answer to a client that has gone can fail too.
			using HttpListenerResponse response = context.Response;
			if (context.Request.HasEntityBody)
			{
				await DiscardBodyAsync(context.Request.InputStream, cancellationToken).ConfigureAwait(false);
			}

			response.Headers["Allow"] = "GET, HEAD";
			await RespondAsync(
				response, HttpStatusCode.MethodNotAllowed, "text/plain", "Method not allowed", head: false, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception exception) when (IsConnectionGone(exception))
		{
			// The client went away, or HttpListener answered a malformed body itself, so nobody is left to refuse.
		}
		catch (Exception exception) when (IsAnswerRace(exception))
		{
			// The read left behind at the limit met a malformed chunk, and HttpListener is sending its own 400.
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			// The dashboard is stopping, and the serving loop ends.
		}
	}

	// Reads the body to its end, or until the limit has passed, and throws it away. Internal for the tests: no real
	// connection keeps bytes ready at every read.
	internal async Task DiscardBodyAsync(Stream body, CancellationToken cancellationToken)
	{
		using CancellationTokenSource limit = new(_refusedBodyLimit, time);
		using CancellationTokenSource reading =
			CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
		byte[] buffer = new byte[8192];
		int read;
		try
		{
			do
			{
				// Asked before each read, since a body whose bytes are always ready never waits.
				reading.Token.ThrowIfCancellationRequested();

				// HttpListener's stream ignores the token while it waits, so the wait is given up and the read left behind.
				Task<int> pending = body.ReadAsync(buffer, reading.Token).AsTask();
				_ = pending.ContinueWith(
					static left => left.Exception,
					CancellationToken.None,
					TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
					TaskScheduler.Default);
				read = await pending.WaitAsync(reading.Token).ConfigureAwait(false);
			}
			while (read > 0);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			// The limit has passed: the request is still refused.
		}
		catch (Exception exception) when (IsConnectionGone(exception))
		{
			// The body can't be read to its end, but the client may still be there for the answer.
		}
	}

	// What a response throws when HttpListener answers it at the same time, on another thread: the first once the other
	// answer's headers are out, the other two when both threads change the headers at once. Only for a refused request's
	// answer, since anywhere else these are faults to hear about.
	internal static bool IsAnswerRace(Exception exception)
	{
		return exception is InvalidOperationException or ArgumentException or NullReferenceException;
	}

	private static bool IsConnectionGone(Exception exception)
	{
		return exception is HttpListenerException or IOException or ObjectDisposedException;
	}

	// Anything but a clear yes opens a tab, and only a board that names its repository counts as one: an older dashboard
	// answers without the header, and whatever else holds the port may not answer at all.
	private static async Task<PortHolder> AskHolderAsync(string address, CancellationToken cancellationToken)
	{
		using SocketsHttpHandler handler = new() { UseProxy = false };
		using HttpClient client = new(handler) { Timeout = TimeSpan.FromSeconds(2) };
		try
		{
			Uri viewing = new(new Uri(address), ViewingPath);
			using HttpResponseMessage response = await client.GetAsync(viewing, cancellationToken).ConfigureAwait(false);
			string? holder = response.Headers.TryGetValues(RepositoryHeader, out IEnumerable<string>? names)
				? Uri.UnescapeDataString(names.First())
				: null;
			bool tabOpen = response.IsSuccessStatusCode
				&& await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false) == "yes";
			return new PortHolder(holder, tabOpen);
		}
		catch (HttpRequestException)
		{
			return new PortHolder(null, false);
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return new PortHolder(null, false);
		}
	}

	// A HEAD gets the status and the headers of the answer and no body.
	private static async Task RespondAsync(
		HttpListenerResponse response,
		HttpStatusCode status,
		string contentType,
		string body,
		bool head,
		CancellationToken cancellationToken)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(body);
		response.StatusCode = (int)status;
		response.ContentType = $"{contentType}; charset=utf-8";
		if (head)
		{
			return;
		}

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

	// What answered on a taken port: the repository its board named, if any, and whether a tab shows that board.
	private sealed record PortHolder(string? Repository, bool TabOpen);
}
