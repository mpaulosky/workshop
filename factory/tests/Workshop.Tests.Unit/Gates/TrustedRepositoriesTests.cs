// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TrustedRepositoriesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

public sealed class TrustedRepositoriesTests
{
	[Fact]
	public void Parse_NamesSeparatedBySpacesOrCommas_KeepsEachOnce()
	{
		// Arrange

		// Act
		IReadOnlyList<string> trusted = TrustedRepositories.Parse(" owner/app,owner/Other\tOWNER/APP\n owner/third ");

		// Assert
		trusted.Should().Equal("owner/app", "owner/Other", "owner/third");
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("app")]
	[InlineData("owner/app/extra")]
	[InlineData("../app")]
	public void Parse_NothingOrNotOwnerAndName_TrustsNothing(string? value)
	{
		// Arrange

		// Act
		IReadOnlyList<string> trusted = TrustedRepositories.Parse(value);

		// Assert
		trusted.Should().BeEmpty();
	}

	[Theory]
	[InlineData("owner/app", true)]
	[InlineData("Owner/App", true)]
	[InlineData("owner/other", false)]
	public void Contains_ComparesAsGitHubDoes_IgnoringCase(string repository, bool expected)
	{
		// Arrange
		IReadOnlyList<string> trusted = TrustedRepositories.Parse("owner/app");

		// Act
		bool contains = TrustedRepositories.Contains(trusted, repository);

		// Assert
		contains.Should().Be(expected);
	}
}
