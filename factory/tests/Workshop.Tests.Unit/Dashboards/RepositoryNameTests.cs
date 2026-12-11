// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RepositoryNameTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Dashboards;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class RepositoryNameTests
{
	private const string Checkout = "/home/someone/github/Auth0-Management";

	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();

	[Theory]
	[InlineData("https://github.com/mpaulosky/Articles.git")]
	[InlineData("https://github.com/mpaulosky/Articles")]
	[InlineData("https://github.com/mpaulosky/Articles/")]
	[InlineData("git@github.com:mpaulosky/Articles.git")]
	[InlineData("ssh://git@github.com/mpaulosky/Articles.git")]
	[InlineData("/srv/git/Articles.git")]
	public void From_OriginUrl_IsItsLastSegmentWithoutGit(string origin)
	{
		// Arrange

		// Act
		string name = RepositoryName.From(origin, Checkout);

		// Assert
		name.Should().Be("Articles");
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("  ")]
	[InlineData("https://github.com/")]
	public void From_NoUsableOrigin_IsTheCheckoutsFolderName(string? origin)
	{
		// Arrange

		// Act
		string name = RepositoryName.From(origin, Checkout + "/");

		// Assert
		name.Should().Be("Auth0-Management");
	}

	[Fact]
	public async Task ReadAsync_Origin_AsksGitForItInTheCheckout()
	{
		// Arrange
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(
					args => args.SequenceEqual(new[] { "-C", Checkout, "remote", "get-url", "origin" })),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "https://github.com/mpaulosky/Articles.git\n", string.Empty));

		// Act
		string name = await RepositoryName.ReadAsync(_git, Checkout, TestContext.Current.CancellationToken);

		// Assert
		name.Should().Be("Articles");
	}

	[Fact]
	public async Task ReadAsync_NoOrigin_IsTheCheckoutsFolderName()
	{
		// Arrange
		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(2, string.Empty, "error: No such remote 'origin'"));

		// Act
		string name = await RepositoryName.ReadAsync(_git, Checkout, TestContext.Current.CancellationToken);

		// Assert
		name.Should().Be("Auth0-Management");
	}
}
