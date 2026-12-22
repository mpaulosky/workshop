// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ReviewRouting.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Config;

/// <summary>
///   <c>routing</c> in <c>factory/config.json</c>: which model each reviewer, the spec-writer, the spec reviewer and
///   the builder run on (factory/docs/workshop.md, "Models and routing"). Models are the aliases the agent
///   runner accepts: <c>haiku</c>, <c>sonnet</c>, <c>opus</c> and <c>fable</c>.
/// </summary>
/// <param name="Code">The code reviewer's model by risk; code review runs on every job.</param>
/// <param name="Security">The security reviewer's model, when intake flags <c>security</c>.</param>
/// <param name="Ux">The UX reviewer's model, when intake flags <c>ui</c>.</param>
/// <param name="Ui">The UI reviewer's model, when intake flags <c>ui</c>.</param>
/// <param name="Spec">The spec-writer's model by kind and risk.</param>
/// <param name="Builder">The builder's model by risk, or null to keep the model its agent file names.</param>
/// <param name="SpecReview">
///   The spec reviewer's model and its alternate; left out, <see cref="SpecReviewRouting.Default" />.
/// </param>
public sealed record ReviewRouting(
	CodeReviewModels Code,
	string Security,
	string Ux,
	string Ui,
	SpecRouting Spec,
	BuilderModels? Builder = null,
	SpecReviewRouting? SpecReview = null)
{
	/// <summary>
	///   The spec reviewer's models: <see cref="SpecReview" />, or <see cref="SpecReviewRouting.Default" /> when it's
	///   left out.
	/// </summary>
	public SpecReviewRouting SpecReviewRules => SpecReview ?? SpecReviewRouting.Default;
}
