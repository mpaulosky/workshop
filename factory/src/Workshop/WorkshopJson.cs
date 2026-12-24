// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorkshopJson.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json;
using System.Text.Json.Serialization;

using Workshop.Config;
using Workshop.Costs;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;
using Workshop.Shots;

namespace Workshop;

/// <summary>
///   Source-generated JSON for the Workshop's files. The scripts are file-based apps, which turn reflection-based
///   serialization off, so every type the Workshop reads or writes is listed here.
/// </summary>
[JsonSourceGenerationOptions(
	JsonSerializerDefaults.Web,
	WriteIndented = true,
	UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkshopConfig))]
[JsonSerializable(typeof(WorkshopStamp))]
[JsonSerializable(typeof(Job))]
[JsonSerializable(typeof(GateReport))]
[JsonSerializable(typeof(TestBaseline))]
[JsonSerializable(typeof(TurnHolder))]
[JsonSerializable(typeof(IntakeFile))]
[JsonSerializable(typeof(ReviewFile))]
[JsonSerializable(typeof(ApprovalFile))]
[JsonSerializable(typeof(JobRoute))]
[JsonSerializable(typeof(ResearchQuestionSet))]
[JsonSerializable(typeof(ResearchQuestion))]
[JsonSerializable(typeof(JobQuestion))]
[JsonSerializable(typeof(QuestionOption))]
[JsonSerializable(typeof(List<GitHubIssue>))]
[JsonSerializable(typeof(List<GitHubPullRequest>))]
[JsonSerializable(typeof(List<GitHubBranchPull>))]
[JsonSerializable(typeof(GitHubCreatedPull))]
[JsonSerializable(typeof(GitHubCheckRuns))]
[JsonSerializable(typeof(GitHubWorkflowRuns))]
[JsonSerializable(typeof(GitHubRef))]
[JsonSerializable(typeof(ShotReport))]
[JsonSerializable(typeof(PricesSection))]
[JsonSerializable(typeof(JobCost))]
[JsonSerializable(typeof(TestLessonsFile))]
internal sealed partial class WorkshopJson : JsonSerializerContext;
