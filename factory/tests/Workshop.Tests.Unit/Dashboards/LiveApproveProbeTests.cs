// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LiveApproveProbeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Cleanup;
using Workshop.Dashboards;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Tests.Unit.Gates;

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
				args.SequenceEqual(Read(Worktree, "merge-base", "--is-ancestor", "origin/main", Head))),
			Arg.Is<IReadOnlyDictionary<string, string>>(variables => Written(variables) == WorktreeGitTests.Variables),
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
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(Read(
				_root.Path, "for-each-ref", "--format=%(refname:lstrip=2) %(objectname)", "refs/heads/feature/42-*",
				"refs/heads/fix/42-*"))),
			Arg.Is<IReadOnlyDictionary<string, string>>(variables => Written(variables) == WorktreeGitTests.Variables),
			Arg.Any<CancellationToken>());
		await _git.Received().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.SequenceEqual(Read(_root.Path, "merge-base", "--is-ancestor", "origin/main", NewHead))),
			Arg.Is<IReadOnlyDictionary<string, string>>(variables => Written(variables) == WorktreeGitTests.Variables),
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
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("--is-ancestor")),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		await _pulls.DidNotReceive().ListCheckRunsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_NoWorktreeAndBranchesUnreadable_AsksNothingMore()
	{
		// Arrange
		Directory.Delete(Worktree);
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("for-each-ref")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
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
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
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
		_git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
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

	// The dashboard runs outside the sandbox, and git fetches a commit the repository lacks from a promisor remote by
	// itself, with the program the config names: the probe's merge-base fails instead, which leaves sync unknown.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ReadAsync_PromisorRemoteProgramAndAMissingMain_LeavesSyncUnknownWithoutRunningIt(bool worktree)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		ProcessCommandRunner git = new("git");
		(string folder, string head) = await RealJobAsync(git, worktree);
		await planted.PromisorAsync(git, folder, "planted");
		await WorktreeGitTests.DeleteObjectAsync(git, folder, "origin/main");
		await planted.ControlAsync(git, folder, ["promisor"], [], "merge-base", "--is-ancestor", "origin/main", head);
		LiveApproveProbe probe = new(new JobFolders(_root.Path), git, _pulls, _time);

		// Act
		ApproveSignals signals = await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		planted.Ran("promisor").Should().BeFalse("the probe fetches no commit the repository lacks");
		signals.Should().Be(new ApproveSignals(null, ChecksState.Passed));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ReadAsync_WithAndWithoutAWorktree_RunsEveryReadWithTheProtections(bool worktree)
	{
		// Arrange
		// Every call is answered, through either overload and whatever its options, and judged by what was recorded.
		List<(string Line, string? Variables)> calls = [];
		CommandResult Answer(IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? variables)
		{
			calls.Add((string.Join('|', args), variables is null ? null : Written(variables)));
			string output = args.Contains("rev-parse") ? Head + "\n"
				: args.Contains("for-each-ref") ? $"feature/42-add-user-search {Head}\n"
				: string.Empty;
			return new CommandResult(0, output, string.Empty);
		}

		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>(), null));
		_git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>(), call.Arg<IReadOnlyDictionary<string, string>>()));
		if (!worktree)
		{
			Directory.Delete(Worktree);
		}

		// Act
		await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		string folder = worktree ? Worktree : _root.Path;
		string read = $"-C|{folder}|{WorktreeGitTests.Options}";
		string first = worktree
			? "rev-parse|HEAD"
			: "for-each-ref|--format=%(refname:lstrip=2) %(objectname)|refs/heads/feature/42-*|refs/heads/fix/42-*";
		calls.Should().Equal(
			(read + first, WorktreeGitTests.Variables),
			(read + $"merge-base|--is-ancestor|origin/main|{Head}", WorktreeGitTests.Variables));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ReadAsync_ProgramsInTheConfig_SaysSyncedAndPassedWithoutRunningThem(bool worktree)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		using TempDirectory outside = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		WorktreeGitTests.RecordingGit git = new(new ProcessCommandRunner("git"));
		(string folder, string head) = await RealJobAsync(git, worktree);
		await planted.FsmonitorAsync(git, folder);
		await planted.FilterAsync(git, folder, "start.txt");
		await planted.ControlAsync(git, folder, ["fsmonitor", "planted"], ["start.txt"]);
		await planted.PromisorAsync(git, folder, "planted");
		git.Calls.Clear();
		LiveApproveProbe probe = new(new JobFolders(_root.Path), git, _pulls, _time);

		// Act
		ApproveSignals signals = await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().BeEmpty("no program the config names may run");
		signals.Should().Be(new ApproveSignals(true, ChecksState.Passed));
		await _pulls.Received(1).ListCheckRunsAsync(head, Arg.Any<CancellationToken>());
		string read = $"-C|{folder}|{WorktreeGitTests.Options}";
		string first = worktree
			? "rev-parse|HEAD"
			: "for-each-ref|--format=%(refname:lstrip=2) %(objectname)|refs/heads/feature/42-*|refs/heads/fix/42-*";
		git.Calls.Should().Equal(
			(read + first, WorktreeGitTests.Variables),
			(read + $"merge-base|--is-ancestor|origin/main|{head}", WorktreeGitTests.Variables));
	}

	// The dashboard hands the probe a GhPullRequests over CleanCli.Gh: with no trusted repository gh would ask the
	// repository the checkout's origin names, so it never runs, and the board shows the checks as unknown, never as
	// passed, as none or as a failure of the whole read.
	[Theory]
	[InlineData(null, "octo/app")]
	[InlineData("octo/app", "octo/other")]
	public async Task ReadAsync_NoTrustedRepository_LeavesChecksUnknownWithoutRunningGh(
		string? repository, string trusted)
	{
		// Arrange: a gh that would answer with one green check run, through either overload, if it were asked
		RecordingGh gh = new(new CommandResult(
			0,
			"""
			{ "total_count": 1,
			  "check_runs": [ { "id": 11, "name": "Checks", "status": "completed", "conclusion": "success",
			  "app": { "id": 15368 }, "check_suite": { "id": 501 } } ] }
			""",
			string.Empty));
		GhPullRequests pulls = new(CleanCli.Gh(gh, repository, [trusted]));
		LiveApproveProbe probe = new(new JobFolders(_root.Path), _git, pulls, _time);

		// Act
		Func<Task<ApproveSignals>> read = () => probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		ApproveSignals signals = (await read.Should().NotThrowAsync()).Subject;
		signals.Should().Be(new ApproveSignals(true, null));
		gh.Calls.Should().BeEmpty("gh would fill the repository from the checkout's origin");
	}

	// A real repository in the root, whose origin/main is main's second commit, and the job's branch one commit on
	// from it: in the job's worktree, or, with none, checked out in the main checkout. Answers the folder the probe
	// reads and the branch's head.
	private async Task<(string Folder, string Head)> RealJobAsync(ICommandRunner git, bool worktree)
	{
		const string Branch = "feature/42-add-user-search";
		string root = await WorktreeGitTests.NewRepositoryAsync(git, _root.Path, "start.txt", "main.txt");
		await WorktreeGitTests.GitAsync(git, root, "update-ref", "refs/remotes/origin/main", "HEAD");
		if (worktree)
		{
			await WorktreeGitTests.GitAsync(git, root, "worktree", "add", Worktree, "-b", Branch);
		}
		else
		{
			Directory.Delete(Worktree);
			await WorktreeGitTests.GitAsync(git, root, "switch", "-c", Branch);
		}

		string folder = worktree ? Worktree : root;
		return (folder, await WorktreeGitTests.CommitFileAsync(git, folder, "work.txt", "work\n"));
	}

	// A read's command line: the folder, the options every read carries, then the command.
	private static string[] Read(string folder, params string[] command)
	{
		return ["-C", folder, .. WorktreeGitTests.Options.Split('|')[..^1], .. command];
	}

	private static string Written(IReadOnlyDictionary<string, string> variables)
	{
		return string.Join('|', variables.OrderBy(variable => variable.Key, StringComparer.Ordinal)
			.Select(variable => $"{variable.Key}={variable.Value}"));
	}

	private LiveApproveProbe Probe()
	{
		return new LiveApproveProbe(new JobFolders(_root.Path), _git, _pulls, _time);
	}

	private void HeadIs(string head)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, head + "\n", string.Empty));
	}

	private void BranchesAre(string output)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("for-each-ref")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, output, string.Empty));
	}

	private void Ancestor(int exitCode)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("--is-ancestor")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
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

	// A gh that records each call, through either overload, and gives every one the same answer.
	private sealed class RecordingGh(CommandResult answer) : ICommandRunner
	{
		public List<string> Calls { get; } = [];

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			Calls.Add(string.Join('|', args));
			return Task.FromResult(answer);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Calls.Add(string.Join('|', args));
			return Task.FromResult(answer);
		}
	}
}
