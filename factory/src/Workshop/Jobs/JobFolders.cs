// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFolders.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Gates;

namespace Workshop.Jobs;

/// <summary>
///   Where the Workshop keeps its jobs: a folder per job in <c>factory/jobs/</c> (which git ignores), so a new session
///   picks every job up where it stopped, and the job's code in <c>.worktrees/</c>. No script builds a job's path itself.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
public sealed class JobFolders(string repositoryRoot)
{
	/// <summary>
	///   Gets the main checkout, whose <c>origin/main</c> has its tests counted.
	/// </summary>
	public string RepositoryRoot { get; } = repositoryRoot;

	/// <summary>
	///   Gets the folder that holds a folder per job, <c>factory/jobs</c>.
	/// </summary>
	public string Root { get; } = Path.Combine(repositoryRoot, "factory", "jobs");

	/// <summary>
	///   Gets the folder that holds a worktree per job, <c>.worktrees</c>.
	/// </summary>
	public string WorktreesFolder { get; } = Path.Combine(repositoryRoot, ".worktrees");

	/// <summary>
	///   Gets the path of <c>main</c>'s test count, which <c>gate.cs --baseline</c> records.
	/// </summary>
	public string BaselinePath => Path.Combine(Root, "main-tests.json");

	/// <summary>
	///   Gets the path of the board <c>dashboard.cs</c> writes.
	/// </summary>
	public string DashboardPath => Path.Combine(Root, "dashboard.html");

	/// <summary>
	///   Gets the path of the readable report <c>telemetry.cs</c> writes for <paramref name="issue" />:
	///   <c>docs/reports/issue-&lt;issue&gt;.md</c>, beside the repository's other documents rather than in the job's
	///   folder, which git ignores.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <returns>Its path.</returns>
	public string ReportPath(int issue)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(issue);
		return Path.Combine(
			RepositoryRoot, "docs", "reports",
			"issue-" + issue.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".md");
	}

	/// <summary>
	///   Gets the folder of the job for <paramref name="issue" />, whether or not it exists yet.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <returns>Its folder.</returns>
	public JobFolder For(int issue)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(issue);
		return new JobFolder(issue, Root, WorktreesFolder);
	}

	/// <summary>
	///   Reads every job, ordered by issue number. Only <c>job.cs</c> writes a <c>job.json</c>, whole, so one that can't
	///   be read is a broken invariant, not an answer to report.
	/// </summary>
	/// <returns>The jobs; none when the folder doesn't exist yet.</returns>
	/// <exception cref="InvalidDataException">A <c>job.json</c> isn't a job.</exception>
	public IReadOnlyList<Job> ListJobs()
	{
		if (!Directory.Exists(Root))
		{
			return [];
		}

		List<Job> jobs = [];
		foreach (string folder in Directory.EnumerateDirectories(Root))
		{
			if (!int.TryParse(Path.GetFileName(folder), System.Globalization.NumberStyles.None,
					System.Globalization.CultureInfo.InvariantCulture, out int issue) || issue <= 0)
			{
				continue;
			}

			Outcome<Job> job = For(issue).ReadJob();
			if (job.Value is Job read)
			{
				jobs.Add(read);
			}
			else if (job.ErrorCode != "Job.NotFound")
			{
				throw new InvalidDataException(job.Message);
			}
		}

		return [.. jobs.OrderBy(job => job.Issue)];
	}

	/// <summary>
	///   Reads <c>main</c>'s test count.
	/// </summary>
	/// <returns>The baseline, or <c>JobFile.Missing</c> or <c>JobFile.Unreadable</c>.</returns>
	public Outcome<TestBaseline> ReadBaseline()
	{
		return JobJson.Read(BaselinePath, WorkshopJson.Default.TestBaseline);
	}

	/// <summary>
	///   Records <c>main</c>'s test count, replacing the file whole.
	/// </summary>
	/// <param name="baseline">The count at <c>main</c>'s head.</param>
	public void WriteBaseline(TestBaseline baseline)
	{
		JobJson.Write(BaselinePath, baseline, WorkshopJson.Default.TestBaseline);
	}
}
