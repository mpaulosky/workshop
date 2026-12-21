// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TighteningTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using FluentAssertions.Equivalency;

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

// The tightening check is advisory: it tells the person reading a protected change what the change widens, and never
// says "tightens" about a file it couldn't read.
public sealed class TighteningTests
{
	private const string Ci = ".github/workflows/ci.yml";
	private const string Settings = ".claude/settings.json";
	private const string Agent = ".claude/agents/helper.md";
	private const string Checks = "factory/checks.sh";
	private const string Pinned = "actions/checkout@8f4b7f84864484a7bf31766abe9204da3cbe65b3";

	private static readonly string[] s_head = ["name: CI", "on:", "  push:"];
	private static readonly string[] s_steps = ["    runs-on: ubuntu-latest", "    steps:", "      - run: dotnet build"];

	private static readonly string s_settings = Lines(
		"{",
		"  \"permissions\": {",
		"    \"deny\": [\"Bash(git clean*)\"],",
		"    \"ask\": [\"Edit(.github/**)\"],",
		"    \"allow\": [\"Bash(ls *)\"]",
		"  },",
		"  \"sandbox\": {",
		"    \"enabled\": true,",
		"    \"excludedCommands\": [\"git push\"],",
		"    \"filesystem\": { \"denyWrite\": [\".claude/hooks\"], \"allowWrite\": [\"$TMPDIR\"] }",
		"  },",
		"  \"hooks\": { \"Stop\": [] }",
		"}");

	private const string Bash = "#!/usr/bin/env bash";
	private const string Strict = "set -euo pipefail";

	private static readonly string s_checks = Lines(Bash, Strict, "dotnet test", "", "echo done");

	public static TheoryData<string, string, string, string[]> PermissionChanges => new()
	{
		{
			Workflow(null, Job("build", "contents: read")),
			Workflow(null, Job("build", "contents: read", "issues: write")),
			"loosens",
			["job build widens issues to write"]
		},
		{
			Workflow(null, Job("build", "contents: read")),
			Workflow(null, Job("build", "contents: write")),
			"loosens",
			["job build widens contents to write"]
		},
		{
			Workflow(null, Job("build", "contents: read", "issues: write")),
			Workflow(null, Job("build", "contents: read")),
			"tightens",
			[]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(["permissions: write-all"], Job("build")),
			"loosens",
			["workflow gets write-all"]
		},
		{
			Workflow(null, Job("build", "contents: read")),
			Workflow(null, Job("build")),
			"loosens",
			["job build drops its permissions"]
		},
		{
			Workflow(null, Job("build", "contents: read")),
			Workflow(null, Job("build", "contents: read"), Job("deploy", "contents: read")),
			"loosens",
			["job deploy widens contents to read"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(null, Job("build", "contents: read")),
			"cantJudge",
			["job build had the repository's default permissions"]
		},
	};

	public static TheoryData<string, string, string, string[]> TriggerSecretAndActionChanges => new()
	{
		{
			Workflow(null, Job("build")),
			Lines("name: CI", "on:", "  push:", "  pull_request_target:", "jobs:", Job("build")),
			"loosens",
			["adds trigger pull_request_target"]
		},
		{
			Lines("name: CI", "on: [push]", "jobs:", Job("build")),
			Lines("name: CI", "on: [push, workflow_run]", "jobs:", Job("build")),
			"loosens",
			["adds trigger workflow_run"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + "\n        env:\n          DEPLOY_KEY: ${{ secrets.DEPLOY_KEY }}"),
			"loosens",
			["references secrets.DEPLOY_KEY"]
		},
		{
			Workflow(null, "  build:\n    uses: ./.github/workflows/build.yml"),
			Workflow(null, "  build:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit"),
			"loosens",
			["references secrets in \"secrets: inherit\""]
		},
		{
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + "\n      - uses: actions/checkout@v4"),
			"loosens",
			["uses actions/checkout@v4 isn't pinned to a commit SHA"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + "\n      - uses: actions/checkout@a1b2c3d"),
			"loosens",
			["uses actions/checkout@a1b2c3d isn't pinned to a commit SHA"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + $"\n      - uses: {Pinned}"),
			"loosens",
			[$"adds uses {Pinned}"]
		},
		{
			Workflow(
				["on_failure: ${{ secrets.DEPLOY_KEY }}"],
				Job("build") + $"\n      - uses: {Pinned}\n      - run: dotnet test"),
			Workflow(
				["on_failure: ${{ secrets.DEPLOY_KEY }}"],
				Job("build") + $"\n      - uses: {Pinned}\n      - run: dotnet test -c Release"),
			"tightens",
			[]
		},
	};

