// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksScriptTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Workshop.Tests.Unit.Ci;

// checks.sh's line-width step: this copy of checks.sh runs on a scratch repository, which has no .slnx or package.json,
// so every other step skips. The width is this copy's gate.maxLineWidth, or the Gate's 120 where it has no config.
//
// Its sweep of old test leftovers too: every run gets a TMPDIR of its own in the scratch folder, and a stand-in for a
// program first on PATH when a test writes one. And TempDirectory, whose folders are among those leftovers.
[UnsupportedOSPlatform("windows")]
public sealed class ChecksScriptTests : IDisposable
{
	// Minutes since an item changed: 2 hours and 5 minutes, and 1 hour and 55 minutes.
	private const int Old = 125;
	private const int Young = 115;

	// The name TempDirectory gives a folder, without its last hex digit.
	private const string TestFolder31 = "workshop-tests-0123456789abcdef0123456789abcde";
	private const string TestFolder = TestFolder31 + "f";

	private readonly TempDirectory _scratch = new();
	private readonly string _copy = FindCopy();
	private readonly int _width;

	public ChecksScriptTests()
	{
		_width = ReadWidth(_copy);
	}

	private string Tree => Path.Combine(_scratch.Path, "tree");

	// The TMPDIR checks.sh is started with, unless a test gives it another.
	private string Temporary => Path.Combine(_scratch.Path, "temporary");

	private string StandIns => Path.Combine(_scratch.Path, "stand-ins");

	private string SweepWarning => $"checks.sh: warning: couldn't remove every old test leftover in {Temporary}; "
		+ "the checks' result stands";

	public void Dispose()
	{
		_scratch.Dispose();
	}

