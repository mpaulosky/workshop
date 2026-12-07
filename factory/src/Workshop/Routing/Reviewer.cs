namespace Workshop.Routing;

/// <summary>
///   A reviewer agent (<c>.claude/agents/workshop-reviewer-&lt;name&gt;.md</c>).
/// </summary>
public enum Reviewer
{
	/// <summary>Reviews every job's code and tests.</summary>
	Code,

	/// <summary>Reviews security-sensitive changes.</summary>
	Security,

	/// <summary>Reviews how a UI change works for the people using it.</summary>
	Ux,

	/// <summary>Reviews how a UI change looks.</summary>
	Ui,
}
