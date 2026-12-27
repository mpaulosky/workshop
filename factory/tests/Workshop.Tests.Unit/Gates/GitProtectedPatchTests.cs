// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitProtectedPatchTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

// These run git in a scratch repository, as the Gate does in a job's worktree.
public sealed class GitProtectedPatchTests : IDisposable
{
	private const string Workflow = ".github/workflows/ci.yml";
	private const string Script = "scripts/run.sh";

	// The line of Script the job's branch replaces, counted from 1: its first changed line and its last.
	private const int Changed = 16;
	private const int Lines = 31;

	// A loose object's file name: the 38 hex digits after the two that name its folder.
	private const string KeptObject = "0123456789abcdef0123456789abcdef012345";

	// The full commit ids a scripted git resolves the names it's given to: main's, and the head's.
	private const string ResolvedMain = "0123456789abcdef0123456789abcdef01234567";
	private const string ResolvedHead = "89abcdef0123456789abcdef0123456789abcdef";

	private readonly TempDirectory _scratch = new();

	// Where a read makes its checked repository when a test names no other folder, never the person's own cache.
	private readonly TempDirectory _checked = new();
	private readonly GitProtectedPatch _sut;

	public GitProtectedPatchTests()
	{
		_sut = new GitProtectedPatch(new ScratchGit(), _checked.Path);
	}

	private string Tree => _scratch.Path;

	public void Dispose()
	{
		_scratch.Dispose();
		_checked.Dispose();
	}

	// A person's go-ahead holds across a clean merge of main, so main moving on doesn't need a second one.
	[Fact]
	public async Task ReadAsync_AfterACleanMergeOfMain_KeepsTheId()
	{
		// Arrange
		string firstMain = await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync(firstMain, "HEAD")).Value!;
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("main moves on", ("src/Other.cs", "class Other {}\n"));
		await GitAsync("update-ref", "refs/remotes/origin/main", "main");
		await GitAsync("checkout", "-q", "feature/1-ci");
		await GitAsync("merge", "-q", "--no-edit", "main");
		string mergedMain = await CommitOfAsync("main");

