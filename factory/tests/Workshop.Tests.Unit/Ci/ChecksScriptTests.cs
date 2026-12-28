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
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Workshop.Issues;
using Workshop.Tests.Unit.Gates;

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

	// How checks.sh starts the line that names a Markdown file with a line break in its path.
	private const string PassedOver = "checks.sh: markdownlint-cli2 passes over a file name with a line break, "
		+ "so rename this Markdown file: ";

	// Markdown with a problem the real markdownlint-cli2 reports as MD012.
	private const string TwoBlankLines = "# Title\n\n\n\nText\n";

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

	// Real shellcheck and shfmt: a problem each reports by itself, so the output shows that each file reached it. CDPATH
	// is exported, as a person's shell can have it.
	[Theory]
	[InlineData("shellcheck", "unused=1\n", "In {0} line 2:")]
	[InlineData("shfmt", "if true; then\n    echo ok\nfi\n", "+++ {0}")]
	public async Task Checks_ShellScriptsWithAwkwardNames_ReportsEachByName(string linter, string code, string report)
	{
		// Arrange
		Assert.SkipUnless(IsOnPath("shellcheck"), "shellcheck isn't installed.");
		await EmptyTreeAsync();
		if (linter == "shellcheck")
		{
			await StandInAsync("shfmt", "exit 0");
		}
		else
		{
			Assert.SkipUnless(IsOnPath(linter), $"{linter} isn't installed.");
		}

		string text = "#!/usr/bin/env bash\n" + code;
		await CommitAsync("scripts", [("-q.sh", text), ("café.sh", text), ("a b.sh", text)]);

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		string[] lines = output.Split('\n');
		foreach (string name in new[] { "./-q.sh", "./café.sh", "./a b.sh" })
		{
			string expected = string.Format(CultureInfo.InvariantCulture, report, name);
			lines.Should().Contain(expected);
		}
	}

	// The linters are stand-ins that keep the files they're handed, and fail on an argument that is no file, or on other
	// options than their own. The last row's repository has every linter's settings and no file for any of them.
	// The Markdown row leaves out the name with a line break, which fails its step, and has one with a backslash and "n".
	// Its files come as :./<path>, which markdownlint-cli2 reads as a literal path and not as a pattern.
	[Theory]
	[InlineData("markdownlint-cli2", "", ".md", "")]
	[InlineData("html-validate", "", ".html", "")]
	[InlineData("yamllint", "", ".yml", ".yaml")]
	[InlineData("actionlint", ".github/workflows/", ".yml", ".yaml")]
	[InlineData("shellcheck", "", ".sh", "")]
	[InlineData("shfmt", "", ".sh", "")]
	[InlineData("none", "", "", "")]
	public async Task Checks_AwkwardNamesInEachList_HandsEveryFileToItsLinter(
		string linter, string folder, string extension, string otherExtension)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(otherExtension);
		await EmptyTreeAsync();
		await LinterStandInsAsync();
		await CommitAsync("settings", [(".gitignore", ".yamllint.yml\nignored*\n")]);
		if (linter is "yamllint" or "none")
		{
			await File.WriteAllTextAsync(
				Path.Combine(Tree, ".yamllint.yml"), "extends: default\n", TestContext.Current.CancellationToken);
		}

		if (linter is "markdownlint-cli2" or "html-validate" or "none")
		{
			await CommitAsync(
				"packages",
				[("package.json", """{ "devDependencies": { "markdownlint-cli2": "1.0.0", "html-validate": "1.0.0" } }""")]);
		}

		List<string> expected = [];
		try
		{
			if (linter != "none")
			{
				expected = await FilesForAsync(linter, folder, extension, otherExtension);
			}

			// Act
			(int exitCode, string output) = await ChecksWithCdPathAsync();

			// Assert
			exitCode.Should().Be(0, output);
			string[] started = linter switch
			{
				"none" => [],
				"shellcheck" or "shfmt" => ["shellcheck", "shfmt"],
				_ => [linter],
			};
			Handed.Keys.Should().BeEquivalentTo(started);
			if (linter == "none")
			{
				(await StepsAsync()).Should().Contain(
				[
					("skipped", "Markdown (no markdownlint-cli2 in package.json, or no Markdown)"),
					("skipped", "HTML (no html-validate in package.json, or no HTML)"),
					("skipped", "YAML (no .yamllint.yml, or no YAML)"),
					("skipped", "workflows (none in .github/workflows/)"),
					("skipped", "shell scripts (none)"),
				]);
			}
			else
			{
				Handed[linter].Should().BeEquivalentTo(expected);
			}
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(Tree);
		}
	}

	// markdownlint-cli2 passes over a path that holds a line break without a word, so the Markdown step fails on one. A
	// "|" stands between two names, and U+FFFD in a name for the byte 0xFF, as in AwkwardFileNames. The xpg_echo row's
	// file is tracked too, and its run has that shell option, with which echo turns an escaped line break into a real
	// one.
	[Theory]
	[InlineData("tracked", "a\nb.md", @"$'a\nb.md'")]
	[InlineData("new", "a\nb.md", @"$'a\nb.md'")]
	[InlineData("tracked", "a\nb.md", @"$'a\nb.md'", "--docs")]
	[InlineData("xpg_echo", "a\nb.md", @"$'a\nb.md'")]
	[InlineData("tracked", "a\nb.md|c\nd.md", @"$'a\nb.md'|$'c\nd.md'")]
	[InlineData("tracked", "a\nb\nc.md", @"$'a\nb\nc.md'")]
	[InlineData("tracked", "a\nb/page.md", @"$'a\nb/page.md'")]
	[InlineData("tracked", "a\\b\nc.md", @"$'a\\b\nc.md'")]
	[InlineData("tracked", "café\nb.md", @"$'café\nb.md'")]
	[InlineData("unmerged", "a\nb.md", @"$'a\nb.md'")]
	[InlineData("tracked", "li\uFFFD\nb.md", @"$'li\377\nb.md'")]
	public async Task Checks_MarkdownNameWithALineBreak_FailsNamingTheFile(
		string state, string names, string shown, params string[] options)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(names);
		ArgumentNullException.ThrowIfNull(shown);
		await PagesAsync("markdownlint-cli2", "html-validate");
		try
		{
			foreach (string name in names.Split('|'))
			{
				await WriteInTreeAsync(name, "text\n");
			}

			if (state != "new")
			{
				await CommitAsync("names", []);
			}

			if (state == "unmerged")
			{
				await LeaveUnmergedAsync(names);
			}

			Dictionary<string, string> exported = state == "xpg_echo" ? new() { ["BASHOPTS"] = "xpg_echo" } : [];

			// Act
			(int exitCode, string output) = await ChecksWithCdPathAsync(exported, options);

			// Assert
			exitCode.Should().Be(1, output);
			PassedOverIn(output).Should().BeEquivalentTo(shown.Split('|').Select(name => PassedOver + name));
			Handed.Should().BeEmpty();
			(await StepsAsync()).Should().Equal(
				("passed", "pnpm install"), ("failed", "Markdown"), ("notrun", "The checks after Markdown"));
			Directory.GetFiles(Path.Combine(Tree, "TestResults"), "checks-*").Should().BeEmpty();
		}
		finally
		{
			// .NET can't delete the name that isn't UTF-8 with the folder.
			await new ProcessCommandRunner("sh").RunAsync(
				["-c", "LC_ALL=C find \"$0\" -maxdepth 1 -name \"li$(printf '\\377')*\" -exec rm -f {} +", Tree],
				CancellationToken.None);
		}
	}

	// A person's shell can have no UTF-8 locale, where bash would write the letter as two octal bytes.
	[Fact]
	public async Task Checks_MarkdownNameWithALineBreakInTheCLocale_ShowsItsLettersAsTheyAre()
	{
		// Arrange
		await PagesAsync("markdownlint-cli2", "html-validate");
		await CommitAsync("names", [("a\né.md", "text\n")]);

		// Act
		(int exitCode, string output) = await ChecksAsync(locale: "C");

		// Assert
		exitCode.Should().Be(1, output);
		PassedOverIn(output).Should().Equal(PassedOver + @"$'a\né.md'");
	}

	[Theory]
	[InlineData("no linter")]
	[InlineData("ignored by git")]
	public async Task Checks_MarkdownNameWithALineBreakThatIsNotLinted_Passes(string row)
	{
		// Arrange
		bool ignored = row == "ignored by git";
		await PagesAsync(ignored ? "markdownlint-cli2" : "html-validate");
		await CommitAsync(
			"names", [(".gitignore", "ignored/\n"), (ignored ? "ignored/a\nb.md" : "a\nb.md", "text\n")]);

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync();

		// Assert
		exitCode.Should().Be(0, output);
		PassedOverIn(output).Should().BeEmpty();
		(await StepsAsync()).Should().Contain(ignored
			? ("passed", "Markdown")
			: ("skipped", "Markdown (no markdownlint-cli2 in package.json, or no Markdown)"));
		Handed.GetValueOrDefault("markdownlint-cli2", []).Should().Equal(ignored ? [":./page.md"] : []);
	}

	[Theory]
	[InlineData("core.fsmonitor on a full run")]
	[InlineData("core.fsmonitor on a --docs run")]
	[InlineData("promisor with HEAD's commit missing")]
	[InlineData("promisor with origin/main's commit missing")]
	[InlineData("promisor for ls-files")]
	[InlineData("promisor for check-ignore")]
	public async Task Checks_ProgramsInTheTreesGitConfig_RunsNone(string row)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(row);
		bool docs = row.Contains("--docs", StringComparison.Ordinal);
		bool fsmonitor = row.StartsWith("core.fsmonitor", StringComparison.Ordinal);
		bool writes = fsmonitor || row == "promisor for check-ignore";
		await RepositoryAsync(
			withOrigin: true, (".gitignore", "written.log\n"), ("ok.sh", "#!/usr/bin/env bash\necho ok\n"));
		await BranchAsync(("notes.txt", "notes\n"));
		await StandInAsync("dotnet", "exit 0");
		await StandInAsync("shellcheck", writes ? "echo written >written.log" : "exit 0");
		await StandInAsync("shfmt", "exit 0");
		string outside = Directory.CreateDirectory(Path.Combine(_scratch.Path, "outside")).FullName;
		ProcessCommandRunner git = new("git");
		string head = (await WorktreeGitTests.GitAsync(git, Tree, "rev-parse", "HEAD")).Trim();
		WorktreeGitTests.Planted planted = new(outside);
		string[] listing = ["ls-files", "--cached", "--others", "--exclude-standard"];
		string[] ignored =
			["-c", "alias.asked=!printf 'written.log\\0' | git check-ignore -z --stdin", "asked"];
		string[][] controls = row switch
		{
			"promisor with HEAD's commit missing" =>
				[["rev-parse", "-q", "--verify", "HEAD^{commit}"], ["merge-base", "origin/main", "HEAD"]],
			"promisor with origin/main's commit missing" => [["rev-parse", "-q", "--verify", "origin/main^{commit}"]],
			"promisor for ls-files" => [listing],
			"promisor for check-ignore" => [ignored],
			_ => [listing, ignored],
		};
		if (fsmonitor)
		{
			await planted.FsmonitorAsync(git, Tree);
		}
		else
		{
			await planted.PromisorAsync(git, Tree, "away");
			switch (row)
			{
				case "promisor with HEAD's commit missing":
					await WorktreeGitTests.DeleteObjectAsync(git, Tree, "HEAD");
					break;
				case "promisor with origin/main's commit missing":
					await WorktreeGitTests.DeleteObjectAsync(git, Tree, "origin/main");
					break;
				default:
					await GitAsync("update-index", "--skip-worktree", ".gitignore");
					File.Delete(Path.Combine(Tree, ".gitignore"));
					await WorktreeGitTests.DeleteObjectAsync(git, Tree, "HEAD:.gitignore");
					// git reads the ignore rules only once there's an untracked file to judge.
					await File.WriteAllTextAsync(
						Path.Combine(Tree, "new.txt"), "new\n", TestContext.Current.CancellationToken);
					break;
			}
		}

		foreach (string[] control in controls)
		{
			await planted.ControlAsync(git, Tree, [fsmonitor ? "fsmonitor" : "promisor"], [], control);
		}

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync(docs ? ["--docs"] : []);

		// Assert
		planted.Markers().Should().BeEmpty();
		exitCode.Should().Be(0, output);
		List<(string Outcome, string Name)> steps = await StepsAsync();
		steps.Should().Contain(("passed", "Shell"));
		string results = Path.Combine(Tree, "TestResults");
		if (fsmonitor)
		{
			(await File.ReadAllTextAsync(
					Path.Combine(results, "checks-ignored"), TestContext.Current.CancellationToken))
				.Should().Be("written.log\0");
			(await File.ReadAllTextAsync(
					Path.Combine(results, "checks-passed"), TestContext.Current.CancellationToken))
				.TrimEnd('\n').Should().Be($"{(docs ? "docs" : "full")} {head}");
		}

		steps.Should().Contain(row switch
		{
			"core.fsmonitor on a --docs run" => ("skipped", "Line width (--docs)"),
			"promisor with HEAD's commit missing" =>
				("skipped", "Line width (the branch shares no history with origin/main, as in a shallow checkout)"),
			"promisor with origin/main's commit missing" =>
				("skipped", "Line width (no origin/main to compare the branch with)"),
			_ => ("passed", "Line width"),
		});
	}

	// The real linter, on two files with the same problem, one of which its own settings name by its path from the root.
	[Theory]
	[InlineData("markdownlint-cli2", "docs/", ".md", "# Title\n\n\n\nText\n", "MD012")]
	[InlineData("html-validate", "docs/", ".html", "<p>one</i></p>\n", "close-order")]
	[InlineData("yamllint", "settings/", ".yml", "---\nname: value   \n", "trailing-spaces")]
	[InlineData(
		"actionlint", ".github/workflows/", ".yml",
		"on: push\njobs:\n  build:\n    runs-on: ubuntu-latest\n    bogus: 1\n    steps:\n      - run: echo ok\n", "bogus")]
	public async Task Checks_FileALinterIgnores_ReportsOnlyTheOther(
		string linter, string folder, string extension, string text, string problem)
	{
		// Arrange
		await EmptyTreeAsync();
		bool fromPackages = linter is "markdownlint-cli2" or "html-validate";
		string installed = Path.Combine(_copy, "node_modules", ".bin");
		Assert.SkipUnless(
			fromPackages ? File.Exists(Path.Combine(installed, linter)) && IsOnPath("node") : IsOnPath(linter),
			$"{linter} isn't installed.");
		await StandInAsync("zizmor", "exit 0");
		await StandInAsync("pnpm", $"[[ \"$1\" == exec ]] || exit 0\nshift\nexec '{installed}'/\"$@\"");
		string ignored = $"{folder}ignored{extension}";
		string other = $"{folder}other{extension}";
		(string, string)[] settings = linter switch
		{
			"markdownlint-cli2" =>
			[
				(".markdownlint-cli2.jsonc", $$"""{ "noProgress": true, "ignores": ["{{ignored}}"] }"""),
				("package.json", """{ "devDependencies": { "markdownlint-cli2": "1.0.0" } }"""),
			],
			"html-validate" =>
			[
				(".htmlvalidate.json", """{ "root": true, "extends": ["html-validate:recommended"] }"""),
				(".htmlvalidateignore", ignored + "\n"),
				("package.json", """{ "devDependencies": { "html-validate": "1.0.0" } }"""),
			],
			"yamllint" => [(".yamllint.yml", $"rules:\n  trailing-spaces: enable\nignore:\n  - {ignored}\n")],
			_ => [(".github/actionlint.yaml", $"paths:\n  {ignored}:\n    ignore:\n      - .*\n")],
		};
		await CommitAsync("files", [.. settings, (ignored, text), (other, text)]);

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		output.Should().Contain(other).And.Contain(problem);
		output.Should().NotContain(ignored);
	}

	// The real linter, since a stand-in takes every name literally. Each other file is at a path the name leads to when
	// it's read as a pattern, or with its backslash as a slash.
	[Theory]
	[InlineData(@"a\nb.md", "a/nb.md")]
	[InlineData("a[b].md", "ab.md")]
	[InlineData("a[b]/page.md", "ab/page.md")]
	[InlineData("{a,b}.md", "a.md")]
	[InlineData("{a,b}/page.md", "a/page.md")]
	public async Task Checks_MarkdownNameTheLinterCouldReadAsAPattern_ReportsThatFile(string name, string other)
	{
		// Arrange
		await RealMarkdownLinterAsync("docs/blogs/**");
		await CommitAsync("files", [(name, TwoBlankLines), (other, "# Title\n")]);

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		(await StepsAsync()).Should().Contain(("failed", "Markdown"));
		FilesWithTheProblem(output).Should().NotBeEmpty(output).And.AllBe(name);
	}

	// As a pattern, a name with brackets matches itself and the other file too. That one is ignored by git, so it isn't
	// the run's to lint, and its problem shows whether the linter reached it.
	[Theory]
	[InlineData("a[b].md", "ab.md")]
	[InlineData("a[b]/page.md", "ab/page.md")]
	public async Task Checks_MarkdownNameThatAlsoMatchesAnIgnoredFile_ReportsOnlyTheListedOne(string name, string ignored)
	{
		// Arrange
		await RealMarkdownLinterAsync("docs/blogs/**");
		await CommitAsync(
			"files", [(".gitignore", ignored + "\n"), (name, TwoBlankLines), (ignored, TwoBlankLines)]);

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync();

		// Assert
		exitCode.Should().NotBe(0, output);
		(await StepsAsync()).Should().Contain(("failed", "Markdown"));
		FilesWithTheProblem(output).Should().NotBeEmpty(output).And.AllBe(name);
	}

	// The linter reads the name with U+FFFD in the byte's place, so it can't open the file, which has no lint problem.
	[Fact]
	public async Task Checks_MarkdownNameThatIsNotUtf8_FailsNamingTheFile()
	{
		// Arrange
		await RealMarkdownLinterAsync("docs/blogs/**");
		try
		{
			await WriteInTreeAsync("li\uFFFDb.md", "# Title\n");
			await CommitAsync("files", [("page.md", "# Title\n")]);

			// Act
			(int exitCode, string output) = await ChecksWithCdPathAsync();

			// Assert
			exitCode.Should().NotBe(0, output);
			(await StepsAsync()).Should().Contain(("failed", "Markdown"));
			output.Should().Contain("li\uFFFDb.md").And.NotContain("page.md");
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(Tree);
		}
	}

	[Theory]
	[InlineData("docs/blogs/page.md")]
	[InlineData("docs/blogs/a[b].md")]
	[InlineData(@"src/obj/a\nb.md")]
	[InlineData("docs/blogs/li\uFFFDb.md")]
	public async Task Checks_MarkdownFileTheLintersSettingsIgnore_Passes(string name)
	{
		// Arrange
		await RealMarkdownLinterAsync("docs/blogs/**", "**/obj/**");
		try
		{
			await WriteInTreeAsync(name, TwoBlankLines);
			await CommitAsync("files", [("page.md", "# Title\n")]);

			// Act
			(int exitCode, string output) = await ChecksWithCdPathAsync();

			// Assert
			exitCode.Should().Be(0, output);
			(await StepsAsync()).Should().Contain(("passed", "Markdown"));
			FilesWithTheProblem(output).Should().BeEmpty();
		}
		finally
		{
			await AwkwardFileNames.RemoveNotUtf8Async(Tree);
		}
	}

	// A broken index fails the first list alone, with real git. For each other list a stand-in git fails that one's
	// ls-files, after it has printed a name, and hands every other command on.
	[Theory]
	[InlineData("Markdown", "", "", "")]
	[InlineData("Markdown", "", "", "", "--docs")]
	[InlineData("Markdown", "*.md", "", "pnpm install")]
	[InlineData("HTML", "*.html", "markdownlint-cli2", "pnpm install|Markdown")]
	[InlineData("YAML", "*.yml", "markdownlint-cli2|html-validate", "pnpm install|Markdown|HTML")]
	[InlineData(
		"workflow", ".github/workflows/*.yml", "markdownlint-cli2|html-validate|yamllint",
		"pnpm install|Markdown|HTML|YAML")]
	[InlineData(
		"shell", "*.sh", "markdownlint-cli2|html-validate|yamllint|actionlint",
		"pnpm install|Markdown|HTML|YAML|Workflows")]
	[InlineData("HTML", "*.html", "markdownlint-cli2", "pnpm install|Markdown", "", "html-validate")]
	[InlineData("YAML", "*.yml", "markdownlint-cli2|html-validate", "pnpm install|Markdown|HTML", "", "yamllint")]
	public async Task Checks_GitCannotListTheFiles_FailsNamingTheList(
		string kind, string pattern, string started, string passed, string option = "", string withoutSettings = "")
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(pattern);
		ArgumentNullException.ThrowIfNull(started);
		ArgumentNullException.ThrowIfNull(passed);
		ArgumentNullException.ThrowIfNull(option);
		await EmptyTreeAsync();
		await LinterStandInsAsync();
		await CommitAsync("shell", [("bad.sh", "#!/usr/bin/env bash\nunused=1\n")]);
		if (pattern.Length == 0)
		{
			await File.WriteAllTextAsync(
				Path.Combine(Tree, ".git", "index"), "no index\n", TestContext.Current.CancellationToken);
		}
		else
		{
			await FileForEveryListAsync(withoutSettings);
			await GitFailingToListAsync(pattern);
		}

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync(option.Length == 0 ? [] : [option]);

		// Assert
		exitCode.Should().Be(1, output);
		string[] lines = output.Split('\n');
		lines.Should().Contain($"checks.sh: git ls-files failed, so the {kind} files can't be checked");
		lines.Should().NotContain("All checks passed.");
		if (pattern.Length > 0)
		{
			lines.Should().Contain("stand-in git: no listing");
		}

		Handed.Keys.Should().BeEquivalentTo(started.Split('|', StringSplitOptions.RemoveEmptyEntries));
		(await StepsAsync()).Should().Equal(
		[
			.. passed.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(step => ("passed", step)),
			("failed", $"Listing the {kind} files"),
			("notrun", $"The checks after Listing the {kind} files"),
		]);
		Directory.GetFiles(Path.Combine(Tree, "TestResults"), "checks-*").Should().BeEmpty();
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

	// bash takes the caller's exported options over, and with noclobber a plain ">" fails on a file that's there. Each
	// run writes its lists to the same file, one after the other.
	[Theory]
	[InlineData()]
	[InlineData("--docs")]
	public async Task Checks_CallerExportsNoclobber_HandsEachListToItsLinter(params string[] options)
	{
		// Arrange
		await EmptyTreeAsync();
		await LinterStandInsAsync();
		await CommitAsync("shell", [("ok.sh", "#!/usr/bin/env bash\necho ok\n")]);
		await FileForEveryListAsync(withoutSettings: "");

		// Act
		(int exitCode, string output) = await ChecksWithCdPathAsync(new() { ["SHELLOPTS"] = "noclobber" }, options);

		// Assert
		exitCode.Should().Be(0, output);
		Handed.Should().BeEquivalentTo(new Dictionary<string, string[]>
		{
			["markdownlint-cli2"] = [":./page.md"],
			["html-validate"] = ["./page.html"],
			["yamllint"] = ["./data.yml", "./.github/workflows/ci.yml", "./.yamllint.yml"],
			["actionlint"] = [".github/workflows/ci.yml"],
			["shellcheck"] = ["./ok.sh"],
			["shfmt"] = ["./ok.sh"],
		});
		File.Exists(Path.Combine(Tree, "TestResults", "checks-passed")).Should().BeTrue(output);
	}

	// The files each stand-in linter was handed, by its name. A name's bytes are read as Latin-1, one character each, so
	// one that isn't UTF-8 compares by its bytes.
	private Dictionary<string, string[]> Handed =>
		Directory.EnumerateFiles(StandIns, "*.handed").ToDictionary(
			file => Path.GetFileNameWithoutExtension(file),
			file => File.ReadAllText(file, Encoding.Latin1).Split('\0')[..^1]);

	// A stand-in for each linter, which takes the linter's own options, and then only files, from the folder it's in.
	// markdownlint-cli2's takes each file as :./<path> alone.
	private async Task LinterStandInsAsync()
	{
		(string Linter, string Options)[] linters =
		[
			("markdownlint-cli2", ""), ("html-validate", ""), ("yamllint", "-c .yamllint.yml --strict"), ("actionlint", "--"),
			("shellcheck", ""), ("shfmt", "-d"),
		];
		foreach ((string linter, string options) in linters)
		{
			string isFile = linter == "markdownlint-cli2"
				? """[[ "$file" == :./* && -f "${file#:}" ]]"""
				: """[[ "$file" != -* && -f "$file" ]]""";
			await StandInAsync(
				linter,
				$$"""
				for option in {{options}}; do
					[[ "$1" == "$option" ]] || { echo "{{linter}}: expected $option, got $1"; exit 64; }
					shift
				done
				for file in "$@"; do
					{{isFile}} || { echo "{{linter}}: no file: $file"; exit 65; }
				done
				printf '%s\0' "$@" >"$0.handed"
				""");
		}

		await StandInAsync("zizmor", "exit 0");
		await StandInAsync("pnpm", "[[ \"$1\" == exec ]] || exit 0\nshift\nexec \"$@\"");
	}

	// One file for each of the five lists, and every linter's settings but this one's.
	private async Task FileForEveryListAsync(string withoutSettings)
	{
		string htmlValidate = withoutSettings == "html-validate" ? "" : """, "html-validate": "1.0.0" """;
		List<(string, string)> files =
		[
			("page.md", "text\n"), ("page.html", "text\n"), ("data.yml", "text\n"),
			(".github/workflows/ci.yml", "text\n"),
			("package.json", $$"""{ "devDependencies": { "markdownlint-cli2": "1.0.0"{{htmlValidate}} } }"""),
		];
		if (withoutSettings != "yamllint")
		{
			files.Add((".yamllint.yml", "extends: default\n"));
		}

		await CommitAsync("files", [.. files]);
	}

	// A git that prints one file's name and fails when it's asked to list the files of one pattern, and is the real git
	// for everything else.
	private async Task GitFailingToListAsync(string pattern)
	{
		string real = (Environment.GetEnvironmentVariable("PATH") ?? "")
			.Split(':', StringSplitOptions.RemoveEmptyEntries)
			.Select(folder => Path.Combine(folder, "git")).First(File.Exists);
		string file = pattern switch
		{
			"*.md" => "page.md",
			"*.html" => "page.html",
			"*.yml" => "data.yml",
			"*.sh" => "bad.sh",
			_ => ".github/workflows/ci.yml",
		};
		await StandInAsync(
			"git",
			$$"""
			lists=false
			for argument in "$@"; do
				[[ "$argument" != ls-files ]] || lists=true
				if [[ "$lists" == true && "$argument" == '{{pattern}}' ]]; then
					printf '%s\0' '{{file}}'
					echo "stand-in git: no listing" >&2
					exit 128
				fi
			done
			exec '{{real}}' "$@"
			""");
	}

	// Files for one linter: the awkward names and any other extension's, tracked, a new one and an ignored one. For
	// markdownlint-cli2 a name with a backslash and an n takes the place of the one with a line break. Answers the
	// arguments the linter should get, as Handed reads them.
	private async Task<List<string>> FilesForAsync(string linter, string folder, string extension, string otherExtension)
	{
		string given = linter switch
		{
			"actionlint" => folder,
			"markdownlint-cli2" => ":./" + folder,
			_ => "./" + folder,
		};
		string full = Path.Combine(Tree, folder);
		List<string> tracked = [.. AwkwardFileNames.WithExtension(extension)];
		if (linter == "markdownlint-cli2")
		{
			tracked.RemoveAll(name => name.Contains('\n', StringComparison.Ordinal));
			tracked.Add(@"a\nb.md");
		}

		if (otherExtension.Length > 0)
		{
			tracked.Add("other" + otherExtension);
		}

		List<string> expected = [];
		foreach (string name in tracked)
		{
			if (await AwkwardFileNames.TryWriteAsync(full, name, "text\n"))
			{
				expected.Add(given + name);
			}
		}

		if (extension == ".sh")
		{
			await AwkwardFileNames.TryWriteAsync(Path.Combine(Tree, ".github", "hooks"), "café hook", "text\n");
			expected.Add("./.github/hooks/café hook");
		}

		await GitAsync("add", "-A");
		await GitAsync("commit", "-q", "-m", "files");
		await AwkwardFileNames.TryWriteAsync(full, "new é" + extension, "text\n");
		await AwkwardFileNames.TryWriteAsync(full, "ignored" + extension, "text\n");
		expected.Add($"{given}new é{extension}");
		return [.. expected.Select(path => Encoding.Latin1.GetString(AwkwardFileNames.BytesOf(path)))];
	}

	// A repository with a Markdown and an HTML page and these Node linters, each linter a stand-in.
	private async Task PagesAsync(params string[] linters)
	{
		await EmptyTreeAsync();
		await LinterStandInsAsync();
		string packages = string.Join(", ", linters.Select(linter => $"\"{linter}\": \"1.0.0\""));
		await CommitAsync(
			"pages",
			[
				("page.md", "text\n"), ("page.html", "text\n"),
				("package.json", $$"""{ "devDependencies": { {{packages}} } }"""),
			]);
	}

	// A repository that lints Markdown with this repository's own markdownlint-cli2, whose settings ignore these
	// patterns. With any set, the linter filters the literal paths once more. It prints no progress, which names files.
	private async Task RealMarkdownLinterAsync(params string[] ignores)
	{
		string installed = Path.Combine(_copy, "node_modules", ".bin");
		Assert.SkipUnless(
			File.Exists(Path.Combine(installed, "markdownlint-cli2")) && IsOnPath("node"),
			"markdownlint-cli2 isn't installed.");
		await EmptyTreeAsync();
		await StandInAsync("pnpm", $"[[ \"$1\" == exec ]] || exit 0\nshift\nexec '{installed}'/\"$@\"");
		string patterns = string.Join(", ", ignores.Select(pattern => $"\"{pattern}\""));
		await CommitAsync(
			"settings",
			[
				(".markdownlint-cli2.jsonc", $$"""{ "noProgress": true, "ignores": [{{patterns}}] }"""),
				("package.json", """{ "devDependencies": { "markdownlint-cli2": "1.0.0" } }"""),
			]);
	}

	// The file each line that reports TwoBlankLines' problem names, which stands before the line's first colon.
	private static string[] FilesWithTheProblem(string output)
	{
		return
		[
			.. output.Split('\n').Where(line => line.Contains("MD012", StringComparison.Ordinal))
				.Select(line => line.Split(':')[0]),
		];
	}

	private Task WriteInTreeAsync(string name, string text)
	{
		string full = Path.Combine(Tree, name);
		return AwkwardFileNames.WriteAsync(Path.GetDirectoryName(full)!, Path.GetFileName(full), text);
	}

	// Changes a committed file differently on two branches and merges them, so git lists it once for each of its stages.
	private async Task LeaveUnmergedAsync(string name)
	{
		await GitAsync("checkout", "-q", "-b", "other");
		await CommitAsync("theirs", [(name, "theirs\n")]);
		await GitAsync("checkout", "-q", "main");
		await CommitAsync("ours", [(name, "ours\n")]);
		(int merged, string output) = await RunAsync(Tree, "git", "merge", "-q", "other");
		merged.Should().Be(1, output);
		(_, string listed) = await RunAsync(Tree, "git", "ls-files", "-z", "--cached", "--", name);
		listed.Should().Be(string.Concat(Enumerable.Repeat(name + "\0", 3)));
	}

	private static string[] PassedOverIn(string output)
	{
		return
		[
			.. output.Split('\n').Where(line =>
				line.StartsWith("checks.sh: markdownlint-cli2 passes over", StringComparison.Ordinal)),
		];
	}

	// Each step's outcome and name, from the run's own record.
	private async Task<List<(string Outcome, string Name)>> StepsAsync()
	{
		string[] lines = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		return [.. lines.Select(line => line.Split('\t')).Select(parts => (parts[0], parts[^1]))];
	}

	// A run with these options in a UTF-8 locale and with CDPATH exported, as a person's shell can have it.
	private Task<(int ExitCode, string Output)> ChecksWithCdPathAsync(params string[] options)
	{
		return ChecksWithCdPathAsync([], options);
	}

	// The same run with these variables exported too.
	private Task<(int ExitCode, string Output)> ChecksWithCdPathAsync(
		Dictionary<string, string> exported, string[] options)
	{
		Directory.CreateDirectory(Temporary);
		Dictionary<string, string> environment = new(exported)
		{
			["TMPDIR"] = Temporary,
			["LC_ALL"] = "C.UTF-8",
			["CDPATH"] = _scratch.Path,
			["PATH"] = $"{StandIns}:{Environment.GetEnvironmentVariable("PATH")}",
		};
		return RunAsync(
			environment, Tree, "bash", [Path.Combine(_copy, "factory", "checks.sh"), .. options, "--in", Tree]);
	}

	private static bool IsOnPath(string program)
	{
		return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries)
			.Any(folder => File.Exists(Path.Combine(folder, program)));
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

