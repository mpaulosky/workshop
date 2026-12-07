namespace Workshop.Gates;

/// <summary>
///   The field of <c>intake.json</c> the gate reads.
/// </summary>
/// <param name="Kind">The job's kind, as intake wrote it.</param>
internal sealed record IntakeKind(string? Kind);
