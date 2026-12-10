// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RouterTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Routing;

namespace Workshop.Tests.Unit.Routing;

public sealed class RouterTests
{
	private static readonly ReviewRouting Routing =
		new(new CodeReviewModels("haiku", "sonnet", "opus"), "fable", "sonnet", "haiku");

	[Theory]
	[InlineData(Risk.Low, "haiku")]
	[InlineData(Risk.Medium, "sonnet")]
	[InlineData(Risk.High, "opus")]
	public void Assign_NoSurfaces_RoutesOnlyCodeReviewByRisk(Risk risk, string model)
	{
		// Arrange
		Triage triage = new(risk, []);

		// Act
		IReadOnlyList<ReviewerAssignment> reviewers = Router.Assign(triage, Routing);

		// Assert
		reviewers.Should().Equal(new ReviewerAssignment(Reviewer.Code, model));
	}

	[Fact]
	public void Assign_EverySurface_AddsSecurityUxAndUiInThatOrder()
	{
		// Arrange
		Triage triage = new(Risk.Low, [Surface.Ui, Surface.Security, Surface.Ui]);

		// Act
		IReadOnlyList<ReviewerAssignment> reviewers = Router.Assign(triage, Routing);

		// Assert
		reviewers.Should().Equal(
			new ReviewerAssignment(Reviewer.Code, "haiku"),
			new ReviewerAssignment(Reviewer.Security, "fable"),
			new ReviewerAssignment(Reviewer.Ux, "sonnet"),
			new ReviewerAssignment(Reviewer.Ui, "haiku"));
	}
}
