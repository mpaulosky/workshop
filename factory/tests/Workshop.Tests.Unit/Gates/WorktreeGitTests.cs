// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorktreeGitTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Tests.Unit.Gates;

// The status WorktreeGit reads, against real git where a planted program could run and against a scripted one where a
// command has to fail. The fixtures the other classes' tests of planted programs share are nested here too.
public sealed class WorktreeGitTests : IDisposable
{
	// What every git read of a worktree carries after -C <folder>, as one recorded line's part.
	internal const string Options =
		"--no-replace-objects|--no-lazy-fetch|--no-optional-locks|-c|core.commitGraph=false|"
		+ "-c|advice.graftFileDeprecated=false|-c|core.fsmonitor=false|--shallow-file||";

	// The variables every such read runs with, as RecordingGit writes them.
	internal const string Variables = "GIT_GRAFT_FILE=/dev/null|GIT_NO_LAZY_FETCH=1";

	// The two lookups a status makes before it asks git status, and the status itself.
	internal const string FilterNames = @"^filter\..*\.(clean|process|required)$";
	internal const string FiltersLookup = "config|-z|--name-only|--get-regexp|" + FilterNames;
	internal const string SubmodulesLookup = "ls-files|--stage|-z";
	internal const string Status = "status|--porcelain|--ignore-submodules=dirty";

	private readonly TempDirectory _folder = new();
	private readonly TempDirectory _outside = new();
	private readonly Planted _planted;

	public WorktreeGitTests()
	{
		_planted = new Planted(_outside.Path);
	}

	public void Dispose()
	{
		_folder.Dispose();
		_outside.Dispose();
	}

	[Theory]
	[InlineData("two filters")]
	[InlineData("a name with an equals sign")]
	[InlineData("required")]
	[InlineData("the worktree's own config")]
	public async Task StatusAsync_FiltersInTheConfig_RunsNoneAndReportsATouchedFileAsUnchanged(string filters)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The programs are shell scripts.");
		ProcessCommandRunner git = new("git");
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt", "two.txt");
		string worktree = root;
		string[] names = ["planted"];
		switch (filters)
		{
			case "two filters":
				names = ["one", "two"];
				await _planted.FilterAsync(git, root, "one.txt", filter: "one");
				await _planted.FilterAsync(git, root, "two.txt", filter: "two");
				break;
			case "a name with an equals sign":
				names = ["a=b.C"];
				await _planted.FilterAsync(git, root, "one.txt", filter: "a=b.C");
				break;
			case "required":
				await _planted.FilterAsync(git, root, "one.txt");
				await GitAsync(git, root, "config", "filter.planted.required", "true");
				break;
			default:
				worktree = Path.Combine(_folder.Path, "linked");
				await GitAsync(git, root, "worktree", "add", worktree, "-b", "feature/7-x");
				await GitAsync(git, root, "config", "extensions.worktreeConfig", "true");
				await _planted.FilterAsync(git, worktree, "one.txt", worktreeConfig: true);
				break;
		}

