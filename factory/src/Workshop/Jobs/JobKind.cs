namespace Workshop.Jobs;

/// <summary>
///   What a job may change, set by intake (docs/plans/workshop.md, "Tests follow the code").
/// </summary>
public enum JobKind
{
	/// <summary>New behavior: new tests only, and <c>src/</c> may change.</summary>
	Feature,

	/// <summary>Changing shipped behavior: only the existing tests the spec names change.</summary>
	Change,

	/// <summary>A bug in shipped code: starts with a test that reproduces it.</summary>
	Fix,

	/// <summary>Cleaner code, same behavior: no test changes at all.</summary>
	Refactor,

	/// <summary>A wrong, flaky or redundant test: no change under <c>src/</c>.</summary>
	TestFix,
}
