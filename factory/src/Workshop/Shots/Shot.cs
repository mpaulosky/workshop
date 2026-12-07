namespace Workshop.Shots;

/// <summary>
///   One screenshot: a page in one Theme and one Palette.
/// </summary>
/// <param name="Route">The page's route, such as <c>/admin/users</c>.</param>
/// <param name="Theme">The Theme's cookie value: <c>light</c> or <c>dark</c>.</param>
/// <param name="Palette">The Palette's cookie value, such as <c>blue</c>.</param>
/// <param name="File">The PNG's name in the job's <c>shots</c> folder.</param>
public sealed record Shot(string Route, string Theme, string Palette, string File);
