// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ReviewerAssignment.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Routing;

/// <summary>
///   One reviewer a job gets, and the model it runs on.
/// </summary>
/// <param name="Reviewer">The reviewer.</param>
/// <param name="Model">The model alias.</param>
public sealed record ReviewerAssignment(Reviewer Reviewer, string Model);