/// <summary>
///   TempDirectory's look for a build file above it. Each test points the system's temporary folder at one of its own,
///   so they run alone.
/// </summary>
[Collection(typeof(SetsTheEnvironment))]
public sealed class TempDirectoryTests : IDisposable
{
	private static readonly string s_variable = OperatingSystem.IsWindows() ? "TMP" : "TMPDIR";

	private readonly TempDirectory _scratch = new();
	private readonly string? _before = Environment.GetEnvironmentVariable(s_variable);

	public void Dispose()
	{
		Environment.SetEnvironmentVariable(s_variable, _before);
		_scratch.Dispose();
	}

	// The temporary folder is outer/middle/temporary, which "in" and "over" lead to: a link to it, and one to middle. An
	// entry is a file, a folder when it ends in "/", or, as "<name> -> <target>", a link.
	[Theory]
	[InlineData(null)]
	[InlineData("middle/temporary/Directory.Build.props", "middle/temporary/Directory.Build.props")]
	[InlineData("middle/temporary/Directory.Build.targets", "middle/temporary/Directory.Build.targets")]
	[InlineData("middle/temporary/Directory.Build.rsp", "middle/temporary/Directory.Build.rsp")]
	[InlineData("middle/temporary/Directory.Solution.props", "middle/temporary/Directory.Solution.props")]
	[InlineData("middle/temporary/Directory.Solution.targets", "middle/temporary/Directory.Solution.targets")]
	[InlineData("middle/temporary/Directory.Packages.props", "middle/temporary/Directory.Packages.props")]
	[InlineData("middle/temporary/global.json", "middle/temporary/global.json")]
	[InlineData("middle/temporary/dotnet-tools.json", "middle/temporary/dotnet-tools.json")]
	[InlineData("middle/temporary/.config/dotnet-tools.json", "middle/temporary/.config/dotnet-tools.json")]
	[InlineData("middle/temporary/pnpm-workspace.yaml", "middle/temporary/pnpm-workspace.yaml")]
	[InlineData("middle/temporary/nuget.config", "middle/temporary/nuget.config")]
	[InlineData("middle/temporary/.editorconfig", "middle/temporary/.editorconfig")]
	[InlineData("middle/temporary/.globalconfig", "middle/temporary/.globalconfig")]
	[InlineData("middle/temporary/NuGet.Config", "middle/temporary/NuGet.Config")]
	[InlineData("middle/global.json", "middle/global.json")]
	[InlineData("global.json", "global.json")]
	[InlineData("middle/global.json", "middle/global.json", "in")]
	[InlineData("middle/global.json", "middle/global.json", "over/temporary")]
	[InlineData("middle/global.json.bak|middle/my.global.json", null)]
	[InlineData("middle/global.json/", null)]
	[InlineData("middle/other.txt|middle/global.json -> other.txt", "middle/global.json")]
	[InlineData("middle/global.json|Directory.Build.props", "middle/global.json")]
	[InlineData("middle/global.json|middle/dotnet-tools.json|middle/NuGet.Config", "middle/NuGet.Config")]
	public async Task Constructor_BuildFileAboveTheTemporaryFolder_FailsNamingIt(
		string? entries, string? named = null, string temporary = "middle/temporary")
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(temporary);
		bool links = temporary != "middle/temporary" || (entries ?? "").Contains(" -> ", StringComparison.Ordinal);
		Assert.SkipWhen(links && OperatingSystem.IsWindows(), "Making a link on Windows takes a right tests lack.");
		string outer = await PhysicalAsync(Directory.CreateDirectory(Path.Combine(_scratch.Path, "outer")).FullName);
		string folder = Directory.CreateDirectory(Path.Combine(outer, "middle", "temporary")).FullName;
		if (links)
		{
			Directory.CreateSymbolicLink(Path.Combine(outer, "in"), folder);
			Directory.CreateSymbolicLink(Path.Combine(outer, "over"), Path.Combine(outer, "middle"));
		}

