namespace Workshop.Config;

/// <summary>
///   The browser settings: each job's ports and the Palettes its screenshots use (docs/plans/workshop.md, "Browser").
/// </summary>
/// <param name="PortBase">The first port; a job's ports start at <c>PortBase + PortStride * issue</c>.</param>
/// <param name="PortStride">How many ports each job has: at least one each for the builder, the UX and the UI reviewer.</param>
/// <param name="Palettes">The Palettes each page is shot in, by their cookie value, such as <c>blue</c>.</param>
public sealed record BrowserSettings(int PortBase, int PortStride, IReadOnlyList<string> Palettes);
