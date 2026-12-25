// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GitBranchPushTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

// No test calls GitHub. The ones that run real git give it a person's config of their own, in which the trusted
// address leads somewhere local: "the trusted repository" is the bare repository it leads to.
public sealed class GitBranchPushTests : IDisposable
{
	// The repository the tests trust, and the address the Gate pushes to for it.
	internal const string Repository = "octo/app";
	internal const string Address = "https://github.com/octo/app.git";

	private const string Branch = "feature/42-x";
	private const string Commit = "c7695bfe075a996eb6059c6d2713d42fcef2bf2e";
	private const string NoHooks = "|-c|core.hooksPath=/dev/null|";
	private const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

	private static readonly CommandResult s_done = new(0, string.Empty, string.Empty);

	// The repositories, the planted programs with their markers, and where the push makes its fresh repository.
	private readonly TempDirectory _folder = new();
	private readonly TempDirectory _outside = new();
	private readonly TempDirectory _scratch = new();

	public void Dispose()
	{
		_folder.Dispose();
		_outside.Dispose();
		_scratch.Dispose();
	}

	// git picks the program that makes an SSH connection from core.sshCommand, which the checkout's config can set.
	[Fact]
	public async Task PushAsync_SshCommandInTheCheckout_RunsOnlyThePersonsOwn()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		Pushing job = await NewJobAsync("ssh://git@localhost/octo/app.git");
		WorktreeGitTests.Planted planted = new(_outside.Path);
		await WorktreeGitTests.GitAsync(
			job.Git, job.Checkout, "config", "core.sshCommand", planted.Program("planted-ssh", "exit 1"));
		await job.Git.SetAsync("core.sshCommand", planted.Program("persons-ssh", "exit 1"));
		WorktreeGitTests.RecordingGit git = new(job.Git);

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			job.Worktree, job.Judged, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().Equal("persons-ssh");
		outcome.ErrorCode.Should().Be("Gate.PushFailed", outcome.Message);
		git.Of("push").Should().ContainSingle().Which.Line.Split('|').Should().NotContain(job.Worktree);
	}

	[Fact]
	public async Task PushAsync_ServerAsksForALogin_AsksOnlyThePersonsHelper()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		await using AsksForALogin server = new();
		Pushing job = await NewJobAsync($"http://127.0.0.1:{server.Port}/octo/app.git");
		WorktreeGitTests.Planted planted = new(_outside.Path);
		await WorktreeGitTests.GitAsync(
			job.Git, job.Checkout, "config", "credential.helper", "!" + planted.Program("planted-helper", "exit 0"));
		await job.Git.SetAsync("credential.helper", "!" + planted.Program("persons-helper", "exit 0"));

		// Act
		Outcome<bool> outcome = await Sut(job.Git).PushAsync(
			job.Worktree, job.Judged, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		planted.Markers().Should().Equal(["persons-helper"], outcome.Message);
		outcome.ErrorCode.Should().Be("Gate.PushFailed");
	}

	// --no-verify skips only pre-push: a fetch and a push run the reference-transaction hook too.
	[Theory]
	[InlineData("the checkout's")]
	[InlineData("the person's")]
	public async Task PushAsync_HooksFolderInAConfig_RunsNoHook(string config)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The hooks are shell scripts.");
		Pushing job = await NewJobAsync();
		WorktreeGitTests.Planted planted = new(_outside.Path);
		string hooks = HooksFolder(planted, _outside.Path, "pre-push", "reference-transaction");
		string control = await BareAsync(job.Git, Path.Combine(_folder.Path, "control.git"));
		await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "remote", "add", "origin", control);
		if (config == "the checkout's")
		{
			await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "config", "core.hooksPath", hooks);
		}
		else
		{
			await job.Git.SetAsync("core.hooksPath", hooks);
		}

		// A plain push in the worktree runs both.
		await planted.ControlAsync(
			job.Git, job.Worktree, ["pre-push", "reference-transaction"], [], "push", "origin", Branch);
		WorktreeGitTests.RecordingGit git = new(job.Git);

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			job.Worktree, job.Judged, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		(await RefAsync(job.Git, job.Trusted, "refs/heads/" + Branch)).Should().Be(job.Judged);
		planted.Markers().Should().BeEmpty("no hook runs, whoever's config names the folder");
		// No hook of git's runs on a push to an address once --no-verify skips pre-push, so the markers can't tell an
		// empty hooks folder from that option: each command on the fresh repository names the folder itself.
		git.Of("init").Should().ContainSingle().Which.Line.Should().Contain(NoHooks);
		git.Of("fetch").Should().ContainSingle().Which.Line.Should().Contain(NoHooks);
		git.Of("push").Should().ContainSingle().Which.Line.Should().Contain(NoHooks);
	}

	[Theory]
	[InlineData("remote.origin.url")]
	[InlineData("remote.origin.pushurl")]
	[InlineData("url.insteadOf")]
	[InlineData("url.pushInsteadOf")]
	[InlineData("url.insteadOf in config.worktree")]
	public async Task PushAsync_OtherAddressInTheCheckout_SendsItNothing(string planted)
	{
		// Arrange
		// The person's config leads all of GitHub somewhere, a shorter match than a planted one for the trusted address:
		// git takes the longest match, and of two as long the one it read first, which is the person's.
		Pushing job = await NewJobAsync(byPrefix: true);
		string other = await BareAsync(job.Git, Path.Combine(_folder.Path, "other.git"));
		switch (planted)
		{
			case "remote.origin.url":
				await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "remote", "add", "origin", other);
				break;
			case "remote.origin.pushurl":
				await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "remote", "add", "origin", job.Trusted);
				await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "config", "remote.origin.pushurl", other);
				break;
			case "url.insteadOf":
				await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "config", $"url.{other}.insteadOf", Address);
				break;
			case "url.pushInsteadOf":
				await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "config", $"url.{other}.pushInsteadOf", Address);
				break;
			default:
				await WorktreeGitTests.GitAsync(job.Git, job.Checkout, "config", "extensions.worktreeConfig", "true");
				await WorktreeGitTests.GitAsync(
					job.Git, job.Worktree, "config", "--worktree", $"url.{other}.insteadOf", Address);
				break;
		}

		// A plain push in the worktree, of the remote for a planted remote and of the trusted address for a planted
		// rewrite of it, reaches the other repository and not the trusted one.
		string pushedTo = planted is "remote.origin.url" or "remote.origin.pushurl" ? "origin" : Address;
		await WorktreeGitTests.GitAsync(job.Git, job.Worktree, "push", pushedTo, Branch);
		(await RefAsync(job.Git, other, "refs/heads/" + Branch)).Should().Be(job.Judged, "the planted address leads there");
		(await WorktreeGitTests.GitAsync(job.Git, job.Trusted, "for-each-ref")).Should().BeEmpty();
		await WorktreeGitTests.GitAsync(job.Git, other, "update-ref", "-d", "refs/heads/" + Branch);
		(await WorktreeGitTests.GitAsync(job.Git, other, "for-each-ref")).Should().BeEmpty();

		// Act
		Outcome<bool> outcome = await Sut(job.Git).PushAsync(
			job.Worktree, job.Judged, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		(await RefAsync(job.Git, job.Trusted, "refs/heads/" + Branch)).Should().Be(job.Judged);
		(await WorktreeGitTests.GitAsync(job.Git, other, "for-each-ref")).Should().BeEmpty();
	}

	// No repository, one with nothing trusted, and one the trusted list leaves out.
	public static TheoryData<string?, string[]> NotTrusted => new()
	{
		{ null, [Repository] },
		{ Repository, [] },
		{ Repository, ["octo/other"] },
	};

	[Theory]
	[MemberData(nameof(NotTrusted))]
	public async Task PushAsync_NoTrustedRepository_IsRefusedWithoutRunningGit(string? repository, string[] trusted)
	{
		// Arrange
		// A scratch folder that isn't there yet: making a folder in it makes it too, and removing that one leaves it.
		string scratch = Path.Combine(_outside.Path, "scratch");
		ICommandRunner git = AnsweringGit();
		GitBranchPush sut = new(git, repository, trusted, scratch);

		// Act
		Outcome<bool> outcome = await sut.PushAsync(
			_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.OriginUnverified");
		git.ReceivedCalls().Should().BeEmpty();
		Directory.Exists(scratch).Should().BeFalse("no folder is made, not even one that is removed again");
		Directory.EnumerateFileSystemEntries(_outside.Path).Should().BeEmpty();
		if (repository is not null)
		{
			outcome.Message.Should().Contain(repository).And.Contain("WORKSHOP_TRUSTED_REPOSITORIES");
		}
	}

	// git fetches an object a repository lacks from a promisor remote by itself, with the program its config names.
	[Theory]
	[InlineData("the commit")]
	[InlineData("a blob of it")]
	public async Task PushAsync_ObjectTheWorktreeLacks_FailsWithoutRunningThePromisorsProgram(string missing)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		Pushing job = await NewJobAsync();
		WorktreeGitTests.Planted planted = new(_outside.Path);
		await planted.PromisorAsync(job.Git, job.Worktree, "planted");
		string revision = missing == "the commit" ? job.Judged : $"{job.Judged}:docs/notes.md";
		await WorktreeGitTests.DeleteObjectAsync(job.Git, job.Worktree, revision);

		// A plain read of the missing object runs the program.
		await planted.ControlAsync(job.Git, job.Worktree, ["promisor"], [], "cat-file", "-p", revision);
		WorktreeGitTests.RecordingGit git = new(job.Git);

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			job.Worktree, job.Judged, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Gate.GitFailed", outcome.Message);
		planted.Ran("promisor").Should().BeFalse("the push fetches no object the worktree lacks");
		(await WorktreeGitTests.GitAsync(job.Git, job.Trusted, "for-each-ref")).Should().BeEmpty();
		// The upload-pack git starts in the worktree fetches no missing object by itself, so the marker can't tell
		// whether the fetch carries the protections: it starts with them and runs with their variables.
		git.Of("fetch").Should().ContainSingle().Which.Should().Match<(string Line, string? Variables)>(fetch =>
			fetch.Line.StartsWith(WorktreeGitTests.Options, StringComparison.Ordinal)
			&& fetch.Variables == WorktreeGitTests.Variables);
	}

	// The fetch is the Gate's own, from a folder on disk, of a commit that may be no ref's tip any more. Before protocol
	// version 2 git hands over only what a ref points at, and protocol.file.allow can refuse a folder on disk
	// altogether: neither setting of the person's may stop the fetch. The push is theirs to steer, so it still follows
	// them, and here their own config refuses the folder on disk the trusted address leads to.
	[Theory]
	[InlineData("an old protocol")]
	[InlineData("no folder on disk")]
	[InlineData("both")]
	public async Task PushAsync_PersonsConfigRefusesTheFetch_StillFetchesTheJudgedCommit(string refuses)
	{
		// Arrange
		Pushing job = await NewJobAsync();
		string control = await BareAsync(job.Git, Path.Combine(_folder.Path, "control.git"));
		await WorktreeGitTests.GitAsync(job.Git, job.Worktree, "commit", "--amend", "-m", "moved");
		(await WorktreeGitTests.GitAsync(job.Git, job.Worktree, "for-each-ref", "--contains", job.Judged))
			.Should().BeEmpty("no ref reaches the judged commit once the branch is amended");
		bool arrives = refuses == "an old protocol";
		if (refuses != "no folder on disk")
		{
			await job.Git.SetAsync("protocol.version", "0");
		}

		if (!arrives)
		{
			await job.Git.SetAsync("protocol.file.allow", "never");
		}

		// A plain fetch of the judged commit by its id is refused under that config.
		CommandResult plain = await job.Git.RunAsync(
			["-C", control, "fetch", "--no-tags", "--quiet", "--", job.Worktree, job.Judged],
			TestContext.Current.CancellationToken);
		plain.ExitCode.Should().NotBe(0, "the person's config refuses a plain fetch of it");

		List<string> held = [];
		int asked = 0;
		WorktreeGitTests.RecordingGit git = new(job.Git)
		{
			Before = async args =>
			{
				if (args.Contains("push"))
				{
					CommandResult type = await job.Git.RunAsync(
						["--git-dir=" + FreshFolderOf(args), "-c", "protocol.file.allow=always", "cat-file", "-t", job.Judged],
						TestContext.Current.CancellationToken);
					held.Add(type.Output.Trim());
				}
			},
		};

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			job.Worktree, job.Judged, Branch,
			() =>
			{
				asked++;
				return Go();
			},
			TestContext.Current.CancellationToken);

		// Assert
		asked.Should().Be(1, outcome.Message);
		held.Should().Equal(["commit"], "the fresh repository holds the judged commit when the push starts");
		git.Of("push").Should().ContainSingle().Which.Line.Should().NotContain("protocol.", "the push follows the person");
		if (arrives)
		{
			outcome.ErrorCode.Should().BeNull(outcome.Message);
			(await RefAsync(job.Git, job.Trusted, "refs/heads/" + Branch)).Should().Be(job.Judged);
		}
		else
		{
			outcome.ErrorCode.Should().Be("Gate.PushFailed");
			outcome.Message.Should().Contain("transport 'file' not allowed");
			(await WorktreeGitTests.GitAsync(job.Git, job.Trusted, "-c", "protocol.file.allow=always", "for-each-ref"))
				.Should().BeEmpty();
		}
	}

	// Other users of the machine can read the folder the fresh repository is made in, so its own folder is one only
	// its user can open. With
	// core.sharedRepository in the person's config, git init gives a repository's folder to its group or to everyone.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task PushAsync_FreshRepository_IsInAFolderOnlyItsUserCanOpen()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		Pushing job = await NewJobAsync();
		await job.Git.SetAsync("core.sharedRepository", "all");

		// A plain git init --bare widens a folder made with exactly that mode.
		string control = Path.Combine(_outside.Path, "control.git");
		Directory.CreateDirectory(control, UserOnly);
		File.GetUnixFileMode(control).Should().Be(UserOnly);
		await WorktreeGitTests.GitAsync(job.Git, control, "init", "--bare");
		File.GetUnixFileMode(control).Should().HaveFlag(UnixFileMode.OtherExecute, "the person's config shares it");

		List<(string Command, string Folder, UnixFileMode Mode)> seen = [];
		WorktreeGitTests.RecordingGit git = new(job.Git)
		{
			Before = args =>
			{
				string? command = args.FirstOrDefault(arg => arg is "fetch" or "push");
				if (command is not null)
				{
					string folder = FreshFolderOf(args);
					seen.Add((command, folder, File.GetUnixFileMode(folder)));
				}

				return Task.CompletedTask;
			},
		};

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			job.Worktree, job.Judged, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull(outcome.Message);
		(await RefAsync(job.Git, job.Trusted, "refs/heads/" + Branch)).Should().Be(job.Judged);
		seen.Select(entry => entry.Command).Should().Equal("fetch", "push");
		seen.Should().OnlyContain(entry => entry.Mode == UserOnly && entry.Folder == seen[0].Folder);
		Path.GetDirectoryName(seen[0].Folder).Should().Be(_scratch.Path);
	}

	[Theory]
	[InlineData("a push that arrives")]
	[InlineData("a fetch that fails")]
	[InlineData("a push git refuses")]
	[InlineData("a refusal by the check before the push")]
	[InlineData("a run cancelled during the push")]
	public async Task PushAsync_HoweverItEnds_RemovesTheFolder(string ending)
	{
		// Arrange
		ICommandRunner git = AnsweringGit();
		List<string> made = [];
		Answer(git, "init", args =>
		{
			// What git init leaves there, so the folder has something to remove.
			string folder = FreshFolderOf(args);
			made.Add(folder);
			File.WriteAllText(Path.Combine(folder, "HEAD"), "ref: refs/heads/main\n");
			return s_done;
		});
		switch (ending)
		{
			case "a fetch that fails":
				Answer(git, "fetch", _ => new CommandResult(128, string.Empty, "fatal: bad object\n"));
				break;
			case "a push git refuses":
				Answer(git, "push", _ => new CommandResult(1, string.Empty, "! [rejected]\n"));
				break;
			case "a run cancelled during the push":
				Answer(git, "push", _ => throw new OperationCanceledException());
				break;
			default:
				break;
		}

		Func<Outcome<bool>> check = ending == "a refusal by the check before the push"
			? () => Outcome<bool>.Fail("Gate.Stopped", "stopped")
			: Go;

		// Act
		Func<Task> act = () => Sut(git).PushAsync(
			_folder.Path, Commit, Branch, check, TestContext.Current.CancellationToken);
		if (ending == "a run cancelled during the push")
		{
			await act.Should().ThrowAsync<OperationCanceledException>();
		}
		else
		{
			await act();
		}

		// Assert
		made.Should().ContainSingle("the push makes one fresh repository");
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty();
	}

	// The substituted git fails only init, so an ignored failure would go on to the fetch and the push.
	[Fact]
	public async Task PushAsync_InitFails_FailsWithGitsErrorAndPushesNothing()
	{
		// Arrange
		ICommandRunner git = AnsweringGit();
		Answer(git, "init", _ => new CommandResult(128, string.Empty, "fatal: cannot mkdir objects\n"));

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { ErrorCode = "Gate.GitFailed", Message = "fatal: cannot mkdir objects" });
		Ran(git, "init").Should().Be(1);
		Ran(git, "fetch").Should().Be(0);
		Ran(git, "push").Should().Be(0);
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty();
	}

	// The folder is removed as well as it can be: one that can't be is left behind, and the push still answers what
	// git did, never the cleanup's exception.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[UnsupportedOSPlatform("windows")]
	public async Task PushAsync_FreshRepositoryThatCantBeRemoved_KeepsThePushsAnswer(int pushExitCode)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		ICommandRunner git = AnsweringGit();
		string? locked = null;
		Answer(git, "push", args =>
		{
			// A file can't be deleted from a folder its user may not write.
			locked = Path.Combine(FreshFolderOf(args), "objects");
			Directory.CreateDirectory(locked);
			File.WriteAllText(Path.Combine(locked, "kept"), "kept");
			File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
			return new CommandResult(pushExitCode, string.Empty, "! [rejected] (fetch first)\n");
		});

		try
		{
			// Act
			Outcome<bool> outcome = await Sut(git).PushAsync(
				_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

			// Assert
			File.Exists(Path.Combine(locked!, "kept")).Should().BeTrue("the fresh repository can't be removed");
			if (pushExitCode == 0)
			{
				outcome.Should().BeEquivalentTo(new { Value = true, ErrorCode = (string?)null });
			}
			else
			{
				outcome.Should().BeEquivalentTo(new { ErrorCode = "Gate.PushFailed", Message = "! [rejected] (fetch first)" });
			}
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

	// Another process can delete the folder during the push: the removal then starts on a folder that isn't there.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public async Task PushAsync_FreshRepositoryGoneBeforeTheRemoval_KeepsThePushsAnswer(int pushExitCode)
	{
		// Arrange
		ICommandRunner git = AnsweringGit();
		List<bool> wasThere = [];
		Answer(git, "push", args =>
		{
			string folder = FreshFolderOf(args);
			wasThere.Add(Directory.Exists(folder));
			Directory.Delete(folder, recursive: true);
			return new CommandResult(pushExitCode, string.Empty, "! [rejected] (fetch first)\n");
		});

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		wasThere.Should().Equal([true], "the folder is deleted during the one push");
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty();
		if (pushExitCode == 0)
		{
			outcome.Should().BeEquivalentTo(new { Value = true, ErrorCode = (string?)null });
		}
		else
		{
			outcome.Should().BeEquivalentTo(new { ErrorCode = "Gate.PushFailed", Message = "! [rejected] (fetch first)" });
		}
	}

	// Another process can put a link in the folder's own place during the push: the removal then deletes the link, and
	// looks at nothing behind it. Clearing read-only on the files listed through it would make the kept file writable.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[UnsupportedOSPlatform("windows")]
	public async Task PushAsync_FreshRepositoryReplacedByALink_RemovesOnlyTheLink(int pushExitCode)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		string behind = Path.Combine(_outside.Path, "behind");
		string kept = Path.Combine(behind, "file");
		Directory.CreateDirectory(behind);
		await File.WriteAllTextAsync(kept, "kept\n", TestContext.Current.CancellationToken);
		File.SetUnixFileMode(kept, UnixFileMode.UserRead);
		ICommandRunner git = AnsweringGit();
		List<string?> linked = [];
		Answer(git, "push", args =>
		{
			string folder = FreshFolderOf(args);
			Directory.Move(folder, Path.Combine(_outside.Path, "moved"));
			Directory.CreateSymbolicLink(folder, behind);
			linked.Add(new DirectoryInfo(folder).LinkTarget);
			return new CommandResult(pushExitCode, string.Empty, "! [rejected] (fetch first)\n");
		});

		// Act
		Outcome<bool> outcome = await Sut(git).PushAsync(
			_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		linked.Should().Equal([behind], "the link is made during the one push");
		File.GetUnixFileMode(kept).Should().Be(UnixFileMode.UserRead);
		(await File.ReadAllTextAsync(kept, TestContext.Current.CancellationToken)).Should().Be("kept\n");
		Directory.EnumerateFileSystemEntries(_scratch.Path).Should().BeEmpty("the link itself is removed");
		if (pushExitCode == 0)
		{
			outcome.Should().BeEquivalentTo(new { Value = true, ErrorCode = (string?)null });
		}
		else
		{
			outcome.Should().BeEquivalentTo(new { ErrorCode = "Gate.PushFailed", Message = "! [rejected] (fetch first)" });
		}
	}

	// The trusted list is the person's own writing, and GitHub's names ignore case, as the origin check's do. The push
	// names the repository as the config spells it.
	[Fact]
	public async Task PushAsync_TrustedInAnotherCase_PushesToTheConfiguredRepository()
	{
		// Arrange
		ICommandRunner git = AnsweringGit();
		List<IReadOnlyList<string>> pushes = [];
		Answer(git, "push", args =>
		{
			pushes.Add(args);
			return s_done;
		});
		GitBranchPush sut = new(git, Repository, ["Octo/App"], _scratch.Path);

		// Act
		Outcome<bool> outcome = await sut.PushAsync(
			_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

		// Assert
		outcome.Should().BeEquivalentTo(new { Value = true, ErrorCode = (string?)null });
		pushes.Should().ContainSingle().Which.Should().Contain(Address)
			.And.NotContain(arg => arg.Contains("Octo/App", StringComparison.Ordinal));
	}

	// The push removes its folder through the one shared removal, which off Windows changes no file's mode: a removal
	// of the push's own that cleared read-only first would make the file writable, here as behind a link.
	[Fact]
	[UnsupportedOSPlatform("windows")]
	public async Task PushAsync_ReadOnlyFileThatCantBeDeleted_KeepsItsMode()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		ICommandRunner git = AnsweringGit();
		string? locked = null;
		Answer(git, "push", args =>
		{
			// A file can't be deleted from a folder its user may not write.
			locked = Path.Combine(FreshFolderOf(args), "kept");
			Directory.CreateDirectory(locked);
			string file = Path.Combine(locked, "file");
			File.WriteAllText(file, "kept");
			File.SetUnixFileMode(file, UnixFileMode.UserRead);
			File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
			return s_done;
		});

		try
		{
			// Act
			Outcome<bool> outcome = await Sut(git).PushAsync(
				_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

			// Assert
			outcome.Should().BeEquivalentTo(new { Value = true, ErrorCode = (string?)null });
			locked.Should().NotBeNull();
			string file = Path.Combine(locked!, "file");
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

	// The substituted git answers every command with exit code 0, so an ignored failure would go on to the push.
	[Theory]
	[InlineData("a plain file")]
	[InlineData("a folder its user may not write")]
	[InlineData("blank")]
	public async Task PushAsync_TemporaryFolderCantBeMade_FailsWithTheErrorAndPushesNothing(string scratchFolder)
	{
		// Arrange
		const string Start = "The temporary folder for the push couldn't be made: ";
		bool readOnly = scratchFolder == "a folder its user may not write";
		bool blank = scratchFolder == "blank";
		Assert.SkipWhen(readOnly && OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		// A blank one is what a home that can't be found gives: no folder is made anywhere for it.
		string scratch = blank ? string.Empty : Path.Combine(_outside.Path, "scratch");
		if (!blank && !readOnly)
		{
			await File.WriteAllTextAsync(scratch, "no folder", TestContext.Current.CancellationToken);
		}
		else if (!blank && !OperatingSystem.IsWindows())
		{
			Directory.CreateDirectory(scratch, UnixFileMode.UserRead | UnixFileMode.UserExecute);
		}

		ICommandRunner git = AnsweringGit();
		GitBranchPush sut = new(git, Repository, [Repository], scratch);

		try
		{
			// Act
			Outcome<bool> outcome = await sut.PushAsync(
				_folder.Path, Commit, Branch, Go, TestContext.Current.CancellationToken);

			// Assert
			outcome.ErrorCode.Should().Be("Gate.GitFailed");
			outcome.Message.Should().StartWith(Start);
			outcome.Message![Start.Length..].Should().NotBeNullOrWhiteSpace("the error's own message follows");
			if (!blank)
			{
				outcome.Message![Start.Length..].Should()
					.Contain(scratch, "both errors name the folder that couldn't be made, in the scratch folder");
			}

			git.ReceivedCalls().Should().BeEmpty();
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

	private GitBranchPush Sut(ICommandRunner git)
	{
		return new GitBranchPush(git, Repository, [Repository], _scratch.Path);
	}

	// The check before the push, when nothing stops it.
	private static Outcome<bool> Go()
	{
		return Outcome<bool>.Ok(true);
	}

	// A checkout with job 42's worktree on its branch, whose one commit is the judged one, and the trusted repository:
	// the person's config leads the trusted address to it, or to the address given, or leads all of GitHub to a folder
	// that holds it at the repository's own name.
	private async Task<Pushing> NewJobAsync(string? address = null, bool byPrefix = false)
	{
		PersonsGit git = new(Path.Combine(_folder.Path, "person.gitconfig"));
		string github = Path.Combine(_folder.Path, "github");
		string trusted = await BareAsync(
			git, byPrefix ? Path.Combine(github, "octo", "app.git") : Path.Combine(_folder.Path, "trusted.git"));
		if (byPrefix)
		{
			await git.SetAsync($"url.{github}/.insteadOf", "https://github.com/");
		}
		else
		{
			await git.LeadsToAsync(address ?? trusted);
		}

		string checkout = await WorktreeGitTests.NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "README.md");
		string worktree = Path.Combine(_folder.Path, "worktree");
		await WorktreeGitTests.GitAsync(git, checkout, "worktree", "add", worktree, "-b", Branch);
		string judged = await WorktreeGitTests.CommitFileAsync(git, worktree, "docs/notes.md", "notes\n");
		return new Pushing(git, checkout, worktree, trusted, judged);
	}

	private sealed record Pushing(PersonsGit Git, string Checkout, string Worktree, string Trusted, string Judged);

	// A new bare repository that runs no hooks of its own. GitHub runs none of the person's, but on disk the
	// receive-pack git starts there reads the person's config, and would run the hooks it names.
	internal static async Task<string> BareAsync(ICommandRunner git, string path)
	{
		Directory.CreateDirectory(path);
		await WorktreeGitTests.GitAsync(git, path, "init", "--bare", "--initial-branch=main");
		await WorktreeGitTests.GitAsync(git, path, "config", "core.hooksPath", "/dev/null");
		return path;
	}

	// The commit a ref of a repository is at, or nothing when it has no such ref.
	internal static async Task<string> RefAsync(ICommandRunner git, string repository, string reference)
	{
		CommandResult read = await git.RunAsync(
			["-C", repository, "rev-parse", "--quiet", "--verify", reference], TestContext.Current.CancellationToken);
		return read.Output.Trim();
	}

	// A folder of hooks with these names, each of which leaves the marker of its own name.
	internal static string HooksFolder(WorktreeGitTests.Planted planted, string outside, params string[] names)
	{
		string hooks = Path.Combine(outside, "hooks");
		Directory.CreateDirectory(hooks);
		foreach (string name in names)
		{
			string hook = Path.Combine(hooks, name);
			File.WriteAllText(hook, $"#!/bin/sh\n{planted.Program(name, "exit 0")}\n");
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(hook, UserOnly);
			}
		}

		return hooks;
	}

	// A git that answers every command with exit code 0, through either overload.
	private static ICommandRunner AnsweringGit()
	{
		ICommandRunner git = Substitute.For<ICommandRunner>();
		git.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(s_done);
		git.RunAsync(
				Arg.Any<IReadOnlyList<string>>(), Arg.Any<IReadOnlyDictionary<string, string>>(),
				Arg.Any<CancellationToken>())
			.Returns(s_done);
		return git;
	}

	// What a substituted git answers a command with, through either overload.
	private static void Answer(ICommandRunner git, string command, Func<IReadOnlyList<string>, CommandResult> answer)
	{
		git.RunAsync(Arg.Is<IReadOnlyList<string>>(args => args.Contains(command)), Arg.Any<CancellationToken>())
			.Returns(call => answer(call.Arg<IReadOnlyList<string>>()));
		git.RunAsync(
				Arg.Is<IReadOnlyList<string>>(args => args.Contains(command)),
				Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>())
			.Returns(call => answer(call.Arg<IReadOnlyList<string>>()));
	}

	// How often a substituted git ran a command, through either overload.
	private static int Ran(ICommandRunner git, string command)
	{
		return git.ReceivedCalls().Count(call => ((IReadOnlyList<string>)call.GetArguments()[0]!).Contains(command));
	}

	// The fresh repository a command names with --git-dir.
	internal static string FreshFolderOf(IReadOnlyList<string> args)
	{
		const string Option = "--git-dir=";
		return args.Single(arg => arg.StartsWith(Option, StringComparison.Ordinal))[Option.Length..];
	}

	/// <summary>
	///   A git whose person's own config is the given file, on every call that names no other, and no system config.
	///   It inherits none of the variables that would decide a push for it: a program for SSH or for a password, or a
	///   proxy.
	/// </summary>
	internal sealed class PersonsGit : ICommandRunner
	{
		private static readonly string[] s_decides =
		[
			"GIT_SSH_COMMAND", "GIT_SSH", "GIT_ASKPASS", "SSH_ASKPASS", "http_proxy", "https_proxy", "HTTP_PROXY",
			"HTTPS_PROXY", "all_proxy", "ALL_PROXY",
		];

		// env takes a variable out of what git inherits, which a runner can't: it only sets them, and git takes an
		// empty GIT_SSH_COMMAND for a command. Windows has no env, and runs none of the tests that plant a program.
		private readonly ProcessCommandRunner _runner = new(OperatingSystem.IsWindows() ? "git" : "env");
		private readonly string[] _start = OperatingSystem.IsWindows()
			? []
			: [.. s_decides.SelectMany(name => new[] { "-u", name }), "git"];

		private readonly Dictionary<string, string> _own;

		public PersonsGit(string config)
		{
			Config = config;
			File.WriteAllText(config, string.Empty);
			_own = new Dictionary<string, string>(StringComparer.Ordinal)
			{
				["GIT_CONFIG_GLOBAL"] = config,
				["GIT_CONFIG_NOSYSTEM"] = "1",
				["GIT_TERMINAL_PROMPT"] = "0",
			};
		}

		public string Config { get; }

		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return _runner.RunAsync([.. _start, .. args], _own, cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			// The call's own variables win, as they would over the person's environment: a call that names another
			// config for the person, or none, gets it.
			Dictionary<string, string> both = new(_own, StringComparer.Ordinal);
			foreach ((string name, string value) in environment)
			{
				both[name] = value;
			}

			return _runner.RunAsync([.. _start, .. args], both, cancellationToken);
		}

		// Sets a value in the person's config.
		public Task SetAsync(string name, string value)
		{
			return WorktreeGitTests.GitAsync(this, Path.GetDirectoryName(Config)!, "config", "--file", Config, name, value);
		}

		// Has the person's config lead the trusted address somewhere else, as url.<somewhere>.insteadOf does.
		public Task LeadsToAsync(string somewhere)
		{
			return SetAsync($"url.{somewhere}.insteadOf", Address);
		}
	}

	// A loopback HTTP server that answers every request with 401 and a Basic challenge, as one that asks for a login.
	internal sealed class AsksForALogin : IAsyncDisposable
	{
		private const string Challenge =
			"HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"login\"\r\nContent-Length: 0\r\n"
			+ "Connection: close\r\n\r\n";

		private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
		private readonly CancellationTokenSource _stop = new();
		private readonly Task _serving;

		public AsksForALogin()
		{
			_listener.Start();
			Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
			_serving = ServeAsync();
		}

		public int Port { get; }

		public async ValueTask DisposeAsync()
		{
			await _stop.CancelAsync();
			await _serving;
			_listener.Dispose();
			_stop.Dispose();
		}

		private async Task ServeAsync()
		{
			try
			{
				while (true)
				{
					using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
					await AnswerAsync(client.GetStream(), _stop.Token);
				}
			}
			catch (OperationCanceledException)
			{
			}
		}

		// Reads a request up to the blank line that ends its headers, and answers it.
		private static async Task AnswerAsync(NetworkStream stream, CancellationToken cancellationToken)
		{
			try
			{
				byte[] buffer = new byte[4096];
				StringBuilder request = new();
				while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
				{
					int read = await stream.ReadAsync(buffer, cancellationToken);
					if (read == 0)
					{
						break;
					}

					request.Append(Encoding.ASCII.GetString(buffer, 0, read));
				}

				await stream.WriteAsync(Encoding.ASCII.GetBytes(Challenge), cancellationToken);
			}
			catch (IOException)
			{
				// A client that hangs up gets no answer, and the next one is served.
			}
		}
	}
}
