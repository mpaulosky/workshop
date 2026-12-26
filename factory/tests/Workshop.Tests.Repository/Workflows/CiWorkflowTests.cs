// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CiWorkflowTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Workshop.Tests.Repository.Workflows;

// .github/workflows/ci.yml, read as text: the project has no YAML parser. `Checks` is the check main's ruleset asks
// for, so these tests hold it to every job and step it stands for, and run its scripts with stand-ins for what they
// call. Two are about tests/apply.test.sh, whose log must say which part it was in when the step's limit stops it.
public sealed partial class CiWorkflowTests
{
	private const string Escape = "\u001b";

	// How a test program's summary line starts when its output goes to a pipe.
	private const string Color = Escape + "[0m" + Escape + "[37m";

	private const string Passes =
		Color + "   One.Tests  Total: 480, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0, Time: 4.003s\n";

	private const string PassesTen =
		Color + "   One.Tests  Total: 10, Errors: 0, Failed: 0, Skipped: 0, Not Run: 0, Time: 4.003s\n";

	private const string OneFailed =
		Color + "   One.Tests  Total: 480, Errors: 0, Failed: 1, Skipped: 0, Not Run: 0, Time: 4.003s\n";

	private const string NoTestRanPlain = "   One.Tests  Total: 0\n";

	private const string NoTestRan = Color + NoTestRanPlain;

	private const string NoTestRanWithReset = Color + "   One.Tests  Total: 0" + Escape + "[0m\n";

	private const string NoSummary = "  Finished:    One.Tests\n";

	// What the program writes after its summary's line, with no line end of its own.
	private const string Resets = Escape + "[0m" + Escape + "[0m";

	private const string LongRunning = "    [One.Tests] [Long Running Test] 'One.Tests.Probe', Elapsed: 00:02:00";

	private const string FastProject = "tests/Fast.Tests/Fast.Tests.csproj";

	private const string SlowProject = "tests/Slow.Tests/Slow.Tests.csproj";

	// What the stand-in `factory/checks.sh --list` prints, in the real one's form.
	private const string NoProjectList = "solution\tDemo.slnx\nrestore\tlocked\nslowTestTimeout\t1800\n";

	private const string OneProjectList = NoProjectList + "fast\t-\t" + FastProject + "\n";

	private const string WholeList = OneProjectList + "slow\tdocker\t" + SlowProject + "\n";

	// The stand-in dotnet: it appends each call to calls.log beside it, every argument followed by a unit separator, and
	// fails any command but `run`. What it prints and its exit code are in <project>.out and <project>.exit. With a
	// <project>.wait, it then waits for the file `release` before it prints that one too.
	private const string StandInDotnet = """
		#!/usr/bin/env bash
		here="$(dirname "$0")"
		{
			printf '%s\037' "$@"
			echo
		} >>"$here/calls.log"
		[[ "$1" == run ]] || exit 1
		project=""
		while (($# > 0)); do
			if [[ "$1" == --project ]]; then project="$(basename "$2" .csproj)"; fi
			shift
		done
		[[ -e "$here/$project.exit" ]] || exit 1
		cat "$here/$project.out"
		if [[ -e "$here/$project.wait" ]]; then
			until [[ -e "$here/release" ]]; do sleep 0.05; done
			cat "$here/$project.wait"
		fi
		exit "$(cat "$here/$project.exit")"
		""";

	// The options a step's script runs under: Actions' own with `shell: bash`, and the fewer ones it may use without a
	// `shell` key, so no script may count on pipefail being set for it.
	private static readonly string[][] Shells = [["-e"], ["--noprofile", "--norc", "-eo", "pipefail"]];

	// Every check step, its job, and each command it runs.
	private static readonly (string Step, string Job, string Command)[] CheckSteps =
	[
		("Build", "build", "dotnet build Workshop.slnx --no-restore"),
		("Check format", "build", "dotnet format Workshop.slnx --verify-no-changes --no-restore"),
		("Test", "build", "list=\"$(factory/checks.sh --list)\""),
		("Lint Markdown", "build",
			"git ls-files -z '*.md' ':!docs/blogs/**' | xargs -0 pnpm dlx markdownlint-cli2@0.24.2"),
		("Lint shell scripts", "build", "git ls-files -z '*.sh' .github/hooks | xargs -0 shellcheck"),
		("Lint shell scripts", "build", "git ls-files -z '*.sh' .github/hooks | xargs -0 shfmt -d"),
		("Test apply.sh", "apply", "tests/apply.test.sh --full"),
		("Test the release cadence", "build", "tests/release.test.sh"),
		("Test the personal install", "build", "tests/personal.test.sh"),
	];