	[Fact]
	public async Task Checks_BranchAddsALineOverTheWidth_FailsNamingTheFileLineAndWidth()
	{
		// Arrange
		await RepositoryAsync(withOrigin: true, ("src/A.cs", "class A\n{\n}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain($"Gate.LongLine: These added lines are over {_width} columns, counting a tab as 2: "
			+ $"src/A.cs:3 ({_width + 1}).");
	}

	[Fact]
	public async Task Checks_LongLineAlreadyOnMain_Passes()
	{
		// Arrange
		await RepositoryAsync(withOrigin: true, ("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n\tint B;\n}}\n"), ("src/C.cs", "class C\n{\n}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
	}

	[Fact]
	public async Task Checks_TreesOwnConfigTurnsTheRuleOff_StillFailsByThisCopysWidth()
	{
		// Arrange
		await RepositoryAsync(
			withOrigin: true,
			("src/A.cs", "class A\n{\n}\n"),
			("factory/config.json", """{ "gate": { "maxLineWidth": 0 } }"""));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain($"src/A.cs:3 ({_width + 1})");
	}

	[Fact]
	public async Task Checks_NoOriginMain_SkipsTheLineWidthStep()
	{
		// Arrange
		await RepositoryAsync(withOrigin: false, ("src/A.cs", "class A\n{\n}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step =>
			step.StartsWith("skipped\t", StringComparison.Ordinal) && step.Contains("Line width"));
	}

	[Fact]
	public async Task Checks_ShallowCloneThatFetchedOriginMain_SkipsTheLineWidthStep()
	{
		// Arrange: CI's one-commit checkout of the branch, where a build step then fetched origin, so origin/main
		// resolves but shares no history with HEAD.
		await RepositoryAsync(withOrigin: true, ("src/A.cs", "class A\n{\n}\n"));
		await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));
		await GitAsync("push", "-q", "origin", "feature/1-test");
		string shallow = Path.Combine(_scratch.Path, "shallow");
		string origin = new Uri(Path.Combine(_scratch.Path, "origin.git")).AbsoluteUri;
		(int cloned, string cloneOutput) = await RunAsync(
			_scratch.Path, "git", "clone", "-q", "--depth", "1", "--branch", "feature/1-test", origin, shallow);
		cloned.Should().Be(0, cloneOutput);
		// actions/checkout's remote fetches every branch, unlike a single-branch clone's.
		(int configured, string configOutput) = await RunAsync(
			shallow, "git", "config", "remote.origin.fetch", "+refs/heads/*:refs/remotes/origin/*");
		configured.Should().Be(0, configOutput);
		(int fetched, string fetchOutput) = await RunAsync(shallow, "git", "fetch", "-q", "origin");
		fetched.Should().Be(0, fetchOutput);
		(int resolved, string resolveOutput) = await RunAsync(shallow, "git", "rev-parse", "--verify", "origin/main");
		resolved.Should().Be(0, resolveOutput);

		// Act
		(int exitCode, string output) = await ChecksAsync(shallow);

		// Assert
		exitCode.Should().Be(0, output);
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(shallow, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step =>
			step.StartsWith("skipped\t", StringComparison.Ordinal) && step.Contains("Line width"));
	}

	[Theory]
	[InlineData("CodeCoverage.abc", "file", false)]
	[InlineData("CodeCoverage.a b\nc", "file", false)]
	[InlineData(TestFolder, "folder", false)]
	[InlineData("workshop-run.abc", "folder", false)]
	[InlineData("CodeCoverage.abc", "file", true)]
	public async Task Checks_OldLeftover_IsRemoved(string name, string type, bool throughLink)
	{
		// Arrange
		await EmptyTreeAsync();
		string outside = Path.Combine(_scratch.Path, "outside");
		await ItemAsync(outside, "folder", Old);
		string item = Path.Combine(Temporary, name);
		await ItemAsync(item, type, Old);
		if (type == "folder")
		{
			Directory.CreateSymbolicLink(Path.Combine(item, "link"), outside);
			await AgeAsync(item, Old);
		}

		string link = Path.Combine(_scratch.Path, "link");
		Directory.CreateSymbolicLink(link, Temporary);

		// Act
		(int exitCode, string output) = await ChecksAsync(temporary: throughLink ? link : Temporary);

		// Assert
		exitCode.Should().Be(0, output);
		Path.Exists(item).Should().BeFalse();
		output.Split('\n').Should().NotContain(line =>
			line.StartsWith("checks.sh: warning:", StringComparison.Ordinal));
		(await HoldsAsync(outside, "folder")).Should().BeTrue();
		new DirectoryInfo(link).LinkTarget.Should().Be(Temporary);
		Directory.Exists(Temporary).Should().BeTrue();
	}

	[Theory]
	// Young.
	[InlineData("CodeCoverage.abc", "file", Young)]
	[InlineData(TestFolder, "folder", Young)]
	[InlineData("workshop-run.abc", "folder", Young)]
	// Another name.
	[InlineData("codecoverage.abc", "file", Old)]
	[InlineData("xCodeCoverage.abc", "file", Old)]
	[InlineData("CodeCoverage", "file", Old)]
	[InlineData(TestFolder31, "folder", Old)]
	[InlineData(TestFolder + "0", "folder", Old)]
	[InlineData(TestFolder31 + "g", "folder", Old)]
	[InlineData(TestFolder31 + "F", "folder", Old)]
	[InlineData("my-" + TestFolder, "folder", Old)]
	[InlineData("workshop-run", "folder", Old)]
	[InlineData("workshop-runs.abc", "folder", Old)]
	[InlineData("my-workshop-run.abc", "folder", Old)]
	[InlineData("Workshop-run.abc", "folder", Old)]
	// The other type.
	[InlineData("CodeCoverage.abc", "folder", Old)]
	[InlineData(TestFolder, "file", Old)]
	[InlineData("workshop-run.abc", "file", Old)]
	// One folder deeper.
	[InlineData("other/CodeCoverage.abc", "file", Old)]
	[InlineData("other/" + TestFolder, "folder", Old)]
	[InlineData("other/workshop-run.abc", "folder", Old)]
	// Links.
	[InlineData("CodeCoverage.abc", "file", Old, true)]
	[InlineData(TestFolder, "folder", Old, true)]
	[InlineData("workshop-run.abc", "folder", Old, true)]
	public async Task Checks_ItemThatMissesOneCondition_IsKept(
		string name, string type, int minutes, bool link = false)
	{
		// Arrange
		await EmptyTreeAsync();
		string item = Path.Combine(Temporary, name);
		string target = Path.Combine(_scratch.Path, "target");
		await ItemAsync(link ? target : item, type, minutes);
		if (link)
		{
			Directory.CreateDirectory(Temporary);
			File.CreateSymbolicLink(item, target);
			await AgeAsync(item, minutes);
		}

		string parent = Path.GetDirectoryName(item)!;
		if (parent != Temporary)
		{
			await AgeAsync(parent, minutes);
		}

		string swept = Path.Combine(Temporary, "CodeCoverage.swept");
		await ItemAsync(swept, "file", Old);

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		File.Exists(swept).Should().BeFalse();
		(await HoldsAsync(item, type)).Should().BeTrue();
		new FileInfo(item).LinkTarget.Should().Be(link ? target : null);
	}

	[Fact]
	public async Task Checks_OldLeftoverOfAnotherUser_IsKept()
	{
		// Arrange: a find that asks for another user's items wherever the sweep asks for the current user's.
		await EmptyTreeAsync();
		(string Name, string Type)[] items =
			[("CodeCoverage.abc", "file"), (TestFolder, "folder"), ("workshop-run.abc", "folder")];
		foreach ((string name, string type) in items)
		{
			await ItemAsync(Path.Combine(Temporary, name), type, Old);
		}

		await StandInAsync(
			"find",
			"""
			args=()
			previous=""
			for arg in "$@"; do
				if [[ "$previous" == -user || "$previous" == -uid ]]; then
					arg=$((EUID + 1))
					: >"$(dirname "$0")/replaced"
				fi
				args+=("$arg")
				previous="$arg"
			done
			PATH="${PATH#*:}"
			exec find "${args[@]}"
			""");

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		File.Exists(Path.Combine(StandIns, "replaced")).Should().BeTrue();
		foreach ((string name, string type) in items)
		{
			(await HoldsAsync(Path.Combine(Temporary, name), type)).Should().BeTrue(name);
		}
	}

	[Theory]
	[InlineData(false, 0)]
	[InlineData(true, 1)]
	public async Task Checks_LeftoverCannotBeRemoved_WarnsOnceAndKeepsTheExitCode(bool longLine, int expected)
	{
		// Arrange
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root removes a folder without write permission too.");
		if (longLine)
		{
			await RepositoryAsync(withOrigin: true, ("src/A.cs", "class A\n{\n}\n"));
			await BranchAsync(("src/A.cs", $"class A\n{{\n{Long}\n}}\n"));
		}
		else
		{
			await EmptyTreeAsync();
		}

		// Coverage files made before, between and after the folders, so some come after a folder in any order of the two.
		string[] folders = [Path.Combine(Temporary, TestFolder), Path.Combine(Temporary, TestFolder31 + "0")];
		await ItemAsync(Path.Combine(Temporary, "CodeCoverage.0"), "file", Old);
		for (int i = 0; i < folders.Length; i++)
		{
			string locked = Path.Combine(folders[i], "locked");
			await ItemAsync(locked, "folder", Old);
			File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
			await AgeAsync(folders[i], Old);
			await ItemAsync(Path.Combine(Temporary, $"CodeCoverage.{i + 1}"), "file", Old);
		}

		try
		{
			// Act
			(int exitCode, string output) = await ChecksAsync();

			// Assert
			exitCode.Should().Be(expected, output);
			WarningsIn(output).Should().Equal(SweepWarning);
			output.Should().NotContain("locked");
			Directory.EnumerateFileSystemEntries(Temporary, "CodeCoverage.*").Should().BeEmpty();
		}
		finally
		{
			foreach (string folder in folders)
			{
				File.SetUnixFileMode(
					Path.Combine(folder, "locked"),
					UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	[Fact]
	public async Task Checks_SweepFails_WarnsAndGoesOn()
	{
		// Arrange
		await EmptyTreeAsync();
		await StandInAsync(
			"find",
			"""
			for arg in "$@"; do
				if [[ "${arg%/}" == "$TMPDIR" ]]; then
					echo "find: the stand-in fails" >&2
					exit 1
				fi
			done
			PATH="${PATH#*:}"
			exec find "$@"
			""");

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		WarningsIn(output).Should().Equal(SweepWarning);
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step => step.Contains("Markdown"));
		steps.Should().Contain(step => step.Contains("Line width"));
	}

	[Fact]
	public async Task Checks_MoreOldLeftoversThanOneCommandTakes_RemovesThemAll()
	{
		// Arrange
		const int Count = 25_000;
		await EmptyTreeAsync();
		Directory.CreateDirectory(Temporary);
		DateTime old = DateTime.UtcNow.AddMinutes(-Old);
		for (int i = 0; i < Count; i++)
		{
			string name = "CodeCoverage." + i.ToString(CultureInfo.InvariantCulture).PadLeft(187, '0');
			string file = Path.Combine(Temporary, name);
			await File.WriteAllBytesAsync(file, [], TestContext.Current.CancellationToken);
			File.SetLastWriteTimeUtc(file, old);
		}

		(int atOnce, string refusal) = await RunAsync(
			_scratch.Path,
			"bash",
			"-c",
			"""export LC_ALL=C; files=("$1"/CodeCoverage.*); echo "${#files[@]}"; "$(type -P true)" "${files[@]}" """,
			"bash",
			Temporary);
		atOnce.Should().NotBe(0);
		refusal.Should().StartWith($"{Count}\n").And.Contain("Argument list too long");

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		Directory.EnumerateFileSystemEntries(Temporary, "CodeCoverage.*").Should().BeEmpty();
		output.Split('\n').Should().NotContain(line =>
			line.StartsWith("checks.sh: warning:", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Checks_TemporaryFolderNamedAsALeftover_IsKept()
	{
		// Arrange: the temporary folder is itself old and named as a leftover, as when a test run starts the checks.
		await EmptyTreeAsync();
		string temporary = Path.Combine(Temporary, "workshop-run.abc");
		string swept = Path.Combine(temporary, "CodeCoverage.swept");
		await ItemAsync(swept, "file", Old);
		await AgeAsync(temporary, Old);

		// Act
		(int exitCode, string output) = await ChecksAsync(temporary: temporary);

		// Assert
		exitCode.Should().Be(0, output);
		File.Exists(swept).Should().BeFalse();
		Directory.Exists(temporary).Should().BeTrue();
	}

	[Fact]
	public async Task Checks_NoRunFolderMade_RemovesNothingForIt()
	{
		// Arrange: an rm that refuses a blank name, which not every rm does.
		await EmptyTreeAsync();
		await StandInAsync(
			"rm",
			"""
			: >"$(dirname "$0")/asked"
			for arg in "$@"; do
				if [[ -z "$arg" ]]; then
					: >"$(dirname "$0")/blank"
					exit 1
				fi
			done
			PATH="${PATH#*:}"
			exec rm "$@"
			""");

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		File.Exists(Path.Combine(StandIns, "asked")).Should().BeTrue();
		File.Exists(Path.Combine(StandIns, "blank")).Should().BeFalse();
		WarningsIn(output).Should().BeEmpty();
	}

	[Fact]
	public async Task Checks_AnotherSweepRemovesLeftoversFirst_WarnsOfNothing()
	{
		// Arrange: leftovers for several batches, and an rm that lets another sweep take them all before its first one.
		const int Count = 2_000;
		await EmptyTreeAsync();
		Directory.CreateDirectory(Temporary);
		DateTime old = DateTime.UtcNow.AddMinutes(-Old);
		for (int i = 0; i < Count; i++)
		{
			string name = "CodeCoverage." + i.ToString(CultureInfo.InvariantCulture).PadLeft(187, '0');
			string file = Path.Combine(Temporary, name);
			await File.WriteAllBytesAsync(file, [], TestContext.Current.CancellationToken);
			File.SetLastWriteTimeUtc(file, old);
		}

		await StandInAsync(
			"rm",
			"""
			if [[ "$*" == *CodeCoverage.* && ! -f "$(dirname "$0")/raced" ]]; then
				echo "$#" >"$(dirname "$0")/raced"
				find "$TMPDIR" -name 'CodeCoverage.*' -delete
			fi
			PATH="${PATH#*:}"
			exec rm "$@"
			""");

		// Act
		(int exitCode, string output) = await ChecksAsync();

		// Assert
		exitCode.Should().Be(0, output);
		string batch = await File.ReadAllTextAsync(
			Path.Combine(StandIns, "raced"), TestContext.Current.CancellationToken);
		int.Parse(batch, CultureInfo.InvariantCulture).Should().BeLessThan(Count);
		Directory.EnumerateFileSystemEntries(Temporary, "CodeCoverage.*").Should().BeEmpty();
		WarningsIn(output).Should().BeEmpty();
	}

	[Fact]
	public async Task Checks_LocaleWithMoreLettersFromAToF_SweepsOnlyHexDigits()
	{
		// Arrange: in this locale [a-f] holds an accented e too. A computer without it still shows the sweep's own locale.
		await EmptyTreeAsync();
		string item = Path.Combine(Temporary, TestFolder31 + "\u00e9");
		await ItemAsync(item, "folder", Old);
		await StandInAsync(
			"find",
			"""
			[[ "$*" == *"$TMPDIR"* ]] && echo "$LC_ALL" >"$(dirname "$0")/locale"
			PATH="${PATH#*:}"
			exec find "$@"
			""");

		// Act
		(int exitCode, string output) = await ChecksAsync(locale: "en_US.UTF-8");

		// Assert
		exitCode.Should().Be(0, output);
		(await HoldsAsync(item, "folder")).Should().BeTrue();
		string locale = await File.ReadAllTextAsync(
			Path.Combine(StandIns, "locale"), TestContext.Current.CancellationToken);
		locale.Should().Be("C\n");
	}

	[Fact]
	public async Task Script_TemporaryFolder_IsTmpdirOrTmpForBoth()
	{
		// Act
		string[] lines = await File.ReadAllLinesAsync(
			Path.Combine(_copy, "factory", "checks.sh"), TestContext.Current.CancellationToken);

		// Assert: TMPDIR= sets it for a test run, so only the other uses read it.
		string[] code =
			[.. lines.Select(line => line.Trim()).Where(line => !line.StartsWith('#', StringComparison.Ordinal))];
		string reads = code.Where(line => Regex.IsMatch(line, "TMPDIR(?!=)|/tmp")).Should().ContainSingle().Which;
		Match set = Regex.Match(reads, """^(\w+)="\$\{TMPDIR:-/tmp\}"$""");
		set.Success.Should().BeTrue(reads);
		string name = set.Groups[1].Value;
		code.Where(line => Regex.IsMatch(line, $@"\b{name}=")).Should().ContainSingle();
		code.Where(line => Regex.IsMatch(line, @"\bmktemp\b")).Should().ContainSingle()
			.Which.Should().Contain($"\"${name}/workshop-run.");
		code.Where(line => Regex.IsMatch(line, @"\bfind\s") && !line.StartsWith("find . ", StringComparison.Ordinal))
			.Should().ContainSingle().Which.Should().MatchRegex($@"\""\${name}/?\""");
	}

	[Fact]
	public async Task Dispose_TempDirectoryWithContents_RemovesItsFolder()
	{
		// Arrange
		TempDirectory directory = new();
		await ItemAsync(Path.Combine(directory.Path, "file"), "file", 0);
		await ItemAsync(Path.Combine(directory.Path, "folder"), "folder", 0);

		// Act
		directory.Dispose();

		// Assert
		Directory.Exists(directory.Path).Should().BeFalse();
	}

	// One column over the width.
	private string Long => new('x', _width + 1);

	// A repository on main with the given files committed, pushed to a bare origin when asked.
	private async Task RepositoryAsync(bool withOrigin, params (string Path, string Text)[] files)
	{
		Assert.SkipWhen(_width == 0, "This copy's gate.maxLineWidth is 0, so the line rule is off.");
		Directory.CreateDirectory(Tree);
		await GitAsync("init", "-q", "-b", "main");
		await CommitAsync("main", files);
		if (withOrigin)
		{
			await RunAsync(_scratch.Path, "git", "init", "-q", "--bare", "origin.git");
			await GitAsync("remote", "add", "origin", "../origin.git");
			await GitAsync("push", "-q", "origin", "main");
		}
	}

	// A feature branch off main with the given files changed.
	private async Task BranchAsync(params (string Path, string Text)[] files)
	{
		await GitAsync("checkout", "-q", "-b", "feature/1-test");
		await CommitAsync("branch", files);
	}

	private async Task CommitAsync(string message, (string Path, string Text)[] files)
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
		(int exitCode, string output) = await RunAsync(Tree, "git", args);
		exitCode.Should().Be(0, output);
	}

	// A repository with no files: every step skips, the line width too, since there's no origin/main. A dotnet that does
	// nothing stands in for the one that writes the summary, which takes most of such a run.
	private async Task EmptyTreeAsync()
	{
		Directory.CreateDirectory(Tree);
		await GitAsync("init", "-q", "-b", "main");
		await StandInAsync("dotnet", "exit 0");
	}

	// A file, or a folder that holds one, last modified the given minutes ago though what it holds is new.
	private static async Task ItemAsync(string path, string type, int minutes)
	{
		string file = type == "folder" ? Path.Combine(path, "file") : path;
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		await File.WriteAllTextAsync(file, "kept", TestContext.Current.CancellationToken);
		await AgeAsync(path, minutes);
	}

	private static async Task<bool> HoldsAsync(string path, string type)
	{
		string file = type == "folder" ? Path.Combine(path, "file") : path;
		return File.Exists(file)
			&& await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken) == "kept";
	}

	// Sets the item's own time, a link's too.
	private static async Task AgeAsync(string path, int minutes)
	{
		string time = DateTimeOffset.UtcNow.AddMinutes(-minutes).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
		(int exitCode, string output) = await RunAsync(
			Path.GetDirectoryName(path)!, "touch", "-h", "-d", $"@{time}", path);
		exitCode.Should().Be(0, output);
	}

	// A bash script that runs in place of a program checks.sh calls.
	private async Task StandInAsync(string program, string script)
	{
		Directory.CreateDirectory(StandIns);
		string path = Path.Combine(StandIns, program);
		await File.WriteAllTextAsync(
			path, $"#!/usr/bin/env bash\n{script.ReplaceLineEndings("\n")}\n", TestContext.Current.CancellationToken);
		File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
	}

	private static string[] WarningsIn(string output)
	{
		return [.. output.Split('\n').Where(line => line.Contains("warning", StringComparison.Ordinal))];
	}

	private Task<(int ExitCode, string Output)> ChecksAsync(
		string? tree = null, string? temporary = null, string? locale = null)
	{
		tree ??= Tree;
		Directory.CreateDirectory(Temporary);
		Dictionary<string, string> environment = new() { ["TMPDIR"] = temporary ?? Temporary };
		if (locale is not null)
		{
			environment["LC_ALL"] = locale;
		}

		if (Directory.Exists(StandIns))
		{
			environment["PATH"] = $"{StandIns}:{Environment.GetEnvironmentVariable("PATH")}";
		}

		return RunAsync(environment, tree, "bash", Path.Combine(_copy, "factory", "checks.sh"), "--in", tree);
	}

	private static Task<(int ExitCode, string Output)> RunAsync(string folder, string program, params string[] args)
	{
		return RunAsync([], folder, program, args);
	}

	private static async Task<(int ExitCode, string Output)> RunAsync(
		Dictionary<string, string> environment, string folder, string program, params string[] args)
	{
		ProcessStartInfo start = new(program)
		{
			WorkingDirectory = folder,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
		};
		foreach (string arg in args)
		{
			start.ArgumentList.Add(arg);
		}

		// The scratch repository is the only one git may touch: drop any repository the test run inherited, and any user
		// or system git config.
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
		foreach ((string name, string value) in environment)
		{
			start.Environment[name] = value;
		}

		using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start.");
		Task<string> stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
		Task<string> stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
		await process.WaitForExitAsync(TestContext.Current.CancellationToken);
		return (process.ExitCode, await stdout + await stderr);
	}

	// The repository this copy of checks.sh lives in, found by walking up from the test's build output.
	private static string FindCopy()
	{
		DirectoryInfo? folder = new(AppContext.BaseDirectory);
		while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "factory", "checks.sh")))
		{
			folder = folder.Parent;
		}

		return folder?.FullName ?? throw new InvalidOperationException("No factory/checks.sh above the test's output.");
	}

	private static int ReadWidth(string copy)
	{
		string config = Path.Combine(copy, "factory", "config.json");
		if (!File.Exists(config))
		{
			return 120;
		}

		using JsonDocument document = JsonDocument.Parse(File.ReadAllText(config));
		return document.RootElement.TryGetProperty("gate", out JsonElement gate)
			&& gate.TryGetProperty("maxLineWidth", out JsonElement width)
				? width.GetInt32()
				: 120;
	}
}
