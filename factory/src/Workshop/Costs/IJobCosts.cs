// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     IJobCosts.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   Prices a job's agent runs and writes them to its <c>cost.json</c>.
/// </summary>
public interface IJobCosts
{
	/// <summary>
	///   Adds up the job's runs and writes <c>factory/jobs/&lt;issue&gt;/cost.json</c>.
	/// </summary>
	/// <param name="issue">The job's issue.</param>
	/// <param name="cancellationToken">Stops the reads.</param>
	/// <returns>The cost it wrote, or <c>Cost.Unreadable</c> when a transcript or the job's folder can't be used.</returns>
	Task<Outcome<JobCost>> WriteAsync(int issue, CancellationToken cancellationToken);
}