	// What each setup step holds, without its comments and without an action's commit id.
	private static readonly Dictionary<string, string> SetupSteps = new(StringComparer.Ordinal)
	{
		["Checkout code"] = """
			      - name: Checkout code
			        uses: actions/checkout
			        with:
			          persist-credentials: false
			""",
		["Setup .NET"] = """
			      - name: Setup .NET
			        uses: actions/setup-dotnet
			        with:
			          global-json-file: global.json
			""",
		["Cache NuGet packages"] = """
			      - name: Cache NuGet packages
			        uses: actions/cache
			        with:
			          path: ${{ github.workspace }}/.nuget/packages
			          key: ${{ runner.os }}-nuget-${{ hashFiles('**/packages.lock.json') }}
			          restore-keys: |
			            ${{ runner.os }}-nuget-
			""",
		["Restore"] = """
			      - name: Restore
			        run: dotnet restore Workshop.slnx --locked-mode
			""",
		["Setup Node.js"] = """
			      - name: Setup Node.js
			        uses: actions/setup-node
			        with:
			          node-version: "22"
			""",
		["Enable pnpm"] = """
			      - name: Enable pnpm
			        run: corepack enable pnpm
			""",
		["Install packages"] = """
			      - name: Install packages
			        run: pnpm install --frozen-lockfile
			""",
		["Install linters"] = """
			      - name: Install linters
			        run: |
			          pipx install yamllint==1.38.0
			          pipx install zizmor==1.30.1
			          mkdir -p "$RUNNER_TEMP/bin"
			          curl -sSfL -o "$RUNNER_TEMP/bin/shfmt" \
			            "https://github.com/mvdan/sh/releases/download/v${SHFMT_VERSION}/shfmt_v${SHFMT_VERSION}_linux_amd64"
			          echo "${SHFMT_SHA256}  $RUNNER_TEMP/bin/shfmt" | sha256sum -c -
			          chmod +x "$RUNNER_TEMP/bin/shfmt"
			          archive="actionlint_${ACTIONLINT_VERSION}_linux_amd64.tar.gz"
			          curl -sSfL -o "$RUNNER_TEMP/$archive" \
			            "https://github.com/rhysd/actionlint/releases/download/v${ACTIONLINT_VERSION}/${archive}"
			          echo "${ACTIONLINT_SHA256}  $RUNNER_TEMP/$archive" | sha256sum -c -
			          tar -xzf "$RUNNER_TEMP/$archive" -C "$RUNNER_TEMP/bin" actionlint
			          echo "$RUNNER_TEMP/bin" >> "$GITHUB_PATH"
			""",
	};

	[Fact]
	public void Workflow_ApplyJob_WaitsForNoOtherJob()
	{
		// Arrange
		string workflow = Workflow();

		// Act
		string apply = Job(workflow, "apply");
		string build = Job(workflow, "build");

		// Assert
		Script(Step(apply, "Test apply.sh")).Should().Equal("tests/apply.test.sh --full");
		StepNames(build).Should().NotContain("Test apply.sh");
		Flat(build).Should().NotContain("tests/apply.test.sh");
		Keys(apply, 4).Should().NotContain("needs").And.NotContain("if");
		Keys(build, 4).Should().NotContain("needs").And.NotContain("if");
	}

	// The one required check: a failure in either job, or in its own step, always shows in it.
	[Fact]
	public void Workflow_ChecksJob_NeedsBothJobsAndAlwaysRuns()
	{
		// Arrange
		string workflow = Workflow();

		// Act
		string checks = Job(workflow, "checks");
		string step = Step(checks, "Gather the checks");
		string[] names = JobNames(workflow);

		// Assert
		Lines(checks).Should().Contain("    name: Checks")
			.And.Contain("    needs: [build, apply]")
			.And.Contain("    if: always()");
		names.Should().ContainSingle(name => name == "Checks");
		StepNames(checks).Should().Equal("Gather the checks");
		Results(step).Keys.Should().BeEquivalentTo("build", "apply");
		Results(step).Values.Should().OnlyHaveUniqueItems();
		Keys(step, 8).Should().BeEquivalentTo("name", "env", "run");
		string.Join('\n', Script(step)).Should().NotContain("${{");
		foreach (string job in (string[])["build", "apply", "checks"])
		{
			Keys(Job(workflow, job), 4).Should().NotContain("continue-on-error", $"{job} may hide no failure");
		}
	}

