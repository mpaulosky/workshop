// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LiveBuildProbeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Dashboards;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class LiveBuildProbeTests : IDisposable
{
	private const string Head = "1111111111111111111111111111111111111111";

	private const string NewHead = "2222222222222222222222222222222222222222";

	private static readonly BranchCommit s_tests = new("a1", ["checks/UserSearchTests.cs"]);

	private static readonly BranchCommit s_code = new("b2", ["app/UserSearch.cs"]);

	private static readonly BranchCommit s_mixed = new("c3", ["checks/UserSearchTests.cs", "app/UserSearch.cs"]);

	private readonly TempDirectory _root = new();
	private readonly ICommandRunner _git = Substitute.For<ICommandRunner>();
	private readonly IBranchChanges _branches = Substitute.For<IBranchChanges>();
	private readonly Clock _time = new(FixedTime.Noon);
	private readonly Job _job = Job.Start(42, "Add User search");

	public LiveBuildProbeTests()
	{
		Directory.CreateDirectory(Worktree);
		HeadIs(Head);
		Kind("change");
		CommitsAre();
	}

	private string Worktree => new JobFolders(_root.Path).For(42).Worktree;

	public void Dispose()
	{
		_root.Dispose();
	}

	[Theory]
	[InlineData("tests then code", true, true)]
	[InlineData("code then tests", true, false)]
	[InlineData("mixed", false, false)]
	[InlineData("tests only", true, false)]
	[InlineData("no commits", false, false)]
	[InlineData("refactor", false, true)]
	[InlineData("no intake", false, false)]
	public async Task ReadAsync_JobsCommits_SaysWhetherTestsCameFirstAndCodeAfter(
		string commits, bool tests, bool code)
	{
		// Arrange
		switch (commits)
		{
			case "tests then code":
				CommitsAre(s_tests, s_code);
				break;
			case "code then tests":
				CommitsAre(s_code, s_tests);
				break;
			case "mixed":
				CommitsAre(s_mixed);
				break;
			case "tests only":
				CommitsAre(s_tests);
				break;
			case "refactor":
				Kind("refactor");
				CommitsAre(s_code);
				break;
			case "no intake":
				File.Delete(Path.Combine(_root.Path, "factory", "jobs", "42", "intake.json"));
				CommitsAre(s_code);
				break;
		}

		// Act
		BuildSignals signals = await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		signals.Should().Be(new BuildSignals(tests, code));
	}

	[Theory]
	[InlineData("same head", 59, 1)]
	[InlineData("same head", 60, 2)]
	[InlineData("new head", 1, 2)]
	[InlineData("failed read", 30, 1)]
	public async Task ReadAsync_SameJobAgain_ReadsTheBranchAtMostOnceAMinutePerHead(
		string change, int seconds, int reads)
	{
		// Arrange
		if (change == "failed read")
		{
			_branches.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
				.Returns(Outcome<BranchChanges>.Fail("Git.Failed", "fatal: bad revision 'origin/main'"));
		}

		LiveBuildProbe probe = Probe();
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);
		_time.Now = _time.Now.AddSeconds(seconds);
		if (change == "new head")
		{
			HeadIs(NewHead);
		}

		// Act
		await probe.ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		await _branches.Received(reads)
			.ReadAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _git.Received(2).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args =>
				args.SequenceEqual(new[] { "--no-replace-objects", "-C", Worktree, "rev-parse", "HEAD" })),
			Arg.Any<CancellationToken>());
	}

	private LiveBuildProbe Probe()
	{
		return new LiveBuildProbe(
			new JobFolders(_root.Path), _git, _branches, new GateSettings(CodeFolders: ["app/"], TestFolders: ["checks/"]),
			_time);
	}

	private void HeadIs(string head)
	{
		_git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, head + "\n", string.Empty));
	}

	private void Kind(string kind)
	{
		string folder = Path.Combine(_root.Path, "factory", "jobs", "42");
		Directory.CreateDirectory(folder);
		File.WriteAllText(
			Path.Combine(folder, "intake.json"), $$"""{ "issue": 42, "kind": "{{kind}}", "risk": "low" }""");
	}

	// Only the job's worktree against origin/main is answered, so a read of anything else finds no branch.
	private void CommitsAre(params BranchCommit[] commits)
	{
		_branches.ReadAsync(Worktree, "origin/main", Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Ok(new BranchChanges(
				Head, "0000000000000000000000000000000000000000", true, [], commits, [])));
	}

	private sealed class Clock(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;
	}
}