		foreach (string entry in (entries ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
		{
			Make(outer, entry);
		}

		string file = Path.Combine([outer, .. (named ?? "").Split('/')]);
		Environment.SetEnvironmentVariable(s_variable, Path.Combine([outer, .. temporary.Split('/')]));

		// Act
		string? failure = null;
		bool made = false;
		try
		{
			using TempDirectory directory = new();
			made = Directory.Exists(directory.Path)
				&& Directory.GetDirectories(folder, "workshop-tests-*").Length == 1;
		}
		catch (InvalidOperationException exception)
		{
			failure = exception.Message;
		}

		// Assert
		failure.Should().Be(named is null
			? null
			: $"{file} would be read by every build under the temporary folder {folder}, so the tests can't run there. "
				+ "Remove it, or set TMPDIR to a folder with no build file above it.");
		made.Should().Be(named is null);
		Directory.GetDirectories(folder, "workshop-tests-*").Should().BeEmpty();
	}

	private static void Make(string outer, string entry)
	{
		string[] link = entry.Split(" -> ");
		string path = Path.Combine([outer, .. link[0].Split('/')]);
		if (entry.EndsWith('/', StringComparison.Ordinal))
		{
			Directory.CreateDirectory(path);
			return;
		}

		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		if (link.Length == 2)
		{
			File.CreateSymbolicLink(path, link[1]);
			return;
		}

		File.WriteAllText(path, "");
	}

	// The folder's path with every link in it followed, as the shell gives it.
	private static async Task<string> PhysicalAsync(string folder)
	{
		return OperatingSystem.IsWindows()
			? folder
			: (await new ProcessCommandRunner("sh").RunAsync(
				["-c", "cd \"$0\" && pwd -P", folder], TestContext.Current.CancellationToken)).Output.TrimEnd('\n');
	}
}