		// A plain status runs each filter, so a status that leaves no marker ran none.
		await GitAsync(git, worktree, "--no-optional-locks", "status");
		names.Where(_planted.Ran).Should().Equal(names);
		foreach (string name in names)
		{
			_planted.Forget(name);
		}

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().BeEmpty();
		names.Where(_planted.Ran).Should().BeEmpty("a status runs no filter the config names");
	}

	[Theory]
	[InlineData("config", "fatal: bad config line 3 in file .git/config\n")]
	[InlineData("ls-files", "fatal: index file corrupt\n")]
	public async Task StatusAsync_ALookupFails_FailsWithGitsErrorAndAsksForNoStatus(string lookup, string error)
	{
		// Arrange
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args.Contains(lookup) ? new CommandResult(128, string.Empty, error)
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: new CommandResult(0, string.Empty, string.Empty),
		};

		// Act
		CommandResult status = await WorktreeGit
			.StatusAsync(git, "/repo/.worktrees/42", TestContext.Current.CancellationToken);

		// Assert
		status.Should().Be(new CommandResult(128, string.Empty, error));
		git.Calls.Should().NotBeEmpty().And.NotContain(call => call.Line.Contains("|status|", StringComparison.Ordinal));
	}

	[Fact]
	public async Task StatusAsync_FilterThatMakesAChangedFileLookCommitted_ReportsTheFile()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "The program is a shell script.");
		// The filter is the person's own, in their config and not the repository's: it's turned off all the same.
		string persons = Path.Combine(_outside.Path, "gitconfig");
		PersonsGit git = new(new ProcessCommandRunner("git"), persons);
		string root = await NewRepositoryAsync(git, Path.Combine(_folder.Path, "repo"), "one.txt");
		await GitAsync(
			git, root, "config", "--file", persons, "filter.planted.clean",
			_planted.Program("planted", "cat > /dev/null\nprintf 'one.txt\\n'"));
		await Planted.AttributeAsync(git, root, "one.txt filter=planted");
		await File.WriteAllTextAsync(Path.Combine(root, "one.txt"), "changed\n", TestContext.Current.CancellationToken);

		// The filter prints the committed content, so a plain status runs it and reports nothing.
		(await GitAsync(git, root, "--no-optional-locks", "status", "--porcelain")).Should().BeEmpty();
		_planted.Ran("planted").Should().BeTrue();
		_planted.Forget("planted");

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(0, status.Error);
		status.Output.Should().Be(" M one.txt\n");
		_planted.Ran("planted").Should().BeFalse("a status runs no filter, whoever's config names it");
	}

	[Theory]
	[InlineData("config", "fatal: bad config line 1 in file config\n")]
	[InlineData("ls-files", "fatal: index file smaller than expected\n")]
	[InlineData("status", "fatal: bad object HEAD\n")]
	public async Task StatusAsync_ACommandInASubmoduleFails_FailsWithGitsError(string command, string error)
	{
		// Arrange
		string root = Path.Combine(_folder.Path, "repo");
		string submodule = Path.Combine(root, "lib");
		Directory.CreateDirectory(Path.Combine(submodule, ".git"));
		RecordingGit git = new(new ProcessCommandRunner("git"))
		{
			Answer = args => args[1] == submodule && args.Contains(command) ? new CommandResult(128, string.Empty, error)
				: args.Contains("config") ? new CommandResult(1, string.Empty, string.Empty)
				: args[1] == root && args.Contains("ls-files")
					? new CommandResult(0, "160000 3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6 0\tlib\0", string.Empty)
				: new CommandResult(0, string.Empty, string.Empty),
		};

		// Act
		CommandResult status = await WorktreeGit.StatusAsync(git, root, TestContext.Current.CancellationToken);

		// Assert
		status.ExitCode.Should().Be(128);
		status.Error.Should().Be(error);
	}

	// A new real repository at the path, on main, that commits without a person's settings and holds these files, each
	// with its own name as its one line.
	internal static async Task<string> NewRepositoryAsync(ICommandRunner git, string root, params string[] files)
	{
		Directory.CreateDirectory(root);
		await GitAsync(git, root, "init", "--initial-branch=main");
		await GitAsync(git, root, "config", "user.email", "tests@example.invalid");
		await GitAsync(git, root, "config", "user.name", "Tests");
		await GitAsync(git, root, "config", "commit.gpgsign", "false");
		foreach (string file in files)
		{
			await CommitFileAsync(git, root, file, file + "\n");
		}

		return root;
	}

	// Commits one file in a real repository or worktree, and answers the commit's id.
	internal static async Task<string> CommitFileAsync(ICommandRunner git, string folder, string file, string content)
	{
		string path = Path.Combine(folder, file);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
		await GitAsync(git, folder, "add", file);
		await GitAsync(git, folder, "commit", "-m", file);
		return (await GitAsync(git, folder, "rev-parse", "HEAD")).Trim();
	}

	// Runs a git command that has to succeed, in a folder, and answers its output.
	internal static async Task<string> GitAsync(ICommandRunner git, string folder, params string[] args)
	{
		CommandResult result = await git.RunAsync(["-C", folder, .. args], TestContext.Current.CancellationToken);
		result.ExitCode.Should().Be(0, result.Error);
		return result.Output;
	}

	// Deletes one loose object from the repository a folder is in, so a read that needs it either fails or fetches it.
	internal static async Task DeleteObjectAsync(ICommandRunner git, string folder, string revision)
	{
		string id = (await GitAsync(git, folder, "rev-parse", revision)).Trim();
		string common = (await GitAsync(git, folder, "rev-parse", "--path-format=absolute", "--git-common-dir")).Trim();
		string file = Path.Combine(common, "objects", id[..2], id[2..]);
		File.Exists(file).Should().BeTrue($"{revision} is a loose object");
		File.Delete(file);
	}

	// A git that keeps every call it gets, with its variables, and passes it on to real git unless a test answers it.
	// A line is the arguments joined by "|", and the variables are "name=value" joined the same way, by name, or null
	// for a call run with none.
	internal sealed class RecordingGit(ICommandRunner git) : IInputCommandRunner
	{
		public List<(string Line, string? Variables)> Calls { get; } = [];

		// Answers a call in real git's place, when it gives a result.
		public Func<IReadOnlyList<string>, CommandResult?> Answer { get; init; } = _ => null;

		// Runs just before a call is passed on, as a process a job's commands left running could.
		public Func<IReadOnlyList<string>, Task> Before { get; init; } = _ => Task.CompletedTask;

		public async Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), null));
			await Before(args);
			return Answer(args) ?? await git.RunAsync(args, cancellationToken);
		}

		public async Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), Written(environment)));
			await Before(args);
			return Answer(args) ?? await git.RunAsync(args, environment, cancellationToken);
		}

		public async Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, string input, CancellationToken cancellationToken)
		{
			Calls.Add((string.Join('|', args), null));
			await Before(args);
			return Answer(args) ?? await ((IInputCommandRunner)git).RunAsync(args, input, cancellationToken);
		}

		// The calls whose arguments hold this one, such as a command's name.
		public List<(string Line, string? Variables)> Of(string argument)
		{
			return [.. Calls.Where(call => call.Line.Split('|').Contains(argument))];
		}

		private static string Written(IReadOnlyDictionary<string, string> environment)
		{
			return string.Join('|', environment.OrderBy(variable => variable.Key, StringComparer.Ordinal)
				.Select(variable => $"{variable.Key}={variable.Value}"));
		}
	}

	// The programs a job's commands could name in a worktree's git config. Each is a script in a folder outside the
	// repository that writes a marker file of its own there, so a read that leaves no marker ran none.
	internal sealed class Planted(string outside)
	{
		private static readonly DateTime Earlier = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

		public bool Ran(string name)
		{
			return File.Exists(MarkerOf(name));
		}

		// The names of the programs that ran, each by its marker.
		public List<string> Markers()
		{
			return [.. Directory.EnumerateFiles(outside, "*-ran")
				.Select(file => Path.GetFileName(file)[..^"-ran".Length]).Order(StringComparer.Ordinal)];
		}

		public void Forget(string name)
		{
			File.Delete(MarkerOf(name));
		}

		// A command that runs a new script, which writes the marker of that name and then does what it's told.
		public string Program(string name, string then)
		{
			string script = Path.Combine(outside, name + ".sh");
			File.WriteAllText(script, $"echo ran > '{MarkerOf(name)}'\n{then}\n");
			return $"sh '{script}'";
		}

		// core.fsmonitor, which git status asks for the changed files. Its marker is "fsmonitor".
		public Task FsmonitorAsync(ICommandRunner git, string folder)
		{
			return GitAsync(git, folder, "config", "core.fsmonitor", Program("fsmonitor", "exit 1"));
		}

		// A filter on one file, which is then touched, so git has to compare it and runs the filter to do so. A clean
		// filter hands the file on as it is, and a process filter never answers. Its marker is the filter's name.
		public async Task FilterAsync(
			ICommandRunner git, string folder, string file, string kind = "clean", string filter = "planted",
			bool worktreeConfig = false)
		{
			string[] scope = worktreeConfig ? ["--worktree"] : [];
			string program = Program(filter, kind == "clean" ? "cat" : "exit 1");
			await GitAsync(git, folder, ["config", .. scope, $"filter.{filter}.{kind}", program]);
			await AttributeAsync(git, folder, $"{file} filter={filter}");
			Touch(Path.Combine(folder, file));
		}

		// A text conversion for the files a pattern names, which git diff runs before it compares them. Its marker is
		// "textconv".
		public async Task TextconvAsync(ICommandRunner git, string folder, string pattern)
		{
			await GitAsync(git, folder, "config", "diff.planted.textconv", Program("textconv", "cat \"$1\""));
			await AttributeAsync(git, folder, $"{pattern} diff=planted");
		}

		// A post-index-change hook in the folder core.hooksPath names, which git runs when a status refreshes the
		// index. Its marker is "hook".
		public async Task HookAsync(ICommandRunner git, string folder)
		{
			string hooks = Path.Combine(outside, "hooks");
			Directory.CreateDirectory(hooks);
			string hook = Path.Combine(hooks, "post-index-change");
			await File.WriteAllTextAsync(
				hook, $"#!/bin/sh\necho ran > '{MarkerOf("hook")}'\n", TestContext.Current.CancellationToken);
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}

			await GitAsync(git, folder, "config", "core.hooksPath", hooks);
		}

		// A promisor remote, whose program git runs to fetch an object the repository lacks. Its marker is "promisor".
		public async Task PromisorAsync(ICommandRunner git, string folder, string remote)
		{
			await GitAsync(git, folder, "config", "core.repositoryFormatVersion", "1");
			await GitAsync(git, folder, "config", "extensions.partialClone", remote);
			await GitAsync(git, folder, "config", $"remote.{remote}.url", outside);
			await GitAsync(git, folder, "config", $"remote.{remote}.promisor", "true");
			await GitAsync(git, folder, "config", $"remote.{remote}.uploadpack", Program("promisor", "exit 1"));
		}

		// Shows that plain git runs the programs with these markers, with a command that has to (git status by default),
		// and forgets them again. The files are touched afterwards, since a plain status refreshes the index and then
		// has nothing left to compare.
		public async Task ControlAsync(
			ICommandRunner git, string folder, string[] markers, string[] touched, params string[] command)
		{
			await git.RunAsync(
				["-C", folder, .. command.Length == 0 ? ["status"] : command], TestContext.Current.CancellationToken);
			markers.Where(Ran).Should().Equal(markers, "plain git runs each of them");
			foreach (string marker in markers)
			{
				Forget(marker);
			}

			foreach (string file in touched)
			{
				Touch(Path.Combine(folder, file));
			}
		}

		// Gives a file another last-write time than it has, and so than the index holds for it, with its bytes as they are.
		public static void Touch(string file)
		{
			DateTime last = File.GetLastWriteTimeUtc(file);
			File.SetLastWriteTimeUtc(file, last > Earlier ? Earlier : last.AddDays(-1));
		}

		// Adds a line to the repository's own attributes file, which no commit holds.
		public static async Task AttributeAsync(ICommandRunner git, string folder, string line)
		{
			string file =
				(await GitAsync(git, folder, "rev-parse", "--path-format=absolute", "--git-path", "info/attributes")).Trim();
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.AppendAllTextAsync(file, line + "\n", TestContext.Current.CancellationToken);
		}

		private string MarkerOf(string name)
		{
			return Path.Combine(outside, name + "-ran");
		}
	}

	// A git whose person's own config is the given file, on every call.
	private sealed class PersonsGit(ICommandRunner git, string config) : ICommandRunner
	{
		public Task<CommandResult> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
		{
			return git.RunAsync(
				args, new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_CONFIG_GLOBAL"] = config },
				cancellationToken);
		}

		public Task<CommandResult> RunAsync(
			IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken cancellationToken)
		{
			Dictionary<string, string> both = new(environment, StringComparer.Ordinal) { ["GIT_CONFIG_GLOBAL"] = config };
			return git.RunAsync(args, both, cancellationToken);
		}
	}
}
