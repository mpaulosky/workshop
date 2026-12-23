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
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Jobs;

public sealed class GitWorktreeBranchTests
{
	private static readonly string[] BranchArgs =
	[
		"-C", "/repo/.worktrees/42", "--no-replace-objects", "--no-lazy-fetch", "--no-optional-locks", "-c",
		"core.commitGraph=false", "-c", "advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false", "--shallow-file",
		"", "symbolic-ref", "--short", "-q", "HEAD",
	];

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
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(BranchArgs)),
				Arg.Is<IReadOnlyDictionary<string, string>>(variables =>
					variables.Count == 2 && variables.GetValueOrDefault("GIT_GRAFT_FILE") == "/dev/null"
					&& variables.GetValueOrDefault("GIT_NO_LAZY_FETCH") == "1"),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "feature/42-add-search\n", string.Empty));

		// Act
		Outcome<string> branch = await _sut.ReadAsync("/repo/.worktrees/42", TestContext.Current.CancellationToken);

		// Assert
		branch.Value.Should().Be("feature/42-add-search");
	}

	[Theory]
	[InlineData(1, "", "", "/repo/.worktrees/42 is on no branch.")]
	[InlineData(128, "", "fatal: no such folder\n", "fatal: no such folder")]
	[InlineData(0, "\n", "", "/repo/.worktrees/42 is on no branch.")]
	public async Task ReadAsync_NoBranch_RefusesWithNoBranch(int exitCode, string output, string error, string message)
	{
		// Arrange
		_git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(exitCode, output, error));

		// Act
		Outcome<string> branch = await _sut.ReadAsync("/repo/.worktrees/42", TestContext.Current.CancellationToken);

		// Assert
		branch.ErrorCode.Should().Be("Job.NoBranch");
		branch.Message.Should().Be(message);
	}

	// job.cs pr runs outside the sandbox, and a job's commands can write the worktree's git config: the read of its
	// branch runs no program that names, and fetches nothing, with the head's commit gone.
	[Fact]
	public async Task ReadAsync_ProgramsInTheWorktreesConfig_ReadsTheBranchWithTheProtections()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory folder = new();
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		WorktreeGitTests.RecordingGit git = new(new ProcessCommandRunner("git"));
		string worktree =
			await WorktreeGitTests.NewRepositoryAsync(git, Path.Combine(folder.Path, "42"), "start.txt", "work.txt");
		await WorktreeGitTests.GitAsync(git, worktree, "switch", "-c", "feature/42-add-search");
		await planted.FsmonitorAsync(git, worktree);
		await planted.FilterAsync(git, worktree, "start.txt");
		await planted.ControlAsync(git, worktree, ["fsmonitor", "planted"], ["start.txt"]);
		await planted.PromisorAsync(git, worktree, "planted");
		await WorktreeGitTests.DeleteObjectAsync(git, worktree, "HEAD");
		git.Calls.Clear();

		// Act
		Outcome<string> branch = await new GitWorktreeBranch(git)
			.ReadAsync(worktree, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("no program the config names may run");
		branch.Value.Should().Be("feature/42-add-search");
		git.Calls.Should().Equal(
			($"-C|{worktree}|{WorktreeGitTests.Options}symbolic-ref|--short|-q|HEAD", WorktreeGitTests.Variables));
	}
}
