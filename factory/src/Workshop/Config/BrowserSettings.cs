// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     BrowserSettings.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   The browser settings: each job's ports and the Palettes its screenshots use (factory/docs/workshop.md, "Browser").
/// </summary>
/// <param name="PortBase">The first port; a job's ports start at <c>PortBase + PortStride * issue</c>.</param>
/// <param name="PortStride">How many ports each job has: at least one each for the builder, the UX and the UI reviewer.</param>
/// <param name="Palettes">The Palettes each page is shot in, by their cookie value, such as <c>blue</c>.</param>
/// <param name="Preview">The preview host the reviews run; left out, there's none and nothing to shoot.</param>
public sealed record BrowserSettings(
	int PortBase, int PortStride, IReadOnlyList<string> Palettes, PreviewSettings? Preview = null);