	[Theory]
	[InlineData("success", "success", true)]
	[InlineData("failure", "success", false)]
	[InlineData("cancelled", "success", false)]
	[InlineData("skipped", "success", false)]
	[InlineData("success", "failure", false)]
	[InlineData("success", "cancelled", false)]
	[InlineData("success", "skipped", false)]
	public async Task Workflow_ChecksStep_PassesOnlyWhenEveryResultIsSuccess(string build, string apply, bool passes)
	{
		// Arrange
		string step = Step(Job(Workflow(), "checks"), "Gather the checks");
		Dictionary<string, string> variables = Results(step);
		using Scratch scratch = new();
		await scratch.WriteAsync("step.sh", string.Join('\n', Script(step)));
		ProcessStartInfo start = scratch.Bash(["--noprofile", "--norc", "-eo", "pipefail", scratch.At("step.sh")]);
		start.Environment[variables["build"]] = build;
		start.Environment[variables["apply"]] = apply;

		// Act
		Run run = await RunAsync(start);

		// Assert
		(run.ExitCode == 0).Should().Be(passes, run.All);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(3)]
	[InlineData(4)]
	[InlineData(5)]
	[InlineData(6)]
	[InlineData(7)]
	[InlineData(8)]
	public void Workflow_CheckStep_RunsOnceInItsJob(int row)
	{
		// Arrange
		string workflow = Workflow();
		(string name, string job, string command) = CheckSteps[row];

		// Act
		string step = Step(Job(workflow, job), name);
		string[] script = Script(step);

		// Assert
		Values(workflow, "name").Count(value => value.Text == name).Should().Be(1, $"{name} runs once");
		(Flat(workflow).Split(command).Length - 1).Should().Be(1, $"'{command}' runs once");
		script.Should().Contain(command);
		// Nothing but its commands, so nothing before or after one hides its failure. "Test" is run in tests of its own.
		if (name != "Test")
		{
			script.Should().Equal(CheckSteps.Where(check => check.Step == name).Select(check => check.Command));
		}

		// No `if`, no `continue-on-error`, and no `shell` that would drop -e.
		Keys(step, 8).Should().BeSubsetOf(["name", "timeout-minutes", "run"]);
	}

	[Theory]
	[InlineData(
		"build",
		"Checkout code, Setup .NET, Cache NuGet packages, Restore, Build, Check format, Setup Node.js, Enable pnpm, "
		+ "Install packages, Install linters, Test, Lint Markdown, Lint shell scripts, Test the release cadence, "
		+ "Test the personal install")]
	[InlineData(
		"apply",
		"Checkout code, Setup .NET, Cache NuGet packages, Restore, Setup Node.js, Enable pnpm, Install linters, "
		+ "Test apply.sh")]
	public void Workflow_Jobs_SetUpOnlyWhatTheyNeed(string job, string steps)
	{
		ArgumentNullException.ThrowIfNull(steps);

		// Arrange
		string workflow = Workflow();

		// Act
		string[] names = StepNames(Job(workflow, job));

		// Assert
		names.Should().Equal(steps.Split(", "));
	}

	[Theory]
	[InlineData("build", "15")]
	[InlineData("apply", "25")]
	[InlineData("checks", "5")]
	public void Workflow_Job_HasItsTimeLimit(string job, string minutes)
	{
		// Arrange
		string workflow = Workflow();

		// Act
		string[] limits = [.. Lines(Job(workflow, job))
			.Where(line => line.StartsWith("    timeout-minutes:", StringComparison.Ordinal))];

		// Assert
		limits.Should().Equal($"    timeout-minutes: {minutes}");
	}

	[Theory]
	[InlineData("build", "Test", "10")]
	[InlineData("apply", "Test apply.sh", "20")]
	public void Workflow_TestStep_HasItsTimeLimit(string job, string name, string minutes)
	{
		// Arrange
		string workflow = Workflow();

		// Act
		string[] limits = [.. Lines(Step(Job(workflow, job), name))
			.Where(line => line.StartsWith("        timeout-minutes:", StringComparison.Ordinal))];

		// Assert
		limits.Should().Equal($"        timeout-minutes: {minutes}");
	}

