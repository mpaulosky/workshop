// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobStage.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

namespace Workshop.Jobs;

/// <summary>
///   Where a job is in the pipeline (docs/plans/workshop.md, "The pipeline").
/// </summary>
public enum JobStage
{
	/// <summary>Intake decides whether to accept the issue.</summary>
	Intake,

	/// <summary>Intake asked the issue's author for more information.</summary>
	NeedsInfo,

	/// <summary>Intake rejected the issue. Final.</summary>
	Rejected,

	/// <summary>The spec-writer writes the spec.</summary>
	Spec,

	/// <summary>The builder works test-first in the job's worktree.</summary>
	Build,

	/// <summary>The gate runs the checks before anything is pushed.</summary>
	Gate,

	/// <summary>The routed reviewers review the pull request.</summary>
	Review,

	/// <summary>The approver merges or escalates.</summary>
	Approve,

	/// <summary>The pull request merged. Final.</summary>
	Merged,

	/// <summary>The job waits on a person.</summary>
	Escalated,
}
