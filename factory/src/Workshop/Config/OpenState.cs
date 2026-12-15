// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     OpenState.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.RegularExpressions;

namespace Workshop.Config;

/// <summary>
///   A state a page shows only after a click, such as an opened menu, which <c>shoot.cs</c> opens and shoots in each
///   Theme and Palette. The controls are the repository's own, so the Workshop names none.
/// </summary>
/// <param name="Route">The page, such as <c>/</c>.</param>
/// <param name="State">
///   The state's name in the shot's file, such as <c>mobile-menu</c>: lowercase words joined by hyphens. The file
///   joins it to the page's name with <c>_</c>, which no page's name has, so it never takes another shot's file.
/// </param>
/// <param name="Control">
///   The accessible name, as a regular expression, of the button that opens the state, such as <c>^Menu$</c>.
/// </param>
/// <param name="Width">The viewport's width in pixels the state shows at, such as 390 for a phone's menu.</param>
public sealed record OpenState(string Route, string State, string Control, int Width)
{
	/// <summary>The narrowest width a state can be shot at.</summary>
	public const int MinWidth = 320;

	/// <summary>The widest width a state can be shot at.</summary>
	public const int MaxWidth = 3840;

	/// <summary>
	///   Whether the entry can be shot: a route starting with <c>/</c>, a state of lowercase words joined by hyphens, a
	///   control that is a regular expression and isn't blank, and a width from <see cref="MinWidth" /> to
	///   <see cref="MaxWidth" />.
	/// </summary>
	/// <returns><c>true</c> when the entry can be used.</returns>
	public bool IsValid() =>
		Route is { Length: > 0 } && Route[0] == '/'
		&& IsStateName(State)
		&& AlertClicks.IsPattern(Control)
		&& Width is >= MinWidth and <= MaxWidth;

	private static bool IsStateName(string? state) =>
		state is not null && Regex.IsMatch(state, "^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.None, TimeSpan.FromSeconds(1));
}
