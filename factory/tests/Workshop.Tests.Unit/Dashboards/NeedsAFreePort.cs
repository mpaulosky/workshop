// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     NeedsAFreePort.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics.CodeAnalysis;

namespace Workshop.Tests.Unit.Dashboards;

/// <summary>
///   Tests that need a port to stay free between picking it and using it. They run while no other test does.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
[SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "xUnit requires a public collection definition.")]
public sealed class NeedsAFreePort;
