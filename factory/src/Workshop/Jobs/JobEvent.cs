namespace Workshop.Jobs;

/// <summary>
///   One move in a job's history.
/// </summary>
/// <param name="From">The stage the job left.</param>
/// <param name="To">The stage the job entered.</param>
/// <param name="At">When it moved.</param>
/// <param name="Note">Why, when the caller said.</param>
public sealed record JobEvent(JobStage From, JobStage To, DateTimeOffset At, string? Note);
