// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobFolders.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization.Metadata;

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
	///   Gets the path of the checkout turn, <c>turn.json</c>, which <c>job.cs turn</c> takes and releases.
	/// </summary>
	public string TurnPath => Path.Combine(Root, "turn.json");

	/// <summary>
	///   Gets the path of the list of test lessons, which every job adds to: <c>test-lessons.json</c>.
	/// </summary>
	public string TestLessonsPath => Path.Combine(Root, "test-lessons.json");

	/// <summary>
	///   Gets the path of the lock each change of the test lessons holds, <c>test-lessons.lock</c>.
	/// </summary>
	public string TestLessonsLockPath => Path.Combine(Root, "test-lessons.lock");

	/// <summary>
	///   Gets the path of the board <c>dashboard.cs</c> writes.
	/// </summary>
	public string DashboardPath => Path.Combine(Root, "dashboard.html");

	/// <summary>
	///   Gets the folder of the job for <paramref name="issue" />, whether or not it exists yet.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <returns>Its folder.</returns>
	public JobFolder For(int issue)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(issue);
		return new JobFolder(issue, this);
	}

	// Whether files may be written in a folder under the repository root, or JobFile.Unwritable naming the first folder
	// below the root, itself included, that is a link: agents can write factory/jobs, and the files would land where the
	// link leads. The root and the folders above it are the person's own, so a link there is followed.
	internal Outcome<bool> CheckFolder(string folder)
	{
		string current = RepositoryRoot;
		foreach (string part in Path.GetRelativePath(RepositoryRoot, folder).Split(Path.DirectorySeparatorChar))
		{
			current = Path.Combine(current, part);
			if (JobJson.IsLink(current))
			{
				return Outcome<bool>.Fail(
					JobJson.Unwritable,
					$"{WorktreeGit.Shown(current)} is a link, so nothing is written there: put a folder in its place, "
					+ "then run the command again.");
			}
		}

		return Outcome<bool>.Ok(true);
	}

	// The same check as the refusal to return, or null when files may be written there.
	internal Outcome<T>? Refusal<T>(string folder)
	{
		return CheckFolder(folder) is { ErrorCode: string code, Message: string linked }
			? Outcome<T>.Fail(code, linked)
			: null;
	}

	// The same check for a change that has no outcome to give: a folder that is a link is thrown.
	internal void RequireFolder(string folder)
	{
		if (CheckFolder(folder) is { ErrorCode: not null, Message: string linked })
		{
			throw new IOException(linked);
		}
	}

	// Every JSON file JobFolder and this class save is written here, so none is written through a linked folder.
	internal void Write<T>(string path, T value, JsonTypeInfo<T> type)
	{
		RequireFolder(Path.GetDirectoryName(path)!); // A path under the jobs folder always has a folder.
		JobJson.Write(path, value, type);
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
	/// <exception cref="IOException">A folder on the way to the file is a link, which the message names.</exception>
	public void WriteBaseline(TestBaseline baseline)
	{
		Write(BaselinePath, baseline, WorkshopJson.Default.TestBaseline);
	}
}
