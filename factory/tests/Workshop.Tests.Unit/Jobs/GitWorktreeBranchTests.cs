// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitWorktreeBranchTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class GitWorktreeBranchTests
{
	private static readonly string[] BranchArgs = ["-C", "/repo/.worktrees/42", "symbolic-ref", "--short", "-q", "HEAD"];

	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly GitWorktreeBranch _sut;

	public GitWorktreeBranchTests()
	{
		_sut = new GitWorktreeBranch(_git);
	}

	[Fact]
	public async Task ReadAsync_OnABranch_ReturnsItsShortName()
	{
		// Arrange
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(BranchArgs)), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "feature/42-add-search\n", string.Empty));

		// Act
		Outcome<string> branch = await _sut.ReadAsync("/repo/.worktrees/42", TestContext.Current.CancellationToken);

		// Assert
		branch.Value.Should().Be("feature/42-add-search");
	}

	[Theory]
	[InlineData(1, "", "", "/repo/.worktrees/42 is on no branch.")]
	[InlineData(128, "", "fatal: cannot change to '/repo/.worktrees/42'\n", "fatal: cannot change to '/repo/.worktrees/42'")]
	[InlineData(0, "\n", "", "/repo/.worktrees/42 is on no branch.")]
	public async Task ReadAsync_NoBranch_RefusesWithNoBranch(int exitCode, string output, string error, string message)
	{
		// Arrange
		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(exitCode, output, error));

		// Act
		Outcome<string> branch = await _sut.ReadAsync("/repo/.worktrees/42", TestContext.Current.CancellationToken);

		// Assert
		branch.ErrorCode.Should().Be("Job.NoBranch");
		branch.Message.Should().Be(message);
	}
}