	public static TheoryData<string, string, string[]> SettingsChanges => new()
	{
		{ With("[\"Bash(git clean*)\"]", "[\"Bash(git clean*)\", \"Bash(rm *)\"]"), "tightens", [] },
		{ With("[\"Edit(.github/**)\"]", "[\"Edit(.github/**)\", \"Edit(factory/**)\"]"), "tightens", [] },
		{ With("[\".claude/hooks\"]", "[\".claude/hooks\", \".claude/skills\"]"), "tightens", [] },
		{ With("[\"Bash(ls *)\"]", "[]"), "tightens", [] },
		{ With("[\"Bash(git clean*)\"]", "[]"), "loosens", ["removes permissions.deny \"Bash(git clean*)\""] },
		{
			With("[\"Bash(git clean*)\"]", "[\"Bash(git stash drop*)\"]"),
			"loosens",
			["removes permissions.deny \"Bash(git clean*)\""]
		},
		{
			With("[\"Bash(ls *)\"]", "[\"Bash(ls *)\", \"Bash(curl *)\"]"),
			"loosens",
			["adds permissions.allow \"Bash(curl *)\""]
		},
		{
			With("[\"$TMPDIR\"]", "[\"$TMPDIR\", \"/tmp\"]"),
			"loosens",
			["adds sandbox.filesystem.allowWrite \"/tmp\""]
		},
		{ With("[\"git push\"]", "[\"git push\", \"gh\"]"), "loosens", ["adds sandbox.excludedCommands \"gh\""] },
		{ With("\"enabled\": true", "\"enabled\": false"), "loosens", ["turns the sandbox off"] },
		{ With("{ \"Stop\": [] }", "{ \"Stop\": [{ \"hooks\": [] }] }"), "cantJudge", ["changes hooks"] },
	};

	public static TheoryData<string, string, string, string[]> AgentChanges => new()
	{
		{ AgentFile("tools: Read, Grep"), AgentFile("tools: Read, Grep, Bash"), "loosens", ["adds tool Bash"] },
		{ AgentFile("tools: Read, Grep, Bash"), AgentFile("tools: Read, Grep"), "tightens", [] },
		{
			AgentFile("tools: Read, Grep"),
			AgentFile("tools: Read, Grep", "mcpServers:", "  playwright:", "    command: npx"),
			"loosens",
			["adds mcpServers server playwright"]
		},
		{
			AgentFile("tools: Read, Grep", "mcpServers:", "  playwright:", "    command: npx"),
			AgentFile("tools: Read, Grep", "mcpServers:", "  playwright:", "    command: node"),
			"loosens",
			["changes mcpServers server playwright"]
		},
		{ AgentFile("tools: Read, Grep"), AgentFile(), "loosens", ["removes the tools list"] },
		{
			AgentFile("tools: Read, Grep"),
			AgentFile("tools: Read, Grep").Replace("Reads the code.", "Runs anything.", StringComparison.Ordinal),
			"tightens",
			[]
		},
		{
			AgentFile("tools: Read, Grep"),
			AgentFile("tools: Read, Grep", "permissionMode: bypassPermissions"),
			"cantJudge",
			["changes frontmatter key permissionMode"]
		},
	};

	public static TheoryData<string, string, string[]> ChecksChanges => new()
	{
		{ Lines(Bash, Strict, "dotnet build", "dotnet test", "", "echo done", "echo more"), "tightens", [] },
		{ Lines(Bash, Strict, "dotnet test", "echo done"), "tightens", [] },
		{ Lines(Bash, Strict, "", "echo done"), "loosens", ["removes line 3: dotnet test"] },
		{ Lines(Bash, Strict, "# dotnet test", "", "echo done"), "loosens", ["removes line 3: dotnet test"] },
	};

