// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LiveApproveProbeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Dashboards;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class LiveApproveProbeTests : IDisposable
{
	private const string Head = "1111111111111111111111111111111111111111";

	private const string NewHead = "2222222222222222222222222222222222222222";

	private static readonly CheckRun s_green = new("Checks", "completed", "success");

	private readonly TempDirectory _root = new();
	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly IPullRequests _pulls = Substitute.For<IPullRequests>();
	private readonly Clock _time = new(FixedTime.Noon);
	private readonly Job _job = Job.Start(42, "Add User search");

	public LiveApproveProbeTests()
	{
		Directory.CreateDirectory(Worktree);
		HeadIs(Head);
		Ancestor(0);
		_pulls.ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<IReadOnlyList<CheckRun>>.Ok([s_green]));
	}

	private string Worktree => Path.Combine(_root.Path, ".worktrees", "42");

	public void Dispose()
	{
		_root.Dispose();
	}

	[Fact]
	public async Task ReadAsync_BranchHoldsMainAndChecksGreen_SaysSyncedAndPassed()
	{
		// Arrange
		LiveApproveProbe probe = Probe();

		// Act
		ApproveSignals signals = await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(new ApproveSignals(true, ChecksState.Passed));
		await _git.Received().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.SequenceEqual(new[]
				{
					"--no-replace-objects", "-C", Worktree, "merge-base", "--is-ancestor", "origin/main", Head,
				})),
			Arg.Any<CancellationToken>());
		await _pulls.Received(1).ListCheckRunsAsync(Head, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_MainNotInTheBranch_SaysNotSynced()
	{
		// Arrange
		Ancestor(1);

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Synced.Should().BeFalse();
	}

	[Fact]
	public async Task ReadAsync_GitCantTellAncestry_LeavesSyncUnknown()
	{
		// Arrange
		Ancestor(128);

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Synced.Should().BeNull();
		signals.Checks.Should().Be(ChecksState.Passed);
	}

	[Theory]
	[InlineData("queued", null, ChecksState.Pending)]
	[InlineData("completed", "failure", ChecksState.Failed)]
	public async Task ReadAsync_ChecksNotGreen_SaysHowTheyStand(string status, string? conclusion, ChecksState expected)
	{
		// Arrange
		ChecksOnHead(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", status, conclusion)]));

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Checks.Should().Be(expected);
	}

	[Fact]
	public async Task ReadAsync_NoCheckOnTheHeadYet_SaysNone()
	{
		// Arrange
		ChecksOnHead(Outcome<IReadOnlyList<CheckRun>>.Ok([]));

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Checks.Should().Be(ChecksState.None);
	}

	[Fact]
	public async Task ReadAsync_GitHubFails_LeavesChecksUnknown()
	{
		// Arrange
		ChecksOnHead(Outcome<IReadOnlyList<CheckRun>>.Fail("GitHub.Failed", "offline"));

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(new ApproveSignals(true, null));
	}

	[Fact]
	public async Task ReadAsync_NoWorktree_ReadsTheBranchRef()
	{
		// Arrange
		Directory.Delete(Worktree);
		BranchesAre($"feature/42-add-user-search {NewHead}\n");

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(new ApproveSignals(true, ChecksState.Passed));
		await _git.Received().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[]
			{
				"--no-replace-objects", "-C", _root.Path, "for-each-ref", "--format=%(refname:lstrip=2) %(objectname)",
				"refs/heads/feature/42-*", "refs/heads/fix/42-*",
			})),
			Arg.Any<CancellationToken>());
		await _git.Received().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.SequenceEqual(new[]
				{
					"--no-replace-objects", "-C", _root.Path, "merge-base", "--is-ancestor", "origin/main", NewHead,
				})),
			Arg.Any<CancellationToken>());
		await _pulls.Received(1).ListCheckRunsAsync(NewHead, Arg.Any<CancellationToken>());
	}

	[Theory]
	[InlineData("")]
	[InlineData("feature/42-add-user-search " + Head + "\nfix/42-search " + NewHead + "\n")]
	[InlineData("feature/42-add-user-search\n")]
	public async Task ReadAsync_NoWorktreeAndNoOneBranch_AsksNothingMore(string branches)
	{
		// Arrange
		Directory.Delete(Worktree);
		BranchesAre(branches);

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(ApproveSignals.Unknown);
		await _git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("--is-ancestor")), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_NoWorktreeAndBranchesUnreadable_AsksNothingMore()
	{
		// Arrange
		Directory.Delete(Worktree);
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("for-each-ref")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "not a git repository"));

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(ApproveSignals.Unknown);
		await _pulls.DidNotReceive().ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_HeadUnreadable_AsksGitHubNothing()
	{
		// Arrange
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "not a git repository"));

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(ApproveSignals.Unknown);
		await _pulls.DidNotReceive().ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_GitMissing_LeavesEveryThingUnknown()
	{
		// Arrange
		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(127, string.Empty, "git couldn't be started"));

		// Act
		ApproveSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(ApproveSignals.Unknown);
	}

	[Fact]
	public async Task ReadAsync_AgainWithinAMinute_AsksGitHubOnce()
	{
		// Arrange
		LiveApproveProbe probe = Probe();
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);
		ChecksOnHead(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "failure")]));
		_time.Now = FixedTime.Noon.AddSeconds(59);

		// Act
		ApproveSignals signals = await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Checks.Should().Be(ChecksState.Passed);
		await _pulls.Received(1).ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_AfterAMinute_AsksGitHubAgain()
	{
		// Arrange
		LiveApproveProbe probe = Probe();
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);
		ChecksOnHead(Outcome<IReadOnlyList<CheckRun>>.Ok([new CheckRun("Checks", "completed", "failure")]));
		_time.Now = FixedTime.Noon.AddMinutes(1);

		// Act
		ApproveSignals signals = await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Checks.Should().Be(ChecksState.Failed);
		await _pulls.Received(2).ListCheckRunsAsync(Head, Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_GitHubFailureWithinAMinute_IsNotAskedAgain()
	{
		// Arrange
		ChecksOnHead(Outcome<IReadOnlyList<CheckRun>>.Fail("GitHub.Failed", "rate limited"));
		LiveApproveProbe probe = Probe();
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);
		_time.Now = FixedTime.Noon.AddSeconds(30);

		// Act
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		await _pulls.Received(1).ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_NewHeadWithinAMinute_AsksGitHubAboutIt()
	{
		// Arrange
		LiveApproveProbe probe = Probe();
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);
		HeadIs(NewHead);
		_time.Now = FixedTime.Noon.AddSeconds(5);

		// Act
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		await _pulls.Received(1).ListCheckRunsAsync(NewHead, Arg.Any<CancellationToken>());
	}

	private LiveApproveProbe Probe()
	{
		return new LiveApproveProbe(new JobFolders(_root.Path), _git, _pulls, _time);
	}

	private void HeadIs(string head)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, head + "\n", string.Empty));
	}

	private void BranchesAre(string output)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("for-each-ref")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, output, string.Empty));
	}

	private void Ancestor(int exitCode)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("--is-ancestor")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(exitCode, string.Empty, string.Empty));
	}

	private void ChecksOnHead(Outcome<IReadOnlyList<CheckRun>> answer)
	{
		_pulls.ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(answer);
	}

	private sealed class Clock(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;
	}
}
