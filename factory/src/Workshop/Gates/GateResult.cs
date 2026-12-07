namespace Workshop.Gates;

/// <summary>
///   What one gate run found.
/// </summary>
/// <param name="Head">The commit the gate judged.</param>
/// <param name="Failures">Every failed check; none means the job passed.</param>
/// <param name="Log">The checks' output.</param>
/// <param name="Tests">The tests that ran, summed over every test project.</param>
public sealed record GateResult(string Head, IReadOnlyList<GateFailure> Failures, string Log, int Tests)
{
	/// <summary>
	///   Gets a value indicating whether every check passed.
	/// </summary>
	public bool Passed => Failures.Count == 0;
}
