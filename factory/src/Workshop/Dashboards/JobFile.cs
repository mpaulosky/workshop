namespace Workshop.Dashboards;

/// <summary>
///   One of a job's files in <c>factory/jobs/&lt;issue&gt;/</c>, as the dashboard shows it.
/// </summary>
/// <param name="Name">The file's name, such as <c>spec.md</c> or <c>review-code.json</c>.</param>
/// <param name="Text">What it holds.</param>
public sealed record JobFile(string Name, string Text);
