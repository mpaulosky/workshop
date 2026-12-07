using System.Globalization;
using System.Text.Json;

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Dashboards;

/// <summary>
///   The command of <c>factory/bin/dashboard.cs</c>: writes <c>factory/jobs/dashboard.html</c> from every job's
///   <c>job.json</c> and <c>cost.json</c>.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="time">The clock for the page's date.</param>
/// <param name="output">Where the page's path goes.</param>
/// <param name="error">Where usage goes.</param>
public sealed class DashboardCli(string repositoryRoot, TimeProvider time, TextWriter output, TextWriter error)
{
	/// <summary>
	///   Writes the page.
	/// </summary>
	/// <param name="args">None.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>0 when it wrote the page, 2 when given arguments.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args.Count > 0)
		{
			await error.WriteLineAsync("usage: dashboard".AsMemory(), cancellationToken).ConfigureAwait(false);
			return 2;
		}

		string jobsFolder = Path.Combine(repositoryRoot, "factory", "jobs");
		IReadOnlyList<Job> jobs = new JobStore(jobsFolder).List();
		Dictionary<int, JobCost> costs = [];
		foreach (Job job in jobs)
		{
			string path = Path.Combine(jobsFolder, job.Issue.ToString(CultureInfo.InvariantCulture), "cost.json");
			if (await ReadCostAsync(path, cancellationToken).ConfigureAwait(false) is JobCost cost)
			{
				costs[job.Issue] = cost;
			}
		}

		Directory.CreateDirectory(jobsFolder);
		string page = Path.Combine(jobsFolder, "dashboard.html");
		await File.WriteAllTextAsync(page, DashboardPage.Render(jobs, costs, time.GetUtcNow()), cancellationToken)
			.ConfigureAwait(false);
		await output.WriteLineAsync($"DASHBOARD {page}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return 0;
	}

	// A missing or unreadable cost.json leaves the job without a cost, as before cost.cs runs.
	private static async Task<JobCost?> ReadCostAsync(string path, CancellationToken cancellationToken)
	{
		if (!File.Exists(path))
		{
			return null;
		}

		try
		{
			return JsonSerializer.Deserialize(
				await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), WorkshopJson.Default.JobCost);
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
