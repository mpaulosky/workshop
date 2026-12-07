namespace Workshop.Gates;

/// <summary>
///   The fields of <c>intake.json</c> the gate reads.
/// </summary>
/// <param name="Kind">The job's kind, as intake wrote it.</param>
/// <param name="Surfaces">The surfaces intake flagged, such as <c>ui</c>.</param>
internal sealed record GateIntake(string? Kind, IReadOnlyList<string?>? Surfaces);
