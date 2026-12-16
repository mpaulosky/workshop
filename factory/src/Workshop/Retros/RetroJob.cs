// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RetroJob.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Costs;
using Workshop.Jobs;

namespace Workshop.Retros;

/// <summary>
///   What the retro reads of one job.
/// </summary>
/// <param name="Job">Its <c>job.json</c>.</param>
/// <param name="Kind">Intake's kind, or <see langword="null" /> when intake didn't settle one.</param>
/// <param name="Cost">
///   Its <c>cost.json</c>, or <see langword="null" /> before its merge or <c>cost.cs</c> wrote it.
/// </param>
/// <param name="Answers">Every Round's reviews and approval.</param>
public sealed record RetroJob(Job Job, JobKind? Kind, JobCost? Cost, JobAnswers Answers);