	[Fact]
	public async Task Workflow_TestStep_ReportsLongRunningTests()
	{
		foreach (string[] shell in Shells)
		{
			// Arrange
			using Scratch scratch = await TestStepAsync(WholeList, 0);
			await scratch.ProgramAsync(FastProject, Passes, 0);
			await scratch.ProgramAsync(SlowProject, Passes, 0);

			// Act
			Run run = await RunAsync(scratch.Step(shell));

			// Assert
			run.ExitCode.Should().Be(0, run.All);
			string calls = await File.ReadAllTextAsync(scratch.At("bin/calls.log"), TestContext.Current.CancellationToken);
			calls.Should().Be(Call(FastProject) + Call(SlowProject));
		}

		static string Call(string project) =>
			string.Concat(
				((string[])["run", "--no-launch-profile", "--project", project, "--no-build", "--", "-longRunning", "120"])
				.Select(argument => argument + "\u001f")) + "\n";
	}

	[Theory]
	[InlineData(WholeList, 0, Passes, 0, Passes, 0, true)]
	[InlineData(WholeList, 0, PassesTen, 0, Passes, 0, true)]
	[InlineData(WholeList, 0, "Total: 0\n" + Passes, 0, Passes, 0, true)]
	[InlineData(WholeList, 0, OneFailed, 1, Passes, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, OneFailed, 1, false)]
	[InlineData(WholeList, 0, Passes, 1, Passes, 0, false)]
	[InlineData(WholeList, 0, NoTestRan, 0, Passes, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, NoTestRan, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, NoTestRanPlain, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, NoTestRanWithReset, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, NoSummary, 0, false)]
	// The summary is found whatever follows it that isn't text, and whatever a test printed before it.
	[InlineData(WholeList, 0, Passes + Resets, 0, Passes + Resets, 0, true)]
	[InlineData(WholeList, 0, Passes + "\n" + Resets + "\r\n", 0, Passes, 0, true)]
	[InlineData(WholeList, 0, "\0\n" + Passes, 0, Passes, 0, true)]
	// A test's own output isn't the summary: not a count before the summary, nor one with no summary after it, though it
	// reads like one or is the last line of a program that stopped there.
	[InlineData(WholeList, 0, Passes, 0, "Total: 5\n" + NoTestRan, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, "Total: 5\n" + NoSummary, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, Passes + NoSummary, 0, false)]
	[InlineData(WholeList, 0, Passes, 0, "Total: 5\n", 0, false)]
	[InlineData(WholeList, 0, Passes, 0, "   Rows  Total: 5\n", 0, false)]
	[InlineData(WholeList, 0, Passes, 0, "Read all rows  Total: 5, Errors: 0\n", 0, false)]
	[InlineData(WholeList, 0, Passes, 0, "", 0, false)]
	[InlineData(WholeList, 1, Passes, 0, Passes, 0, false)]
	[InlineData(NoProjectList, 0, Passes, 0, Passes, 0, false)]
	public async Task Workflow_TestStep_PassesOnlyWhenEveryProjectRanTestsAndNoneFailed(
		string list,
		int listExit,
		string first,
		int firstExit,
		string second,
		int secondExit,
		bool passes)
	{
		foreach (string[] shell in Shells)
		{
			// Arrange
			using Scratch scratch = await TestStepAsync(list, listExit);
			await scratch.ProgramAsync(FastProject, first, firstExit);
			await scratch.ProgramAsync(SlowProject, second, secondExit);

			// Act
			Run run = await RunAsync(scratch.Step(shell));

			// Assert
			(run.ExitCode == 0).Should().Be(passes, $"bash {string.Join(' ', shell)} printed: {run.All}");
		}
	}

