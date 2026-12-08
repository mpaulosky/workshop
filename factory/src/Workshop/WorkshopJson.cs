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
[JsonSerializable(typeof(Job))]
[JsonSerializable(typeof(GateReport))]
[JsonSerializable(typeof(TestBaseline))]
[JsonSerializable(typeof(IntakeTriage))]
[JsonSerializable(typeof(GateIntake))]
[JsonSerializable(typeof(JobRoute))]
[JsonSerializable(typeof(List<GitHubIssue>))]
[JsonSerializable(typeof(List<GitHubPullRequest>))]
[JsonSerializable(typeof(List<GitHubBranchPull>))]
[JsonSerializable(typeof(GitHubCheckRuns))]
[JsonSerializable(typeof(GitHubRef))]
[JsonSerializable(typeof(ShotReport))]
[JsonSerializable(typeof(PricesSection))]
[JsonSerializable(typeof(JobCost))]
internal sealed partial class WorkshopJson : JsonSerializerContext;
