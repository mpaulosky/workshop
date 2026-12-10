// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AgentRunCost.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Costs;

/// <summary>
///   What one agent run of a job cost.
/// </summary>
/// <param name="Agent">The agent's type, such as <c>workshop-builder</c>.</param>
/// <param name="Description">The description the orchestrator gave the run, such as <c>#42 builder round 1</c>.</param>
/// <param name="PromptTokens">Every input token, cached or not.</param>
/// <param name="OutputTokens">The output tokens.</param>
/// <param name="Usd">The cost in US dollars, leaving out replies from models with no price.</param>
public sealed record AgentRunCost(string Agent, string Description, long PromptTokens, long OutputTokens, decimal Usd);