	// A step that GitHub stops at its limit leaves only what was already in the log.
	[Fact]
	public async Task Workflow_TestStep_ShowsOutputWhileTheProgramRuns()
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		foreach (string[] shell in Shells)
		{
			// Arrange
			using Scratch scratch = await TestStepAsync(OneProjectList, 0);
			await scratch.ProgramAsync(FastProject, LongRunning + "\n", 0, afterRelease: Passes);
			TaskCompletionSource shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
			List<string> output = [];

			// Act
			using Process process = Start(scratch.Step(shell));
			Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
			Task reading = ReadAsync();
			bool inTime;
			try
			{
				Task first = await Task.WhenAny(shown.Task, reading, Task.Delay(TimeSpan.FromSeconds(30), cancellationToken));
				inTime = first == shown.Task;
			}
			finally
			{
				// Released even when the line never came, so nothing is left waiting.
				await File.WriteAllTextAsync(scratch.At("bin/release"), "", CancellationToken.None);
				await reading;
				await process.WaitForExitAsync(CancellationToken.None);
			}

			// Assert
			string all = $"bash {string.Join(' ', shell)} printed: {string.Join('\n', output)}\n{await errors}";
			inTime.Should().BeTrue(all);
			process.ExitCode.Should().Be(0, all);

			async Task ReadAsync()
			{
				while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
				{
					output.Add(line);
					if (line == LongRunning)
					{
						shown.TrySetResult();
					}
				}
			}
		}
	}

	[Fact]
	public void ApplyTest_EveryPart_IsNamedBeforeItsFirstCommand()
	{
		// Arrange
		string[] lines = Lines(File.ReadAllText(ApplyTest()).ReplaceLineEndings("\n"));
		int[] headings =
			[.. Enumerable.Range(0, lines.Length).Where(at => lines[at].StartsWith("# ---", StringComparison.Ordinal))];

		// Act
		string[] names = [.. headings.Select(at => Heading().Match(lines[at]).Groups["name"].Value)];
		string[] firstCommands = [.. headings.Select(at => FirstCommand(at, last: at == headings[^1]))];
		string[] parts = [.. lines.Select(line => line.Trim())
			.Where(line => line.StartsWith("part ", StringComparison.Ordinal))];

		// Assert
		names[0].Should().Be("Refusals");
		names[^1].Should().Be("Full: a buildable repository passes its own checks.sh");
		firstCommands.Should().Equal(names.Select(name => $"part \"{name}\""));
		parts.Should().Equal(names.Select(name => $"part \"{name}\""));

		// The first line after a heading that isn't a comment or blank. The last part runs only with --full.
		string FirstCommand(int heading, bool last) =>
			lines.Skip(heading + 1)
				.Select(line => line.Trim())
				.First(line => line.Length > 0 && line[0] != '#' && !(last && line == "if [[ \"$full\" == true ]]; then"));
	}

	[Fact]
	public async Task ApplyTest_StoppedInItsFirstPart_LastPrintsThatPartsName()
	{
		// Arrange
		using Scratch scratch = new();
		await scratch.WriteAsync("bin/git", "#!/usr/bin/env bash\nexit 1\n");
		ProcessStartInfo start =
			scratch.Bash(["-c", "chmod +x \"$1\" && exec \"$2\"", "bash", scratch.At("bin/git"), ApplyTest()]);

		// Act
		Run run = await RunAsync(start);

		// Assert
		run.ExitCode.Should().NotBe(0, run.All);
		Lines(run.Output.TrimEnd('\n'))[^1].Should().Be("== Refusals", run.All);
	}

	[Fact]
	public void Workflow_Permissions_StayReadOnlyWithNoSecret()
	{
		// Arrange
		string workflow = Workflow();

		// Act
		string[] topLevel = WithoutComments(Section(workflow, "permissions:", 0));
		string[] all = [.. WithoutComments(workflow).Where(line => line.Contains("permissions", StringComparison.Ordinal))];

		// Assert
		topLevel.Should().Equal("permissions:", "  contents: read");
		all.Should().Equal("permissions:", "    permissions: {}");
		Lines(Job(workflow, "target")).Should().Contain("    permissions: {}");
		foreach (string job in (string[])["build", "apply", "checks"])
		{
			Keys(Job(workflow, job), 4).Should().NotContain("permissions", $"{job} takes the workflow's own");
		}

		workflow.Should().NotContainEquivalentOf("secrets");
	}

	[Theory]
	[InlineData("build", "Checkout code")]
	[InlineData("build", "Setup .NET")]
	[InlineData("build", "Cache NuGet packages")]
	[InlineData("build", "Restore")]
	[InlineData("build", "Setup Node.js")]
	[InlineData("build", "Enable pnpm")]
	[InlineData("build", "Install packages")]
	[InlineData("build", "Install linters")]
	[InlineData("apply", "Checkout code")]
	[InlineData("apply", "Setup .NET")]
	[InlineData("apply", "Cache NuGet packages")]
	[InlineData("apply", "Restore")]
	[InlineData("apply", "Setup Node.js")]
	[InlineData("apply", "Enable pnpm")]
	[InlineData("apply", "Install linters")]
	public void Workflow_SetupStep_KeepsWhatItDoes(string job, string name)
	{
		// Arrange
		string workflow = Workflow();

		// Act
		string[] step = WithoutComments(Step(Job(workflow, job), name));
		string[] block = [.. step.Select(line => Uses().Match(line) is { Success: true } uses
			? $"        uses: {uses.Groups["action"].Value}"
			: line)];
		string[] actions = [.. step.Select(line => Uses().Match(line)).Where(uses => uses.Success)
			.Select(uses => uses.Groups["action"].Value)];

		// Assert
		block.Should().Equal(Lines(SetupSteps[name].ReplaceLineEndings("\n")));
		foreach (string action in actions)
		{
			string[] refs = [.. Values(workflow, "uses").Select(value => value.Text.Split('@', 2))
				.Where(uses => uses[0].Equals(action, StringComparison.OrdinalIgnoreCase))
				.Select(uses => uses[^1])];
			refs.Should().OnlyContain(reference => CommitId().IsMatch(reference), $"{action} is pinned to a commit");
			refs.Distinct().Should().ContainSingle($"every use of {action} is the same commit");
		}
	}

	// The rows of ChecksScriptTests that run a real linter skip without it, so a Test step that can't find one would pass
	// with those rows never run. Each program is looked for where they look for it.
	[Theory]
	[InlineData("shellcheck")]
	[InlineData("shfmt")]
	[InlineData("actionlint")]
	[InlineData("yamllint")]
	[InlineData("node")]
	[InlineData("markdownlint-cli2")]
	public void Workflow_TestStepOnGitHubActions_FindsEachLinter(string program)
	{
		// Arrange
		Assert.SkipUnless(
			Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true",
			"Only the Test step on GitHub Actions must have every linter.");
		string[] folders = program == "markdownlint-cli2"
			? [Path.Combine(RepositoryRoot.Find(), "node_modules", ".bin")]
			: (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries);

		// Act
		bool found = folders.Any(folder => File.Exists(Path.Combine(folder, program)));

		// Assert
		found.Should().BeTrue($"the Test step needs {program}, in one of: {string.Join(", ", folders)}");
	}

	// The workflow's text. An alias, a tag or a `{ ... }` with keys in it could name or run something that the helpers
	// below don't see, so the file may have none.
	private static string Workflow()
	{
		string workflow = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), ".github", "workflows", "ci.yml"))
			.ReplaceLineEndings("\n");
		WithoutComments(workflow).Should().NotContain(line => Unreadable().IsMatch(line), "these tests read plain blocks");
		return workflow;
	}

	private static string ApplyTest() => Path.Combine(RepositoryRoot.Find(), "tests", "apply.test.sh");

	private static string[] Lines(string text) => text.Split('\n');

	private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

	private static bool IsCommentOrBlank(string line) => line.Trim().Length == 0 || line.TrimStart()[0] == '#';

	// The lines from <first> up to the next one indented no deeper than <indent> spaces. A comment ends no block, however
	// it's indented, but those after the block's last line aren't part of it.
	private static string Section(string text, string first, int indent)
	{
		string[] lines = Lines(text);
		lines.Count(line => line == first).Should().Be(1, $"the workflow should have the line '{first}' once");
		string[] rest = [.. lines.SkipWhile(line => line != first).Skip(1)
			.TakeWhile(line => IsCommentOrBlank(line) || Indent(line) > indent)];
		int length = Array.FindLastIndex(rest, line => line.Trim().Length > 0 && Indent(line) > indent) + 1;
		return string.Join('\n', rest.Take(length).Prepend(first));
	}

	private static string Job(string workflow, string id) => Section(workflow, $"  {id}:", 2);

	// A block's lines, without its comment lines and blank lines.
	private static string[] WithoutComments(string block) =>
		[.. Lines(block).Where(line => !IsCommentOrBlank(line))];

	// A block's text on one line, so a command is found in it however the YAML holds it: after "- ", in quotes, folded or
	// continued over lines, before a comment or beside another command.
	private static string Flat(string block) =>
		Spaces().Replace(string.Join(' ', WithoutComments(block).Select(line => line.Trim().TrimEnd('\\'))), " ")
			.Replace("''", "'", StringComparison.Ordinal)
			.Replace("\\\"", "\"", StringComparison.Ordinal);

	// Every value of <key> in a block and the column its key is in, however the YAML writes it: after "- " or not, the
	// key or the value in quotes, with a comment after it, or on the lines below.
	private static (int Column, string Text)[] Values(string block, string key)
	{
		string[] lines = WithoutComments(block);
		return [.. lines.Select((line, at) => (Match: KeyLine().Match(line), at))
			.Where(found => found.Match.Success && found.Match.Groups["key"].Value == key)
			.Select(found =>
			{
				int column = found.Match.Groups["lead"].Length;
				string first = found.Match.Groups["value"].Value;
				IEnumerable<string> below = lines.Skip(found.at + 1).TakeWhile(line => Indent(line) > column);
				string text = BlockScalar().IsMatch(first)
					? string.Join(' ', below.Select(line => line.Trim()))
					: Scalar().Match(string.Join(' ', below.Select(line => line.Trim()).Prepend(first)).Trim())
						.Groups["text"].Value;
				return (column, text);
			})];
	}

	// The name each job shows, which is its id when it has none.
	private static string[] JobNames(string workflow)
	{
		string[] lines = [.. WithoutComments(Section(workflow, "jobs:", 0)).Skip(1)];
		return [.. lines.Select((line, at) => (Line: line, at)).Where(job => Indent(job.Line) == 2).Select(job =>
		{
			string[] body = [.. lines.Skip(job.at + 1).TakeWhile(line => Indent(line) > 2)];
			return Values(string.Join('\n', body), "name").Where(name => name.Column == Indent(body[0]))
				.Select(name => name.Text)
				.FirstOrDefault(KeyLine().Match(job.Line).Groups["key"].Value);
		})];
	}

	// A job's steps, each from its "- " line to the next step's.
	private static string[] Steps(string job) =>
		[.. StepStart().Split(job).Where(step => step.StartsWith("      -", StringComparison.Ordinal))];

	// Each step's name, or its first line when it doesn't start with one, so a step without a name counts too.
	private static string[] StepNames(string job) => [.. Steps(job).Select(step =>
	{
		string first = Lines(step)[0];
		return KeyLine().Match(first).Groups["key"].Value == "name" ? Values(step, "name")[0].Text : first;
	})];

	private static string Step(string job, string name)
	{
		string[] steps = [.. Steps(job).Where(step => Lines(step)[0] == $"      - name: {name}")];
		steps.Should().ContainSingle($"the job should have one step named {name}");
		return steps[0];
	}

	// The keys <indent> spaces deep. A step's first key follows its "- ".
	private static string[] Keys(string block, int indent) =>
		[.. WithoutComments(block)
			.Select(line => line.StartsWith("      - ", StringComparison.Ordinal) ? "        " + line[8..] : line)
			.Where(line => Indent(line) == indent)
			.Select(line => line.Split(':')[0].Trim().Trim('"', '\''))];

	// A step's script as the runner hands it to bash: the lines under "run: |" without the block's indent, or the one on
	// the "run:" line.
	private static string[] Script(string step)
	{
		string[] runs = [.. Lines(step).Where(line => line.StartsWith("        run:", StringComparison.Ordinal))];
		runs.Should().ContainSingle("a step runs one script");
		return runs[0] == "        run: |"
			? [.. Lines(Section(step, runs[0], 8).TrimEnd()).Skip(1).Select(line => line.Length > 10 ? line[10..] : "")]
			: [runs[0]["        run:".Length..].Trim()];
	}

	// The variable the step's env gives each needed job's result, by the job's id. It holds nothing else.
	private static Dictionary<string, string> Results(string step)
	{
		string[] env = [.. WithoutComments(Section(step, "        env:", 8)).Skip(1)];
		Match[] results = [.. env.Select(line => Result().Match(line))];
		results.Should().OnlyContain(result => result.Success, string.Join('\n', env));
		results.Select(result => result.Groups["job"].Value).Should().OnlyHaveUniqueItems();
		return results.ToDictionary(result => result.Groups["job"].Value, result => result.Groups["name"].Value);
	}

	// A scratch folder with the "Test" step's script, a stand-in checks.sh that prints <list> and exits <exit>, and the
	// stand-in dotnet.
	private static async Task<Scratch> TestStepAsync(string list, int exit)
	{
		string script = string.Join('\n', Script(Step(Job(Workflow(), "build"), "Test")));
		Scratch scratch = new();
		await scratch.WriteAsync("step.sh", script + "\n");
		await scratch.WriteAsync("factory/list", list);
		await scratch.WriteAsync(
			"factory/checks.sh",
			$"#!/usr/bin/env bash\n[[ \"$*\" == --list ]] || exit 2\ncat factory/list\nexit {exit}\n");
		await scratch.WriteAsync("bin/dotnet", StandInDotnet + "\n");
		return scratch;
	}

	private static Process Start(ProcessStartInfo start) =>
		Process.Start(start) ?? throw new InvalidOperationException("bash didn't start.");

	private static async Task<Run> RunAsync(ProcessStartInfo start)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		using Process process = Start(start);
		Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
		Task<string> errors = process.StandardError.ReadToEndAsync(cancellationToken);
		await process.WaitForExitAsync(cancellationToken);
		return new Run(process.ExitCode, await output, await errors);
	}

	private sealed record Run(int ExitCode, string Output, string Errors)
	{
		public string All => Output + Errors;
	}

	// A folder of its own for one run, removed with it: stand-ins in bin, first on PATH, and temp for what the script
	// writes.
	private sealed class Scratch : IDisposable
	{
		private readonly string _root = Directory.CreateTempSubdirectory("ci-step-test-").FullName;

		public Scratch()
		{
			Directory.CreateDirectory(At("bin"));
			Directory.CreateDirectory(At("temp"));
		}

		public string At(string path) => Path.Combine(_root, path);

		public async Task WriteAsync(string path, string text)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
			await File.WriteAllTextAsync(At(path), text, TestContext.Current.CancellationToken);
		}

		// What the stand-in dotnet prints for a project and its exit code. With <afterRelease>, it waits for bin/release
		// between the two.
		public async Task ProgramAsync(string project, string output, int exit, string? afterRelease = null)
		{
			string name = Path.GetFileNameWithoutExtension(project);
			await WriteAsync($"bin/{name}.out", output);
			await WriteAsync($"bin/{name}.exit", $"{exit}");
			if (afterRelease is not null)
			{
				await WriteAsync($"bin/{name}.wait", afterRelease);
			}
		}

		// step.sh under bash with these options. The stand-ins are made executable first, so the script runs as written.
		public ProcessStartInfo Step(string[] options) =>
			Bash(["-c", "chmod +x bin/dotnet factory/checks.sh && exec bash \"$@\"", "bash", .. options, "step.sh"]);

		public ProcessStartInfo Bash(string[] arguments)
		{
			ProcessStartInfo start = new("bash", arguments)
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				WorkingDirectory = _root,
			};

			// The scratch folder is the only one the script may touch: drop any repository the test run inherited.
			foreach (string name in start.Environment.Keys
				.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal)).ToList())
			{
				start.Environment.Remove(name);
			}

			start.Environment["PATH"] = At("bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
			start.Environment["RUNNER_TEMP"] = At("temp");
			start.Environment["TMPDIR"] = At("temp");
			return start;
		}

		public void Dispose() => Directory.Delete(_root, recursive: true);
	}

	// A list item or a key whose value is an anchor, an alias, a tag or a mapping in braces that isn't empty.
	[GeneratedRegex(@"^\s*(?:-\s+|[\w""'-]+\s*:\s+)+\[?\s*(?:[&*!]\S|\{(?!\s*\}))")]
	private static partial Regex Unreadable();

	[GeneratedRegex(@"^(?<lead>\s*(?:-\s+)*)(?<quote>[""']?)(?<key>[\w-]+)\k<quote>\s*:(?:\s+(?<value>.*))?$")]
	private static partial Regex KeyLine();

	// The "|" or ">" of a value written on the lines below it.
	[GeneratedRegex(@"^[|>][-+\d]*(?:\s+#.*)?\s*$")]
	private static partial Regex BlockScalar();

	// A value without its quotes or the comment after it.
	[GeneratedRegex(@"^(?:(?<quote>[""'])(?<text>.*?)\k<quote>|(?<text>.*?))(?:\s+#.*)?$")]
	private static partial Regex Scalar();

	[GeneratedRegex(@"\s+")]
	private static partial Regex Spaces();

	[GeneratedRegex(@"^(?=      -(?: |$))", RegexOptions.Multiline)]
	private static partial Regex StepStart();

	[GeneratedRegex(@"^          (?<name>\w+): \$\{\{ needs\.(?<job>[\w-]+)\.result \}\}$")]
	private static partial Regex Result();

	// An action's name and what follows its "@", without the version comment.
	[GeneratedRegex(@"^\s*(?:- )?uses: (?<action>[^@\s]+)@(?<ref>\S+)(?: #.*)?$")]
	private static partial Regex Uses();

	[GeneratedRegex(@"^[0-9a-f]{40}\z")]
	private static partial Regex CommitId();

	[GeneratedRegex(@"^# --- (?<name>.+) -{3,}$")]
	private static partial Regex Heading();
}
