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
	[InlineData("failed files read", 30, 1)]
	public async Task ReadAsync_SameJobAgain_ReadsTheBranchAtMostOnceAMinutePerHead(
		string change, int seconds, int reads)
	{
		// Arrange
		if (change == "failed read")
		{
			ReadFails("rev-list", "fatal: bad revision 'origin/main..HEAD'");
		}
		else if (change == "failed files read")
		{
			CommitsAre(s_tests);
			ReadFails("diff-tree", "fatal: unable to read tree");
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
		await _git.Received(reads).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-list")),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
		await _git.Received(2).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.SequenceEqual(new[]
			{
				"-C", Worktree, "--no-replace-objects", "--no-lazy-fetch", "--no-optional-locks", "-c",
				"core.commitGraph=false", "-c", "advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false",
				"--shallow-file", string.Empty, "rev-parse", "HEAD",
			})),
			Arg.Any<IReadOnlyDictionary<string, string>>(),
			Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task ReadAsync_FsmonitorProgramInTheWorktreesConfig_ReadsTheCommitsWithoutRunningIt()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner git = new("git");
		await RepositoryAsync(git);
		(string program, string marker) = MarkerProgram();
		await RealGit(git, "config", "core.fsmonitor", program);

		// Git runs the program, so a read that leaves no marker didn't run it.
		await RealGit(git, "status");
		File.Exists(marker).Should().BeTrue();
		File.Delete(marker);

		// Act
		BuildSignals signals = await Probe(git).ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		File.Exists(marker).Should().BeFalse("the probe runs no program the worktree's git config names");
		signals.Should().Be(new BuildSignals(true, true));
	}

	[Theory]
	[InlineData("commit")]
	[InlineData("tree")]
	public async Task ReadAsync_PromisorRemoteProgramAndAMissingObject_TellsNothingWithoutRunningIt(string missing)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		ProcessCommandRunner git = new("git");
		await RepositoryAsync(git);
		(string program, string marker) = MarkerProgram();
		(string Object, string[] Read) needed = missing == "commit"
			? ("refs/remotes/origin/main", ["rev-list", "--reverse", "--no-merges", "origin/main..HEAD"])
			: ("HEAD^{tree}", ["diff-tree", "--no-commit-id", "--name-only", "-r", "-z", "HEAD"]);
		string id = (await RealGit(git, "rev-parse", needed.Object)).Trim();
		await RealGit(git, "config", "core.repositoryFormatVersion", "1");
		await RealGit(git, "config", "extensions.partialClone", "origin");
		await RealGit(git, "config", "remote.origin.url", _root.Path);
		await RealGit(git, "config", "remote.origin.promisor", "true");
		await RealGit(git, "config", "remote.origin.uploadpack", program);
		File.Delete(Path.Combine(Worktree, ".git", "objects", id[..2], id[2..]));

		// The plain read fetches the missing object, which runs the program, so no marker means no fetch.
		await git.RunAsync(["-C", Worktree, .. needed.Read], TestContext.Current.CancellationToken);
		File.Exists(marker).Should().BeTrue();
		File.Delete(marker);

		// Act
		BuildSignals signals = await Probe(git).ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		File.Exists(marker).Should().BeFalse("the probe runs no program the worktree's git config names");
		signals.Should().Be(BuildSignals.Unknown);
	}

	[Fact]
	public async Task ReadAsync_BranchWithCommits_RunsEveryObjectReadWithItsProtections()
	{
		// Arrange
		List<(string Command, string? GraftFile, string? NoLazyFetch)> calls = [];
		RecordEveryCall((args, environment) =>
			calls.Add((
				string.Join('|', args),
				environment?.GetValueOrDefault("GIT_GRAFT_FILE"),
				environment?.GetValueOrDefault("GIT_NO_LAZY_FETCH"))));

		// Act
		await Probe().ReadAsync(_job, TestContext.Current.CancellationToken);

		// Assert
		string protections = $"-C|{Worktree}|--no-replace-objects|--no-lazy-fetch|--no-optional-locks|"
			+ "-c|core.commitGraph=false|-c|advice.graftFileDeprecated=false|-c|core.fsmonitor=false|--shallow-file||";
		calls.Should().Equal(
			(protections + "rev-parse|HEAD", "/dev/null", "1"),
			(protections + "rev-list|--reverse|--no-merges|origin/main..HEAD", "/dev/null", "1"),
			(protections + "diff-tree|--no-commit-id|--name-only|-r|-z|--no-textconv|a1", "/dev/null", "1"),
			(protections + "diff-tree|--no-commit-id|--name-only|-r|-z|--no-textconv|b2", "/dev/null", "1"));
	}

	private LiveBuildProbe Probe(ICommandRunner? git = null)
	{
		return new LiveBuildProbe(
			new JobFolders(_root.Path), git ?? _git, new GateSettings(CodeFolders: ["app/"], TestFolders: ["checks/"]),
			_time);
	}

	private void HeadIs(string head)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, head + "\n", string.Empty));
	}

	private void Kind(string kind)
	{
		string folder = Path.Combine(_root.Path, "factory", "jobs", "42");
		Directory.CreateDirectory(folder);
		File.WriteAllText(
			Path.Combine(folder, "intake.json"), $$"""{ "issue": 42, "kind": "{{kind}}", "risk": "low" }""");
	}

	// Only the job's worktree, and origin/main..HEAD in it, is answered, so a read of anything else fails. As git does,
	// it lists the newest commit first without --reverse, and ends each path with a line feed without -z. The head is
	// HeadIs's to answer.
	private void CommitsAre(params BranchCommit[] commits)
	{
		CommandResult Answer(IReadOnlyList<string> args)
		{
			if (args is not ["-C", _, ..] || args[1] != Worktree)
			{
				return new CommandResult(128, string.Empty, "fatal: not a git repository");
			}

			if (args.Contains("rev-list") && args[^1] == "origin/main..HEAD")
			{
				IEnumerable<BranchCommit> listed = args.Contains("--reverse") ? commits : commits.Reverse();
				return new CommandResult(0, string.Concat(listed.Select(commit => commit.Sha + "\n")), string.Empty);
			}

			if (args.Contains("diff-tree") && commits.SingleOrDefault(commit => commit.Sha == args[^1]) is { } read)
			{
				char end = args.Contains("-z") ? '\0' : '\n';
				return new CommandResult(0, string.Concat(read.Paths.Select(path => path + end)), string.Empty);
			}

			return new CommandResult(128, string.Empty, "fatal: bad revision");
		}

		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => !args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>()));
	}

	// Set after CommitsAre, so every other read still answers.
	private void ReadFails(string command, string error)
	{
		_git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains(command)),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, error));
	}

	// Answers every call, through either overload and whatever its options, so a read that lost some still runs and is
	// judged by what was recorded.
	private void RecordEveryCall(Action<IReadOnlyList<string>, IReadOnlyDictionary<string, string>?> record)
	{
		CommandResult Answer(IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? environment)
		{
			record(args, environment);
			string output = args.Contains("rev-list") ? "a1\nb2\n" : args.Contains("rev-parse") ? Head + "\n" : string.Empty;
			return new CommandResult(0, output, string.Empty);
		}

		_git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>(), null));
		_git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(),
				Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(call => Answer(call.Arg<IReadOnlyList<string>>(), call.Arg<IReadOnlyDictionary<string, string>>()));
	}

	// Makes the job's worktree a real repository, whose branch commits tests and then code after its local origin/main,
	// and which commits without a person's settings.
	private async Task RepositoryAsync(ICommandRunner git)
	{
		await RealGit(git, "init", "--initial-branch=main");
		await RealGit(git, "config", "user.email", "tests@example.invalid");
		await RealGit(git, "config", "user.name", "Tests");
		await RealGit(git, "config", "commit.gpgsign", "false");
		await RealGit(git, "config", "core.hooksPath", "no-hooks");
		await CommitFileAsync(git, "start.txt");
		await RealGit(git, "update-ref", "refs/remotes/origin/main", "HEAD");
		await CommitFileAsync(git, "checks/UserSearchTests.cs");
		await CommitFileAsync(git, "app/UserSearch.cs");
	}

	private async Task CommitFileAsync(ICommandRunner git, string file)
	{
		string path = Path.Combine(Worktree, file);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, file + "\n", TestContext.Current.CancellationToken);
		await RealGit(git, "add", file);
		await RealGit(git, "commit", "-m", file);
	}

	private async Task<string> RealGit(ICommandRunner git, params string[] args)
	{
		CommandResult result = await git.RunAsync(["-C", Worktree, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}

	// A command that runs a script outside the worktree, for git's config to name, and the file the script writes.
	private (string Program, string Marker) MarkerProgram()
	{
		string script = Path.Combine(_root.Path, "program.sh");
		string marker = Path.Combine(_root.Path, "program-ran");
		File.WriteAllText(script, $"echo ran > '{marker}'\nexit 1\n");
		return ($"sh '{script}'", marker);
	}

	private sealed class Clock(DateTimeOffset now) : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = now;

		public override DateTimeOffset GetUtcNow() => Now;
	}
}