		// Act
		Outcome<string> after = await ReadAsync(mergedMain, "HEAD");

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().Be(before);
	}

	// The merge base of main and a branch that merged it lies in main's history, so the checked repository holds that
	// history too: the read after the merge gives an id, the one from before it, and not the same failure twice.
	[Fact]
	public async Task ReadAsync_AfterACleanMergeOfMain_ReadsTheSameIdFromMainsHistory()
	{
		// Arrange
		string firstMain = await BranchWithAProtectedChangeAsync();
		Outcome<string> before = await ReadAsync(firstMain, "HEAD");
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("main moves on", ("src/Other.cs", "class Other {}\n"));
		await GitAsync("checkout", "-q", "feature/1-ci");
		await GitAsync("merge", "-q", "--no-edit", "main");
		string mergedMain = await CommitOfAsync("main");

		// Act
		Outcome<string> after = await ReadAsync(mergedMain, "HEAD");

		// Assert
		before.ErrorCode.Should().BeNull(before.Message);
		after.ErrorCode.Should().BeNull(after.Message);
		after.Value.Should().NotBeNullOrEmpty().And.Be(before.Value);
	}

	// main changing other lines of a protected file leaves the job's own changes as the person read them, so the
	// go-ahead holds: lines added above only shift the hunk, and the 11th line above it is outside the pinned context.
	[Theory]
	[InlineData(1, false)]
	[InlineData(Changed - 11, true)]
	public async Task ReadAsync_MergeOfMainChangingLinesAwayFromTheJobsHunks_KeepsTheId(int line, bool replaces)
	{
		// Arrange
		string firstMain = await BranchChangingTheMiddleOfAScriptAsync();
		string before = (await ReadScriptAsync(firstMain)).Value!;
		List<string> mains = NumberedLines();
		if (replaces)
		{
			mains[line - 1] = "main's line";
		}
		else
		{
			mains.InsertRange(line - 1, ["main's first line", "main's second line"]);
		}

		string mergedMain = await MergeMainWithAsync(mains);

		// Act
		Outcome<string> after = await ReadScriptAsync(mergedMain);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().Be(before);
	}

	// The person read the job's changes where they stood, so main changing a line within 10 lines of them ends the
	// go-ahead: the second line above the changed line, the 10th above it, and the 10th below it. (The line right next
	// to a change can't be tried: git reports a conflict there, never a clean merge.)
	[Theory]
	[InlineData(Changed - 2)]
	[InlineData(Changed - 10)]
	[InlineData(Changed + 10)]
	public async Task ReadAsync_MergeOfMainChangingTheLinesAroundTheJobsHunks_ChangesTheId(int line)
	{
		// Arrange
		string firstMain = await BranchChangingTheMiddleOfAScriptAsync();
		string before = (await ReadScriptAsync(firstMain)).Value!;
		List<string> mains = NumberedLines();
		mains[line - 1] = "main's line";
		string mergedMain = await MergeMainWithAsync(mains);

		// Act
		Outcome<string> after = await ReadScriptAsync(mergedMain);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// A space can change what a command or a workflow does, so the id keeps every byte of the protected changes, and the
	// executable bit decides whether a script runs at all, so it keeps the file's mode too.
	[Theory]
	[InlineData("content")]
	[InlineData("whitespace")]
	[InlineData("mode")]
	public async Task ReadAsync_ChangeToTheJobsProtectedChanges_ChangesTheId(string change)
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync(main, "HEAD")).Value!;
		switch (change)
		{
			case "content":
				await CommitAsync("more", (Workflow, "on: push\njobs: { other: {} }\n"));
				break;
			case "whitespace":
				await CommitAsync("spaces", (Workflow, "on:  [push, pull_request]\n"));
				break;
			default:
				await GitAsync("add", "--chmod=+x", Workflow);
				await GitAsync("commit", "-q", "-m", "executable");
				break;
		}

		// Act
		Outcome<string> after = await ReadAsync(main, "HEAD");

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// Whether git's patch-id hashes a diff's mode lines isn't relied on: with a git whose patch-ids stay the same
	// across a mode change, the id still changes, since its third part holds each file's mode.
	[Fact]
	public async Task ReadAsync_ModeChangeThePatchIdsLeaveOut_ChangesTheId()
	{
		// Arrange
		IInputCommandRunner git = Substitute.For<IInputCommandRunner>();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "a diff", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("patch-id")), Arg.Any<string>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "1234 0000\n", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("ls-tree")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(
				new CommandResult(0, $"100644 blob abcd\t{Script}\n", string.Empty),
				new CommandResult(0, $"100755 blob abcd\t{Script}\n", string.Empty));
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Path.Combine(Tree, "no-grafts") + "\n", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, ResolvedHead + "\n", string.Empty));
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("init")), Arg.Any<CancellationToken>())
			.Returns(call => InitOrFetch(call.Arg<IReadOnlyList<string>>()));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call => InitOrFetch(call.Arg<IReadOnlyList<string>>()));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fsck")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		GitProtectedPatch sut = new(git, _checked.Path);
		string before = (await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken)).Value!;

		// Act
		Outcome<string> after = await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// patch-id ignores line numbers, so the same lines added inside another copy of the same block would keep the id of
	// a diff with git's usual 3 lines of context. The wide-context id is what catches the move: here the 9 lines on each
	// side of "rm x" are the same at both places, and only the 10th line out differs.
	[Fact]
	public async Task ReadAsync_SameLinesAddedAtAnotherPlace_ChangesTheId()
	{
		// Arrange
		const string Above = "a1\na2\na3\na4\na5\na6\na7\na8\na9\n";
		const string Below = "b1\nb2\nb3\nb4\nb5\nb6\nb7\nb8\nb9\n";
		const string Block = Above + Below;
		const string Moved = Above + "rm x\n" + Below;
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (Script, "top\n" + Block + "middle\n" + Block + "end\n"));
		await GitAsync("update-ref", "refs/remotes/origin/main", "main");
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		await CommitAsync("first", (Script, "top\n" + Moved + "middle\n" + Block + "end\n"));
		string before = (await ReadScriptAsync(main)).Value!;
		await CommitAsync("moved", (Script, "top\n" + Block + "middle\n" + Moved + "end\n"));

		// Act
		Outcome<string> after = await ReadScriptAsync(main);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	// A branch's own tests can move the checkout's origin/main after the origin check, to a commit that holds the
	// branch's protected changes, say, so they'd leave the diff. The id is read against the commit it's given.
	[Fact]
	public async Task ReadAsync_OriginMainMovedAfterTheCheck_KeepsTheIdOfTheGivenMain()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync(main, "HEAD")).Value!;
		await GitAsync("checkout", "-q", "-b", "moved");
		await CommitAsync("another change", (Workflow, "on: push\njobs: { other: {} }\n"));
		await GitAsync("update-ref", "refs/remotes/origin/main", "moved");
		await GitAsync("checkout", "-q", "feature/1-ci");

		// Act
		Outcome<string> after = await ReadAsync(main, "HEAD");

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().Be(before);
	}

	// Sandboxed commands can write the worktree's .git, so a replace ref there could stand another commit in for the
	// main the origin check verified, one that already holds the branch's protected changes, say. The id is read from
	// the real objects.
	[Fact]
	public async Task ReadAsync_MainCommitReplacedInTheWorktreesGit_KeepsTheIdOfTheRealCommit()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync(main, "HEAD")).Value!;
		await GitAsync("checkout", "-q", "--orphan", "stand-in");
		await CommitAsync("a main that never was", (Workflow, "on: [push, pull_request, workflow_dispatch]\n"));
		await GitAsync("checkout", "-q", "feature/1-ci");
		await GitAsync("replace", main, "stand-in");

		// Act
		Outcome<string> after = await ReadAsync(main, "HEAD");

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().Be(before);
	}

	// A commit-graph file in the worktree's .git says who each commit's parents are, and git believes it before the
	// commits themselves. One that hangs main and the job's commit on a stand-in commit, which already holds the
	// branch's other change to the protected file, would leave only the approved hunk in the diff. The parents are read
	// from the commits.
	[Fact]
	public async Task ReadAsync_CommitGraphGivingMainAnotherParent_KeepsTheIdOfTheRealCommits()
	{
		// Arrange
		ForgedParents forged = await BranchWithAChangeOnlyForgedParentsHideAsync();
		await GitAsync("commit-graph", "write", "--reachable");
		ForgeCommitGraph(forged.StandIn, forged.MainsParent, forged.JobsCommit);

		// Act
		Outcome<string> after = await ReadScriptAsync(forged.Main);

		// Assert
		forged.Approved.Should().NotBeEmpty();
		forged.Honest.Should().NotBeEmpty().And.NotBe(forged.Approved);
		after.Value.Should().Be(forged.Honest);
	}

	// A grafts file does the same. The reads of git's objects run with GIT_GRAFT_FILE naming a file that holds none,
	// and a .git that holds one is refused all the same, as a second safeguard beside that: a go-ahead never rests on
	// parents the commits don't name.
	[Fact]
	public async Task ReadAsync_GraftsGivingMainAnotherParent_IsRefused()
	{
		// Arrange
		ForgedParents forged = await BranchWithAChangeOnlyForgedParentsHideAsync();
		string grafts = Path.Combine(Tree, ".git", "info", "grafts");
		Directory.CreateDirectory(Path.GetDirectoryName(grafts)!);
		await File.WriteAllTextAsync(
			grafts, $"{forged.MainsParent} {forged.StandIn}\n{forged.JobsCommit} {forged.StandIn}\n",
			TestContext.Current.CancellationToken);

		// Act
		Outcome<string> after = await ReadScriptAsync(forged.Main);

		// Assert
		forged.Approved.Should().NotBeEmpty();
		after.Value.Should().BeNull();
		after.ErrorCode.Should().Be("Gate.GitFailed");
		after.Message.Should().Contain(grafts);
	}

	// A shallow file cuts the parents off a commit. Cutting them off the branch's commit that puts main's old line
	// back would leave main's older commit as the merge base, which holds that line, so the diff would show only the
	// approved hunk. The worktree's git still reads its shallow file when it answers the fetch, and the checked
	// repository takes no head whose history is cut, so the read fails.
	[Fact]
	public async Task ReadAsync_ShallowFileCuttingABranchCommitsParents_IsRefused()
	{
		// Arrange
		List<string> olds = NumberedLines();
		olds[0] = "main's old line";
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main's old script", (Script, Text(olds)));
		await CommitAsync("main", (Script, Text(NumberedLines())));
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "-b", "side", "main~1");
		await CommitAsync("beside main", ("src/Other.cs", "class Other {}\n"));
		await GitAsync("checkout", "-q", "-b", "feature/1-ci", "main");
		List<string> jobs = NumberedLines();
		jobs[Changed - 1] = "the job's line";
		await CommitAsync("branch", (Script, Text(jobs)));
		string approved = (await ReadScriptAsync(main)).Value!;
		jobs[0] = olds[0];
		await CommitAsync("main's old line back", (Script, Text(jobs)));
		string cut = await CommitOfAsync("HEAD");
		await GitAsync("merge", "-q", "--no-edit", "-s", "ours", "side");
		string honest = (await ReadScriptAsync(main)).Value!;
		await File.WriteAllTextAsync(
			Path.Combine(Tree, ".git", "shallow"), cut + "\n", TestContext.Current.CancellationToken);

		// Act
		Outcome<string> after = await ReadScriptAsync(main);

		// Assert
		approved.Should().NotBeEmpty();
		honest.Should().NotBeEmpty().And.NotBe(approved);
		after.ErrorCode.Should().Be("Gate.GitFailed");
		after.Value.Should().BeNull();
	}

	// git rehashes a commit named on the command line, but not one it only reaches on the way to a merge base. So a
	// commit under main, rewritten in the worktree's .git under its own id with the branch's unapproved commit as a
	// second parent, would move the merge base past that commit and leave only the approved hunk in the diff. The
	// objects are fetched into a repository of the read's own first, which rehashes each, and the fetch fails.
	[Fact]
	public async Task ReadAsync_ObjectOfMainsParentRewrittenWithAnotherParent_IsRefused()
	{
		// Arrange
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main0", (Script, Text(NumberedLines())));
		string main0 = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		List<string> jobs = NumberedLines();
		jobs[0] = "a line nobody approved";
		await CommitAsync("U", (Script, Text(jobs)));
		string unapproved = await CommitOfAsync("HEAD");
		jobs[Changed - 1] = "the job's line";
		await CommitAsync("A", (Script, Text(jobs)));
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("M", ("src/Other.cs", "class Other {}\n"));
		string rewritten = await CommitOfAsync("main");
		await CommitAsync("M2", ("src/Other.cs", "class Other { }\n"));
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "feature/1-ci");
		string honest = (await ReadScriptAsync(main)).Value!;
		string approved = (await ReadScriptAsync(unapproved)).Value!;
		ScratchGit git = new();
		CommandResult commit =
			await git.RunAsync(["-C", Tree, "cat-file", "commit", rewritten], TestContext.Current.CancellationToken);
		commit.ExitCode.Should().Be(0, commit.Error);
		string forgedText = commit.Output.Replace(
			$"parent {main0}\n", $"parent {main0}\nparent {unapproved}\n", StringComparison.Ordinal);
		forgedText.Should().NotBe(commit.Output);
		CommandResult written = await git.RunAsync(
			["-C", Tree, "hash-object", "-t", "commit", "-w", "--stdin"], forgedText, TestContext.Current.CancellationToken);
		written.ExitCode.Should().Be(0, written.Error);
		string forgedFile = LooseObject(written.Output.Trim());
		string rewrittenFile = LooseObject(rewritten);
		File.SetAttributes(rewrittenFile, FileAttributes.Normal);
		File.Delete(rewrittenFile);
		File.Copy(forgedFile, rewrittenFile);

		// Act
		Outcome<string> after = await ReadScriptAsync(main);

		// Assert
		honest.Should().NotBeEmpty();
		approved.Should().NotBeEmpty().And.NotBe(honest);
		after.Value.Should().BeNull("the id a person approved is {0}, and the honest one {1}", approved, honest);
		after.ErrorCode.Should().Be("Gate.GitFailed");
	}

	// The diffs and the ls-tree run in a bare repository of the read's own, outside the worktree, and every object in
	// it came through a fetch that checks each against its id. A real repository can't tell a checked fetch from an
	// unchecked one, so the commands themselves are read.
	[Fact]
	public async Task ReadAsync_ProtectedPatch_IsReadFromAFsckCheckedBareRepositoryOutsideTheWorktree()
	{
		// Arrange
		const string Main = "main";
		const string Head = "feature/1-ci";
		using TempDirectory parent = new();
		IInputCommandRunner git = AnsweringGit();
		GitProtectedPatch sut = new(git, parent.Path);

		// Act
		Outcome<string> outcome = await sut.ReadAsync(Tree, Main, Head, [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().NotBeEmpty();
		// Neither name is the id it resolves to, so a name passed on in place of its id shows below.
		Main.Should().NotBe(ResolvedMain);
		Head.Should().NotBe(ResolvedHead);
		List<List<string>> commands = CommandsOf(git);
		string folder = CheckedFolderOf(commands);
		Path.GetDirectoryName(folder).Should().Be(parent.Path);
		Path.GetRelativePath(Tree, folder).Should().StartWith("..");
		List<List<string>> fetches = [.. commands.Where(args => args.Contains("fetch"))];
		fetches.Should().NotBeEmpty();
		foreach (List<string> fetch in fetches)
		{
			// git asks fetch.fsckObjects first and transfer.fsckObjects only when it's unset, so a person's own
			// fetch.fsckObjects=false would turn the check off unless the command line, which wins, sets it too.
			foreach (string setting in (string[])["transfer.fsckObjects=true", "fetch.fsckObjects=true"])
			{
				int option = fetch.IndexOf(setting);
				option.Should().BePositive($"the fetch sets {setting}");
				fetch[option - 1].Should().Be("-c");
				option.Should().BeLessThan(fetch.IndexOf("fetch"));
			}

			fetch.Should().NotContain(arg => arg.EndsWith("fsckObjects=false", StringComparison.OrdinalIgnoreCase));
			FolderOf(fetch).Should().Be(folder);
			fetch.Skip(fetch.IndexOf("fetch")).Should().Contain(Tree);
		}

		fetches.SelectMany(fetch => fetch).Should()
			.Contain(arg => arg.StartsWith(ResolvedMain + ":", StringComparison.Ordinal))
			.And.Contain(arg => arg.StartsWith(ResolvedHead + ":", StringComparison.Ordinal));
		// The fetch asks for the ids the two names resolved to, never for a name the worktree could move meanwhile.
		fetches.Should().ContainSingle().Which.TakeLast(2).Should()
			.Equal($"{ResolvedMain}:refs/checked/main", $"{ResolvedHead}:refs/checked/head");
		List<List<string>> reads = [.. commands.Where(args => args.Contains("diff") || args.Contains("ls-tree"))];
		reads.Should().HaveCount(3).And.OnlyContain(args => FolderOf(args) == folder);
		reads.Should().NotContain(args => args.Contains(Tree));
		// And every read after it names the commits by those ids, never by a ref of the checked repository.
		reads.Where(args => args.Contains("diff")).Should().HaveCount(2)
			.And.OnlyContain(args => args.Contains($"{ResolvedMain}...{ResolvedHead}"));
		List<string> lsTree = reads.Should().ContainSingle(args => args.Contains("ls-tree")).Subject;
		lsTree[lsTree.IndexOf("--full-tree") + 1].Should().Be(ResolvedHead);
		reads.SelectMany(args => args).Should().NotContain(
			arg => arg.Contains("refs/", StringComparison.Ordinal) || arg.Contains("FETCH_HEAD", StringComparison.Ordinal));
	}

	// The reads take a while, and the grafts file was looked for before them: one written meanwhile is found by the
	// second look, after the last of git's reads.
	[Fact]
	public async Task ReadAsync_GraftsFileWrittenDuringTheReads_IsRefused()
	{
		// Arrange
		string grafts = Path.Combine(Tree, "grafts-written-later");
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, grafts + "\n", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("ls-tree")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(_ =>
			{
				File.WriteAllText(grafts, "a commit and the parent it never had\n");
				return new CommandResult(0, $"100644 blob abcd\t{Script}\n", string.Empty);
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Contain(grafts);
	}

	// The two looks for a grafts file miss one written after the first and removed before the second, so the reads
	// between them don't go by the looks alone: git is told to read its grafts from a file that holds none. The graft
	// here keeps main's real parent and adds the branch's unapproved commit, which would make that commit the merge
	// base and leave the approved hunk alone in the diff. In the checked repository it's written once the fetch has
	// returned, so the diffs are the first to see it, and in the worktree's .git just before the fetch starts. Either
	// way the id is the one the real commits give.
	[Theory]
	[InlineData("checked")]
	[InlineData("worktree")]
	public async Task ReadAsync_GraftsWrittenAndRemovedBetweenTheLooks_NeverReadsThroughTheGraft(string where)
	{
		// Arrange
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main0", (Script, Text(NumberedLines())));
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		List<string> jobs = NumberedLines();
		jobs[0] = "a line nobody approved";
		await CommitAsync("U", (Script, Text(jobs)));
		string unapproved = await CommitOfAsync("HEAD");
		jobs[Changed - 1] = "the job's line";
		await CommitAsync("A", (Script, Text(jobs)));
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("M", ("src/Other.cs", "class Other {}\n"));
		string mainsParent = await CommitOfAsync("main");
		await CommitAsync("M2", ("src/Other.cs", "class Other { }\n"));
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "feature/1-ci");
		string honest = (await ReadScriptAsync(main)).Value!;
		string approved = (await ReadScriptAsync(unapproved)).Value!;
		string graft = $"{main} {mainsParent} {unapproved}\n";
		bool inChecked = where == "checked";
		string? grafts = null;
		bool written = false;
		bool removed = false;
		WatchedGit git = new(
			(args, _) =>
			{
				// In the worktree: after the first look, which has run by now, and before the fetch starts.
				if (!inChecked && args.Contains("fetch"))
				{
					grafts = Path.Combine(Tree, ".git", "info", "grafts");
					Plant(grafts, graft);
					written = true;
				}
			},
			(args, folder, result) =>
			{
				// In the checked repository: after the fetch, and so after the first look there, before the first diff.
				if (inChecked && args.Contains("fetch") && result.ExitCode == 0)
				{
					grafts = In(folder!, "info/grafts");
					Plant(grafts, graft);
					written = true;
				}

				// Gone before the second look, with the folder the second look in the checked repository would refuse.
				bool readsAreOver = args.Contains("ls-tree") || (args.Contains("fetch") && result.ExitCode != 0);
				if (written && !removed && readsAreOver)
				{
					File.Delete(grafts!);
					if (inChecked)
					{
						Directory.Delete(Path.GetDirectoryName(grafts!)!);
					}

					removed = true;
				}
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> after = await sut.ReadAsync(Tree, main, "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		honest.Should().NotBeEmpty();
		approved.Should().NotBeEmpty().And.NotBe(honest);
		written.Should().BeTrue("the grafts file is written between the looks");
		removed.Should().BeTrue("the grafts file is removed before the second look");
		File.Exists(grafts).Should().BeFalse();
		after.ErrorCode.Should().BeNull(after.Message);
		after.Value.Should().Be(honest, "the id a person approved is {0}", approved);
	}

	// GIT_GRAFT_FILE names the file git reads its grafts from, and GIT_NO_LAZY_FETCH=1 keeps git from fetching an
	// object that's missing. So the seven commands that read git's objects (the two that resolve main and the head,
	// each once and before init, the fetch, the two diffs, the ls-tree and the check of every object against its id,
	// which comes after them) run with the first naming a file that holds no grafts and the second set. The lookups of
	// the worktree's own grafts file run without them, since with the first git would answer the variable's path, and
	// init and patch-id read no object.
	[Fact]
	public async Task ReadAsync_ProtectedPatch_SetsTheReadVariablesOnEveryObjectReadAndNoOtherCall()
	{
		// Arrange
		RecordingGit git = new(Path.Combine(Tree, "no-grafts"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().NotBeEmpty();
		git.Calls.Should().Equal(
			("rev-parse", null, null),
			("rev-parse", "/dev/null", "1"),
			("rev-parse", "/dev/null", "1"),
			("init", null, null),
			("fetch", "/dev/null", "1"),
			("diff", "/dev/null", "1"),
			("patch-id", null, null),
			("diff", "/dev/null", "1"),
			("patch-id", null, null),
			("ls-tree", "/dev/null", "1"),
			("fsck", "/dev/null", "1"),
			("rev-parse", null, null));
	}

	// Sandboxed commands can write the folder the checked repository is made in, so an object could be waiting in it
	// before the fetch, which then never asks the worktree for it and never checks it. The object here is a real one,
	// copied from the worktree, so git itself has nothing to complain about.
	[Theory]
	[InlineData("loose")]
	[InlineData("pack")]
	public async Task ReadAsync_ObjectPlantedBeforeTheFetch_IsRefused(string kind)
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string objects = Path.Combine(Tree, ".git", "objects");
		string[] real = [LooseObject(main)];
		if (kind == "pack")
		{
			await GitAsync("repack", "-a", "-q");
			real = Directory.GetFiles(Path.Combine(objects, "pack"));
		}

		PlantingGit git = new("init", folder =>
		{
			foreach (string file in real)
			{
				string copy = Path.Combine(folder, "objects", Path.GetRelativePath(objects, file));
				Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
				File.Copy(file, copy);
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		real.Should().NotBeEmpty();
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(Path.Combine(git.Folder!, "objects")));
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// An alternates file sends git to another folder's objects, which no fetch checked, and a grafts file gives commits
	// other parents. Neither is in a repository init just made, so anything at either path is refused before the fetch
	// and named as itself, an empty file, a folder and a link that leads nowhere too: whoever made it can fill it later.
	[Theory]
	[InlineData("objects/info/alternates", "content")]
	[InlineData("objects/info/alternates", "empty")]
	[InlineData("objects/info/alternates", "folder")]
	[InlineData("objects/info/alternates", "link")]
	[InlineData("info/grafts", "content")]
	[InlineData("info/grafts", "empty")]
	[InlineData("info/grafts", "folder")]
	[InlineData("info/grafts", "link")]
	public async Task ReadAsync_AlternatesOrGraftsPlantedBeforeTheFetch_IsRefused(string file, string kind)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(file);
		Assert.SkipWhen(kind == "link" && OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("init", folder =>
		{
			string path = In(folder, file);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			switch (kind)
			{
				case "folder":
					Directory.CreateDirectory(path);
					break;
				case "link":
					File.CreateSymbolicLink(path, Path.Combine(folder, "nowhere"));
					break;
				default:
					File.WriteAllText(path, kind == "content" ? PlantedText(file, main) : string.Empty);
					break;
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, file)));
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// A config can send git to other files (an include, an attributes file, a worktree's config), and one could be
	// planted before any copy of it is taken. So before the fetch only a config init itself writes passes, and a
	// missing one doesn't. Nor does one of init's names with a value that isn't letters and digits, with none, with a
	// second "=", under the other section or before any section, nor a config that's empty or far longer than any
	// init writes, which is never read whole.
	[Theory]
	[InlineData("include")]
	[InlineData("attributesFile")]
	[InlineData("worktreeConfig")]
	[InlineData("deleted")]
	[InlineData("valueWithASlash")]
	[InlineData("noValue")]
	[InlineData("secondEquals")]
	[InlineData("otherSection")]
	[InlineData("beforeAnySection")]
	[InlineData("empty")]
	[InlineData("tooLong")]
	public async Task ReadAsync_ConfigInitDidntWriteBeforeTheFetch_IsRefused(string change)
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("init", folder =>
		{
			string config = Path.Combine(folder, "config");
			switch (change)
			{
				case "include":
					File.AppendAllText(config, "[include]\n\tpath = other\n");
					break;
				case "attributesFile":
					File.AppendAllText(config, "[core]\n\tattributesFile = attributes\n");
					break;
				case "worktreeConfig":
					File.AppendAllText(config, "[extensions]\n\tworktreeConfig = true\n");
					break;
				case "valueWithASlash":
					File.AppendAllText(config, "[core]\n\tbare = true/x\n");
					break;
				case "noValue":
					File.AppendAllText(config, "[core]\n\tbare =\n");
					break;
				case "secondEquals":
					File.AppendAllText(config, "[core]\n\tbare = true=x\n");
					break;
				case "otherSection":
					File.AppendAllText(config, "[extensions]\n\tbare = true\n");
					break;
				case "beforeAnySection":
					File.WriteAllText(config, "\tbare = true\n" + File.ReadAllText(config));
					break;
				case "empty":
					File.WriteAllText(config, string.Empty);
					break;
				case "tooLong":
					// Blank lines only, which the rule for the lines takes: the length alone gives it away.
					File.AppendAllText(config, new string('\n', 100_000));
					break;
				default:
					File.Delete(config);
					break;
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(Path.Combine(git.Folder!, "config")));
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// The reads take a while, and one of the two files written while they ran could have shaped them: the second look,
	// after the last of git's reads, finds it, an empty one too.
	[Theory]
	[InlineData("objects/info/alternates", true)]
	[InlineData("objects/info/alternates", false)]
	[InlineData("info/grafts", true)]
	[InlineData("info/grafts", false)]
	public async Task ReadAsync_AlternatesOrGraftsPlantedAfterTheLsTree_IsRefused(string file, bool withContent)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(file);
		string main = await BranchWithAProtectedChangeAsync();
		string text = withContent ? PlantedText(file, main) : string.Empty;
		PlantingGit git = new("ls-tree", folder => Plant(In(folder, file), text));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, file)));
	}

	// The second look compares the config with the bytes the first look read, so a change the first look's rule would
	// accept (one more line init could have written) is still a change, and so is a config that's gone.
	[Theory]
	[InlineData("appended")]
	[InlineData("deleted")]
	public async Task ReadAsync_ConfigChangedAfterTheLsTree_IsRefused(string change)
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("ls-tree", folder =>
		{
			string config = Path.Combine(folder, "config");
			if (change == "appended")
			{
				File.AppendAllText(config, "[core]\n\tbare = true\n");
			}
			else
			{
				File.Delete(config);
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(Path.Combine(git.Folder!, "config")));
	}

	// With no change to the named files the read stops after its first diff, and the second look still runs: a grafts
	// file planted once that diff has run fails the read, which never answers the empty id for it.
	[Fact]
	public async Task ReadAsync_GraftsPlantedWhenTheFilesHaveNoChanges_IsRefused()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("diff", folder => Plant(In(folder, "info/grafts"), main + "\n"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", ["docs/unchanged.md"], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		git.Commands.Should().NotContain(args => args.Contains("ls-tree"));
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "info/grafts")));
	}

	// A checked repository either look refuses is removed as any other is.
	[Theory]
	[InlineData("init")]
	[InlineData("ls-tree")]
	public async Task ReadAsync_CheckedRepositoryRefused_RemovesIt(string after)
	{
		// Arrange
		using TempDirectory parent = new();
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new(after, folder => Plant(In(folder, "info/grafts"), main + "\n"));
		GitProtectedPatch sut = new(git, parent.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		Path.GetDirectoryName(git.Folder).Should().Be(parent.Path);
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "info/grafts")));
		Directory.EnumerateFileSystemEntries(parent.Path).Should().BeEmpty();
	}

	// A look names the first thing it finds, in its own order: the alternates file, the grafts file, the config, at
	// the first look the objects folder, and then any other entry. So with two things planted at once the message is
	// the earlier one's, whatever their names sort as.
	[Theory]
	[InlineData("init", "objects/info/alternates", "info/grafts", "objects/info/alternates")]
	[InlineData("init", "info/grafts", "config", "info/grafts")]
	[InlineData("init", "config", "objects/planted", "config")]
	[InlineData("init", "config", ".git", "config")]
	[InlineData("init", "objects/planted", ".git", "objects")]
	[InlineData("ls-tree", "objects/info/alternates", "info/grafts", "objects/info/alternates")]
	[InlineData("ls-tree", "info/grafts", "config", "info/grafts")]
	[InlineData("ls-tree", "config", ".git", "config")]
	public async Task ReadAsync_TwoPlantedAtOnce_NamesTheFirstInTheLooksOrder(
		string after, string first, string second, string named)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(named);
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new(after, folder =>
		{
			foreach (string planted in new[] { first, second })
			{
				if (planted == "config")
				{
					File.AppendAllText(In(folder, planted), "[include]\n\tpath = other\n");
				}
				else
				{
					Plant(In(folder, planted), "planted\n");
				}
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, named)));
	}

	// A config a look can't read is refused as a folder it can't read is, and the read never throws for it, whether
	// its mode forbids opening it or another handle holds it exclusively: each fails the open with its own exception.
	[Theory]
	[InlineData("init", "mode")]
	[InlineData("init", "held")]
	[InlineData("ls-tree", "mode")]
	[InlineData("ls-tree", "held")]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_ConfigALookCantRead_IsRefused(string after, string unreadable)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		string main = await BranchWithAProtectedChangeAsync();
		FileStream? held = null;
		PlantingGit git = new(after, folder =>
		{
			string config = In(folder, "config");
			if (unreadable == "held")
			{
				held = new FileStream(config, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
			}
			else
			{
				File.SetUnixFileMode(config, UnixFileMode.None);
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome;
		try
		{
			outcome = await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);
		}
		finally
		{
			if (held is not null)
			{
				await held.DisposeAsync();
			}
		}

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "config")));
	}

	// Opening a FIFO for reading waits until something writes to it, so a config replaced by one, or by a link to one,
	// would hold the read for as long as whoever planted it likes. A look never opens either: it refuses the config
	// by what it is.
	[Theory]
	[InlineData("init", "fifo")]
	[InlineData("init", "linkToAFifo")]
	[InlineData("ls-tree", "fifo")]
	[InlineData("ls-tree", "linkToAFifo")]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_ConfigReplacedByAFifo_IsRefusedWithoutBeingOpened(string after, string kind)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no FIFOs in a folder.");
		using TempDirectory outside = new();
		string main = await BranchWithAProtectedChangeAsync();
		string? fifo = null;
		PlantingGit git = new(after, folder =>
		{
			string config = In(folder, "config");
			File.Delete(config);
			fifo = kind == "fifo" ? config : Path.Combine(outside.Path, "fifo");
			using Process made = Process.Start("mkfifo", [fifo])!;
			made.WaitForExit();
			if (kind != "fifo")
			{
				File.CreateSymbolicLink(config, fifo);
			}
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		(Outcome<string> outcome, bool held) = await ReadPastAFifoAsync(sut, main, () => fifo!);

		// Assert
		held.Should().BeFalse("a look never opens a FIFO");
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "config")));
	}

	// Removing the checked repository follows nothing planted in it: a link there is removed as a link, and the file
	// it leads to, or the files of the folder it leads to, keep their modes. Making a file writable is only for the
	// read's own files, which git stores read-only.
	[Theory]
	[InlineData("folder")]
	[InlineData("file")]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_LinkPlantedInTheCheckedRepository_IsRemovedWithoutChangingWhatItLeadsTo(string kind)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory outside = new();
		using TempDirectory parent = new();
		string kept = Path.Combine(outside.Path, "kept", "file");
		Plant(kept, "kept\n");
		File.SetUnixFileMode(kept, UnixFileMode.UserRead);
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("ls-tree", folder =>
		{
			if (kind == "folder")
			{
				Directory.CreateSymbolicLink(In(folder, "planted"), Path.GetDirectoryName(kept)!);
			}
			else
			{
				File.CreateSymbolicLink(In(folder, "planted"), kept);
			}
		});
		GitProtectedPatch sut = new(git, parent.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "planted")));
		File.GetUnixFileMode(kept).Should().Be(UnixFileMode.UserRead);
		(await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Should().Be("kept\n");
		Directory.EnumerateFileSystemEntries(parent.Path).Should().BeEmpty();
	}

	// A listed entry passes only as what git makes there. A FIFO, an empty file or a folder in the place of a listed
	// file is refused, and so is a file in the place of a listed folder. A FIFO at HEAD would otherwise hold the fetch,
	// which opens it, for as long as whoever planted it likes.
	[Theory]
	[InlineData("init", "HEAD", "fifo")]
	[InlineData("ls-tree", "FETCH_HEAD", "fifo")]
	[InlineData("ls-tree", "refs/checked/main", "fifo")]
	[InlineData("ls-tree", "objects/ab/" + KeptObject, "fifo")]
	[InlineData("ls-tree", "objects/pack/pack-0123abcd.pack", "fifo")]
	[InlineData("init", "HEAD", "empty")]
	[InlineData("init", "HEAD", "folder")]
	[InlineData("ls-tree", "FETCH_HEAD", "folder")]
	[InlineData("init", "refs/heads", "file")]
	[InlineData("ls-tree", "refs/tags", "file")]
	[InlineData("ls-tree", "refs/checked", "file")]
	public async Task ReadAsync_ListedEntryReplacedByAnotherKind_IsRefused(string after, string entry, string kind)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(entry);
		Assert.SkipWhen(kind == "fifo" && OperatingSystem.IsWindows(), "Windows has no FIFOs in a folder.");
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new(after, folder => ReplaceBy(In(folder, entry), kind));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		(Outcome<string> outcome, bool held) = await ReadPastAFifoAsync(sut, main, () => In(git.Folder!, entry));

		// Assert
		held.Should().BeFalse("nothing opens what a look refuses");
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, entry)));
		if (after == "init")
		{
			git.Commands.Should().NotContain(args => args.Contains("fetch"));
		}
	}

	// The checked repository is made where sandboxed commands can't write, and its removal still enters no link: with
	// the folder moved away and a link in its place, removing it removes only that link. Nothing behind it is the
	// read's to change, so a read-only file there keeps its mode.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_CheckedRepositoryReplacedByALink_RemovesOnlyTheLink()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory outside = new();
		using TempDirectory parent = new();
		string kept = Path.Combine(outside.Path, "kept", "file");
		Plant(kept, "kept\n");
		File.SetUnixFileMode(kept, UnixFileMode.UserRead);
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("init", folder =>
		{
			Directory.Move(folder, Path.Combine(outside.Path, "moved"));
			Directory.CreateSymbolicLink(folder, Path.GetDirectoryName(kept)!);
		});
		GitProtectedPatch sut = new(git, parent.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "config")));
		File.GetUnixFileMode(kept).Should().Be(UnixFileMode.UserRead);
		(await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Should().Be("kept\n");
		Directory.EnumerateFileSystemEntries(parent.Path).Should().BeEmpty();
	}

	// A folder that vanishes between a look finding it and reading it could have held anything, so it's refused
	// itself and nothing is thrown. No planting runner can time that, so the walker is asked about a folder that's
	// already gone.
	[Fact]
	public void FirstRefused_FolderThatIsGone_IsRefusedItself()
	{
		// Arrange
		string gone = Path.Combine(Tree, "gone");

		// Act
		string? refused = GitProtectedPatch.FirstRefused(gone, _ => null);

		// Assert
		refused.Should().Be(gone);
	}

	// A config that grows between the look asking its length and reading it is still refused: the read takes one byte
	// more than the longest config and refuses what fills it. Only a write timed into that instant shows it through a
	// read, so the reading itself is asked.
	[Theory]
	[InlineData(0, false)]
	[InlineData(1, true)]
	[InlineData(4096, true)]
	[InlineData(4097, false)]
	[InlineData(8192, false)]
	public void ConfigIn_StreamOfThatManyBytes_IsReadOnlyUpToTheLongestConfig(int length, bool read)
	{
		// Arrange
		byte[] written = [.. Enumerable.Repeat((byte)'\n', length)];
		using MemoryStream stream = new(written);

		// Act
		byte[]? config = GitProtectedPatch.ConfigIn(stream);

		// Assert
		if (read)
		{
			config.Should().Equal(written);
		}
		else
		{
			config.Should().BeNull();
		}
	}

	// git reads a config's names without heeding case, so the first look does too: a line init could have written in
	// another case passes both looks, and the id is the one a read nothing wrote to gives.
	[Fact]
	public async Task ReadAsync_ConfigNameInAnotherCase_ReadsTheSameId()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		Outcome<string> untouched = await ReadAsync(main, "HEAD");
		PlantingGit git = new(
			"init", folder => File.AppendAllText(Path.Combine(folder, "config"), "[core]\n\tBARE = true\n"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		untouched.ErrorCode.Should().BeNull(untouched.Message);
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().NotBeNullOrEmpty().And.Be(untouched.Value);
	}

	// A link in the place of the objects folder, or of one of the two folders init makes in it, sends git to a folder
	// the looks never see. Each leads to a folder that holds just what init made, so only the link gives it away.
	[Theory]
	[InlineData("objects")]
	[InlineData("objects/info")]
	[InlineData("objects/pack")]
	public async Task ReadAsync_ObjectsFolderReplacedByALinkBeforeTheFetch_IsRefused(string replaced)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(replaced);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		using TempDirectory outside = new();
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("init", folder =>
		{
			string elsewhere = Path.Combine(outside.Path, Path.GetFileName(replaced));
			Directory.CreateDirectory(elsewhere);
			if (replaced == "objects")
			{
				Directory.CreateDirectory(Path.Combine(elsewhere, "info"));
				Directory.CreateDirectory(Path.Combine(elsewhere, "pack"));
			}

			Directory.Delete(In(folder, replaced), recursive: true);
			Directory.CreateSymbolicLink(In(folder, replaced), elsewhere);
		});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(Path.Combine(git.Folder!, "objects")));
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// A folder a look can't read could hold anything, so it's refused, and the read answers that as any other refusal
	// and never throws. Before the fetch a folder at or under objects is named as the objects folder; any other, and
	// each one after the ls-tree, as itself.
	[Theory]
	[InlineData("init", "objects", "objects")]
	[InlineData("init", "objects/info", "objects")]
	[InlineData("init", "objects/pack", "objects")]
	[InlineData("init", "refs", "refs")]
	[InlineData("ls-tree", "objects/pack", "objects/pack")]
	[InlineData("ls-tree", "refs", "refs")]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_FolderALookCantRead_IsRefused(string after, string unreadable, string named)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(unreadable);
		ArgumentNullException.ThrowIfNull(named);
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory parent = new();
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new(after, folder => File.SetUnixFileMode(In(folder, unreadable), UnixFileMode.None));
		GitProtectedPatch sut = new(git, parent.Path);

		try
		{
			// Act
			Outcome<string> outcome =
				await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

			// Assert
			git.Folder.Should().NotBeNull();
			outcome.ErrorCode.Should().Be("Gate.GitFailed");
			outcome.Value.Should().BeNull();
			outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, named)));
		}
		finally
		{
			// So the test's own folder can be removed.
			if (git.Folder is not null && Directory.Exists(In(git.Folder, unreadable)))
			{
				File.SetUnixFileMode(
					In(git.Folder, unreadable), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	// The first look allows only what init makes, so anything else in the checked repository is refused before the
	// fetch, whatever it's named: a .git or a commondir that sends git elsewhere, a hook, a ref, a FETCH_HEAD, which
	// only the fetch makes, and a link in the place of a file init made. refs/checked is the fetch's to make too, so a
	// ref planted in it is refused by naming that folder and not the ref.
	[Theory]
	[InlineData(".git")]
	[InlineData(".git/")]
	[InlineData("commondir")]
	[InlineData("hooks/reference-transaction")]
	[InlineData("FETCH_HEAD")]
	[InlineData("refs/heads/planted")]
	[InlineData("refs/checked/main")]
	[InlineData("planted")]
	[InlineData("HEAD@link")]
	[InlineData("config@link")]
	public async Task ReadAsync_EntryInitDoesntMakeBeforeTheFetch_IsRefused(string entry)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(entry);
		Assert.SkipWhen(
			entry.EndsWith(Link, StringComparison.Ordinal) && OperatingSystem.IsWindows(),
			"Making a link needs a privilege on Windows.");
		using TempDirectory outside = new();
		string main = await BranchWithAProtectedChangeAsync();
		string? named = null;
		PlantingGit git = new("init", folder => named = PlantEntry(folder, entry, outside.Path));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		named.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(named!));
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// The second look allows only what init and the fetch make, so anything else planted once the ls-tree has run is
	// refused too, under objects/ and refs/ as well, where the fetch wrote: only an object's or a pack's name passes
	// there, and only the two refs the read fetched, each as a plain file: a link with a ref's, an object's or a pack's
	// name is refused as any other link is.
	[Theory]
	[InlineData(".git")]
	[InlineData(".git/")]
	[InlineData("commondir")]
	[InlineData("hooks/reference-transaction")]
	[InlineData("planted")]
	[InlineData("refs/heads/planted")]
	[InlineData("refs/checked/planted")]
	[InlineData("objects/planted")]
	[InlineData("objects/info/commit-graph")]
	[InlineData("objects/pack/planted")]
	[InlineData("objects/ab/planted")]
	[InlineData("FETCH_HEAD@link")]
	[InlineData("refs/checked/main@link")]
	[InlineData("objects/ab/" + KeptObject + "@link")]
	[InlineData("objects/pack/pack-0123abcd.pack@link")]
	public async Task ReadAsync_EntryTheFetchDoesntMakeAfterTheLsTree_IsRefused(string entry)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(entry);
		Assert.SkipWhen(
			entry.EndsWith(Link, StringComparison.Ordinal) && OperatingSystem.IsWindows(),
			"Making a link needs a privilege on Windows.");
		using TempDirectory outside = new();
		string main = await BranchWithAProtectedChangeAsync();
		string? named = null;
		PlantingGit git = new("ls-tree", folder => named = PlantEntry(folder, entry, outside.Path));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		named.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(named!));
	}

	// Under objects/ the second look goes by the names a fetch gives: a folder of two hex digits holding files of 38 or
	// 62, and a pack's three files. A name that's only close to one of those is refused, a folder that isn't hex as
	// itself.
	[Theory]
	[InlineData("objects/zz/" + KeptObject, "objects/zz")]
	[InlineData("objects/abc/" + KeptObject, "objects/abc")]
	[InlineData("objects/ab/0123456789abcdef0123456789abcdef01234", "objects/ab/0123456789abcdef0123456789abcdef01234")]
	[InlineData("objects/ab/0123456789abcdef0123456789abcdef01234z", "objects/ab/0123456789abcdef0123456789abcdef01234z")]
	[InlineData("objects/pack/pack-0123abcd.keep", "objects/pack/pack-0123abcd.keep")]
	[InlineData("objects/pack/pack-.pack", "objects/pack/pack-.pack")]
	[InlineData("objects/pack/pack-xyz.pack", "objects/pack/pack-xyz.pack")]
	[InlineData("objects/pack/tmp-0123abcd.pack", "objects/pack/tmp-0123abcd.pack")]
	public async Task ReadAsync_NameNoFetchedObjectHasAfterTheLsTree_IsRefused(string entry, string named)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(entry);
		ArgumentNullException.ThrowIfNull(named);
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("ls-tree", folder => Plant(In(folder, entry), "planted\n"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, named)));
	}

	// A fetch that unpacks what it receives leaves loose objects, named with the 38 hex digits of a SHA-1 id or the 62
	// of a SHA-256 one after the two of their folder. The second look takes both for the fetch's own.
	[Theory]
	[InlineData(KeptObject)]
	[InlineData(KeptObject + "0123456789abcdef01234567")]
	public async Task ReadAsync_LooseObjectTheFetchLeft_IsAccepted(string name)
	{
		// Arrange
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				Plant(In(FolderOf(call.Arg<IReadOnlyList<string>>())!, "objects/ab/" + name), "an object");
				return new CommandResult(0, string.Empty, string.Empty);
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().NotBeNullOrEmpty();
	}

	// The read removes its folder through the one shared removal, which off Windows changes no file's mode: a removal
	// of the read's own that cleared read-only first would make the file writable, here as behind a link.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_ReadOnlyFileThatCantBeDeleted_KeepsItsMode()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
		IInputCommandRunner git = AnsweringGit();
		string? locked = null;
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				// Named as a fetched object is, so the second look takes both for the fetch's own. A file can't be deleted
				// from a folder its user may not write.
				string file = In(FolderOf(call.Arg<IReadOnlyList<string>>())!, "objects/ab/" + KeptObject);
				Plant(file, "an object");
				File.SetUnixFileMode(file, UnixFileMode.UserRead);
				locked = Path.GetDirectoryName(file)!;
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
				return new CommandResult(0, string.Empty, string.Empty);
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		try
		{
			// Act
			Outcome<string> outcome =
				await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

			// Assert
			outcome.ErrorCode.Should().BeNull(outcome.Message);
			outcome.Value.Should().NotBeNullOrEmpty();
			locked.Should().NotBeNull();
			string file = Path.Combine(locked!, KeptObject);
			File.Exists(file).Should().BeTrue("the delete fails in a folder its user may not write");
			File.GetUnixFileMode(file).Should().Be(UnixFileMode.UserRead);
			File.GetUnixFileMode(locked!).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserExecute);
		}
		finally
		{
			// So the test's own folder can be removed.
			if (locked is not null)
			{
				File.SetUnixFileMode(locked, UserOnly);
			}
		}
	}

	// git finds a repository by looking around the folder it runs in, and runs the hooks it finds there. So each of
	// the six commands on the checked repository, the check of its objects included, names it outright and points its
	// hooks at nothing, and the fetch starts no maintenance that would write there after it.
	[Fact]
	public async Task ReadAsync_EveryCommandOnTheCheckedRepository_NamesItAndRunsNoHooks()
	{
		// Arrange
		// The scratch folder is given as a relative path, where it can be (not across Windows drives), so the full
		// path in --git-dir is the read's own doing: the fetch, the diffs and the ls-tree run in the folder, where a
		// relative one would name another place.
		using TempDirectory parent = new();
		string[] subcommands = ["init", "fetch", "diff", "ls-tree", "fsck"];
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("init", _ => { });
		GitProtectedPatch sut = new(git, Path.GetRelativePath(Directory.GetCurrentDirectory(), parent.Path));

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		git.Folder.Should().NotBeNull();
		Path.IsPathFullyQualified(git.Folder!).Should().BeTrue();
		Path.GetDirectoryName(git.Folder).Should().Be(parent.Path);
		List<List<string>> onChecked = [.. git.Commands.Where(args => args.Any(subcommands.Contains))];
		onChecked.Select(args => args.First(subcommands.Contains)).Should()
			.BeEquivalentTo(["init", "fetch", "diff", "diff", "ls-tree", "fsck"]);
		foreach (List<string> command in onChecked)
		{
			int subcommand = command.FindIndex(subcommands.Contains);
			string name = command[subcommand];
			command.IndexOf("--git-dir=" + git.Folder).Should()
				.BeInRange(0, subcommand - 1, $"the {name} names the checked repository");
			SettingOf(command, "core.hooksPath=/dev/null").Should()
				.BeInRange(1, subcommand - 1, $"the {name} runs no hooks");
		}

		List<string> fetch = onChecked.Single(args => args.Contains("fetch"));
		SettingOf(fetch, "maintenance.auto=false").Should()
			.BeInRange(1, fetch.IndexOf("fetch") - 1, "the fetch starts no maintenance");
	}

	// git runs a reference-transaction hook when a fetch writes its refs. One planted after the first look, just before
	// the fetch starts, is in place for it and still never runs; the second look then refuses the folder it's in.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_HookPlantedBeforeTheFetchRuns_NeverRuns()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory outside = new();
		string marker = Path.Combine(outside.Path, "the-hook-ran");
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new(
			"fetch",
			folder =>
			{
				string hook = In(folder, "hooks/reference-transaction");
				Plant(hook, $"#!/bin/sh\ntouch '{marker}'\n");
				File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			},
			before: true);
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		git.Folder.Should().NotBeNull();
		File.Exists(marker).Should().BeFalse("the planted hook never runs");
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be(NotAsInitMadeIt(In(git.Folder!, "hooks")));
	}

	// A person's own git config can change what git makes in a new repository: a template's files, another ref format,
	// reflogs, a pack kept instead of loose objects, a repository shared with a group, for which init writes two more
	// config lines. The commands on the checked repository set what the looks rely on,
	// and the second look takes a pack as it does loose objects, so the read answers the id it does without them.
	[Theory]
	[InlineData("templateDir")]
	[InlineData("defaultRefFormat")]
	[InlineData("logAllRefUpdates")]
	[InlineData("unpackLimit")]
	[InlineData("sharedRepository")]
	public async Task ReadAsync_PersonsGitSettingsChangeWhatGitMakes_ReadsTheSameId(string setting)
	{
		// Arrange
		using TempDirectory persons = new();
		string template = Path.Combine(persons.Path, "template");
		Plant(Path.Combine(template, "description"), "A person's template.\n");
		Plant(Path.Combine(template, "hooks", "post-update"), "#!/bin/sh\n");
		string config = Path.Combine(persons.Path, "gitconfig");
		await File.WriteAllTextAsync(
			config,
			setting switch
			{
				// With forward slashes: a backslash starts an escape in a config's value.
				"templateDir" => $"[init]\n\ttemplateDir = {template.Replace('\\', '/')}\n",
				"defaultRefFormat" => "[init]\n\tdefaultRefFormat = reftable\n",
				"logAllRefUpdates" => "[core]\n\tlogAllRefUpdates = always\n",
				"sharedRepository" => "[core]\n\tsharedRepository = group\n",
				_ => "[fetch]\n\tunpackLimit = 1\n",
			},
			TestContext.Current.CancellationToken);
		string main = await BranchWithAProtectedChangeAsync();
		Outcome<string> without = await ReadAsync(main, "HEAD");
		GitProtectedPatch sut = new(new ScratchGit(config), _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		without.ErrorCode.Should().BeNull(without.Message);
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().NotBeNullOrEmpty().And.Be(without.Value);
	}

	// A fetch that fails left objects out, or brought one that isn't what its id says: nothing is read after it.
	[Fact]
	public async Task ReadAsync_FetchFails_FailsWithGitsErrorAndReadsNothing()
	{
		// Arrange
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(128, string.Empty, "fatal: bad object\n"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Be("fatal: bad object");
		await git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff")),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
	}

	// An init that fails made no repository to fetch into, and a command with an explicit --git-dir never looks for one
	// above the folder: nothing is fetched or read after it.
	[Fact]
	public async Task ReadAsync_InitFails_FailsWithGitsErrorAndFetchesNothing()
	{
		// Arrange
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("init")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(1, string.Empty, "fatal: cannot mkdir\n"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().Be("fatal: cannot mkdir");
		await git.DidNotReceive().RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch") || args.Contains("diff")),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
	}

	// The checked repository is the read's own: none is left behind, whether the read gave an id or failed.
	[Theory]
	[InlineData(0)]
	[InlineData(128)]
	public async Task ReadAsync_AfterTheRead_RemovesTheCheckedRepository(int fetchExitCode)
	{
		// Arrange
		using TempDirectory parent = new();
		bool existed = false;
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				existed = Directory.Exists(FolderOf(call.Arg<IReadOnlyList<string>>()));
				return new CommandResult(fetchExitCode, string.Empty, "fatal: bad object\n");
			});
		GitProtectedPatch sut = new(git, parent.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		(outcome.ErrorCode is null).Should().Be(fetchExitCode == 0);
		existed.Should().BeTrue();
		Directory.EnumerateFileSystemEntries(parent.Path).Should().BeEmpty();
	}

	// The folder is removed as well as it can be: one that can't be (a file another process holds, a folder made
	// read-only) is left behind, and the read still answers what it read, never the cleanup's exception.
	[Theory]
	[InlineData(0)]
	[InlineData(128)]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_CheckedRepositoryThatCantBeRemoved_KeepsTheReadsOutcome(int fetchExitCode)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory parent = new();
		string? locked = null;
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				// A file can't be deleted from a folder its user may not write. Both are named as a fetched object's
				// are, so the read's second look takes them for the fetch's own.
				locked = Path.Combine(FolderOf(call.Arg<IReadOnlyList<string>>())!, "objects", "ab");
				Directory.CreateDirectory(locked);
				File.WriteAllText(Path.Combine(locked, KeptObject), "kept");
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
				return new CommandResult(fetchExitCode, string.Empty, "fatal: bad object\n");
			});
		GitProtectedPatch sut = new(git, parent.Path);

		try
		{
			// Act
			Outcome<string> outcome =
				await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

			// Assert
			File.Exists(Path.Combine(locked!, KeptObject)).Should().BeTrue("the test's folder can't be removed");
			if (fetchExitCode == 0)
			{
				outcome.ErrorCode.Should().BeNull();
				outcome.Value.Should().NotBeEmpty();
			}
			else
			{
				outcome.ErrorCode.Should().Be("Gate.GitFailed");
				outcome.Message.Should().Be("fatal: bad object");
			}
		}
		finally
		{
			// So the test's own folder can be removed.
			if (locked is not null)
			{
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	// The substituted git answers every command with exit code 0, so an ignored failure would go on to the fetch.
	[Theory]
	[InlineData("a plain file")]
	[InlineData("a folder its user may not write")]
	[InlineData("blank")]
	public async Task ReadAsync_TemporaryFolderCantBeMade_FailsWithTheErrorAndFetchesNothing(string scratchFolder)
	{
		// Arrange
		const string Start = "The temporary folder for the protected changes couldn't be made: ";
		const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
		bool readOnly = scratchFolder == "a folder its user may not write";
		bool blank = scratchFolder == "blank";
		Assert.SkipWhen(readOnly && OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory parent = new();
		// A blank one is what a home that can't be found gives: no folder is made anywhere for it.
		string scratch = blank ? string.Empty : Path.Combine(parent.Path, "scratch");
		if (!blank && !readOnly)
		{
			await File.WriteAllTextAsync(scratch, "no folder", TestContext.Current.CancellationToken);
		}
		else if (!blank && !OperatingSystem.IsWindows())
		{
			Directory.CreateDirectory(scratch, UnixFileMode.UserRead | UnixFileMode.UserExecute);
		}

		IInputCommandRunner git = AnsweringGit();
		GitProtectedPatch sut = new(git, scratch);

		try
		{
			// Act
			Func<Task<Outcome<string>>> read = () =>
				sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

			// Assert
			Outcome<string> outcome = (await read.Should().NotThrowAsync()).Subject;
			outcome.ErrorCode.Should().Be("Gate.GitFailed");
			outcome.Value.Should().BeNull();
			outcome.Message.Should().StartWith(Start);
			outcome.Message![Start.Length..].Should().NotBeNullOrWhiteSpace("the error's own message follows");
			if (!blank)
			{
				outcome.Message![Start.Length..].Should()
					.Contain(scratch, "both errors name the folder that couldn't be made, in the scratch folder");
			}

			CommandsOf(git).Should().NotContain(
				args => args.Contains("init") || args.Contains("fetch") || args.Contains("diff"));
		}
		finally
		{
			// So the test's own folder can be removed.
			if (readOnly && !OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(scratch, UserOnly);
			}
		}
	}

	// Other users of the machine can read the folder the checked repository is made in, so its own folder is one only
	// its user can open, as the baseline's is.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task ReadAsync_CheckedRepositorysFolder_OnlyItsUserCanOpen()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		using TempDirectory parent = new();
		UnixFileMode? mode = null;
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call =>
			{
				mode = File.GetUnixFileMode(FolderOf(call.Arg<IReadOnlyList<string>>())!);
				return new CommandResult(0, string.Empty, string.Empty);
			});
		GitProtectedPatch sut = new(git, parent.Path);

		// Act
		await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		mode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
	}

	// The modes are read from the head's tree, which the worktree's .git could swap as well: every command that reads
	// git's objects starts with the same options, the two rev-parse commands that resolve main and the head to commit
	// ids, the fetch that fills the checked repository, the diffs, the ls-tree and the check of every object against
	// its id. One of them turns off git's hint about a grafts file, which would otherwise come before its error.
	[Fact]
	public async Task ReadAsync_EveryCommandReadingGitsObjects_ReadsThemAsStored()
	{
		// Arrange
		string[] asStored =
		[
			"--no-replace-objects", "--no-lazy-fetch", "--no-optional-locks", "-c", "core.commitGraph=false", "-c",
			"advice.graftFileDeprecated=false", "-c", "core.fsmonitor=false", "--shallow-file", string.Empty,
		];
		IInputCommandRunner git = AnsweringGit();
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().NotBeEmpty();
		await git.Received(2).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff") && args.Take(11).SequenceEqual(asStored)),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		await git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("ls-tree") && args.Take(11).SequenceEqual(asStored)),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		await git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch") && args.Take(11).SequenceEqual(asStored)),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		await git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("fsck") && args.Take(11).SequenceEqual(asStored)),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		CommandsOf(git).Where(args => args.Contains("fsck")).Should().ContainSingle();
		CommandsOf(git).Where(args => args.Contains("fetch")).Should().NotBeEmpty()
			.And.OnlyContain(args => args.Take(11).SequenceEqual(asStored));
		CommandsOf(git)
			.Where(args => args.Contains("rev-parse") && args.Any(arg => arg.EndsWith("^{commit}", StringComparison.Ordinal)))
			.Should().HaveCount(2).And.OnlyContain(args =>
				args.Take(2).SequenceEqual(new[] { "-C", Tree }) && args.Skip(2).Take(11).SequenceEqual(asStored));
	}

	[Fact]
	public async Task ReadAsync_ProtectedPatch_RunsEveryCommandOnTheWorktreeWithTheProtections()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		WorktreeGitTests.RecordingGit git = new(new ScratchGit());
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().NotBeNullOrEmpty(outcome.Message);
		string read = $"-C|{Tree}|{WorktreeGitTests.Options}";
		(string, string?) grafts = (read + "rev-parse|--path-format=absolute|--git-path|info/grafts", null);
		git.Of("--git-path").Should().Equal(grafts, grafts);
		git.Of("patch-id").Should().Equal((read + "patch-id|--verbatim", null), (read + "patch-id|--verbatim", null));
		git.Of("--verify").Should().Equal(
			($"{read}rev-parse|--verify|{main}^{{commit}}", WorktreeGitTests.Variables),
			($"{read}rev-parse|--verify|HEAD^{{commit}}", WorktreeGitTests.Variables));
		List<(string Line, string? Variables)> fetches = git.Of("fetch");
		fetches.Should().ContainSingle();
		fetches[0].Line.Should().StartWith(WorktreeGitTests.Options + "--git-dir=");
		fetches[0].Variables.Should().Be(WorktreeGitTests.Variables);
	}

	// The read runs outside the sandbox on a worktree whose git config sandboxed commands can write: whatever that
	// config names, the id is the one it was before, or the read fails.
	[Theory]
	[InlineData("fsmonitor")]
	[InlineData("clean filter")]
	[InlineData("textconv")]
	[InlineData("promisor remote")]
	public async Task ReadAsync_ProgramsInTheWorktreesConfig_ReadsThePatchWithoutRunningThem(string program)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		string main = await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync(main, "HEAD")).Value!;
		using TempDirectory outside = new();
		ScratchGit git = new();
		WorktreeGitTests.Planted planted = new(outside.Path);
		if (program == "fsmonitor")
		{
			await planted.FsmonitorAsync(git, Tree);
		}
		else if (program == "clean filter")
		{
			await planted.FilterAsync(git, Tree, Workflow);
		}
		else if (program == "textconv")
		{
			await planted.TextconvAsync(git, Tree, Workflow);
			await planted.ControlAsync(git, Tree, ["textconv"], [], "diff", main, "HEAD", "--", Workflow);
		}
		else
		{
			await planted.PromisorAsync(git, Tree, "planted");
			await WorktreeGitTests.DeleteObjectAsync(git, Tree, "HEAD:" + Workflow);
		}

		// Act
		Outcome<string> outcome = await ReadAsync(main, "HEAD");

		// Assert
		planted.Markers().Should().BeEmpty("no program the config names may run");
		before.Should().NotBeNullOrEmpty();
		if (program == "promisor remote")
		{
			outcome.ErrorCode.Should().Be("Gate.GitFailed");
			outcome.Value.Should().BeNull();
		}
		else
		{
			outcome.Value.Should().Be(before, outcome.Message);
		}
	}

	// An attribute, which the worktree's .git can set too, can mark a protected file binary, and a binary diff holds
	// none of the file's lines. Both diffs are read as text, so the id never rests on what git prints for a binary file.
	[Fact]
	public async Task ReadAsync_DiffsOfTheProtectedFiles_AreReadAsText()
	{
		// Arrange
		IInputCommandRunner git = AnsweringGit();
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().NotBeEmpty();
		await git.Received(2).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff") && args.Contains("--text")),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
	}

	// An entry is a file's name: one written as git's pathspec magic can't leave a protected file out of the id.
	[Fact]
	public async Task ReadAsync_EntryWrittenAsAPathspecPattern_IsTakenAsAFileName()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		IReadOnlyList<string> files = [Workflow, ":(exclude).github/workflows/ci.yml"];
		string before = (await _sut.ReadAsync(Tree, main, "HEAD", files, TestContext.Current.CancellationToken)).Value!;
		await CommitAsync("more", (Workflow, "on: push\njobs: { other: {} }\n"));

		// Act
		Outcome<string> after = await _sut.ReadAsync(Tree, main, "HEAD", files, TestContext.Current.CancellationToken);

		// Assert
		before.Should().NotBeEmpty();
		after.Value.Should().NotBeEmpty().And.NotBe(before);
	}

	[Theory]
	[MemberData(nameof(AwkwardFileNames.Utf8), MemberType = typeof(AwkwardFileNames))]
	public async Task ReadAsync_FileWithAnAwkwardName_ReadsItsChange(string name)
	{
		// Arrange: ab.log is what the name "a[b].log" names when it's read as a pattern.
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (name, "first\n"), ("ab.log", "first\n"));
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		await CommitAsync("branch", (name, "second\n"), ("ab.log", "second\n"));
		Outcome<string> before = await ReadNamedAsync(main, name);
		await CommitAsync("the other file", ("ab.log", "third\n"));
		Outcome<string> otherChanged = await ReadNamedAsync(main, name);
		await CommitAsync("the file", (name, "third\n"));

		// Act
		Outcome<string> changed = await ReadNamedAsync(main, name);

		// Assert
		before.Value.Should().NotBeNullOrEmpty(before.Message);
		otherChanged.Value.Should().Be(before.Value, "only another file changed");
		changed.Value.Should().NotBeNullOrEmpty(changed.Message).And.NotBe(before.Value);
	}

	[Theory]
	[InlineData("li\uFFFDb.log")]
	[InlineData("li\uFFFDb.log", Workflow)]
	[InlineData(Workflow, "li\uFFFDb.log")]
	public async Task ReadAsync_FileWhoseNameIsNotUtf8_IsRefusedByName(params string[] files)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name that isn't UTF-8.");
		string main = await BranchWithAProtectedChangeAsync();
		try
		{
			await AwkwardFileNames.WriteAsync(Tree, "li\uFFFDb.log", "added\n");
			await GitAsync("add", "-A");
			await GitAsync("commit", "-q", "-m", "a name that isn't UTF-8");

			// Act
			Outcome<string> outcome =
				await _sut.ReadAsync(Tree, main, "HEAD", files, TestContext.Current.CancellationToken);

			// Assert
			outcome.Should().BeEquivalentTo(new
			{
				Value = (string?)null,
				ErrorCode = "Gate.GitFailed",
				Message = "li\uFFFDb.log isn't UTF-8, so its changes can't be read.",
			});
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(Tree);
		}
	}

	// A space for each character that breaks a line or hides, one outside the BMP too, which is two chars. The last
	// row's name is longer than the 200 characters a reason of the tightening check is cut at.
	[Theory]
	[InlineData("li\uFFFDb\n\u001b[31mPASS.log", "li\uFFFDb  [31mPASS.log")]
	[InlineData("li\uFFFDb\u2028PASS.log", "li\uFFFDb PASS.log")]
	[InlineData("li\uFFFDb\u202EPASS.log", "li\uFFFDb PASS.log")]
	[InlineData("li\uFFFDb\U000E0001PASS.log", "li\uFFFDb PASS.log")]
	[InlineData("li\uFFFDb\U0001F600PASS.log", "li\uFFFDb\U0001F600PASS.log")]
	[InlineData("li\uFFFDb\nPASS.log", "li\uFFFDb PASS.log", 250)]
	public async Task ReadAsync_NameThatIsNotUtf8WithHiddenCharacters_ShowsThemAsSpaces(
		string name, string shown, int length = 0)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(name);
		ArgumentNullException.ThrowIfNull(shown);

		// Act
		Outcome<string> outcome = await ReadNamedAsync("main", name.PadRight(length, 'x'));

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			Value = (string?)null,
			ErrorCode = "Gate.GitFailed",
			Message = $"{shown.PadRight(length, 'x')} isn't UTF-8, so its changes can't be read.",
		});
	}

	[Theory]
	[InlineData("a planted entry")]
	[InlineData("a grafts file")]
	[InlineData("an object git fsck refuses")]
	public async Task ReadAsync_FoundFileWithHiddenCharactersInItsPath_ShowsThemAsSpaces(string found)
	{
		// Arrange
		using TempDirectory outside = new();
		string odd = AwkwardFileNames.MakeHiddenFolder(outside.Path);
		string shown = $"{outside.Path}/odd  [31mfolder";
		string main = await BranchWithAProtectedChangeAsync();
		string mains = await ObjectOfAsync($"{main}:{Workflow}");
		string heads = await ObjectOfAsync($"HEAD:{Workflow}");
		string tree = Tree;
		string scratch = _checked.Path;
		string? folder = null;
		CommandResult? check = null;
		if (found == "a grafts file")
		{
			tree = odd;
			Directory.Move(Path.Combine(Tree, ".git"), Path.Combine(odd, ".git"));
			Plant(Path.Combine(odd, ".git", "info", "grafts"), main + "\n");
		}
		else if (found == "an object git fsck refuses")
		{
			scratch = odd;
		}

		WatchedGit git = new((_, _) => { }, (args, made, result) =>
		{
			folder = made;
			if (args.Contains("init") && found == "a planted entry")
			{
				Plant(Path.Combine(made!, "planted\n\u001b[31mPASS"), "planted\n");
			}
			else if (args.Contains("fetch") && found == "an object git fsck refuses")
			{
				ReplaceByLooseObjects(made!, heads, mains);
			}
			else if (args.Contains("fsck"))
			{
				check = result;
			}
		});
		GitProtectedPatch sut = new(git, scratch);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new
		{
			Value = (string?)null,
			ErrorCode = "Gate.GitFailed",
			Message = found switch
			{
				"a planted entry" =>
					$"{folder}/planted  [31mPASS isn't as git init made it, so the diff can't be trusted.",
				"a grafts file" =>
					$"{shown}/.git/info/grafts gives commits other parents than their own, so the diff can't be trusted.",
				// What git wrote is passed on as it is, the folder's real name and line breaks included.
				_ => $"git fsck refused {shown}/{Path.GetFileName(folder)} with exit code {check!.ExitCode}, so the diff can't "
					+ $"be trusted. {check.Error.Trim()}",
			},
		});
	}

	[Fact]
	public async Task ReadAsync_ChangeOutsideTheProtectedFiles_KeepsTheId()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string before = (await ReadAsync(main, "HEAD")).Value!;
		await CommitAsync("code", ("src/App.cs", "class App { int x; }\n"));

		// Act
		Outcome<string> after = await ReadAsync(main, "HEAD");

		// Assert
		after.Value.Should().Be(before);
	}

	[Fact]
	public async Task ReadAsync_NoProtectedFilesNamed_IsEmpty()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();

		// Act
		Outcome<string> outcome = await _sut.ReadAsync(Tree, main, "HEAD", [], TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeEmpty();
	}

	[Fact]
	public async Task ReadAsync_UnknownHead_FailsWithGitsError()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();

		// Act
		Outcome<string> outcome = await ReadAsync(main, "no-such-commit");

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Message.Should().NotBeEmpty();
	}

	// Sandboxed commands can write the checked repository, and the looks don't see a ref whose contents changed. So
	// the reads after the fetch name the commits by the ids pinned before it, never by the refs the fetch wrote: a ref
	// rewritten once the fetch has returned, to the branch's first commit, changes nothing. That commit differs from
	// the head in the script's lines and in its mode, so each of the two diffs and the ls-tree would show it.
	[Theory]
	[InlineData("main")]
	[InlineData("head")]
	public async Task ReadAsync_CheckedRefRewrittenAfterTheFetch_KeepsTheIdOfTheGivenCommits(string rewritten)
	{
		// Arrange
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (Script, Text(NumberedLines())));
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		List<string> jobs = NumberedLines();
		jobs[0] = "the job's first line";
		await CommitAsync("first", (Script, Text(jobs)));
		string first = await CommitOfAsync("HEAD");
		jobs[Changed - 1] = "the job's line";
		await CommitAsync("middle", (Script, Text(jobs)));
		await GitAsync("add", "--chmod=+x", Script);
		await GitAsync("commit", "-q", "-m", "executable");
		string untouched = (await ReadScriptAsync(main)).Value!;
		// What the read would answer if it went by the rewritten ref.
		Outcome<string> byTheRef = rewritten == "main"
			? await ReadScriptAsync(first)
			: await _sut.ReadAsync(Tree, main, first, [Script], TestContext.Current.CancellationToken);
		bool rewrote = false;
		WatchedGit git = new(
			(_, _) => { },
			(args, folder, result) =>
			{
				// Once the fetch has returned, and so before the first diff.
				string file = In(folder ?? Tree, "refs/checked/" + rewritten);
				if (args.Contains("fetch") && result.ExitCode == 0 && File.Exists(file))
				{
					File.WriteAllText(file, first + "\n");
					rewrote = true;
				}
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> after = await sut.ReadAsync(Tree, main, "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		rewrote.Should().BeTrue("the ref is rewritten once the fetch has returned");
		untouched.Should().NotBeEmpty();
		byTheRef.Value.Should().NotBeEmpty().And.NotBe(untouched);
		after.ErrorCode.Should().BeNull(after.Message);
		after.Value.Should().Be(untouched, "the id of the rewritten ref's commit is {0}", byTheRef.Value);
	}

	// A worktree's HEAD can move while the read runs. The head's name is resolved once, before the fetch, and the fetch
	// and every read after it go by that id: a HEAD moved just before the fetch starts, to a later commit that changes
	// the protected file again, leaves the id of the commit HEAD named when it was resolved.
	[Fact]
	public async Task ReadAsync_HeadMovedAfterItWasResolved_KeepsTheIdOfTheResolvedCommit()
	{
		// Arrange
		string main = await BranchChangingTheMiddleOfAScriptAsync();
		string head = await CommitOfAsync("HEAD");
		string expected = (await ReadScriptAsync(main)).Value!;
		await GitAsync("checkout", "-q", "-b", "later");
		List<string> laters = NumberedLines();
		laters[Changed - 1] = "the job's line";
		laters[0] = "a line of the later commit";
		await CommitAsync("later", (Script, Text(laters)));
		// And its mode, so the ls-tree of the later commit would show it by itself, as each diff would.
		await GitAsync("add", "--chmod=+x", Script);
		await GitAsync("commit", "-q", "-m", "later and executable");
		string later = await CommitOfAsync("HEAD");
		string latersOwn = (await ReadScriptAsync(main)).Value!;
		// Forced, since the file in the folder never got the mode the index was given.
		await GitAsync("checkout", "-q", "-f", "feature/1-ci");
		string? fetchedHead = null;
		WatchedGit git = new(
			(args, _) =>
			{
				// After the names are resolved, which is before init, and just before the fetch starts.
				if (args.Contains("fetch"))
				{
					File.WriteAllText(Path.Combine(Tree, ".git", "HEAD"), "ref: refs/heads/later\n");
				}
			},
			(args, folder, result) =>
			{
				if (args.Contains("fetch") && result.ExitCode == 0)
				{
					fetchedHead = File.ReadAllText(In(folder!, "refs/checked/head")).Trim();
				}
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> after = await sut.ReadAsync(Tree, main, "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		(await CommitOfAsync("HEAD")).Should().Be(later, "HEAD moved before the fetch started");
		later.Should().NotBe(head);
		expected.Should().NotBeEmpty();
		latersOwn.Should().NotBeEmpty().And.NotBe(expected);
		after.ErrorCode.Should().BeNull(after.Message);
		fetchedHead.Should().Be(head, "the fetch asks for the commit the head resolved to");
		after.Value.Should().Be(expected, "the later commit's id is {0}", latersOwn);
	}

	// A name that names no commit, an unknown one or a tree, fails the read where it's resolved, before anything is
	// fetched: a tree's id would otherwise pass as a commit's.
	[Theory]
	[InlineData("main", "no-such-commit")]
	[InlineData("main", "HEAD^{tree}")]
	[InlineData("head", "no-such-commit")]
	[InlineData("head", "HEAD^{tree}")]
	public async Task ReadAsync_NameThatIsNoCommit_FailsAndFetchesNothing(string which, string name)
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		PlantingGit git = new("init", _ => { });
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome = await sut.ReadAsync(
			Tree, which == "main" ? name : main, which == "head" ? name : "HEAD", [Workflow],
			TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// Only a full commit id is taken from the rev-parse that resolves a name: an empty answer would make a refspec
	// with no source, which deletes, and a short or malformed one names nothing certain. Nor does one that's too long,
	// a digit more than a SHA-1 id or than a SHA-256 one: a full id has exactly 40 or 64. A length that fits makes no
	// id either, at 40 characters or at 64, when one of them isn't a hex digit. Nothing is fetched for it.
	[Theory]
	[InlineData("main", "empty")]
	[InlineData("main", "39 digits")]
	[InlineData("main", "not hex")]
	[InlineData("main", "41 digits")]
	[InlineData("main", "64 not hex")]
	[InlineData("main", "65 digits")]
	[InlineData("head", "empty")]
	[InlineData("head", "39 digits")]
	[InlineData("head", "not hex")]
	[InlineData("head", "41 digits")]
	[InlineData("head", "64 not hex")]
	[InlineData("head", "65 digits")]
	public async Task ReadAsync_ResolvedNameIsNoFullId_FailsAndFetchesNothing(string which, string printed)
	{
		// Arrange
		string answer = printed switch
		{
			"empty" => "\n",
			"39 digits" => ResolvedHead[..39] + "\n",
			"41 digits" => ResolvedHead + "0\n",
			"64 not hex" => ResolvedHead + "89abcdef0123456789abcde" + "g\n",
			"65 digits" => ResolvedHead + "89abcdef0123456789abcdef" + "0\n",
			_ => ResolvedHead[..39] + "g\n",
		};
		IInputCommandRunner git = AnsweringGit();
		ResolveAs(git, which == "main" ? "main" : "HEAD", new CommandResult(0, answer, string.Empty));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
		CommandsOf(git).Should().NotContain(args => args.Contains("fetch"));
	}

	// A rev-parse that fails resolved nothing, whatever it printed: the read fails with git's error and fetches
	// nothing, and the full id in its output is never used. Any exit code but 0 is a failure, 128 as much as 1.
	[Theory]
	[InlineData("main", 128)]
	[InlineData("main", 1)]
	[InlineData("head", 128)]
	[InlineData("head", 1)]
	public async Task ReadAsync_ResolvingANameFails_FailsWithGitsErrorAndFetchesNothing(string which, int exitCode)
	{
		// Arrange
		IInputCommandRunner git = AnsweringGit();
		ResolveAs(
			git, which == "main" ? "main" : "HEAD",
			new CommandResult(exitCode, ResolvedHead + "\n", "fatal: bad revision\n"));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().Be("fatal: bad revision");
		CommandsOf(git).Should().NotContain(args => args.Contains("fetch"));
	}

	// A SHA-256 repository's ids have 64 hex digits, and they're full ids too: the fetch asks for every digit of each.
	[Fact]
	public async Task ReadAsync_NamesResolvedToIdsOf64Digits_FetchesThoseIds()
	{
		// Arrange
		const string Main = ResolvedMain + "0123456789abcdef01234567";
		const string Head = ResolvedHead + "89abcdef0123456789abcdef";
		IInputCommandRunner git = AnsweringGit();
		ResolveAs(git, "main", new CommandResult(0, Main + "\n", string.Empty));
		ResolveAs(git, "HEAD", new CommandResult(0, Head + "\n", string.Empty));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		Main.Should().HaveLength(64);
		Head.Should().HaveLength(64).And.NotBe(Main);
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().NotBeNullOrEmpty();
		CommandsOf(git).Should().ContainSingle(args => args.Contains("fetch")).Which.TakeLast(2).Should()
			.Equal($"{Main}:refs/checked/main", $"{Head}:refs/checked/head");
	}

	// The read runs outside the sandbox, and sandboxed commands can write the worktree's git config: a promisor remote
	// there names the program its fetch runs. git fetches a missing object from such a remote by itself, so the two
	// commands that resolve the names turn that off: a missing commit fails the read, and the program never runs.
	[Theory]
	[InlineData("main")]
	[InlineData("head")]
	public async Task ReadAsync_PromisorRemoteProgramAndAMissingCommit_FailsWithoutRunningIt(string missing)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		string main = await BranchWithAProtectedChangeAsync();
		using TempDirectory outside = new();
		string script = Path.Combine(outside.Path, "program.sh");
		string marker = Path.Combine(outside.Path, "program-ran");
		await File.WriteAllTextAsync(script, $"echo ran > '{marker}'\n", TestContext.Current.CancellationToken);
		await GitAsync("config", "core.repositoryFormatVersion", "1");
		await GitAsync("config", "extensions.partialClone", "origin");
		await GitAsync("config", "remote.origin.url", outside.Path);
		await GitAsync("config", "remote.origin.promisor", "true");
		await GitAsync("config", "remote.origin.uploadpack", $"sh '{script}'");
		string name = missing == "main" ? main : "HEAD";
		File.Delete(LooseObject(missing == "main" ? main : await CommitOfAsync("HEAD")));

		// The plain rev-parse fetches the missing commit, which runs the program, so no marker means no fetch.
		await new ScratchGit().RunAsync(
			["-C", Tree, "rev-parse", "--verify", $"{name}^{{commit}}"], TestContext.Current.CancellationToken);
		File.Exists(marker).Should().BeTrue("git fetches a missing commit from the promisor remote by itself");
		File.Delete(marker);
		PlantingGit git = new("init", _ => { });
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		File.Exists(marker).Should().BeFalse("the read runs no program the worktree's git config names");
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
		git.Commands.Should().NotContain(args => args.Contains("fetch"));
	}

	// Sandboxed commands can write the checked repository, and neither look reads an object's contents. So an object
	// replaced once the fetch has returned, by contents its id doesn't name, would be what the diff reads: here the
	// head's blob of the workflow file gives main's contents, the diff is empty, and the read would answer the empty
	// id for a branch that changes the file. The check of every object against its id refuses it, whether the
	// repository holds its objects loose or in the pack the fetch kept.
	[Theory]
	[InlineData("loose")]
	[InlineData("pack")]
	public async Task ReadAsync_ObjectReplacedAfterTheFetch_IsRefused(string held)
	{
		// Arrange
		using TempDirectory persons = new();
		string config = Path.Combine(persons.Path, "gitconfig");
		await File.WriteAllTextAsync(config, "[fetch]\n\tunpackLimit = 1\n", TestContext.Current.CancellationToken);
		string main = await BranchWithAProtectedChangeAsync();
		string mains = await ObjectOfAsync($"{main}:{Workflow}");
		string heads = await ObjectOfAsync($"HEAD:{Workflow}");
		CommandResult? fetched = null;
		bool replaced = false;
		List<CommandResult> diffs = [];
		WatchedGit git = new(
			(_, _) => { },
			(args, folder, result) =>
			{
				if (args.Contains("diff"))
				{
					diffs.Add(result);
				}

				// Once the fetch has returned, and so before the first diff.
				if (args.Contains("fetch"))
				{
					fetched = result;
					replaced = held == "loose"
						? ReplaceByLooseObjects(folder!, heads, mains)
						: ReplaceInThePacksIndex(folder!, heads, mains);
				}
			},
			held == "pack" ? config : null);
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		heads.Should().NotBe(mains);
		fetched.Should().NotBeNull();
		fetched!.ExitCode.Should().Be(0, fetched.Error);
		replaced.Should().BeTrue("the head's blob gives main's contents once the fetch has returned");
		diffs.Should().ContainSingle().Which.ExitCode.Should().Be(0);
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
	}

	// An object planted alone before the fetch fails the fetch, which compares each object it receives with one
	// already there. With every object of both commits planted, the fetch finds the commits complete, asks the
	// worktree for nothing and so compares nothing: one swapped among them, the head's blob of the workflow file
	// holding main's contents, would be read as the head's. The check of every object against its id refuses it.
	[Fact]
	public async Task ReadAsync_ObjectWithOtherContentsPlantedJustBeforeTheFetch_IsRefused()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string mains = await ObjectOfAsync($"{main}:{Workflow}");
		string heads = await ObjectOfAsync($"HEAD:{Workflow}");
		CommandResult? fetched = null;
		bool stillSwapped = false;
		List<CommandResult> diffs = [];
		WatchedGit git = new(
			(args, folder) =>
			{
				// After the first look, and just before the fetch starts.
				if (args.Contains("fetch") && folder is not null)
				{
					CopyLooseObjects(folder, heads, mains);
				}
			},
			(args, folder, result) =>
			{
				if (args.Contains("diff"))
				{
					diffs.Add(result);
				}

				if (args.Contains("fetch"))
				{
					fetched = result;
					stillSwapped = HoldsTheBytesOf(folder!, heads, mains);
				}
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		heads.Should().NotBe(mains);
		fetched.Should().NotBeNull();
		fetched!.ExitCode.Should().Be(0, fetched.Error);
		stillSwapped.Should().BeTrue("the fetch left the planted blob as it was");
		diffs.Should().ContainSingle().Which.ExitCode.Should().Be(0);
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
	}

	// With no change to the named files the read stops after its first diff, which never reads the blob of another
	// file. The check still runs: an object replaced after the fetch fails the read, which never answers the empty id
	// from a repository something wrote to.
	[Fact]
	public async Task ReadAsync_ObjectReplacedWhenTheFilesHaveNoChanges_IsRefused()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		string mains = await ObjectOfAsync($"{main}:{Workflow}");
		string heads = await ObjectOfAsync($"HEAD:{Workflow}");
		CommandResult? fetched = null;
		bool replaced = false;
		bool listed = false;
		List<CommandResult> diffs = [];
		WatchedGit git = new(
			(_, _) => { },
			(args, folder, result) =>
			{
				listed |= args.Contains("ls-tree");
				if (args.Contains("diff"))
				{
					diffs.Add(result);
				}

				// Once the fetch has returned, and so before the first diff.
				if (args.Contains("fetch"))
				{
					fetched = result;
					replaced = ReplaceByLooseObjects(folder!, heads, mains);
				}
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", ["docs/unchanged.md"], TestContext.Current.CancellationToken);

		// Assert
		heads.Should().NotBe(mains);
		fetched.Should().NotBeNull();
		fetched!.ExitCode.Should().Be(0, fetched.Error);
		replaced.Should().BeTrue("the head's blob gives main's contents once the fetch has returned");
		CommandResult diff = diffs.Should().ContainSingle().Subject;
		diff.ExitCode.Should().Be(0);
		diff.Output.Should().BeEmpty();
		listed.Should().BeFalse("the read stops after its first diff");
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
	}

	// git's exit code says what the check found, 1 for an object that isn't its id's and others for a missing one or a
	// repository it can't read, and it doesn't always say why on stderr. Any code but 0 fails the read, with a message
	// of the read's own.
	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(128)]
	public async Task ReadAsync_ObjectCheckExitsNonzeroWithNoError_IsRefusedWithAMessage(int exitCode)
	{
		// Arrange
		IInputCommandRunner git = AnsweringGit();
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fsck")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(exitCode, string.Empty, string.Empty));
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, "main", "HEAD", [Script], TestContext.Current.CancellationToken);

		// Assert
		await git.Received(1).RunAsync(
			Arg.Is<IReadOnlyList<string>>(args => args.Contains("fsck")),
			Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>());
		outcome.ErrorCode.Should().Be("Gate.GitFailed");
		outcome.Value.Should().BeNull();
		outcome.Message.Should().NotBeNullOrWhiteSpace();
	}

	// A fetch may leave loose objects instead of a pack. The check takes them as it takes a pack: with the pack's files
	// gone and the same objects there loose, each with the contents its id names, the read answers the id it does
	// from the pack.
	[Fact]
	public async Task ReadAsync_FetchedObjectsHeldLoose_ReadsTheSameId()
	{
		// Arrange
		string main = await BranchWithAProtectedChangeAsync();
		Outcome<string> untouched = await ReadAsync(main, "HEAD");
		CommandResult? fetched = null;
		bool noPackLeft = false;
		WatchedGit git = new(
			(_, _) => { },
			(args, folder, result) =>
			{
				// Once the fetch has returned, and so before the first diff.
				if (args.Contains("fetch"))
				{
					fetched = result;
					noPackLeft = ReplaceByLooseObjects(folder!, null, null);
				}
			});
		GitProtectedPatch sut = new(git, _checked.Path);

		// Act
		Outcome<string> outcome =
			await sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken);

		// Assert
		untouched.ErrorCode.Should().BeNull(untouched.Message);
		fetched.Should().NotBeNull();
		fetched!.ExitCode.Should().Be(0, fetched.Error);
		noPackLeft.Should().BeTrue("the checked repository holds its objects loose");
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		outcome.Value.Should().NotBeNullOrEmpty().And.Be(untouched.Value);
	}

	// A git that answers every command the pin runs, so a test can read the arguments it was given: the fetch, the
	// diffs, the ls-tree and the check of the objects, which finds nothing, where they're run with an environment, and
	// init and the lookup of the grafts file where they're run without. The two rev-parse commands run with an
	// environment resolve the names: the first of a read
	// is main's and the second the head's, and each gets a full id of its own.
	private IInputCommandRunner AnsweringGit()
	{
		IInputCommandRunner git = Substitute.For<IInputCommandRunner>();
		int resolved = 0;
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(_ => new CommandResult(0, (resolved++ % 2 == 0 ? ResolvedMain : ResolvedHead) + "\n", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("diff")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "a diff", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("patch-id")), Arg.Any<string>(),
				Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, "1234 0000\n", string.Empty));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("ls-tree")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, $"100644 blob abcd\t{Script}\n", string.Empty));
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse")), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, Path.Combine(Tree, "no-grafts") + "\n", string.Empty));
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains("init")), Arg.Any<CancellationToken>())
			.Returns(call => InitOrFetch(call.Arg<IReadOnlyList<string>>()));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fetch")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call => InitOrFetch(call.Arg<IReadOnlyList<string>>()));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("fsck")),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(new CommandResult(0, string.Empty, string.Empty));
		return git;
	}

	// Has a scripted git answer the rev-parse that resolves one name, main or HEAD, in the test's own way.
	private static void ResolveAs(IInputCommandRunner git, string name, CommandResult answer)
	{
		string revision = name + "^{commit}";
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains("rev-parse") && args.Contains(revision)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(answer);
	}

	// A scripted git's answer to init or fetch. init makes no repository, so its answer leaves the config a bare one
	// starts with in the folder it names, its last argument: the read refuses a checked repository without one.
	private static CommandResult InitOrFetch(IReadOnlyList<string> args)
	{
		if (args.Contains("init"))
		{
			File.WriteAllText(Path.Combine(args[^1], "config"), "[core]\n\tbare = true\n");
		}

		return new CommandResult(0, string.Empty, string.Empty);
	}

	// What a refused checked repository's message says of the path that isn't init's.
	private static string NotAsInitMadeIt(string path)
	{
		return $"{path} isn't as git init made it, so the diff can't be trusted.";
	}

	// A file of the checked repository, from its name as git writes it.
	private static string In(string folder, string file)
	{
		return Path.Combine([folder, .. file.Split('/')]);
	}

	// What a planted file holds: the worktree's objects as an alternate, or a graft that cuts main's parents off.
	private string PlantedText(string file, string main)
	{
		return file.EndsWith("alternates", StringComparison.Ordinal)
			? Path.Combine(Tree, ".git", "objects") + "\n"
			: main + "\n";
	}

	private static void Plant(string path, string text)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
	}

	// Puts something of another kind in the place of an entry of the checked repository, or where one would be: a
	// FIFO, an empty file, a folder, or a file with a line in it.
	private static void ReplaceBy(string path, string kind)
	{
		if (Directory.Exists(path))
		{
			Directory.Delete(path, recursive: true);
		}
		else if (File.Exists(path))
		{
			File.Delete(path);
		}

		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		switch (kind)
		{
			case "fifo":
				using (Process made = Process.Start("mkfifo", [path])!)
				{
					made.WaitForExit();
				}

				break;
			case "folder":
				Directory.CreateDirectory(path);
				break;
			case "empty":
				File.WriteAllBytes(path, []);
				break;
			default:
				File.WriteAllText(path, "planted\n");
				break;
		}
	}

	// Ends the name of an entry PlantEntry replaces by a link.
	private const string Link = "@link";

	// Plants one entry in the checked repository and answers the path a look names for it. A name that ends in "/" is
	// a folder, and one that ends in "@link" a file replaced by a link to a copy of itself in the folder outside, or,
	// where git made no such file, a link to a new file there. A hook is named by its folder, which neither init nor
	// the fetch makes, and refs/checked/main by refs/checked, which is the fetch's to make: planted as a plain file,
	// it's refused only by the look before the fetch. A file under objects/ab is named itself: a folder of two hex
	// digits is one a fetch makes for loose objects, though this fetch keeps a pack.
	private static string PlantEntry(string folder, string entry, string outside)
	{
		if (entry.EndsWith(Link, StringComparison.Ordinal))
		{
			string file = In(folder, entry[..^Link.Length]);
			string copy = Path.Combine(outside, Path.GetFileName(file));
			if (File.Exists(file))
			{
				File.Copy(file, copy);
				File.Delete(file);
			}
			else
			{
				Plant(copy, "planted\n");
				Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			}

			File.CreateSymbolicLink(file, copy);
			return file;
		}

		if (entry[^1] == '/')
		{
			return Directory.CreateDirectory(In(folder, entry.TrimEnd('/'))).FullName;
		}

		string path = In(folder, entry);
		Plant(path, "planted\n");
		if (entry == "refs/checked/main")
		{
			return In(folder, "refs/checked");
		}

		return entry.StartsWith("hooks/", StringComparison.Ordinal) ? In(folder, "hooks") : path;
	}

	// Where a command sets a value with -c: the place of the value, which follows its -c, or -1.
	private static int SettingOf(List<string> command, string setting)
	{
		int value = command.IndexOf(setting);
		return value > 0 && command[value - 1] == "-c" ? value : -1;
	}

	// The arguments of each command a scripted git was given, in the order it got them.
	private static List<List<string>> CommandsOf(IInputCommandRunner git)
	{
		return [.. git.ReceivedCalls().Select(call => ((IReadOnlyList<string>)call.GetArguments()[0]!).ToList())];
	}

	// The folder a command runs in: the one after its -C, or none.
	private static string? FolderOf(IReadOnlyList<string> args)
	{
		int option = args.ToList().IndexOf("-C");
		return option < 0 ? null : args[option + 1];
	}

	// The folder of the bare repository the read made: the one its init names, as its path or after -C.
	private static string CheckedFolderOf(List<List<string>> commands)
	{
		List<string> init = commands.Should().ContainSingle(args => args.Contains("init")).Subject;
		init.Should().Contain("--bare");
		return FolderOf(init) ?? init[^1];
	}

	// Reads with a FIFO planted, and says whether the read was held at it: it's given 30 seconds, and then released, so
	// a test whose read opens the FIFO fails instead of hanging. The FIFO's path is asked for only once the read is
	// held, since the checked folder is known only after init.
	private async Task<(Outcome<string> Outcome, bool Held)> ReadPastAFifoAsync(
		GitProtectedPatch sut, string main, Func<string> fifo)
	{
		Task<Outcome<string>> read = Task.Run(
			() => sut.ReadAsync(Tree, main, "HEAD", [Workflow], TestContext.Current.CancellationToken),
			TestContext.Current.CancellationToken);
		Task waited = await Task.WhenAny(
			read, Task.Delay(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
		bool held = waited != read;
		if (held)
		{
			// A read held at a FIFO goes on once something writes to it. Opened for reading too, so this never waits
			// itself for a reader that isn't there.
			await using FileStream writer = new(fifo(), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
			await writer.WriteAsync("planted\n"u8.ToArray(), TestContext.Current.CancellationToken);
		}

		return (await read, held);
	}

	private Task<Outcome<string>> ReadAsync(string main, string head)
	{
		return _sut.ReadAsync(Tree, main, head, [Workflow], TestContext.Current.CancellationToken);
	}

	// main with a workflow and some code, origin/main at it, and a branch that changes both. Answers main's commit.
	private async Task<string> BranchWithAProtectedChangeAsync()
	{
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (Workflow, "on: push\n"), ("src/App.cs", "class App {}\n"));
		await GitAsync("update-ref", "refs/remotes/origin/main", "main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		await CommitAsync("branch", (Workflow, "on: [push, pull_request]\n"), ("src/App.cs", "class App { }\n"));
		return await CommitOfAsync("main");
	}

	private Task<Outcome<string>> ReadNamedAsync(string main, string name)
	{
		return _sut.ReadAsync(Tree, main, "HEAD", [name], TestContext.Current.CancellationToken);
	}

	private Task<Outcome<string>> ReadScriptAsync(string main)
	{
		return _sut.ReadAsync(Tree, main, "HEAD", [Script], TestContext.Current.CancellationToken);
	}

	private static List<string> NumberedLines()
	{
		return [.. Enumerable.Range(1, Lines).Select(number => $"line {number:00}")];
	}

	// main with a script of numbered lines, and a branch that replaces the script's middle line. Answers main's commit.
	// No origin/main is set: the id is read against the commit it's given.
	private async Task<string> BranchChangingTheMiddleOfAScriptAsync()
	{
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", (Script, Text(NumberedLines())));
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		List<string> jobs = NumberedLines();
		jobs[Changed - 1] = "the job's line";
		await CommitAsync("branch", (Script, Text(jobs)));
		return await CommitOfAsync("main");
	}

	// main commits its own version of the script, and the branch merges it cleanly. Answers the merged main's commit.
	private async Task<string> MergeMainWithAsync(List<string> mains)
	{
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("main changes the script", (Script, Text(mains)));
		await GitAsync("checkout", "-q", "feature/1-ci");
		await GitAsync("merge", "-q", "--no-edit", "main");
		return await CommitOfAsync("main");
	}

	// main (on a first commit of its own) with a script of numbered lines, and a branch that replaces the script's
	// middle line, read as Approved, and then its first line too, read as Honest. A stand-in commit, an orphan, holds
	// main's script with that first line already changed: with it as the parent of main's parent and of the job's
	// first commit, the merge base would be the stand-in, and the diff the approved hunk alone.
	private async Task<ForgedParents> BranchWithAChangeOnlyForgedParentsHideAsync()
	{
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("start", ("README.md", "start\n"));
		string mainsParent = await CommitOfAsync("main");
		await CommitAsync("main", (Script, Text(NumberedLines())));
		string main = await CommitOfAsync("main");
		await GitAsync("checkout", "-q", "-b", "feature/1-ci");
		List<string> jobs = NumberedLines();
		jobs[Changed - 1] = "the job's line";
		await CommitAsync("branch", (Script, Text(jobs)));
		string jobsCommit = await CommitOfAsync("HEAD");
		string approved = (await ReadScriptAsync(main)).Value!;
		jobs[0] = "a line nobody approved";
		await CommitAsync("another change", (Script, Text(jobs)));
		string honest = (await ReadScriptAsync(main)).Value!;
		await GitAsync("checkout", "-q", "--orphan", "stand-in");
		List<string> standIns = NumberedLines();
		standIns[0] = jobs[0];
		await CommitAsync("a main that never was", (Script, Text(standIns)));
		string standIn = await CommitOfAsync("HEAD");
		await GitAsync("checkout", "-q", "feature/1-ci");
		return new ForgedParents(main, mainsParent, jobsCommit, standIn, approved, honest);
	}

	// Rewrites the commit-graph file git just wrote, as a sandboxed command could: each child gets the stand-in as its
	// only parent, and the stand-in the oldest date, since git walks a graph by its dates. The format is git's
	// gitformat-commit-graph: an 8-byte header, a table of each chunk's id and offset, the chunks, and a checksum only
	// "git commit-graph verify" reads.
	private void ForgeCommitGraph(string standIn, params string[] children)
	{
		const int Oid = 20;
		const int Record = Oid + 16;
		string file = Path.Combine(Tree, ".git", "objects", "info", "commit-graph");
		byte[] graph = File.ReadAllBytes(file);
		int ChunkAt(string id)
		{
			int entry = Enumerable.Range(0, graph[6])
				.Select(chunk => 8 + (12 * chunk))
				.First(entry => Encoding.ASCII.GetString(graph, entry, 4) == id);
			return (int)BinaryPrimitives.ReadUInt64BigEndian(graph.AsSpan(entry + 4));
		}

		int names = ChunkAt("OIDL");
		int data = ChunkAt("CDAT");
		int count = (int)BinaryPrimitives.ReadUInt32BigEndian(graph.AsSpan(ChunkAt("OIDF") + (255 * 4)));
		int PlaceOf(string commit)
		{
			return Enumerable.Range(0, count)
				.First(place => Convert.ToHexStringLower(graph.AsSpan(names + (Oid * place), Oid)) == commit);
		}

		// A commit's record: its tree, its first and second parent's places, and 8 bytes of its level and date.
		int standInAt = PlaceOf(standIn);
		new byte[] { 0, 0, 0, 4, 0, 0, 0, 1 }.CopyTo(graph, data + (Record * standInAt) + Oid + 8);
		foreach (string child in children)
		{
			BinaryPrimitives.WriteUInt32BigEndian(
				graph.AsSpan(data + (Record * PlaceOf(child)) + Oid), (uint)standInAt);
		}

		File.Delete(file);
		File.WriteAllBytes(file, graph);
	}

	// A revision's full commit id.
	private async Task<string> CommitOfAsync(string revision)
	{
		CommandResult result = await new ScratchGit()
			.RunAsync(["-C", Tree, "rev-parse", "--verify", $"{revision}^{{commit}}"], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output.Trim();
	}

	// An object's full id, from a name such as <commit>:<path>.
	private async Task<string> ObjectOfAsync(string name)
	{
		CommandResult result = await new ScratchGit()
			.RunAsync(["-C", Tree, "rev-parse", "--verify", name], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output.Trim();
	}

	// Copies every loose object of the worktree's .git, which holds all of both commits' objects loose, to the same
	// path in the checked repository. With a swapped id, the file at that id's path is a copy of the other object's
	// file instead, so it holds contents its id doesn't name.
	private void CopyLooseObjects(string folder, string? swapped, string? with)
	{
		string objects = Path.Combine(Tree, ".git", "objects");
		foreach (string file in Directory.GetFiles(objects, "*", SearchOption.AllDirectories))
		{
			string name = Path.GetRelativePath(objects, file);
			if (Path.GetDirectoryName(name) is not { Length: 2 })
			{
				continue;
			}

			string copy = Path.Combine(folder, "objects", name);
			Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
			File.Copy(swapped is not null && file == LooseObject(swapped) ? LooseObject(with!) : file, copy);
		}
	}

	// Whether the file at an object's id in the checked repository holds the bytes of another object's file.
	private bool HoldsTheBytesOf(string folder, string id, string others)
	{
		string file = In(folder, $"objects/{id[..2]}/{id[2..]}");
		return File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(LooseObject(others)));
	}

	// Has the checked repository hold its objects loose, as a sandboxed command could once the fetch has returned:
	// every file in objects/pack is deleted, and the worktree's loose objects are copied in, one of them swapped when
	// the test names it, so the swapped file is the only object git can read under that id. Answers whether that was
	// done: no pack is left, and the swapped file holds the other object's bytes.
	private bool ReplaceByLooseObjects(string folder, string? swapped, string? with)
	{
		string pack = In(folder, "objects/pack");
		foreach (string file in Directory.GetFiles(pack))
		{
			File.SetAttributes(file, FileAttributes.Normal);
			File.Delete(file);
		}

		CopyLooseObjects(folder, swapped, with);
		return Directory.GetFileSystemEntries(pack).Length == 0
			&& (swapped is null || HoldsTheBytesOf(folder, swapped, with!));
	}

	// Rewrites the index of the pack the fetch kept, as a sandboxed command could: one object gets another's offset and
	// CRC, so git reads the other's bytes from the pack under its id, and the index's own checksum is recomputed, so
	// the index reads as whole. The format is git's gitformat-pack, version 2: an 8-byte header, 256 counts, the
	// sorted ids, a CRC for each, a 4-byte offset for each, the pack's checksum and the index's own. The pack's
	// reverse index (.rev) is deleted too, as such a command would: git checks it against the index even when it
	// rehashes no packed object, so left there it alone would refuse the pack, and the second look accepts a pack
	// without one. Answers whether that was done: the one pack's index gives both objects the same place, and no
	// reverse index is left.
	private static bool ReplaceInThePacksIndex(string folder, string id, string others)
	{
		const int Oid = 20;
		const int Names = 8 + (256 * 4);
		string pack = In(folder, "objects/pack");
		string[] indexes = Directory.GetFiles(pack, "*.idx");
		if (indexes.Length != 1)
		{
			return false;
		}

		foreach (string reverse in Directory.GetFiles(pack, "*.rev"))
		{
			File.SetAttributes(reverse, FileAttributes.Normal);
			File.Delete(reverse);
		}

		byte[] index = File.ReadAllBytes(indexes[0]);
		int count = (int)BinaryPrimitives.ReadUInt32BigEndian(index.AsSpan(Names - 4));
		int PlaceOf(string name)
		{
			return Enumerable.Range(0, count)
				.First(place => Convert.ToHexStringLower(index.AsSpan(Names + (Oid * place), Oid)) == name);
		}

		int crcs = Names + (Oid * count);
		int offsets = crcs + (4 * count);
		int to = PlaceOf(id);
		int from = PlaceOf(others);
		index.AsSpan(crcs + (4 * from), 4).CopyTo(index.AsSpan(crcs + (4 * to)));
		index.AsSpan(offsets + (4 * from), 4).CopyTo(index.AsSpan(offsets + (4 * to)));
		using (IncrementalHash checksum = IncrementalHash.CreateHash(HashAlgorithmName.SHA1))
		{
			checksum.AppendData(index.AsSpan(0, index.Length - Oid));
			checksum.GetHashAndReset().CopyTo(index, index.Length - Oid);
		}

		File.SetAttributes(indexes[0], FileAttributes.Normal);
		File.Delete(indexes[0]);
		File.WriteAllBytes(indexes[0], index);
		byte[] written = File.ReadAllBytes(indexes[0]);
		return to != from
			&& Directory.GetFiles(pack, "*.rev").Length == 0
			&& written.AsSpan(offsets + (4 * to), 4).SequenceEqual(written.AsSpan(offsets + (4 * from), 4))
			&& written.AsSpan(crcs + (4 * to), 4).SequenceEqual(written.AsSpan(crcs + (4 * from), 4));
	}

	// The file that holds a loose object in the scratch repository's .git.
	private string LooseObject(string id)
	{
		return Path.Combine(Tree, ".git", "objects", id[..2], id[2..]);
	}

	private static string Text(List<string> lines)
	{
		return string.Concat(lines.Select(line => line + "\n"));
	}

	private async Task CommitAsync(string message, params (string Path, string Text)[] files)
	{
		foreach ((string path, string text) in files)
		{
			string full = Path.Combine(Tree, path);
			Directory.CreateDirectory(Path.GetDirectoryName(full)!);
			await File.WriteAllTextAsync(full, text, TestContext.Current.CancellationToken);
		}

		await GitAsync("add", "-A");
		await GitAsync("commit", "-q", "-m", message);
	}

	private async Task GitAsync(params string[] args)
	{
		CommandResult result =
			await new ScratchGit().RunAsync(["-C", Tree, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
	}

	// The commits of a branch whose second change to the script only forged parents could hide, and the ids read
	// before that change (Approved) and after it (Honest).
	private sealed record ForgedParents(
		string Main, string MainsParent, string JobsCommit, string StandIn, string Approved, string Honest);

	// Real git that writes to the checked repository right after a chosen command (init, diff or ls-tree) returns, or
	// right before it starts (the fetch), the first time it's given one, as a process that can write the folder could,
	// which a sandboxed command no longer can: the looks stay as a second safeguard. It does so whether the command is
	// run with an environment or without. It keeps the commands it was given and
	// the folder the read's init named.
	private sealed class PlantingGit(string at, Action<string> plant, bool before = false) : IInputCommandRunner
	{
		private readonly ScratchGit _git = new();
		private bool _planted;

		public List<List<string>> Commands { get; } = [];

		public string? Folder { get; private set; }

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return PlantingAsync(args, () => _git.RunAsync(args, cancellationToken));
		}

		// Runs a command, planting before it or after it when it's the chosen one, with or without an environment.
		private async Task<CommandResult> PlantingAsync(IReadOnlyList<string> args, Func<Task<CommandResult>> run)
		{
			Commands.Add([.. args]);
			if (before)
			{
				PlantAt(args);
			}

			CommandResult result = await run();
			if (args.Contains("init"))
			{
				Folder = args[^1];
			}

			if (!before)
			{
				PlantAt(args);
			}

			return result;
		}

		private void PlantAt(IReadOnlyList<string> args)
		{
			if (!_planted && Folder is not null && args.Contains(at))
			{
				_planted = true;
				plant(Folder);
			}
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			Commands.Add([.. args]);
			return _git.RunAsync(args, input, cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return PlantingAsync(args, () => _git.RunAsync(args, environment, cancellationToken));
		}
	}

	// Real git that tells a test of each command before it starts and once it has returned, with the folder the read's
	// init named, on all three ways of running one. So a test can write a file at one command and remove it at a later
	// one, as a process that can write the folder and times itself between the read's two looks could. A test can give
	// it a file as the
	// person's own (global) config.
	private sealed class WatchedGit(
		Action<IReadOnlyList<string>, string?> before, Action<IReadOnlyList<string>, string?, CommandResult> after,
		string? globalConfig = null)
		: IInputCommandRunner
	{
		private readonly ScratchGit _git = new(globalConfig);
		private string? _folder;

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return WatchedAsync(args, () => _git.RunAsync(args, cancellationToken));
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			return WatchedAsync(args, () => _git.RunAsync(args, input, cancellationToken));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return WatchedAsync(args, () => _git.RunAsync(args, environment, cancellationToken));
		}

		private async Task<CommandResult> WatchedAsync(IReadOnlyList<string> args, Func<Task<CommandResult>> run)
		{
			before(args, _folder);
			CommandResult result = await run();
			if (args.Contains("init"))
			{
				_folder = args[^1];
			}

			after(args, _folder, result);
			return result;
		}
	}

	// A scripted git that answers every command the read runs, however it's run, and keeps each one's name with the
	// grafts file and the GIT_NO_LAZY_FETCH its environment named, or none, in the order it got them. A rev-parse run
	// with an environment resolves a name, main's first and then the head's, each to a full id of its own; one run
	// without is the lookup of the grafts file.
	private sealed class RecordingGit(string noGrafts) : IInputCommandRunner
	{
		private static readonly string[] Subcommands =
			["init", "fetch", "diff", "patch-id", "ls-tree", "fsck", "rev-parse"];

		private int _resolved;

		public List<(string Command, string? GraftFile, string? NoLazyFetch)> Calls { get; } = [];

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return Task.FromResult(Answer(args, null));
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			return Task.FromResult(Answer(args, null));
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return Task.FromResult(Answer(args, environment));
		}

		private CommandResult Answer(IReadOnlyList<string> args, IReadOnlyDictionary<string, string>? environment)
		{
			string command = args.First(Subcommands.Contains);
			Calls.Add((
				command,
				environment?.GetValueOrDefault("GIT_GRAFT_FILE"),
				environment?.GetValueOrDefault("GIT_NO_LAZY_FETCH")));
			return command switch
			{
				"init" => InitOrFetch(args),
				"diff" => new CommandResult(0, "a diff", string.Empty),
				"patch-id" => new CommandResult(0, "1234 0000\n", string.Empty),
				"ls-tree" => new CommandResult(0, $"100644 blob abcd\t{Script}\n", string.Empty),
				"rev-parse" when environment is not null => new CommandResult(
					0, (_resolved++ % 2 == 0 ? ResolvedMain : ResolvedHead) + "\n", string.Empty),
				"rev-parse" => new CommandResult(0, noGrafts + "\n", string.Empty),
				_ => new CommandResult(0, string.Empty, string.Empty),
			};
		}
	}

	// git with no repository, user or system config inherited from the test run, as ChecksScriptTests runs it, or with
	// the file a test gives it as the person's own (global) config.
	private sealed class ScratchGit(string? globalConfig = null) : IInputCommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return RunCoreAsync(args, null, Persons(null), cancellationToken);
		}

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			return RunCoreAsync(args, input, Persons(null), cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			return RunCoreAsync(args, null, Persons(environment), cancellationToken);
		}

		// The environment a command runs with: the one it was given, under the person's config when the test gave one.
		private Dictionary<string, string> Persons(IReadOnlyDictionary<string, string>? environment)
		{
			Dictionary<string, string> persons = new(environment ?? new Dictionary<string, string>());
			if (globalConfig is not null)
			{
				persons.TryAdd("GIT_CONFIG_GLOBAL", globalConfig);
			}

			return persons;
		}

		private static async Task<CommandResult> RunCoreAsync(
			IReadOnlyList<string> args,
			string? input,
			IReadOnlyDictionary<string, string>? environment,
			CancellationToken cancellationToken)
		{
			ProcessStartInfo start = new("git")
			{
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			foreach (string arg in args)
			{
				start.ArgumentList.Add(arg);
			}

			string[] inherited = [.. start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal))];
			foreach (string name in inherited)
			{
				start.Environment.Remove(name);
			}

			start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
			start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
			start.Environment["GIT_AUTHOR_NAME"] = "test";
			start.Environment["GIT_AUTHOR_EMAIL"] = "test@example.invalid";
			start.Environment["GIT_COMMITTER_NAME"] = "test";
			start.Environment["GIT_COMMITTER_EMAIL"] = "test@example.invalid";
			foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
			{
				start.Environment[name] = value;
			}

			using Process process = Process.Start(start) ?? throw new InvalidOperationException("git didn't start.");
			Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
			Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
			await process.StandardInput.WriteAsync((input ?? string.Empty).AsMemory(), cancellationToken);
			process.StandardInput.Close();
			await process.WaitForExitAsync(cancellationToken);
			return new CommandResult(process.ExitCode, await output, await error);
		}
	}
}
