// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ChecksSlowTierTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Workshop.Tests.Unit.Ci;

// checks.sh's time limit on the slow tier: this copy of checks.sh, copied into a scratch folder with the config each
// test writes beside it, runs on a scratch tree whose dotnet and docker are fakes first on PATH. The fake dotnet runs
// each project's tests as a file in its folder says: pass, fail, slow (5 seconds, then a pass) or one of three hangs,
// each a child sleep it waits for: hang, hang-exits-0 (it answers TERM by exiting 0) and hang-child-ignores-term (the
// child ignores TERM, so only KILL ends it). A rerun of failed tests reads <Project>.rerun instead.
//
// Every run gets a TMPDIR of its own in the scratch folder. Each fake test run writes a line to the file temporary, its
// TMPDIR and what that folder holds, and the first one writes to the file coverage which CodeCoverage.* files the
// caller's folder holds. It then leaves a coverage file and a test's folder in its TMPDIR, as a real run does, and a
// folder that can't be emptied when the file locks exists. A fourth hang, hang-makes-a-folder, answers TERM by waiting
// a second and making a folder in its TMPDIR, and fail-3 prints a line to each of its outputs and exits 3. When the
// file terminal exists, each fake test run also prints a line and then uses its terminal as that file says: read reads
// a line from it, settings changes its settings, and prompt asks again whenever TTIN interrupts its read, as a password
// prompt does. How each ended goes to the file asked, and whether a program the run starts ignores INT or QUIT.
//
// A fifth hang, hang-until-told, writes the file hanging, waits for the file go-on, whatever signal comes, and exits 0.
//
// Each fake build writes a line to the file builds: what it builds, its TMPDIR, that folder's mode and what it holds.
// It then leaves an empty folder with a six-character name and a folder with a file in its TMPDIR, and a folder that
// can't be emptied when the file build-locks exists. The file build says how the solution's build ends, and
// build.<script> how a script's does: fail, or hang-until-told, which makes a folder in its TMPDIR once it's told, as
// a real build that outlives its run does. That one also starts a child, which writes the file child-started, goes on
// after the build ends, waits up to 30 seconds for the builds' folder to go and then makes a folder in it again. TERM
// ends the child, but not with hang-until-told-child-ignores-term. Two more start no child: hang-alone writes its
// process ID to the file build-process and the file hanging, and then is one sleep of 287 seconds, which
// hang-alone-ignores-term has ignore TERM. Build number n writes the arguments it got after build to the file
// arguments-<n>, a NUL after each.
//
// Each fake command writes its name and its TMPDIR to the file commands, and the summary's run its results folder to
// the file results. Each test run writes whether the builds' folder is there or gone to the file builds-folder. The
// fake format fails when the file format says fail.
[UnsupportedOSPlatform("windows")]
public sealed class ChecksSlowTierTests : IDisposable
{
	private const string Slow = "tests/AppHost.Tests.Integration/AppHost.Tests.Integration.csproj";
	private const string Fast = "tests/Domain.Tests.Unit/Domain.Tests.Unit.csproj";

	private const string FakeDotnet = """
		#!/usr/bin/env bash
		fake="$(dirname "$0")"
		wait_until_told() {
			trap '' TERM INT HUP
			: >"$fake/hanging"
			until [[ -f "$fake/go-on" ]]; do sleep 0.1; done
		}
		command="$1"
		[[ "$1" != tool ]] || command="tool $2"
		printf '%s\t%s\n' "$command" "$TMPDIR" >>"$fake/commands"
		case "$1" in
		sln)
			printf 'Project(s)\n----------\n'
			cat "$fake/projects"
			;;
		msbuild)
			echo '{"Properties":{"IsTestProject":"true","IsTestingPlatformApplication":"false"}}'
			;;
		build)
			held="$(shopt -s dotglob nullglob && cd "$TMPDIR" && printf '%s ' *)"
			printf '%s\t%s\t%s\t%s\n' "$2" "$TMPDIR" "$(stat -c %a "$TMPDIR")" "${held% }" >>"$fake/builds"
			number="$(($(wc -l <"$fake/builds")))"
			printf '%s\0' "${@:2}" >"$fake/arguments-$number"
			mkdir "$TMPDIR/build$number" "$TMPDIR/filled-$number"
			: >"$TMPDIR/filled-$number/file"
			if [[ -f "$fake/build-locks" ]]; then
				mkdir "$TMPDIR/locked"
				: >"$TMPDIR/locked/one"
				chmod 500 "$TMPDIR/locked"
			fi
			behaviour="$fake/build"
			[[ "$2" != *.cs ]] || behaviour="$fake/build.$(basename "$2")"
			# A caller's exported SHELLOPTS hands the checks' set -e on to this script.
			behaviour="$(cat "$behaviour" 2>/dev/null || true)"
			case "$behaviour" in
			hang-until-told*)
				# Before the build ignores TERM itself, which a child would take over.
				(
					[[ "$behaviour" != *-child-ignores-term ]] || trap '' TERM
					: >"$fake/child-started"
					limit="$((SECONDS + 30))"
					while [[ -d "$TMPDIR" ]] && ((SECONDS < limit)); do sleep 0.1; done
					mkdir -p "$TMPDIR/late-child"
				) &
				until [[ -f "$fake/child-started" ]]; do sleep 0.1; done
				wait_until_told
				mkdir -p "$TMPDIR/late"
				;;
			hang-alone*)
				[[ "$behaviour" != *-ignores-term ]] || trap '' TERM
				echo "$$" >"$fake/build-process"
				: >"$fake/hanging"
				exec sleep 287
				;;
			fail) exit 1 ;;
			esac
			;;
		format) [[ "$(cat "$fake/format" 2>/dev/null)" != fail ]] || exit 1 ;;
		run)
			[[ "$5" == --failed ]] || echo "$5" >>"$fake/results"
			for arg in "$@"; do
				[[ "$arg" == --failed ]] && echo Tests.A.Hangs
			done
			;;
		test)
			project=""
			rerun=""
			previous=""
			for arg in "$@"; do
				[[ "$previous" == --project ]] && project="$arg"
				[[ "$arg" == --filter-method ]] && rerun=.rerun
				previous="$arg"
			done
			name="$(basename "$project" .csproj)"
			held="$(shopt -s dotglob nullglob && cd "$TMPDIR" && printf '%s ' *)"
			printf '%s\t%s\n' "$TMPDIR" "${held% }" >>"$fake/temporary"
			built_in="$(head -n 1 "$fake/builds" | cut -f 2)"
			if [[ -e "$built_in" ]]; then echo there; else echo gone; fi >>"$fake/builds-folder"
			if [[ ! -f "$fake/coverage" ]]; then
				(shopt -s nullglob && cd "$fake/../temporary" && printf '%s\n' CodeCoverage.*) >"$fake/coverage"
			fi
			: >"$TMPDIR/CodeCoverage.$name$rerun"
			mkdir -p "$TMPDIR/workshop-tests-$name$rerun"
			: >"$TMPDIR/workshop-tests-$name$rerun/file"
			if [[ -f "$fake/locks" && ! -d "$TMPDIR/locked" ]]; then
				mkdir "$TMPDIR/locked"
				: >"$TMPDIR/locked/one"
				: >"$TMPDIR/locked/two"
				chmod 500 "$TMPDIR/locked"
			fi
			echo "test $name$rerun" >>"$fake/calls"
			if [[ -f "$fake/terminal" ]]; then
				echo "$name$rerun prints"
				case "$(cat "$fake/terminal")" in
				read) read -r _ </dev/tty ;;
				settings) stty -echo </dev/tty ;;
				prompt)
					keep_asking='import os, signal; signal.signal(signal.SIGTTIN, lambda *_: None);'
					keep_asking+=' os.read(os.open("/dev/tty", os.O_RDONLY), 1)'
					python3 -c "$keep_asking"
					;;
				esac && ended=answered || ended=refused
				bash -c 'kill -INT $$' && ended+=", INT ignored"
				python3 -c 'import signal; exit(signal.getsignal(signal.SIGQUIT) != signal.SIG_IGN)' &&
					ended+=", QUIT ignored"
				echo "$name$rerun $ended" >>"$fake/asked"
			fi
			case "$(cat "$fake/$name$rerun" 2>/dev/null)" in
			hang)
				sleep 300 &
				wait $!
				;;
			hang-exits-0)
				trap 'exit 0' TERM
				sleep 300 &
				wait $!
				;;
			hang-child-ignores-term)
				(
					trap '' TERM
					exec sleep 300
				) &
				wait $!
				;;
			hang-makes-a-folder)
				trap 'sleep 1; mkdir -p "$TMPDIR/late" && : >"$fake/made"; exit 0' TERM
				sleep 300 &
				: >"$fake/hanging"
				wait $!
				;;
			hang-until-told) wait_until_told ;;
			fail) exit 1 ;;
			fail-3)
				echo "$name$rerun to stdout"
				echo "$name$rerun to stderr" >&2
				exit 3
				;;
			slow) sleep 5 ;;
			esac
			;;
		esac
		exit 0
		""";

