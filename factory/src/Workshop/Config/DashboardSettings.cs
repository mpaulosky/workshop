// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardSettings.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   The dashboard's settings. A repository that runs its board beside another repository's gives it its own port.
/// </summary>
/// <param name="Port">The port <c>dashboard.cs --serve</c> uses when given none.</param>
public sealed record DashboardSettings(int Port);