	public static TheoryData<string, string?, string, string> UnreadableFiles => new()
	{
		{ ".claude/hooks/on-stop.py", "print('a')\n", "print('b')\n", "not a file the check judges" },
		{ "factory/src/Workshop/Gates/Gate.cs", "class A;\n", "class B;\n", "not a file the check judges" },
		{ ".github/workflows/README.md", "# CI\n", "# The CI\n", "not a file the check judges" },
		{
			Ci,
			Lines("name: CI", "on: push", "permissions:", "  contents: read"),
			Lines("name: CI", "on: push", "permissions:", "  contents: &perms read"),
			"line 4: anchors, aliases, tags and merge keys aren't read"
		},
		{
			Ci,
			Lines("name: CI", "on: push", "jobs:", "  build:", "    steps:", "      - run: dotnet build"),
			Lines("name: CI", "on: push", "jobs:", "  build:", "    steps:", "      - { uses: actions/checkout@v4 }"),
			"line 6: flow mappings aren't read"
		},
		{
			Ci,
			Lines("name: CI", "on: push", "jobs:", "  build:", "    permissions:", "      contents: read"),
			Lines(
				"name: CI", "on: push", "jobs:", "  build:", "    permissions:", "      contents: read", "    permissions:",
				"      contents: write"),
			"line 7: key permissions appears twice"
		},
		{
			Settings,
			"{ \"permissions\": { \"deny\": [\"Bash(git clean*)\"] } }",
			"{ \"permissions\": { \"deny\": [\"Bash(git clean*)\"] }, \"permissions\": { \"deny\": [] } }",
			"key permissions appears twice"
		},
	};

	[Theory]
	[MemberData(nameof(PermissionChanges))]
	public void Judge_WorkflowPermissionsChange_ReportsEachRaisedScope(
		string before, string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Ci, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Ci, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(TriggerSecretAndActionChanges))]
	public void Judge_WorkflowAddsATriggerSecretOrAction_ReportsLoosensWithTheReason(
		string before, string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Ci, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Ci, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(SettingsChanges))]
	public void Judge_SettingsChange_ReportsTheVerdictForEachRuleAndPath(string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Settings, s_settings, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Settings, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentChanges))]
	public void Judge_AgentFrontmatterChange_ReportsToolsAndServersItGains(
		string before, string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(ChecksChanges))]
	public void Judge_ChecksScriptChange_ReportsEachRemovedLine(string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Checks, s_checks, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Checks, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(UnreadableFiles))]
	public void Judge_FileTheCheckCantRead_ReportsCantJudgeWithWhy(
		string path, string? before, string after, string reason)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(path, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(path, "cantJudge", [reason]));
	}

	[Fact]
	public void Judge_SettingsThatArentJson_ReportsCantJudgeWithTheParsersMessage()
	{
		// Arrange
		const string Prefix = "not JSON: ";

		// Act
		TighteningVerdict judged = Tightening.Judge(Settings, s_settings, "{ \"permissions\": ");

		// Assert
		judged.Verdict.Should().Be("cantJudge");
		judged.Reasons.Should().ContainSingle().Which.Should().StartWith(Prefix);
		judged.Reasons[0].Length.Should().BeGreaterThan(Prefix.Length);
	}

	// The reasons in the order the check gives them.
	private static EquivalencyOptions<TighteningVerdict> Strictly(EquivalencyOptions<TighteningVerdict> options)
	{
		return options.WithStrictOrdering();
	}

	private static string Lines(params string[] lines)
	{
		return string.Join('\n', lines) + "\n";
	}

	// A workflow with these lines between its triggers and its jobs, such as its own permissions block.
	private static string Workflow(string[]? top, params string[] jobs)
	{
		return Lines([.. s_head, .. top ?? [], "jobs:", .. jobs]);
	}

	// A job with one step and, when any scope is given, its own permissions block.
	private static string Job(string id, params string[] scopes)
	{
		string[] block = scopes.Length == 0 ? [] : ["    permissions:", .. scopes.Select(scope => $"      {scope}")];
		return string.Join('\n', [$"  {id}:", .. block, .. s_steps]);
	}

	// The settings with one of their values replaced.
	private static string With(string value, string replacement)
	{
		s_settings.Should().Contain(value);
		return s_settings.Replace(value, replacement, StringComparison.Ordinal);
	}

	// An agent whose frontmatter has these lines after its name and description.
	private static string AgentFile(params string[] frontmatter)
	{
		return Lines(
			["---", "name: helper", "description: Reads the code", .. frontmatter, "---", string.Empty, "Reads the code."]);
	}
}