	private readonly TempDirectory _scratch = new();

	private string Copy => Path.Combine(_scratch.Path, "copy");

	private string Tree => Path.Combine(_scratch.Path, "tree");

	private string FakeBin => Path.Combine(_scratch.Path, "fake");

	// The TMPDIR checks.sh is started with.
	private string Temporary => Path.Combine(_scratch.Path, "temporary");

	// The person's home folder, for a run that gets one.
	private string Home => Path.Combine(_scratch.Path, "home");

	public void Dispose()
	{
		_scratch.Dispose();
	}

	[Theory]
	[InlineData("hang")]
	[InlineData("hang-exits-0")]
	[InlineData("hang-child-ignores-term")]
	public async Task Checks_SlowProjectHangs_FailsWithinTheLimitNamingTheProject(string hang)
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 3 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", hang);

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output + errors);
		errors.Split('\n').Should().Contain("checks.sh: AppHost.Tests.Integration timed out after 3 seconds");
		string[] steps = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		steps.Should().Contain(step =>
			step.StartsWith("failed\t", StringComparison.Ordinal)
			&& step.EndsWith("\tdotnet test AppHost.Tests.Integration", StringComparison.Ordinal));
	}

	[Fact]
	public async Task Checks_SlowProjectTimesOut_DoesNotRerunIt()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 3 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", "hang");

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output + errors);
		string[] calls = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
		calls.Should().Equal("test AppHost.Tests.Integration");
		(output + errors).Should().NotContain("rerunning its failed tests");
	}

	[Fact]
	public async Task Checks_SlowProjectsRerunHangs_FailsWithinTheLimitNamingTheProject()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 3 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", "fail");
		await BehaveAsync("AppHost.Tests.Integration.rerun", "hang");

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output + errors);
		errors.Split('\n').Should().Contain("checks.sh: AppHost.Tests.Integration timed out after 3 seconds");
		string[] calls = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
		calls.Should().Equal("test AppHost.Tests.Integration", "test AppHost.Tests.Integration.rerun");
	}

	[Fact]
	public async Task Checks_FastProjectRunsPastTheLimit_Passes()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 2 } }""", Fast);
		await BehaveAsync("Domain.Tests.Unit", "slow");

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		(output + errors).Should().NotContain("timed out");
	}

	[Theory]
	[InlineData(null, "1800")]
	[InlineData("""{ "gate": { "maxLineWidth": 120 } }""", "1800")]
	[InlineData("""{ "checks": { "slowTestTimeoutSeconds": 90 } }""", "90")]
	public async Task List_CopysConfig_PrintsTheSlowTestTimeout(string? config, string expected)
	{
		// Arrange
		await SetUpAsync(config, Slow);

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		LineAfterRestore(output).Should().Be($"slowTestTimeout\t{expected}");
	}

	[Fact]
	public async Task List_TreesOwnConfigSetsALimit_PrintsThisCopysLimit()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 90 } }""", Slow);
		Directory.CreateDirectory(Path.Combine(Tree, "factory"));
		await File.WriteAllTextAsync(
			Path.Combine(Tree, "factory", "config.json"),
			"""{ "checks": { "slowTestTimeoutSeconds": 5 } }""",
			TestContext.Current.CancellationToken);

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		LineAfterRestore(output).Should().Be("slowTestTimeout\t90");
	}

	[Theory]
	[InlineData("0", "0")]
	[InlineData("-5", "-5")]
	[InlineData("\"abc\"", "abc")]
	[InlineData("1.5", "1.5")]
	[InlineData("false", "false")]
	[InlineData("\"\"", "")]
	public async Task List_SlowTestTimeoutNotAPositiveWholeNumber_FailsNamingTheKey(string json, string shown)
	{
		// Arrange
		await SetUpAsync($$"""{ "checks": { "slowTestTimeoutSeconds": {{json}} } }""", Slow);

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().NotBe(0, output + errors);
		errors.Split('\n').Should().Contain("checks.sh: checks.slowTestTimeoutSeconds in factory/config.json must be a "
			+ $"whole number of seconds above 0, not '{shown}'");
	}

	[Fact]
	public async Task Checks_InterruptedDuringASlowRun_StopsTheRunAndItsWatchdog()
	{
		// Arrange: a limit no other test uses, so the watchdog's own sleep is this test's.
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 257 } }""", Slow);
		await BehaveAsync("AppHost.Tests.Integration", "hang");
		// What checks.sh prints before the hang fits in the pipe, so its output is read only once it's signalled.
		using Process checks = Start("bash", [Path.Combine(Copy, "factory", "checks.sh"), "--merge", "--in", Tree]);
		await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "calls")));

		// Act
		(int signalled, string signalOutput, string signalErrors) =
			await RunAsync(Tree, "kill", ["-TERM", checks.Id.ToString(CultureInfo.InvariantCulture)]);
		(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

		// Assert
		signalled.Should().Be(0, signalOutput + signalErrors);
		exitCode.Should().NotBe(0, output + errors);
		await UntilAsync(async () => (await RunAsync(Tree, "pgrep", ["-f", "^sleep 257$"])).ExitCode == 1);
	}

	[Fact]
	public async Task Checks_EachTestRunAndRerun_GetsTheRunsOwnNewTemporaryFolder()
	{
		// Arrange
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 60 } }""", Fast, Slow);
		await BehaveAsync("Domain.Tests.Unit", "fail");
		await BehaveAsync("AppHost.Tests.Integration", "fail");
		string earlier = Path.Combine(Temporary, "workshop-run.earlier");
		Directory.CreateDirectory(earlier);
		await File.WriteAllTextAsync(Path.Combine(earlier, "file"), "", TestContext.Current.CancellationToken);

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--merge", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		string[] calls = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
		calls.Should().Equal(
			"test Domain.Tests.Unit",
			"test Domain.Tests.Unit.rerun",
			"test AppHost.Tests.Integration",
			"test AppHost.Tests.Integration.rerun");
		(string Folder, string Held)[] given = await GivenAsync();
		given.Should().HaveCount(4);
		given.Select(call => call.Folder).Distinct().Should().ContainSingle();
		string folder = given[0].Folder;
		Path.GetDirectoryName(folder).Should().Be(Temporary);
		Path.GetFileName(folder).Should().MatchRegex("^workshop-run\\.[A-Za-z0-9]+$").And.NotBe("workshop-run.earlier");
		given[0].Held.Should().BeEmpty();
		File.Exists(Path.Combine(earlier, "file")).Should().BeTrue();
	}

	[Theory]
	[InlineData(Slow, "pass", "pass", 60, 0)]
	[InlineData(Slow, "fail", "fail", 60, 1)]
	[InlineData(Slow, "hang", "hang", 3, 1)]
	[InlineData(Slow, "hang-makes-a-folder", "pass", 60, null)]
	[InlineData(Fast, "hang-makes-a-folder", "pass", 60, null)]
	[InlineData(Fast, "fail", "hang-makes-a-folder", 60, null)]
	public async Task Checks_HoweverTheRunEnds_RemovesItsTemporaryFolder(
		string project, string behaviour, string rerun, int limit, int? expected)
	{
		// Arrange: with no exit code expected, the run is interrupted.
		string name = Path.GetFileNameWithoutExtension(project);
		await SetUpAsync($$"""{ "checks": { "slowTestTimeoutSeconds": {{limit}} } }""", project);
		await BehaveAsync(name, behaviour);
		await BehaveAsync($"{name}.rerun", rerun);

		// Act
		using Process checks = Start("bash", [Path.Combine(Copy, "factory", "checks.sh"), "--merge", "--in", Tree]);
		if (expected is null)
		{
			await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "hanging")));
			(int signalled, string signalOutput, string signalErrors) =
				await RunAsync(Tree, "kill", ["-TERM", checks.Id.ToString(CultureInfo.InvariantCulture)]);
			signalled.Should().Be(0, signalOutput + signalErrors);
		}

		(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

		// Assert
		if (expected is null)
		{
			exitCode.Should().NotBe(0, output + errors);
			File.Exists(Path.Combine(FakeBin, "made")).Should().BeTrue("the run answers TERM by making a folder");
			string[] calls = await File.ReadAllLinesAsync(
				Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
			calls.Should().Equal(behaviour == "fail" ? [$"test {name}", $"test {name}.rerun"] : [$"test {name}"]);
		}
		else
		{
			exitCode.Should().Be(expected, output + errors);
		}

		if (expected == 0)
		{
			errors.Split('\n').Should().NotContain(line =>
				line.StartsWith("checks.sh: warning:", StringComparison.Ordinal));
		}

		(string Folder, string Held)[] given = await GivenAsync();
		given.Should().NotBeEmpty().And.OnlyContain(call =>
			Path.GetFileName(call.Folder).StartsWith("workshop-run.", StringComparison.Ordinal));
		Directory.EnumerateFileSystemEntries(Temporary, "workshop-run.*").Should().BeEmpty();
	}

	[Theory]
	[InlineData("build", "pass", "pass", 3, 0)]
	[InlineData("build", "pass", "fail", 3, 1)]
	[InlineData("build", "fail", "pass", 1, 1)]
	[InlineData("build.second.cs", "fail", "pass", 3, 1)]
	[InlineData("build", "hang-until-told", "pass", 1, null)]
	[InlineData("build.first.cs", "hang-until-told", "pass", 2, null)]
	[InlineData("build", "hang-until-told-child-ignores-term", "pass", 1, null)]
	[InlineData("rm", "interrupts-the-removal", "pass", 3, null)]
	public async Task Checks_HoweverTheBuildsEnd_LeavesNothingInTheTemporaryFolder(
		string build, string behaviour, string tests, int builds, int? expected)
	{
		// Arrange: with no exit code expected, the run is interrupted, by the test during a build or by the rm that is to
		// remove the builds' folder. env undoes a signal the tests were started ignoring, which bash couldn't handle.
		bool duringRemoval = build == "rm";
		await SetUpAsync(null, Fast);
		await ScriptsAsync();
		if (duringRemoval)
		{
			await RemovalInterruptsAsync();
		}
		else
		{
			await BehaveAsync(build, behaviour);
		}

		await BehaveAsync("Domain.Tests.Unit", tests);
		await BehaveAsync("Domain.Tests.Unit.rerun", tests);

		// Act
		using Process checks = Start(
			"env", ["--default-signal=TERM", "bash", Path.Combine(Copy, "factory", "checks.sh"), "--in", Tree]);
		if (expected is null && !duringRemoval)
		{
			await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "hanging")));
			(int signalled, string signalOutput, string signalErrors) =
				await RunAsync(Tree, "kill", ["-TERM", checks.Id.ToString(CultureInfo.InvariantCulture)]);
			signalled.Should().Be(0, signalOutput + signalErrors);
			await BehaveAsync("go-on", "");
		}

		(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

		// Assert
		if (expected is null)
		{
			exitCode.Should().NotBe(0, output + errors);
			string note = duringRemoval ? "removal-interrupted" : "child-started";
			File.Exists(Path.Combine(FakeBin, note)).Should().BeTrue(note);
			File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse("the run ends before its tests");
		}
		else
		{
			exitCode.Should().Be(expected, output + errors);
		}

		string[] all = ["Tree.slnx", "factory/bin/first.cs", "factory/bin/second.cs"];
		(await BuildsAsync()).Select(each => each.Target).Should().Equal(all.Take(builds));
		Directory.EnumerateFileSystemEntries(Temporary).Should().BeEmpty();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Checks_EachBuild_GetsTheRunsOwnNewTemporaryFolder(bool relative)
	{
		// Arrange: a relative TMPDIR counts from the tree.
		await SetUpAsync(null, Fast);
		await ScriptsAsync();
		string earlier = Path.Combine(Temporary, "workshop-run.earlier");
		Directory.CreateDirectory(earlier);
		await File.WriteAllTextAsync(Path.Combine(earlier, "file"), "", TestContext.Current.CancellationToken);

		string variable = $"TMPDIR={(relative ? "../temporary" : Temporary)}";

		// Act: two runs, since only a second one shows a name that's the same each time.
		(int exitCode, string output, string errors) = await ChecksAtHomeAsync(variable);
		(int secondExitCode, string secondOutput, string secondErrors) = await ChecksAtHomeAsync(variable);

		// Assert
		exitCode.Should().Be(0, output + errors);
		secondExitCode.Should().Be(0, secondOutput + secondErrors);
		(string Target, string Folder, string Mode, string Held)[] builds = await BuildsAsync();
		string[] targets = ["Tree.slnx", "factory/bin/first.cs", "factory/bin/second.cs"];
		builds.Select(build => build.Target).Should().Equal([.. targets, .. targets]);
		builds.Should().OnlyContain(build => build.Mode == "700");
		string[] testRuns = [.. (await GivenAsync()).Select(call => call.Folder)];
		string[] results = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "results"), TestContext.Current.CancellationToken);
		testRuns.Should().HaveCount(2);
		results.Should().HaveCount(2);
		string[] folders = [builds[0].Folder, builds[3].Folder];
		folders.Should().OnlyHaveUniqueItems();
		for (int run = 0; run < 2; run++)
		{
			string folder = folders[run];
			builds.Skip(3 * run).Take(3).Should().OnlyContain(build => build.Folder == folder);
			builds[3 * run].Held.Should().BeEmpty();
			Path.IsPathFullyQualified(folder).Should().BeTrue(folder);
			Path.GetDirectoryName(Path.GetFullPath(folder)).Should().Be(Temporary);
			Path.GetFileName(folder).Should().MatchRegex("^workshop-run\\.[A-Za-z0-9]+$")
				.And.NotBe("workshop-run.earlier");
			testRuns[run].Should().NotBe(folder);
			$"{results[run]}/".Should().NotStartWith($"{folder}/");
			$"{folder}/".Should().NotStartWith($"{results[run]}/");
		}

		File.Exists(Path.Combine(earlier, "file")).Should().BeTrue();
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Checks_EachBuild_GetsExactlyItsArguments(bool setsid)
	{
		// Arrange: without setsid, only a run with no tests to start gets as far as its builds.
		await SetUpAsync(null, setsid ? Fast : Slow);
		await ScriptsAsync("third one.cs", @"fourth\two.cs");

		// Act
		(int exitCode, string output, string errors) = setsid
			? await ChecksAsync("--in", Tree)
			: await ChecksWithoutSetsidAsync();

		// Assert
		exitCode.Should().Be(0, output + errors);
		(await ArgumentsAsync(1)).Should().Equal(
			"Tree.slnx", "-c", "Release", "--no-restore", "-warnaserror", "-p:UseSharedCompilation=false");
		(await ArgumentsAsync(2)).Should().Equal("factory/bin/first.cs", "-c", "Release");
		(await ArgumentsAsync(3)).Should().Equal(@"factory/bin/fourth\two.cs", "-c", "Release");
		(await ArgumentsAsync(4)).Should().Equal("factory/bin/second.cs", "-c", "Release");
		(await ArgumentsAsync(5)).Should().Equal("factory/bin/third one.cs", "-c", "Release");
		(await BuildsAsync()).Should().HaveCount(5);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task Checks_CommandsOtherThanTheBuilds_DoNotGetTheBuildsFolder(bool scripts)
	{
		// Arrange: a tool manifest without reportgenerator, so the tools are restored and no coverage is merged.
		await SetUpAsync(null, Fast);
		string[] targets = ["Tree.slnx"];
		if (scripts)
		{
			await ScriptsAsync();
			targets = [.. targets, "factory/bin/first.cs", "factory/bin/second.cs"];
		}

		await File.WriteAllTextAsync(
			Path.Combine(Tree, "dotnet-tools.json"), "{}\n", TestContext.Current.CancellationToken);

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		(await BuildsAsync()).Select(build => build.Target).Should().Equal(targets);
		string[] seen = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "builds-folder"), TestContext.Current.CancellationToken);
		seen.Should().Equal("gone");
		(string Command, string Folder)[] commands =
		[
			.. (await File.ReadAllLinesAsync(Path.Combine(FakeBin, "commands"), TestContext.Current.CancellationToken))
				.Select(line => line.Split('\t')).Select(parts => (parts[0], parts[1])),
		];
		string[] others = ["restore", "tool restore", "sln", "msbuild", "format", "run"];
		commands.Select(each => each.Command).Distinct().Should().BeEquivalentTo([.. others, "build", "test"]);
		commands.Where(each => others.Contains(each.Command)).Should().OnlyContain(each => each.Folder == Temporary);
	}

	[Fact]
	public async Task Checks_BuildFolderCannotBeMade_FailsWithoutABuild()
	{
		// Arrange
		await SetUpAsync(null, Fast);
		await ScriptsAsync();
		await ExecutableAsync(
			"mktemp",
			"""
			#!/usr/bin/env bash
			: >"$(dirname "$0")/mktemp-ran"
			echo "mktemp: the stand-in fails" >&2
			exit 1

			""");

		// Act
		(int exitCode, string output, string errors) = await ChecksAtHomeAsync();

		// Assert
		File.Exists(Path.Combine(FakeBin, "mktemp-ran")).Should().BeTrue(output + errors);
		exitCode.Should().NotBe(0, output + errors);
		File.Exists(Path.Combine(FakeBin, "builds")).Should().BeFalse();
		File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse();
		File.Exists(Path.Combine(Tree, "TestResults", "checks-passed")).Should().BeFalse();
	}

	[Theory]
	[InlineData("pass", "pass", 0)]
	[InlineData("pass", "fail", 1)]
	[InlineData("fail", "pass", null)]
	public async Task Checks_BuildFolderCannotBeRemoved_WarnsOnceAndKeepsTheExitCode(
		string build, string tests, int? expected)
	{
		// Arrange: with no exit code expected, any but 0 will do.
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root removes a folder without write permission too.");
		await SetUpAsync(null, Fast);
		await BehaveAsync("build", build);
		await BehaveAsync("build-locks", "");
		await BehaveAsync("Domain.Tests.Unit", tests);
		await BehaveAsync("Domain.Tests.Unit.rerun", tests);

		try
		{
			// Act
			(int exitCode, string output, string errors) = await ChecksAtHomeAsync();

			// Assert
			if (expected is null)
			{
				exitCode.Should().NotBe(0, output + errors);
			}
			else
			{
				exitCode.Should().Be(expected, output + errors);
			}

			string folder = (await BuildsAsync()).Should().ContainSingle().Which.Folder;
			string warning =
				$"checks.sh: warning: couldn't remove {folder}, the builds' temporary folder; the checks' result stands";
			errors.Split('\n').Where(line => line.Contains("warning", StringComparison.Ordinal)).Should().Equal(warning);
			output.Should().NotContain(warning);
			(output + errors).Should().NotContain(Path.Combine(folder, "locked"));
			Directory.GetDirectories(Temporary, "workshop-run.*").Should().Equal(folder);
			Directory.GetDirectories(Path.Combine(Home, ".cache"), "workshop-run.*").Should().BeEmpty();
			output.Split('\n').Should().ContainSingle(line => line.StartsWith("Summary: ", StringComparison.Ordinal));
			File.Exists(Path.Combine(Tree, "TestResults", "steps.tsv")).Should().BeTrue();
		}
		finally
		{
			foreach (string locked in Directory.GetDirectories(Temporary, "locked", SearchOption.AllDirectories))
			{
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	[Fact]
	public async Task Checks_FastRunFails_KeepsItsExitCodeAndOutput()
	{
		// Arrange
		await SetUpAsync(null, Fast);
		await BehaveAsync("Domain.Tests.Unit", "fail-3");
		await BehaveAsync("Domain.Tests.Unit.rerun", "fail-3");

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--in", Tree);

		// Assert: a rerun's lines both go to its log, which is printed to stdout.
		exitCode.Should().Be(3, output + errors);
		output.Split('\n').Where(line => line.Contains(" to std", StringComparison.Ordinal)).Should().Equal(
			"Domain.Tests.Unit to stdout",
			"Domain.Tests.Unit.rerun to stdout",
			"Domain.Tests.Unit.rerun to stderr");
		errors.Split('\n').Where(line => line.Contains(" to std", StringComparison.Ordinal)).Should().Equal(
			"Domain.Tests.Unit to stderr");
	}

	[Fact]
	public async Task Checks_RunFolderCannotBeMade_FailsWithoutATestRun()
	{
		// Arrange: the first folder is the builds', and the test runs' is the second.
		await SetUpAsync(null, Fast);
		await ExecutableAsync(
			"mktemp",
			"""
			#!/usr/bin/env bash
			fake="$(dirname "$0")"
			if [[ ! -f "$fake/mktemp-passed-on" ]]; then
				: >"$fake/mktemp-passed-on"
				PATH="${PATH#*:}"
				exec mktemp "$@"
			fi
			: >"$fake/mktemp-ran"
			echo "mktemp: the stand-in fails" >&2
			exit 1

			""");

		// Act
		(int exitCode, string output, string errors) = await ChecksAtHomeAsync();

		// Assert
		File.Exists(Path.Combine(FakeBin, "mktemp-ran")).Should().BeTrue(output + errors);
		exitCode.Should().NotBe(0, output + errors);
		(await BuildsAsync()).Select(build => build.Target).Should().Equal("Tree.slnx");
		File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse();
		File.Exists(Path.Combine(Tree, "TestResults", "checks-passed")).Should().BeFalse();
	}

	[Theory]
	[InlineData(true, "solution\tTree.slnx")]
	[InlineData(false, "solution\t-")]
	public async Task List_OldLeftovers_KeepsThemAndMakesNoRunFolder(bool solution, string first)
	{
		// Arrange
		await SetUpAsync(null, Fast, Slow);
		if (!solution)
		{
			File.Delete(Path.Combine(Tree, "Tree.slnx"));
		}

		string[] files = await OldLeftoversAsync();

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--list", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		output.Split('\n')[0].Should().Be(first);
		Directory.EnumerateFileSystemEntries(Temporary).Should().HaveCount(files.Length);
		foreach (string file in files)
		{
			File.Exists(file).Should().BeTrue(file);
			(await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Should().Be("kept");
		}
	}

	[Fact]
	public async Task Docs_OldLeftovers_AreRemoved()
	{
		// Arrange
		await SetUpAsync(null, Fast);
		await OldLeftoversAsync();

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--docs", "--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse();
		Directory.EnumerateFileSystemEntries(Temporary).Should().BeEmpty();
	}

	[Theory]
	[InlineData("pass", 0)]
	[InlineData("fail", 1)]
	public async Task Checks_RunFolderCannotBeRemoved_WarnsOnceAndKeepsTheExitCode(string behaviour, int expected)
	{
		// Arrange
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root removes a folder without write permission too.");
		await SetUpAsync(null, Fast);
		await BehaveAsync("Domain.Tests.Unit", behaviour);
		await BehaveAsync("Domain.Tests.Unit.rerun", behaviour);
		await BehaveAsync("locks", "");

		try
		{
			// Act
			(int exitCode, string output, string errors) = await ChecksAsync("--in", Tree);

			// Assert
			exitCode.Should().Be(expected, output + errors);
			string folder = (await GivenAsync())[0].Folder;
			errors.Split('\n').Where(line => line.Contains("warning", StringComparison.Ordinal)).Should().Equal(
				$"checks.sh: warning: couldn't remove {folder}, the test runs' temporary folder; the checks' result stands");
			(output + errors).Should().NotContain(Path.Combine(folder, "locked"));
		}
		finally
		{
			foreach (string locked in Directory.GetDirectories(Temporary, "locked", SearchOption.AllDirectories))
			{
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	[Theory]
	[InlineData(Fast)]
	[InlineData(Slow)]
	public async Task Checks_InterruptedDuringARerun_WarnsOnItsOwnStderr(string project)
	{
		// Arrange: the rerun's output goes to its log, and the run folder can't be removed.
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root removes a folder without write permission too.");
		string name = Path.GetFileNameWithoutExtension(project);
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 60 } }""", project);
		await BehaveAsync(name, "fail");
		await BehaveAsync($"{name}.rerun", "hang-makes-a-folder");
		await BehaveAsync("locks", "");

		try
		{
			// Act
			using Process checks = Start("bash", [Path.Combine(Copy, "factory", "checks.sh"), "--merge", "--in", Tree]);
			await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "hanging")));
			(int signalled, string signalOutput, string signalErrors) =
				await RunAsync(Tree, "kill", ["-TERM", checks.Id.ToString(CultureInfo.InvariantCulture)]);
			(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

			// Assert
			signalled.Should().Be(0, signalOutput + signalErrors);
			exitCode.Should().NotBe(0, output + errors);
			string[] calls = await File.ReadAllLinesAsync(
				Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
			calls.Should().Equal($"test {name}", $"test {name}.rerun");
			string folder = (await GivenAsync())[0].Folder;
			errors.Split('\n').Where(line => line.Contains("warning", StringComparison.Ordinal)).Should().Equal(
				$"checks.sh: warning: couldn't remove {folder}, the test runs' temporary folder; the checks' result stands");
			output.Split('\n').Should().ContainSingle(line => line.StartsWith("Summary: ", StringComparison.Ordinal));
		}
		finally
		{
			foreach (string locked in Directory.GetDirectories(Temporary, "locked", SearchOption.AllDirectories))
			{
				File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}
		}
	}

	[Theory]
	[InlineData("TERM", Fast, "Domain.Tests.Unit")]
	[InlineData("TERM", Slow, "AppHost.Tests.Integration")]
	[InlineData("TERM", Fast, "Domain.Tests.Unit.rerun")]
	[InlineData("TERM", Slow, "AppHost.Tests.Integration.rerun")]
	[InlineData("INT", Fast, "Domain.Tests.Unit")]
	[InlineData("HUP", Fast, "Domain.Tests.Unit")]
	[InlineData("TERM", Fast, "build")]
	public async Task Checks_InterruptedDuringAStep_RecordsTheStepAsFailed(string signal, string project, string hangs)
	{
		// Arrange: env undoes a signal the tests were started ignoring, which bash couldn't handle.
		string name = Path.GetFileNameWithoutExtension(project);
		string step = hangs == "build" ? "dotnet build" : $"dotnet test {name}";
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 60 } }""", project);
		await BehaveAsync(name, "fail");
		await BehaveAsync(hangs, "hang-until-told");
		using Process checks = Start(
			"env",
			[
				"--default-signal=TERM,INT,HUP", "bash", Path.Combine(Copy, "factory", "checks.sh"), "--merge", "--in", Tree,
			]);
		await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "hanging")));

		// Act
		(int signalled, string signalOutput, string signalErrors) =
			await RunAsync(Tree, "kill", [$"-{signal}", checks.Id.ToString(CultureInfo.InvariantCulture)]);
		await BehaveAsync("go-on", "");
		(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

		// Assert
		signalled.Should().Be(0, signalOutput + signalErrors);
		exitCode.Should().NotBe(0, output + errors);
		string[] lines = await File.ReadAllLinesAsync(
			Path.Combine(Tree, "TestResults", "steps.tsv"), TestContext.Current.CancellationToken);
		(string Outcome, string Name)[] steps =
			[.. lines.Select(line => line.Split('\t')).Select(parts => (parts[0], parts[^1]))];
		steps.TakeLast(2).Should().Equal(("failed", step), ("notrun", $"The checks after {step}"));
		steps.Should().NotContain(("passed", step));
		File.Exists(Path.Combine(Tree, "TestResults", "checks-passed")).Should().BeFalse();
	}

	[Fact]
	public async Task Checks_InterruptedBeforeTheRunHasItsGroup_StopsTheRun()
	{
		// Arrange: a setsid that never makes the test run's session, as if the interrupt came right before it did. The
		// builds' it makes.
		await SetUpAsync(null, Fast);
		await ExecutableAsync(
			"setsid",
			"""
			#!/usr/bin/env bash
			if [[ "$1 $2" == "dotnet build" ]]; then
				real="$(PATH="${PATH#*:}" && command -v setsid)"
				exec "$real" "$@"
			fi
			: >"$(dirname "$0")/hanging"
			exec sleep 300

			""");
		using Process checks = Start("bash", [Path.Combine(Copy, "factory", "checks.sh"), "--in", Tree]);
		await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "hanging")));

		// Act
		(int signalled, string signalOutput, string signalErrors) =
			await RunAsync(Tree, "kill", ["-TERM", checks.Id.ToString(CultureInfo.InvariantCulture)]);
		(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

		// Assert: it ended at all, since a run left behind would hold the output open.
		signalled.Should().Be(0, signalOutput + signalErrors);
		exitCode.Should().NotBe(0, output + errors);
		errors.Should().NotContain("kill:", "a group that isn't there is no error to show");
		(await BuildsAsync()).Select(build => build.Target).Should().Equal("Tree.slnx");
		Directory.EnumerateFileSystemEntries(Temporary, "workshop-run.*").Should().BeEmpty();
	}

	[Theory]
	[InlineData(Fast, "read")]
	[InlineData(Slow, "read")]
	[InlineData(Fast, "settings")]
	[InlineData(Slow, "settings")]
	[InlineData(Fast, "prompt")]
	[InlineData(Slow, "prompt")]
	public async Task Checks_TestsUseTheTerminal_RunsThemToTheirEnd(string project, string use)
	{
		// Arrange: script gives checks.sh a terminal of its own that nobody answers, where stty tostop stops a background
		// group that writes, too. env undoes an INT or QUIT the tests were started ignoring.
		string name = Path.GetFileNameWithoutExtension(project);
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 20 } }""", project);
		await BehaveAsync(name, "fail");
		await BehaveAsync("terminal", use);
		string checks = Path.Combine(Copy, "factory", "checks.sh");
		string command = $"stty tostop && env --default-signal=INT,QUIT bash '{checks}' --merge --in '{Tree}'";

		// Act
		(int exitCode, string output, string errors) = await RunAsync(Tree, "script", ["-qec", command, "/dev/null"]);

		// Assert: the first run's line reaches the terminal, and a passing rerun's stays in its log.
		exitCode.Should().Be(0, output + errors);
		output.Split('\n').Select(line => line.TrimEnd('\r'))
			.Where(line => line.EndsWith(" prints", StringComparison.Ordinal))
			.Should().Equal($"{name} prints");
		string[] asked = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "asked"), TestContext.Current.CancellationToken);
		asked.Should().Equal($"{name} refused", $"{name}.rerun refused");
	}

	// Each way a caller turns job control on: bash -m, which a null setting stands for, and the two variables bash reads
	// as it starts.
	[Theory]
	[InlineData(Fast, null)]
	[InlineData(Slow, null)]
	[InlineData(Fast, "SHELLOPTS=monitor")]
	[InlineData(Slow, "SHELLOPTS=monitor")]
	[InlineData(Fast, "BASH_ENV=turns-on-job-control")]
	[InlineData(Slow, "BASH_ENV=turns-on-job-control")]
	public async Task Checks_CallerTurnedJobControlOn_FailsWithTheTests(string project, string? setting)
	{
		// Arrange
		string name = Path.GetFileNameWithoutExtension(project);
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 60 } }""", project);
		await BehaveAsync(name, "fail");
		await BehaveAsync($"{name}.rerun", "fail");
		await File.WriteAllTextAsync(
			Path.Combine(Tree, "turns-on-job-control"), "set -m\n", TestContext.Current.CancellationToken);
		string checks = Path.Combine(Copy, "factory", "checks.sh");

		// Act: without a terminal, bash turns -m off again, so script gives it one.
		(int exitCode, string output, string errors) = setting is null
			? await RunAsync(
				Tree, "script", ["-qec", $"bash -m '{checks}' --merge --in '{Tree}'", "/dev/null"])
			: await RunAsync(Tree, "env", [setting, "bash", checks, "--merge", "--in", Tree]);

		// Assert
		exitCode.Should().Be(1, output + errors);
		(output + errors).Split('\n').Select(line => line.TrimEnd('\r'))
			.Should().Contain($"checks.sh: {name}'s failed tests failed again");
		string[] calls = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "calls"), TestContext.Current.CancellationToken);
		calls.Should().Equal($"test {name}", $"test {name}.rerun");
	}

	// The same three ways, where a build fails and everything after it would pass.
	[Theory]
	[InlineData(null)]
	[InlineData("SHELLOPTS=monitor")]
	[InlineData("BASH_ENV=turns-on-job-control")]
	public async Task Checks_CallerTurnedJobControlOn_FailsWithTheBuild(string? setting)
	{
		// Arrange
		await SetUpAsync(null, Fast);
		await ScriptsAsync();
		await BehaveAsync("build", "fail");
		await File.WriteAllTextAsync(
			Path.Combine(Tree, "turns-on-job-control"), "set -m\n", TestContext.Current.CancellationToken);
		string checks = Path.Combine(Copy, "factory", "checks.sh");

		// Act: without a terminal, bash turns -m off again, so script gives it one.
		(int exitCode, string output, string errors) = setting is null
			? await RunAsync(Tree, "script", ["-qec", $"bash -m '{checks}' --in '{Tree}'", "/dev/null"])
			: await RunAsync(Tree, "env", [setting, "bash", checks, "--in", Tree]);

		// Assert
		exitCode.Should().NotBe(0, output + errors);
		(await BuildsAsync()).Select(build => build.Target).Should().Equal("Tree.slnx");
		File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse();
		File.Exists(Path.Combine(Tree, "TestResults", "checks-passed")).Should().BeFalse();
		Directory.EnumerateFileSystemEntries(Temporary).Should().BeEmpty();
	}

	[Fact]
	public async Task Checks_NoSetsid_FailsNamingItBeforeTheBuild()
	{
		// Arrange
		await SetUpAsync(null, Fast);

		// Act
		(int exitCode, string output, string errors) = await ChecksWithoutSetsidAsync();

		// Assert
		exitCode.Should().Be(1, output + errors);
		errors.Split('\n').Should().Contain("checks.sh: missing tool: setsid");
		output.Should().NotContain("==> dotnet build");
	}

	[Fact]
	public async Task Checks_NoSetsidAndNoTestsToRun_Passes()
	{
		// Arrange: a slow project, which a run without --merge skips.
		await SetUpAsync(null, Slow);

		// Act
		(int exitCode, string output, string errors) = await ChecksWithoutSetsidAsync();

		// Assert
		exitCode.Should().Be(0, output + errors);
		(output + errors).Should().NotContain("missing tool");
		output.Should().Contain("==> dotnet build");
		File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse();
		(await BuildsAsync()).Select(build => build.Target).Should().Equal("Tree.slnx");
		Directory.EnumerateFileSystemEntries(Temporary).Should().BeEmpty();
	}

	[Theory]
	[InlineData("build", 1)]
	[InlineData("build.first.cs", 2)]
	public async Task Checks_NoSetsidAndABuildFails_FailsTheRun(string build, int builds)
	{
		// Arrange: a slow project, which a run without --merge skips.
		await SetUpAsync(null, Slow);
		await ScriptsAsync();
		await BehaveAsync(build, "fail");

		// Act
		(int exitCode, string output, string errors) = await ChecksWithoutSetsidAsync();

		// Assert
		exitCode.Should().NotBe(0, output + errors);
		string[] all = ["Tree.slnx", "factory/bin/first.cs", "factory/bin/second.cs"];
		(await BuildsAsync()).Select(each => each.Target).Should().Equal(all.Take(builds));
		File.Exists(Path.Combine(Tree, "TestResults", "checks-passed")).Should().BeFalse();
		(output + errors).Should().NotContain("missing tool");
		Directory.EnumerateFileSystemEntries(Temporary).Should().BeEmpty();
	}

	[Theory]
	[InlineData("hang-alone")]
	[InlineData("hang-alone-ignores-term")]
	public async Task Checks_NoSetsidAndInterruptedDuringABuild_StopsTheBuild(string hang)
	{
		// Arrange: a slow project, which a run without --merge skips. env undoes a signal the tests were started
		// ignoring, which bash couldn't handle.
		await SetUpAsync(null, Slow);
		await BehaveAsync("build", hang);
		using Process checks = Start("env", ["--default-signal=TERM", .. WithoutSetsid()]);
		try
		{
			await UntilAsync(() => File.Exists(Path.Combine(FakeBin, "hanging")));

			// Act
			(int signalled, string signalOutput, string signalErrors) =
				await RunAsync(Tree, "kill", ["-TERM", checks.Id.ToString(CultureInfo.InvariantCulture)]);
			(int exitCode, string output, string errors) = await FinishAsync(checks, "checks.sh");

			// Assert
			signalled.Should().Be(0, signalOutput + signalErrors);
			(await BuildStillHangsAsync()).Should().BeFalse("the run stops its build before it ends");
			exitCode.Should().NotBe(0, output + errors);
			(await BuildsAsync()).Select(build => build.Target).Should().Equal("Tree.slnx");
			(output + errors).Should().NotContain("missing tool");
			Directory.EnumerateFileSystemEntries(Temporary).Should().BeEmpty();
		}
		finally
		{
			if (await BuildStillHangsAsync())
			{
				await RunAsync(Tree, "kill", ["-KILL", await BuildProcessAsync()]);
			}
		}
	}

	[Fact]
	public async Task Checks_CallersVariablesNamedAsItsOwn_TouchesNothingTheyName()
	{
		// Arrange: a run that ends before it has a build or a test run, with the caller's own folders and processes in the
		// variables the checks' exit reads.
		await SetUpAsync(null, Fast);
		string folder = Path.Combine(_scratch.Path, "callers");
		Directory.CreateDirectory(folder);
		string buildFolder = Path.Combine(_scratch.Path, "callers-build");
		Directory.CreateDirectory(buildFolder);
		using Process first = Start("sleep", ["300"]);
		using Process second = Start("sleep", ["300"]);
		try
		{
			// Act
			(int exitCode, string output, string errors) = await RunAsync(
				Tree,
				"env",
				[
					$"run_folder={folder}",
					$"build_folder={buildFolder}",
					$"test_group={first.Id.ToString(CultureInfo.InvariantCulture)}",
					$"limited_watchdog={second.Id.ToString(CultureInfo.InvariantCulture)}",
					"bash", Path.Combine(Copy, "factory", "checks.sh"), "--docs", "--in", Tree,
				]);

			// Assert
			exitCode.Should().Be(0, output + errors);
			errors.Should().NotContain("stop_group", "there's no test run to stop");
			Directory.Exists(folder).Should().BeTrue();
			Directory.Exists(buildFolder).Should().BeTrue();
			// A process that was signalled is seen to end a moment later.
			await Task.Delay(500, TestContext.Current.CancellationToken);
			first.HasExited.Should().BeFalse("test_group is the checks' own");
			second.HasExited.Should().BeFalse("limited_watchdog is the checks' own");
		}
		finally
		{
			first.Kill();
			second.Kill();
		}
	}

	// Once a test run has ended, its number can be another process's, so nothing may signal it: the only signal is the
	// one that ends a slow run's watchdog.
	[Theory]
	[InlineData(Fast, 0)]
	[InlineData(Slow, 1)]
	public async Task Checks_TestRunHasEnded_SignalsItNoMore(string project, int signals)
	{
		// Arrange: kill is bash's own, so a function that bash reads as it starts records the calls.
		await SetUpAsync("""{ "checks": { "slowTestTimeoutSeconds": 60 } }""", project);
		string signalled = Path.Combine(FakeBin, "signalled");
		string records = Path.Combine(FakeBin, "records-kill");
		await File.WriteAllTextAsync(signalled, "", TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			records,
			$"kill() {{ echo \"$*\" >>'{signalled}'; builtin kill \"$@\"; }}\n",
			TestContext.Current.CancellationToken);

		// Act
		(int exitCode, string output, string errors) = await RunAsync(
			Tree,
			"env",
			[$"BASH_ENV={records}", "bash", Path.Combine(Copy, "factory", "checks.sh"), "--merge", "--in", Tree]);

		// Assert: a call without an option is the watchdog's, which stops its own sleep.
		exitCode.Should().Be(0, output + errors);
		errors.Should().BeEmpty("the checks passed, with nothing to say");
		string[] calls = await File.ReadAllLinesAsync(signalled, TestContext.Current.CancellationToken);
		string[] sent = [.. calls.Where(call => call.StartsWith('-', StringComparison.Ordinal))];
		sent.Should().HaveCount(signals).And.OnlyContain(call => Regex.IsMatch(call, "^-TERM [0-9]+$"));
	}

	// The same for a build, whose run here ends with no test run after it, so there's nothing at all to signal.
	[Theory]
	[InlineData(true, null)]
	[InlineData(false, null)]
	[InlineData(true, "format")]
	[InlineData(true, "build")]
	public async Task Checks_BuildHasEnded_SignalsItNoMore(bool setsid, string? fails)
	{
		// Arrange: a kill that records its calls, as above, and each script that got it. The slow project's tests don't
		// run without --merge.
		await SetUpAsync(null, Slow);
		if (fails is not null)
		{
			await BehaveAsync(fails, "fail");
		}

		string signalled = Path.Combine(FakeBin, "signalled");
		string replaced = Path.Combine(FakeBin, "kill-replaced");
		string records = Path.Combine(FakeBin, "records-kill");
		await File.WriteAllTextAsync(
			records,
			$"kill() {{ echo \"$*\" >>'{signalled}'; builtin kill \"$@\"; }}\necho \"$0\" >>'{replaced}'\n",
			TestContext.Current.CancellationToken);

		// Act
		(int exitCode, string output, string errors) = setsid
			? await ChecksAtHomeAsync($"BASH_ENV={records}")
			: await ChecksWithoutSetsidAsync($"BASH_ENV={records}");

		// Assert
		(exitCode == 0).Should().Be(fails is null, output + errors);
		(await BuildsAsync()).Select(build => build.Target).Should().Equal("Tree.slnx");
		File.Exists(Path.Combine(FakeBin, "calls")).Should().BeFalse();
		string[] scripts = await File.ReadAllLinesAsync(replaced, TestContext.Current.CancellationToken);
		scripts.Should().Contain(Path.Combine(Copy, "factory", "checks.sh"));
		File.Exists(signalled).Should().BeFalse("nothing is signalled once the build has ended");
	}

	[Fact]
	public async Task Checks_OldLeftover_IsGoneBeforeTheFirstTestRun()
	{
		// Arrange: a find that takes 3 seconds over the caller's folder, so a sweep nothing waits for comes too late.
		await SetUpAsync(null, Fast);
		await ExecutableAsync(
			"find",
			"""
			#!/usr/bin/env bash
			for arg in "$@"; do
				[[ "${arg%/}" == "$TMPDIR" ]] && sleep 3
			done
			PATH="${PATH#*:}"
			exec find "$@"

			""");
		foreach ((string name, int minutes) in new[] { ("CodeCoverage.old", 125), ("CodeCoverage.young", 0) })
		{
			string file = Path.Combine(Temporary, name);
			await File.WriteAllTextAsync(file, "", TestContext.Current.CancellationToken);
			File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-minutes));
		}

		// Act
		(int exitCode, string output, string errors) = await ChecksAsync("--in", Tree);

		// Assert
		exitCode.Should().Be(0, output + errors);
		string[] held = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "coverage"), TestContext.Current.CancellationToken);
		held.Should().Equal("CodeCoverage.young");
	}

	// The checks without --merge, on a PATH with every program of this computer's but setsid, and with the environment
	// variables given.
	private Task<(int ExitCode, string Output, string Errors)> ChecksWithoutSetsidAsync(params string[] variables)
	{
		return RunAsync(Tree, "env", WithoutSetsid(variables));
	}

	// What env is given to start those checks. It makes the PATH's folder, so a test asks for it once.
	private string[] WithoutSetsid(params string[] variables)
	{
		string programs = Path.Combine(_scratch.Path, "programs");
		Directory.CreateDirectory(programs);
		foreach (string program in Environment.GetEnvironmentVariable("PATH")!.Split(':')
			.Where(Directory.Exists).SelectMany(Directory.EnumerateFiles).DistinctBy(Path.GetFileName)
			.Where(program => Path.GetFileName(program) != "setsid"))
		{
			File.CreateSymbolicLink(Path.Combine(programs, Path.GetFileName(program)), program);
		}

		string checks = Path.Combine(Copy, "factory", "checks.sh");
		return [$"PATH={FakeBin}:{programs}", .. variables, "bash", checks, "--in", Tree];
	}

	// The process ID of the fake build that hangs alone.
	private async Task<string> BuildProcessAsync()
	{
		return (await File.ReadAllTextAsync(
			Path.Combine(FakeBin, "build-process"), TestContext.Current.CancellationToken)).Trim();
	}

	// Whether that build is still there. Its number can be another process's once it ended, so its command counts too.
	private async Task<bool> BuildStillHangsAsync()
	{
		return File.Exists(Path.Combine(FakeBin, "hanging"))
			&& (await RunAsync(Tree, "ps", ["-o", "args=", "-p", await BuildProcessAsync()])).Output.Trim() == "sleep 287";
	}

	// An rm that, the first time it's to remove the builds' folder, sends TERM to checks.sh and removes nothing. Every
	// other call goes to the real one.
	private Task RemovalInterruptsAsync()
	{
		return ExecutableAsync(
			"rm",
			"""
			#!/usr/bin/env bash
			fake="$(dirname "$0")"
			built_in="$(head -n 1 "$fake/builds" 2>/dev/null | cut -f 2)"
			if [[ -n "$built_in" && "${*: -1}" == "$built_in" && ! -f "$fake/removal-interrupted" ]]; then
				: >"$fake/removal-interrupted"
				kill -TERM "$PPID"
				exit 1
			fi
			PATH="${PATH#*:}"
			exec rm "$@"

			""");
	}

	// The copy of checks.sh with its config (none when null), the tree with its .slnx and projects, and the fakes.
	private async Task SetUpAsync(string? config, params string[] projects)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		Directory.CreateDirectory(Path.Combine(Copy, "factory"));
		File.Copy(Path.Combine(FindCopy(), "factory", "checks.sh"), Path.Combine(Copy, "factory", "checks.sh"));
		if (config is not null)
		{
			await File.WriteAllTextAsync(Path.Combine(Copy, "factory", "config.json"), config, cancellationToken);
		}

		Directory.CreateDirectory(Temporary);
		Directory.CreateDirectory(Tree);
		(int initialised, string initOutput, string initErrors) = await RunAsync(Tree, "git", ["init", "-q", "-b", "main"]);
		initialised.Should().Be(0, initOutput + initErrors);
		await File.WriteAllTextAsync(Path.Combine(Tree, "Tree.slnx"), "<Solution />\n", cancellationToken);
		foreach (string project in projects)
		{
			string full = Path.Combine(Tree, project);
			Directory.CreateDirectory(Path.GetDirectoryName(full)!);
			string reference = project == Slow ? "<PackageReference Include=\"Aspire.Hosting.Testing\" />" : "";
			await File.WriteAllTextAsync(
				full, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{reference}</ItemGroup></Project>\n", cancellationToken);
		}

		Directory.CreateDirectory(FakeBin);
		await File.WriteAllTextAsync(
			Path.Combine(FakeBin, "projects"), string.Join('\n', projects) + "\n", cancellationToken);
		await ExecutableAsync("dotnet", FakeDotnet + "\n");
		await ExecutableAsync("docker", "#!/usr/bin/env bash\nexit 0\n");
	}

	// One leftover of each name the sweep removes, last changed 2 hours and 5 minutes ago. Returns the file each one is
	// or holds.
	private async Task<string[]> OldLeftoversAsync()
	{
		string[] folders =
		[
			Path.Combine(Temporary, "workshop-tests-0123456789abcdef0123456789abcdef"),
			Path.Combine(Temporary, "workshop-run.abc"),
		];
		string coverage = Path.Combine(Temporary, "CodeCoverage.abc");
		string[] files = [coverage, .. folders.Select(folder => Path.Combine(folder, "file"))];
		foreach (string file in files)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllTextAsync(file, "kept", TestContext.Current.CancellationToken);
		}

		DateTime old = DateTime.UtcNow.AddMinutes(-125);
		File.SetLastWriteTimeUtc(coverage, old);
		foreach (string folder in folders)
		{
			Directory.SetLastWriteTimeUtc(folder, old);
		}

		return files;
	}

	// Each fake test run's TMPDIR and what that folder held as the run started, in order.
	private async Task<(string Folder, string Held)[]> GivenAsync()
	{
		string[] lines = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "temporary"), TestContext.Current.CancellationToken);
		return [.. lines.Select(line => line.Split('\t')).Select(parts => (parts[0], parts[1]))];
	}

	// Two scripts in the tree's factory/bin, and any more given, which checks.sh builds one by one.
	private async Task ScriptsAsync(params string[] more)
	{
		string folder = Path.Combine(Tree, "factory", "bin");
		Directory.CreateDirectory(folder);
		string[] names = ["first.cs", "second.cs", .. more];
		foreach (string name in names)
		{
			await File.WriteAllTextAsync(Path.Combine(folder, name), "", TestContext.Current.CancellationToken);
		}
	}

	// What each fake build built, its TMPDIR, and that folder's mode and what it held as the build started, in order.
	private async Task<(string Target, string Folder, string Mode, string Held)[]> BuildsAsync()
	{
		string[] lines = await File.ReadAllLinesAsync(
			Path.Combine(FakeBin, "builds"), TestContext.Current.CancellationToken);
		return [.. lines.Select(line => line.Split('\t')).Select(parts => (parts[0], parts[1], parts[2], parts[3]))];
	}

	// Each argument that fake build number got after build, in order.
	private async Task<string[]> ArgumentsAsync(int number)
	{
		string arguments = await File.ReadAllTextAsync(
			Path.Combine(FakeBin, $"arguments-{number}"), TestContext.Current.CancellationToken);
		return arguments.Split('\0')[..^1];
	}

	private Task BehaveAsync(string name, string behaviour)
	{
		return File.WriteAllTextAsync(Path.Combine(FakeBin, name), behaviour, TestContext.Current.CancellationToken);
	}

	private async Task ExecutableAsync(string name, string text)
	{
		string path = Path.Combine(FakeBin, name);
		await File.WriteAllTextAsync(path, text.ReplaceLineEndings("\n"), TestContext.Current.CancellationToken);
		File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
	}

	private Task<(int ExitCode, string Output, string Errors)> ChecksAsync(params string[] args)
	{
		return RunAsync(Tree, "bash", [Path.Combine(Copy, "factory", "checks.sh"), .. args]);
	}

	// The checks with a home folder of their own, so the run's own folder goes into its .cache, and with the environment
	// variables given.
	private Task<(int ExitCode, string Output, string Errors)> ChecksAtHomeAsync(params string[] variables)
	{
		return RunAsync(
			Tree,
			"env",
			[$"HOME={Home}", .. variables, "bash", Path.Combine(Copy, "factory", "checks.sh"), "--in", Tree]);
	}

	// The line --list prints right after its restore line.
	private static string LineAfterRestore(string output)
	{
		string[] lines = output.Split('\n');
		int restore = Array.FindIndex(lines, line => line.StartsWith("restore\t", StringComparison.Ordinal));
		restore.Should().BeGreaterThanOrEqualTo(0, output);
		return restore + 1 < lines.Length ? lines[restore + 1] : "";
	}

	// Checks a condition every 100 ms, failing after 30 seconds.
	private static async Task UntilAsync(Func<bool> condition)
	{
		await UntilAsync(() => Task.FromResult(condition()));
	}

	private static async Task UntilAsync(Func<Task<bool>> condition)
	{
		for (int tries = 0; tries < 300; tries++)
		{
			if (await condition())
			{
				return;
			}

			await Task.Delay(100, TestContext.Current.CancellationToken);
		}

		throw new TimeoutException("The condition didn't hold within 30 seconds.");
	}

	private async Task<(int ExitCode, string Output, string Errors)> RunAsync(
		string folder, string program, string[] args)
	{
		using Process process = Start(program, args, folder);
		return await FinishAsync(process, $"{program} {string.Join(' ', args)}");
	}

	private Process Start(string program, string[] args, string? folder = null)
	{
		ProcessStartInfo start = new(program)
		{
			WorkingDirectory = folder ?? Tree,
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
		start.Environment["GITHUB_ACTIONS"] = null;
		start.Environment["TMPDIR"] = Temporary;
		start.Environment["PATH"] = $"{FakeBin}:{Environment.GetEnvironmentVariable("PATH")}";
		return Process.Start(start) ?? throw new InvalidOperationException($"{program} didn't start.");
	}

	// Waits at most 60 seconds for the run to exit and close its output, then kills what's left of it and fails, so a
	// limit that leaves a process holding the output open fails the test instead of hanging it.
	private static async Task<(int ExitCode, string Output, string Errors)> FinishAsync(Process process, string what)
	{
		using CancellationTokenSource bound = CancellationTokenSource.CreateLinkedTokenSource(
			TestContext.Current.CancellationToken);
		bound.CancelAfter(TimeSpan.FromSeconds(60));
		try
		{
			Task<string> stdout = process.StandardOutput.ReadToEndAsync(bound.Token);
			Task<string> stderr = process.StandardError.ReadToEndAsync(bound.Token);
			await process.WaitForExitAsync(bound.Token);
			return (process.ExitCode, await stdout, await stderr);
		}
		catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException($"{what} didn't exit and close its output in 60 seconds.");
		}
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
}
