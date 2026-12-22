// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Router.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;
using Workshop.Jobs;

namespace Workshop.Routing;

/// <summary>
///   Picks a job's spec-writer, spec reviewer and builder models, and its reviewers and their models, from intake's
///   triage.
/// </summary>
public static class Router
{
	/// <summary>
	///   Code review always, by risk; security when the job touches security or changed protected paths; UX and UI
	///   when it touches the UI or changed a file a person sees.
	/// </summary>
	/// <param name="triage">Intake's triage.</param>
	/// <param name="routing">The routing table from <c>factory/config.json</c>.</param>
	/// <param name="protectedChanged">Whether the Manual Gate listed protected paths the job changed.</param>
	/// <param name="uiChanged">Whether the Gate listed changed files that match <c>uiPaths</c>.</param>
	/// <returns>The reviewers, in a fixed order: code, security, UX, UI.</returns>
	public static IReadOnlyList<ReviewerAssignment> Assign(
		Triage triage, ReviewRouting routing, bool protectedChanged = false, bool uiChanged = false)
	{
		ArgumentNullException.ThrowIfNull(triage);
		ArgumentNullException.ThrowIfNull(routing);
		string codeModel = triage.Risk switch
		{
			Risk.Low => routing.Code.Low,
			Risk.Medium => routing.Code.Medium,
			_ => routing.Code.High,
		};
		List<ReviewerAssignment> reviewers = [new(Reviewer.Code, codeModel)];
		if (protectedChanged || triage.Surfaces.Contains(Surface.Security))
		{
			reviewers.Add(new ReviewerAssignment(Reviewer.Security, routing.Security));
		}

		if (uiChanged || triage.Surfaces.Contains(Surface.Ui))
		{
			reviewers.Add(new ReviewerAssignment(Reviewer.Ux, routing.Ux));
			reviewers.Add(new ReviewerAssignment(Reviewer.Ui, routing.Ui));
		}

		return reviewers;
	}

	/// <summary>
	///   The spec-writer's model: the first override for the job's kind and risk, or the default.
	/// </summary>
	/// <param name="triage">Intake's triage.</param>
	/// <param name="routing">The routing table from <c>factory/config.json</c>.</param>
	/// <returns>The model alias.</returns>
	public static string SpecWriter(Triage triage, ReviewRouting routing)
	{
		ArgumentNullException.ThrowIfNull(triage);
		ArgumentNullException.ThrowIfNull(routing);
		SpecOverride? match = routing.Spec.Overrides.FirstOrDefault(rule =>
			JobKinds.Parse(rule.Kind) == triage.Kind
			&& string.Equals(rule.Risk, triage.Risk.ToString(), StringComparison.OrdinalIgnoreCase));
		return match?.Model ?? routing.Spec.Default;
	}

	/// <summary>
	///   The spec reviewer's model, never the spec-writer's for the job: <c>routing.specReview</c>'s model, or its
	///   alternate when the spec-writer runs on that model.
	/// </summary>
	/// <param name="triage">Intake's triage.</param>
	/// <param name="routing">The routing table from <c>factory/config.json</c>.</param>
	/// <returns>The model alias.</returns>
	public static string SpecReviewer(Triage triage, ReviewRouting routing)
	{
		ArgumentNullException.ThrowIfNull(triage);
		ArgumentNullException.ThrowIfNull(routing);
		SpecReviewRouting models = routing.SpecReviewRules;
		return models.Model == SpecWriter(triage, routing) ? models.Alternate : models.Model;
	}

	/// <summary>
	///   The builder's model for the job's risk, or null when <c>routing.builder</c> is left out, so the builder keeps
	///   the model its agent file names.
	/// </summary>
	/// <param name="triage">Intake's triage.</param>
	/// <param name="routing">The routing table from <c>factory/config.json</c>.</param>
	/// <returns>The model alias, or null.</returns>
	public static string? Builder(Triage triage, ReviewRouting routing)
	{
		ArgumentNullException.ThrowIfNull(triage);
		ArgumentNullException.ThrowIfNull(routing);
		return routing.Builder is not BuilderModels builder
			? null
			: triage.Risk switch
			{
				Risk.Low => builder.Low,
				Risk.Medium => builder.Medium,
				_ => builder.High,
			};
	}
}
