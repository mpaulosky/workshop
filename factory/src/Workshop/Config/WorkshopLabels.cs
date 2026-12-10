// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorkshopLabels.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   The GitHub issue labels the Workshop reads and sets.
/// </summary>
/// <param name="Queue">Marks an issue waiting for the Workshop to build it.</param>
/// <param name="InProgress">Replaces <paramref name="Queue" /> while the Workshop works the issue.</param>
/// <param name="NeedsInfo">Set while intake waits on the issue's author.</param>
/// <param name="NeedsHuman">Set while an escalated job waits on a person.</param>
public sealed record WorkshopLabels(string Queue, string InProgress, string NeedsInfo, string NeedsHuman);
