namespace Workshop.Issues;

/// <summary>
///   An open issue labelled for the Workshop.
/// </summary>
/// <param name="Number">The issue number.</param>
/// <param name="Title">The issue's title, with any control characters replaced by spaces.</param>
public sealed record QueuedIssue(int Number, string Title);
