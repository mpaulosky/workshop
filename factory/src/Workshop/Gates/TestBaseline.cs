namespace Workshop.Gates;

/// <summary>
///   <c>factory/jobs/main-tests.json</c>: how many tests <c>checks.sh</c> ran on <c>main</c> at one commit. A job's
///   branch must run at least as many.
/// </summary>
/// <param name="Head">The <c>main</c> commit that was counted.</param>
/// <param name="Tests">The tests that ran there.</param>
public sealed record TestBaseline(string Head, int Tests);
