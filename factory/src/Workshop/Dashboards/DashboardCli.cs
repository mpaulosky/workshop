using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   The command of <c>factory/bin/dashboard.cs</c>. With no arguments it writes <c>factory/jobs/dashboard.html</c>
///   from every job's folder; with <c>--serve [port]</c> it serves the page on <c>http://127.0.0.1:&lt;port&gt;/</c>,
///   reading the folders afresh on each request, until stopped.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="time">The clock for the page's date and the running jobs' elapsed time.</param>
/// <param name="output">Where the page's path or address goes.</param>
/// <param name="error">Where usage and a failed request go.</param>
public sealed class DashboardCli(string repositoryRoot, TimeProvider time, TextWriter output, TextWriter error)
{
	/// <summary>The port <c>--serve</c> uses when given none: below the jobs' ports in <c>browser</c>.</summary>
	public const int DefaultPort = 5090;

	private const string Usage = "usage: dashboard [--serve [port]]";

	// The page shows a job's answers, not what's too big to read there: the diff, the gate's log and the screenshots
	// stay files, and a file past this many characters is cut.
	private const int MaxFileLength = 100_000;

	private string JobsFolder => Path.Combine(repositoryRoot, "factory", "jobs");

	/// <summary>
	///   Writes or serves the page.
	/// </summary>
	/// <param name="args">None, or <c>--serve</c> and an optional port.</param>
	/// <param name="cancellationToken">Stops the run, and the server.</param>
	/// <returns>0 when it wrote the page or the server stopped, 2 on bad arguments.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args.Count == 0)
		{
			return await WriteAsync(cancellationToken).ConfigureAwait(false);
		}

		if (args[0] != "--serve" || args.Count > 2)
		{
			return await UsageAsync(cancellationToken).ConfigureAwait(false);
		}

		int port = DefaultPort;
		if (args.Count == 2
			&& (!int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535))
		{
			return await UsageAsync(cancellationToken).ConfigureAwait(false);
		}

		return await ServeAsync(port, cancellationToken).ConfigureAwait(false);
	}

	/// <summary>
	///   Reads every job's <c>job.json</c>, its <c>cost.json</c> and its other Markdown and JSON files.
	/// </summary>
	/// <param name="cancellationToken">Stops the reads.</param>
	/// <returns>The jobs, as <see cref="JobStore.List" /> orders them.</returns>
	public async Task<IReadOnlyList<DashboardJob>> LoadAsync(CancellationToken cancellationToken)
	{
		List<DashboardJob> jobs = [];
		foreach (Job job in new JobStore(JobsFolder).List())
		{
			string folder = Path.Combine(JobsFolder, job.Issue.ToString(CultureInfo.InvariantCulture));
			List<JobFile> files = [];
			foreach (string path in Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal))
			{
				string name = Path.GetFileName(path);
				if (name == "job.json" || Path.GetExtension(name) is not (".json" or ".md"))
				{
					continue;
				}

				string text = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
				files.Add(new JobFile(name, text.Length > MaxFileLength ? $"{text[..MaxFileLength]}\n… (cut)" : text));
			}

			JobFile? cost = files.Find(file => file.Name == "cost.json");
			jobs.Add(new DashboardJob(job, cost is null ? null : ReadCost(cost.Text), files));
		}

		return jobs;
	}

	private async Task<int> WriteAsync(CancellationToken cancellationToken)
	{
		IReadOnlyList<DashboardJob> jobs = await LoadAsync(cancellationToken).ConfigureAwait(false);
		Directory.CreateDirectory(JobsFolder);
		string page = Path.Combine(JobsFolder, "dashboard.html");
		await File.WriteAllTextAsync(page, DashboardPage.Render(jobs, time.GetUtcNow(), live: false), cancellationToken)
			.ConfigureAwait(false);
		await output.WriteLineAsync($"DASHBOARD {page}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return 0;
	}

	// Loopback only: the page shows the jobs' files, which nobody else on the network should read.
	private async Task<int> ServeAsync(int port, CancellationToken cancellationToken)
	{
		string address = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/");
		using HttpListener listener = new();
		listener.Prefixes.Add(address);
		listener.Start();
		CancellationTokenRegistration stop = cancellationToken.Register(listener.Stop);
		await using ConfiguredAsyncDisposable stopping = stop.ConfigureAwait(false);
		await output.WriteLineAsync($"SERVING {address}".AsMemory(), CancellationToken.None).ConfigureAwait(false);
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

		await RespondAsync(response, HttpStatusCode.OK, "text/html", page, cancellationToken).ConfigureAwait(false);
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

	private async Task<int> UsageAsync(CancellationToken cancellationToken)
	{
		await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
		return 2;
	}

	// An unreadable cost.json leaves the job without a cost, as before cost.cs runs.
	private static JobCost? ReadCost(string json)
	{
		try
		{
			return JsonSerializer.Deserialize(json, WorkshopJson.Default.JobCost);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
