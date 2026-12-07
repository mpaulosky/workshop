namespace Workshop.Routing;

/// <summary>
///   What intake decided about a job that decides its reviewers.
/// </summary>
/// <param name="Risk">The job's risk.</param>
/// <param name="Surfaces">The surfaces it touches.</param>
public sealed record Triage(Risk Risk, IReadOnlyList<Surface> Surfaces);
