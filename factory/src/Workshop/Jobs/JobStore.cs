// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobStore.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Text.Json;

namespace Workshop.Jobs;

/// <summary>
///   Keeps each job in <c>&lt;root&gt;/&lt;issue&gt;/job.json</c> (<c>factory/jobs/</c>, which git ignores), so a new
///   session picks every job up where it stopped.
/// </summary>
/// <param name="root">The folder that holds a folder per job.</param>
public sealed class JobStore(string root)
{
	private const string FileName = "job.json";

	/// <summary>
	///   Reads the job for <paramref name="issue" />.
	/// </summary>
	/// <param name="issue">The issue number.</param>
	/// <returns>The job, or <c>Job.NotFound</c>.</returns>
	public Outcome<Job> Load(int issue)
	{
		string path = PathOf(issue);
		if (!File.Exists(path))
		{
			return Outcome<Job>.Fail("Job.NotFound", $"There's no job for issue {issue}.");
		}

		return Outcome<Job>.Ok(Read(path));
	}

	/// <summary>
	///   Writes <paramref name="job" />, replacing the file whole so a reader never sees half of it.
	/// </summary>
	/// <param name="job">The job to save.</param>
	public void Save(Job job)
	{
		ArgumentNullException.ThrowIfNull(job);
		string path = PathOf(job.Issue);
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
		string temporary = $"{path}.tmp";
		File.WriteAllText(temporary, JsonSerializer.Serialize(job, WorkshopJson.Default.Job));
		File.Move(temporary, path, overwrite: true);
	}

	/// <summary>
	///   Reads every job, ordered by issue number.
	/// </summary>
	/// <returns>The jobs; none when the folder doesn't exist yet.</returns>
	public IReadOnlyList<Job> List()
	{
		if (!Directory.Exists(root))
		{
			return [];
		}

		return
		[
			.. Directory.EnumerateDirectories(root)
				.Select(folder => Path.Combine(folder, FileName))
				.Where(File.Exists)
				.Select(Read)
				.OrderBy(job => job.Issue),
		];
	}

	private static Job Read(string path)
	{
		return JsonSerializer.Deserialize(File.ReadAllText(path), WorkshopJson.Default.Job)
			?? throw new InvalidDataException($"{path} holds no job.");
	}

	private string PathOf(int issue)
	{
		return Path.Combine(root, issue.ToString(System.Globalization.CultureInfo.InvariantCulture), FileName);
	}
}
