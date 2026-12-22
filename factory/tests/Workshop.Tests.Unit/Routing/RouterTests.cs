// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RouterTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Jobs;
using Workshop.Routing;

namespace Workshop.Tests.Unit.Routing;

public sealed class RouterTests
{
	private static readonly ReviewRouting Routing =
		new(
			new CodeReviewModels("haiku", "sonnet", "opus"),
			"fable",
			"sonnet",
			"haiku",
			new SpecRouting(
				"opus",
				[new SpecOverride("test-fix", "low", "sonnet"), new SpecOverride("refactor", "low", "haiku")]),
			new BuilderModels("sonnet", "opus", "fable"));

	[Theory]
	[InlineData(Risk.Low, "haiku")]
	[InlineData(Risk.Medium, "sonnet")]
	[InlineData(Risk.High, "opus")]
	public void Assign_NoSurfaces_RoutesOnlyCodeReviewByRisk(Risk risk, string model)
	{
		// Arrange
		Triage triage = new(JobKind.Feature, risk, []);

		// Act
		IReadOnlyList<ReviewerAssignment> reviewers = Router.Assign(triage, Routing);

		// Assert
		reviewers.Should().Equal(new ReviewerAssignment(Reviewer.Code, model));
	}

	[Fact]
	public void Assign_EverySurface_AddsSecurityUxAndUiInThatOrder()
	{
		// Arrange
		Triage triage = new(JobKind.Feature, Risk.Low, [Surface.Ui, Surface.Security, Surface.Ui]);

		// Act
		IReadOnlyList<ReviewerAssignment> reviewers = Router.Assign(triage, Routing);

		// Assert
		reviewers.Should().Equal(
			new ReviewerAssignment(Reviewer.Code, "haiku"),
			new ReviewerAssignment(Reviewer.Security, "fable"),
			new ReviewerAssignment(Reviewer.Ux, "sonnet"),
			new ReviewerAssignment(Reviewer.Ui, "haiku"));
	}

	[Fact]
	public void Assign_UiChangedWithoutTheSurface_AddsUxAndUi()
	{
		// Arrange
		Triage triage = new(JobKind.Fix, Risk.Medium, []);

		// Act
		IReadOnlyList<ReviewerAssignment> reviewers = Router.Assign(triage, Routing, uiChanged: true);

		// Assert
		reviewers.Should().Equal(
			new ReviewerAssignment(Reviewer.Code, "sonnet"),
			new ReviewerAssignment(Reviewer.Ux, "sonnet"),
			new ReviewerAssignment(Reviewer.Ui, "haiku"));
	}

	[Fact]
	public void Assign_UiChangedAndTheSurface_AddsUxAndUiOnce()
	{
		// Arrange
		Triage triage = new(JobKind.Fix, Risk.Low, [Surface.Ui]);

		// Act
		IReadOnlyList<ReviewerAssignment> reviewers = Router.Assign(triage, Routing, uiChanged: true);

		// Assert
		reviewers.Select(reviewer => reviewer.Reviewer).Should().Equal(Reviewer.Code, Reviewer.Ux, Reviewer.Ui);
	}

	[Theory]
	[InlineData(JobKind.TestFix, Risk.Low, "sonnet")]
	[InlineData(JobKind.Refactor, Risk.Low, "haiku")]
	[InlineData(JobKind.TestFix, Risk.Medium, "opus")]
	[InlineData(JobKind.Refactor, Risk.High, "opus")]
	[InlineData(JobKind.Feature, Risk.Low, "opus")]
	[InlineData(JobKind.Fix, Risk.Low, "opus")]
	public void SpecWriter_KindAndRisk_TakesTheMatchingOverrideOrTheDefault(JobKind kind, Risk risk, string model)
	{
		// Arrange
		Triage triage = new(kind, risk, []);

		// Act
		string specWriter = Router.SpecWriter(triage, Routing);

		// Assert
		specWriter.Should().Be(model);
	}

	[Theory]
	[InlineData(Risk.Low, "sonnet")]
	[InlineData(Risk.Medium, "opus")]
	[InlineData(Risk.High, "fable")]
	public void Builder_Risk_TakesTheModelForThatRisk(Risk risk, string model)
	{
		// Arrange
		Triage triage = new(JobKind.Feature, risk, []);

		// Act
		string? builder = Router.Builder(triage, Routing);

		// Assert
		builder.Should().Be(model);
	}

	[Fact]
	public void Builder_NoBuilderRouting_IsNullSoTheAgentKeepsItsOwnModel()
	{
		// Arrange
		Triage triage = new(JobKind.Feature, Risk.High, []);
		ReviewRouting routing = Routing with { Builder = null };

		// Act
		string? builder = Router.Builder(triage, routing);

		// Assert
		builder.Should().BeNull();
	}

	// A model that reviews its own spec tends to miss what it missed when writing it. The writer here runs on opus, or by
	// an override on sonnet or haiku, so each case's model is the writer's for some job.
	[Theory]
	[InlineData(null, null)]
	[InlineData("opus", "fable")]
	[InlineData("sonnet", "opus")]
	[InlineData("haiku", "sonnet")]
	public void SpecReviewer_EveryKindAndRisk_DiffersFromTheSpecWriter(string? model, string? alternate)
	{
		// Arrange
		ReviewRouting routing = WithSpecReview(model, alternate);
		Triage[] triages = [.. Enum.GetValues<JobKind>()
			.SelectMany(kind => Enum.GetValues<Risk>().Select(risk => new Triage(kind, risk, [])))];

		// Act
		Triage[] reviewedByTheirWriter = [.. triages
			.Where(triage => Router.SpecReviewer(triage, routing) == Router.SpecWriter(triage, routing))];

		// Assert
		triages.Should().HaveCount(15);
		reviewedByTheirWriter.Should().BeEmpty();
	}

	// A low-risk test-fix has its spec written on sonnet, a low-risk refactor on haiku, and a feature on opus. Only the
	// refactor tells the built-in model from its alternate: the other two writers each run on one of them.
	[Theory]
	[InlineData(JobKind.Feature, "opus", "fable", "fable")]
	[InlineData(JobKind.TestFix, "opus", "fable", "opus")]
	[InlineData(JobKind.TestFix, "sonnet", "haiku", "haiku")]
	[InlineData(JobKind.Feature, null, null, "sonnet")]
	[InlineData(JobKind.TestFix, null, null, "opus")]
	[InlineData(JobKind.Refactor, null, null, "sonnet")]
	public void SpecReviewer_ModelAndSpecWriter_TakesTheModelOrTheAlternate(
		JobKind kind, string? model, string? alternate, string expected)
	{
		// Arrange
		Triage triage = new(kind, Risk.Low, []);

		// Act
		string specReviewer = Router.SpecReviewer(triage, WithSpecReview(model, alternate));

		// Assert
		specReviewer.Should().Be(expected);
	}

	private static ReviewRouting WithSpecReview(string? model, string? alternate)
	{
		return model is null || alternate is null
			? Routing
			: Routing with { SpecReview = new SpecReviewRouting(model, alternate) };
	}
}
