namespace Workshop.Config;

/// <summary>
///   The GitHub issue labels the Workshop reads and sets.
/// </summary>
/// <param name="Queue">Marks an issue for the Workshop to build.</param>
/// <param name="NeedsInfo">Set while intake waits on the issue's author.</param>
/// <param name="NeedsHuman">Set while an escalated job waits on a person.</param>
public sealed record WorkshopLabels(string Queue, string NeedsInfo, string NeedsHuman);
