// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RetroCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Retros;

/// <summary>
///   The command of <c>factory/bin/retro.cs</c>: counts what happened to the Workshop's jobs, from their folders, and
///   prints it as Markdown for <c>/workshop retro</c> to read. It only reads.
/// </summary>
/// <param name="jobs">The Workshop's jobs.</param>
/// <param name="git">Runs <c>git</c>, to list the repository's tracked files.</param>
/// <param name="output">Where the report goes.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class RetroCli(JobFolders jobs, ICommandRunner git, TextWriter output, TextWriter error)
{
	private const int Reported = 0;
	private const int NoJobs = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: retro [--since <issue> | --since <yyyy-mm-dd>]";

	/// <summary>
	///   Reports on every job, or on those since an issue or a day.
	/// </summary>
	/// <param name="args">Nothing, or <c>--since</c> and an issue number or a date.</param>
	/// <param name="cancellationToken">Cancels the listing and the writes.</param>
	/// <returns>0 with a report, 1 when no job matches, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		Func<Job, bool>? keep = args switch
		{
			[] => _ => true,
			["--since", string since] => ParseSince(since),
			_ => null,
		};
		if (keep is null)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		List<RetroJob> read = [];
		foreach (Job job in jobs.ListJobs().Where(keep))
		{
			JobFolder folder = jobs.For(job.Issue);
			read.Add(new RetroJob(
				job,
				folder.ReadIntake().Value?.Kind,
				folder.ReadCost().Value,
				folder.ReadAnswers(job.Round)));
		}

		if (read.Count == 0)
		{
			await error.WriteLineAsync("NONE no jobs to look back on".AsMemory(), cancellationToken).ConfigureAwait(false);
			return NoJobs;
		}

		CommandResult listing = await WorktreeGit
			.ReadAsync(git, jobs.RepositoryRoot, ["ls-files", "-z"], cancellationToken).ConfigureAwait(false);
		await output.WriteAsync(RetroReport.Write(read, listing).AsMemory(), cancellationToken).ConfigureAwait(false);
		return Reported;
	}

	private static Func<Job, bool>? ParseSince(string since)
	{
		if (int.TryParse(since, NumberStyles.None, CultureInfo.InvariantCulture, out int issue))
		{
			return issue > 0 ? job => job.Issue >= issue : null;
		}

		if (DateOnly.TryParseExact(since, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day))
		{
			DateTimeOffset from = new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
			return job => job.History.Count > 0 && job.History[0].At >= from;
		}

		return null;
	}
}
