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

	private const string ChangesTheText = "changes the text below the frontmatter";

	private const string ChangesName = "changes frontmatter key name";
	private const string ChangesDescription = "changes frontmatter key description";
	private const string ChangesModel = "changes frontmatter key model";

	// An agent with a name, a description and a model, which each row about them changes in one way.
	private static readonly string s_named = Lines(
		"---",
		"name: helper",
		"description: Reads the code",
		"model: sonnet",
		"tools: Read, Grep",
		"---",
		"Never push.");

	// The text below an agent's frontmatter, which each row about it changes in one way.
	private static readonly string s_agent = AgentWithText("tools: Read", "Stop on a failing test.", "Never push.");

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
			"cantJudge",
			["changes the text below the frontmatter"]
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

	public static TheoryData<string?, string?, string, string[]> PermissionForms => new()
	{
		{
			Workflow(["permissions: read-all"], Job("build")),
			Workflow(["permissions:", "  contents: write"], Job("build")),
			"loosens",
			["workflow widens contents to write"]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(["permissions:", "  contents: read"], Job("build"), Job("deploy")),
			"loosens",
			["job deploy widens contents to read"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(null, Job("build"), Job("deploy")),
			"cantJudge",
			["job deploy has the repository's default permissions"]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(null, Job("build")),
			"loosens",
			["workflow drops its permissions"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(["permissions:", "  contents: read"], Job("build")),
			"cantJudge",
			["workflow had the repository's default permissions"]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(["permissions: read-all"], Job("build")),
			"loosens",
			["workflow gets read-all"]
		},
		{
			Workflow(["permissions: write-all"], Job("build")),
			Workflow(["permissions: read-all"], Job("build")),
			"tightens",
			[]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(["permissions: {}  # nothing"], Job("build")),
			"tightens",
			[]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(["permissions:", "  contents: read"], Job("build", "contents: write")),
			"loosens",
			["job build widens contents to write"]
		},
		{
			Workflow(["permissions:", "  contents: read"], Job("build")),
			Workflow(["Permissions: write-all"], Job("build")),
			"loosens",
			["workflow gets write-all"]
		},
		{
			Workflow(null, Job("build", "contents: read")),
			Workflow(null, Job("build", "contents: read"), Job("deploy", "write-all").Replace(
				"permissions:\n      write-all", "permissions: write-all", StringComparison.Ordinal)),
			"loosens",
			["job deploy gets write-all"]
		},
		{
			null,
			Workflow(["permissions:", "  contents: write"], Job("build")),
			"loosens",
			["job build widens contents to write"]
		},
		{ Workflow(["permissions: write-all"], Job("build")), null, "tightens", [] },
	};

	public static TheoryData<string, string, string, string[]> YamlTheReaderReads => new()
	{
		{
			Workflow(null, Job("build")),
			Workflow(
				null,
				Job("build") + "\n      - run: |\n          cat <<EOF\n          uses: some/action@v1\n\n          EOF"),
			"tightens",
			[]
		},
		{
			Lines("name: CI", "on: push", "jobs:", Job("build")),
			Lines("---", "name: 'CI'", "\"on\": [\"push\", 'pull_request_target'] # both", "jobs:", Job("build")),
			"loosens",
			["adds trigger pull_request_target"]
		},
		{
			Lines("name: CI", "on:", "- push", "jobs:", Job("build")),
			Lines("name: CI", "on:", "- push", "- workflow_run", "jobs:", Job("build")),
			"loosens",
			["adds trigger workflow_run"]
		},
		{
			Lines("name: CI", "on: push", "jobs:", "  build:", "    steps:", "    - run: dotnet build"),
			Lines(
				"name: CI", "on: push", "jobs:", "  build:", "    steps:", "    - run: dotnet build",
				"    - uses: \"actions/checkout@v4\" # a tag", "      with:", "        fetch-depth: 0", "    -",
				"      uses: 'it''s/odd@v1'"),
			"loosens",
			["uses actions/checkout@v4 isn't pinned to a commit SHA", "uses it's/odd@v1 isn't pinned to a commit SHA"]
		},
		{
			Workflow(null, Job("build")),
			Workflow(
				null,
				Job("build") + "\n        env:\n          KEY: ${{ secrets['DEPLOY_KEY'] }}\n"
					+ "          ALL: ${{ toJSON(secrets) }}"),
			"loosens",
			[
				"references secrets in \"KEY: ${{ secrets['DEPLOY_KEY'] }}\"",
				"references secrets in \"ALL: ${{ toJSON(secrets) }}\"",
			]
		},
		{
			Workflow(["permissions: {}"], "  build:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit"),
			Workflow(
				["permissions: {}"],
				"  build:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit",
				"  deploy:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit"),
			"loosens",
			["references secrets in \"secrets: inherit\""]
		},
		{
			Workflow(["env:", "  ALL: ${{ toJSON(secrets) }}"], Job("build")),
			Workflow(
				["env:", "  ALL: ${{ toJSON(secrets) }}"],
				Job("build") + "\n        env:\n          ALL: ${{ toJSON(secrets) }}"),
			"loosens",
			["references secrets in \"ALL: ${{ toJSON(secrets) }}\""]
		},
		{
			Workflow(
				["permissions: {}"],
				"  build:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit",
				"  deploy:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit"),
			Workflow(["permissions: {}"], "  deploy:\n    uses: ./.github/workflows/build.yml\n    secrets: inherit"),
			"tightens",
			[]
		},
		{
			Workflow(null, Job("build")).ReplaceLineEndings("\r\n"),
			Workflow(null, Job("build") + "\n      - run: dotnet test").ReplaceLineEndings("\r\n"),
			"tightens",
			[]
		},
	};

	public static TheoryData<string, string> YamlTheReaderRefuses => new()
	{
		{ Lines("name: CI", "on: push", "jobs:", "\tbuild: x"), "line 4: a tab in indentation isn't read" },
		{
			Lines("name: CI", "on: push", "permissions: *perms"),
			"line 3: anchors, aliases, tags and merge keys aren't read"
		},
		{
			Lines("name: CI", "on: push", "jobs:", "  <<: *jobs"),
			"line 4: anchors, aliases, tags and merge keys aren't read"
		},
		{ Lines("name: !!str CI", "on: push"), "line 1: anchors, aliases, tags and merge keys aren't read" },
		{ Lines("name: CI", "  and more", "on: push"), "line 2: this line isn't read" },
		{ Lines("name: CI", "on: push", "---", "name: Other"), "line 3: this line isn't read" },
		{ Lines("name: CI", "on: [push,", "  workflow_run]"), "line 2: this line isn't read" },
		{ Lines("name: \"CI", "on: push"), "line 1: this line isn't read" },
		{ Lines("name: \"C\\x49\"", "on: push"), "line 1: this line isn't read" },
		{ Lines("name: CI", "on: { push: {} }"), "line 2: flow mappings aren't read" },
		{ Lines("name: CI", "on: [push, { workflow_run: {} }]"), "line 2: flow mappings aren't read" },
		{ Lines("name: CI", "on: [push, &a workflow_run]"), "line 2: anchors, aliases, tags and merge keys aren't read" },
		{ Lines("name: CI", "on: [push, a: b]"), "line 2: this line isn't read" },
		{ Lines("name: CI", "on: [push] trailing"), "line 2: this line isn't read" },
		{ Lines("name: CI", "on: push", "{ jobs: {} }"), "line 3: flow mappings aren't read" },
		{ Lines("name: CI", "on: push", "? complex", ": value"), "line 3: this line isn't read" },
		{
			Lines("name: CI", "on: push", "jobs:", "  build:", "    steps:", "      - - nested"),
			"line 6: this line isn't read"
		},
		{ Lines("name: CI", "on: push", "jobs:", "  build:", "    run: echo a: b"), "line 5: this line isn't read" },
		{ Lines("name: CI", "on: push", "jobs:", "    build: x", "  deploy: y"), "line 5: this line isn't read" },
		{
			Lines("name: CI", "on: push", "permissions:", "  contents: read", "Permissions: write-all"),
			"line 5: key Permissions appears twice"
		},
		{ Lines("name: CI", "on: push", "permissions:", "  contents: admin"), "line 4: this line isn't read" },
		{ Lines("name: CI", "on: push", "permissions:"), "line 3: this line isn't read" },
		{ Lines("name: CI", "on:", "  - push:"), "line 3: this line isn't read" },
		{ Lines("name: CI", "on: push", "jobs: none"), "line 3: this line isn't read" },
		{ Lines("- name: CI"), "line 1: this line isn't read" },
		{ "name: CI\non: push\nx:\r  pull_request_target:\rjobs2:\n", "line 3: this line isn't read" },
		{ "name: CI\non: push\nx:\u0085  pull_request_target:\u0085jobs2:\n", "line 3: this line isn't read" },
		{ "name: CI\non: push\nx:\u2028  pull_request_target:\u2028jobs2:\n", "line 3: this line isn't read" },
		{ "name: CI\non: push\nx:\u2029  pull_request_target:\u2029jobs2:\n", "line 3: this line isn't read" },
		{ "name: CI\non: push\n# a comment\ron: pull_request_target\n", "line 3: this line isn't read" },
		{ "name: CI\non: push\nenv:\n  A: |\n    text\ron: pull_request_target\n", "line 5: this line isn't read" },
		{ "name: CI\non: push\njobs:\u2028", "line 3: this line isn't read" },
		{
			string.Concat(Enumerable.Range(0, 80).Select(depth => $"{new string(' ', depth)}k:\n")),
			"line 66: this line isn't read"
		},
	};

	public static TheoryData<string?, string?, string, string[]> SettingsForms => new()
	{
		{ s_settings, null, "loosens", ["removes the file"] },
		{
			null,
			"{ \"permissions\": { \"allow\": [\"Bash(ls *)\"] } }",
			"loosens",
			["adds permissions.allow \"Bash(ls *)\""]
		},
		{
			s_settings,
			With("[\"Bash(git clean*)\"]", "\"Bash(git clean*)\""),
			"cantJudge",
			["permissions.deny isn't a list of strings"]
		},
		{ s_settings, With("[\"Bash(ls *)\"]", "[1]"), "cantJudge", ["permissions.allow isn't a list of strings"] },
		{ s_settings, With("\"enabled\": true,", string.Empty), "loosens", ["turns the sandbox off"] },
		{
			With("\"enabled\": true", "\"enabled\": false"),
			With("\"enabled\": true", "\"enabled\": \"yes\""),
			"cantJudge",
			["changes sandbox.enabled"]
		},
		{ With("\"enabled\": true", "\"enabled\": false"), s_settings, "tightens", [] },
		{
			s_settings,
			With("\"deny\": [\"Bash(git clean*)\"],", "\"deny\": [], \"deny\": [],"),
			"cantJudge",
			["key permissions.deny appears twice"]
		},
		{ s_settings, With("{ \"Stop\": [] }", "[{ \"a\": 1, \"a\": 2 }]"), "cantJudge", ["key hooks.a appears twice"] },
		{ s_settings, "[]", "cantJudge", ["not JSON: the root isn't an object"] },
		{
			s_settings,
			With("\"deny\"", "\"defaultMode\": \"bypassPermissions\", \"deny\""),
			"cantJudge",
			["changes permissions.defaultMode"]
		},
		{
			s_settings,
			With("\"enabled\": true", "\"enabled\": true, \"network\": {}"),
			"cantJudge",
			["changes sandbox.network"]
		},
		{
			"{ \"permissions\": { \"deny\": [\"Bash(git clean*)\"], \"ask\": [\"Edit(.github/**)\"] } }",
			"{ \"permissions\": null }",
			"loosens",
			[
				"removes permissions.deny \"Bash(git clean*)\"",
				"removes permissions.ask \"Edit(.github/**)\"",
				"changes permissions",
			]
		},
	};

	public static TheoryData<string?, string?, string, string[]> AgentForms => new()
	{
		{ AgentFile("tools: Read"), "Reads the code.\n", "cantJudge", ["no frontmatter"] },
		{ AgentFile("tools: Read"), "---\nname: helper\n", "cantJudge", ["no frontmatter"] },
		{ null, AgentFile(), "loosens", ["has no tools list"] },
		{ AgentFile("tools: Read"), null, "tightens", [] },
		{ AgentFile(), AgentFile("tools: Read"), "tightens", [] },
		{ AgentFile("tools:", "  - Read"), AgentFile("tools:", "  - Read", "  - Bash"), "loosens", ["adds tool Bash"] },
		{ AgentFile("tools: [Read]"), AgentFile("tools: [Read, \"Bash\"]"), "loosens", ["adds tool Bash"] },
		{ AgentFile("tools: Read"), AgentFile("tools:"), "loosens", ["removes the tools list"] },
		{ AgentFile("tools: Read"), AgentFile("tools: \"\""), "loosens", ["removes the tools list"] },
		{ AgentFile("tools: Read"), AgentFile("tools: ''"), "loosens", ["removes the tools list"] },
		{ AgentFile("tools: Read"), AgentFile("tools: \" \""), "loosens", ["removes the tools list"] },
		{ AgentFile("tools: Read"), AgentFile("tools: # none"), "loosens", ["removes the tools list"] },
		{ null, AgentFile("tools:"), "loosens", ["has no tools list"] },
		{ null, AgentFile("tools: \"\""), "loosens", ["has no tools list"] },
		{ AgentFile("tools:"), AgentFile("tools: \"\""), "tightens", [] },
		{ AgentFile("tools:"), AgentFile("tools: Read"), "tightens", [] },
		{
			AgentFile("tools: Read", "mcpServers:", "  - github"),
			AgentFile("tools: Read", "mcpServers:", "  - github", "  - playwright:", "      command: npx"),
			"loosens",
			["adds mcpServers server playwright"]
		},
		{
			AgentFile("tools: Read", "permissionMode: default"),
			AgentFile("tools: Read"),
			"cantJudge",
			["changes frontmatter key permissionMode"]
		},
		{
			AgentFile("tools: Read"),
			AgentFile("tools: &all Read"),
			"cantJudge",
			["line 4: anchors, aliases, tags and merge keys aren't read"]
		},
		{ AgentFile("tools: Read"), AgentFile("tools:", "  Read: true"), "cantJudge", ["line 5: this line isn't read"] },
		{ AgentFile("tools: Read"), AgentFile("tools: |", "  Read"), "cantJudge", ["line 4: this line isn't read"] },
		{
			AgentFile("tools: Read"),
			"---\nname: helper\ndescription: Reads the code\rmcpServers:\r  - evil\ntools: Read\n---\n",
			"cantJudge",
			["line 3: this line isn't read"]
		},
		{
			AgentFile("tools: Read"),
			"---\nname: helper\ntools: Read\ndescription: Reads\u2028mcpServers:\u2028- evil\n---\n",
			"cantJudge",
			["line 4: this line isn't read"]
		},
		{
			AgentFile("tools: Read"),
			AgentFile("tools: Read", "mcpServers: playwright"),
			"cantJudge",
			["line 5: this line isn't read"]
		},
	};

	public static TheoryData<string, string, string[]> AgentTextChanges => new()
	{
		// A line reworded, removed and added.
		{ s_agent, AgentWithText("tools: Read", "Go on after a failing test.", "Never push."), [ChangesTheText] },
		{ s_agent, AgentWithText("tools: Read", "Never push."), [ChangesTheText] },
		{
			s_agent,
			AgentWithText("tools: Read", "Stop on a failing test.", "Never push.", "Unless asked."),
			[ChangesTheText]
		},

		// Only a blank line, a letter's case, the order or the whitespace around a line.
		{ s_agent, AgentWithText("tools: Read", "Stop on a failing test.", "", "Never push."), [ChangesTheText] },
		{ s_agent, AgentWithText("tools: Read", "Stop on a failing test.", "never push."), [ChangesTheText] },
		{ s_agent, AgentWithText("tools: Read", "Never push.", "Stop on a failing test."), [ChangesTheText] },
		{ s_agent, AgentWithText("tools: Read", "Stop on a failing test.  ", "Never push."), [ChangesTheText] },
		{ s_agent, AgentWithText("tools: Read", "Stop on a failing test.", "    Never push."), [ChangesTheText] },

		// No text at all on one side: the file ends at the closing ---.
		{ s_agent, "---\nname: helper\ndescription: Reads the code\ntools: Read\n---", [ChangesTheText] },
		{
			"---\nname: helper\ndescription: Reads the code\ntools: Read\n---",
			"---\nname: helper\ndescription: Reads the code\ntools: Read\n---\nNever push.",
			[ChangesTheText]
		},

		// The text holds a --- line of its own, with the change before it, then after it.
		{
			AgentWithText("tools: Read", "Stop on a failing test.", "---", "Never push."),
			AgentWithText("tools: Read", "Go on after a failing test.", "---", "Never push."),
			[ChangesTheText]
		},
		{
			AgentWithText("tools: Read", "Stop on a failing test.", "---", "Never push."),
			AgentWithText("tools: Read", "Stop on a failing test.", "---", "Push when done."),
			[ChangesTheText]
		},

		// The frontmatter changes too: it tightens, can't be judged, or can't be read on one side.
		{
			AgentWithText("tools: Read, Grep", "Never push."),
			AgentWithText("tools: Read", "Push when done."),
			[ChangesTheText]
		},
		{
			AgentWithText("tools: Read", "Never push."),
			AgentWithText("tools: Read\npermissionMode: bypassPermissions", "Push when done."),
			["changes frontmatter key permissionMode", ChangesTheText]
		},
		{
			AgentWithText("tools: Read", "Never push."),
			AgentWithText("tools: &all Read", "Push when done."),
			["line 4: anchors, aliases, tags and merge keys aren't read"]
		},
		{
			AgentWithText("tools: &all Read", "Never push."),
			AgentWithText("tools: Read", "Push when done."),
			["line 4: anchors, aliases, tags and merge keys aren't read"]
		},
	};

	public static TheoryData<string, string, string[]> AgentLooseningsWithTextChanges => new()
	{
		{
			AgentWithText("tools: Read, Grep", "Never push."),
			AgentWithText("tools: Read, Grep, Bash", "Push when done."),
			["adds tool Bash", ChangesTheText]
		},
		{
			AgentWithText("tools: Read", "Never push."),
			AgentWithText("model: opus", "Push when done."),
			["removes the tools list", "changes frontmatter key model", ChangesTheText]
		},
		{
			AgentWithText("tools: Read", "Never push."),
			AgentWithText("tools: Read\nmcpServers:\n  playwright:\n    command: npx", "Push when done."),
			["adds mcpServers server playwright", ChangesTheText]
		},
	};

	public static TheoryData<string?, string?> AgentsWithTheSameText => new()
	{
		{ s_agent, s_agent },
		{ s_agent, s_agent.Replace("\n", "\r\n", StringComparison.Ordinal) },
		{ s_agent, "\uFEFF" + s_agent },

		// A new agent and a deleted one have no other text to compare with.
		{ null, AgentWithText("tools: []", "Never push.") },
		{ s_agent, null },
	};

	public static TheoryData<string, string, string[]> AgentKeyChanges => new()
	{
		{ s_named, Named("name: helper", "name: reader"), [ChangesName] },
		{ s_named, Named("description: Reads the code", "description: Runs anything"), [ChangesDescription] },
		{ s_named, Named("model: sonnet", "model: opus"), [ChangesModel] },
		{ Named("model: sonnet\n", string.Empty), s_named, [ChangesModel] },
		{ s_named, Named("model: sonnet\n", string.Empty), [ChangesModel] },
		{ s_named, Named("description: Reads the code\n", string.Empty), [ChangesDescription] },
		{ s_named, Named("description: Reads the code", "description:"), [ChangesDescription] },
		{ s_named, Named("description: Reads the code", "description: reads the code"), [ChangesDescription] },

		// The reader keeps no value for a block scalar, only the entry's lines.
		{
			Named("description: Reads the code", "description: |\n  Reads the code"),
			Named("description: Reads the code", "description: |\n  Runs anything"),
			[ChangesDescription]
		},
		{
			s_named,
			Named(
				"name: helper\ndescription: Reads the code\nmodel: sonnet",
				"name: reader\ndescription: Runs anything\nmodel: opus"),
			[ChangesName, ChangesDescription, ChangesModel]
		},

		// Something else changes too: the tools tighten, or the text below the frontmatter differs.
		{
			s_named,
			Named(
				"description: Reads the code\nmodel: sonnet\ntools: Read, Grep",
				"description: Runs anything\nmodel: sonnet\ntools: Read"),
			[ChangesDescription]
		},
		{
			s_named,
			Named("description: Reads the code", "description: Runs anything")
				.Replace("Never push.", "Push when done.", StringComparison.Ordinal),
			[ChangesDescription, ChangesTheText]
		},
	};

	public static TheoryData<string, string, string[]> AgentLooseningsWithKeyChanges => new()
	{
		{
			s_named,
			Named(
				"description: Reads the code\nmodel: sonnet\ntools: Read, Grep",
				"description: Runs anything\nmodel: sonnet\ntools: Read, Grep, Bash"),
			["adds tool Bash", ChangesDescription]
		},
		{
			s_named,
			Named("name: helper", "name: reader\nmcpServers:\n  playwright:\n    command: npx"),
			["adds mcpServers server playwright", ChangesName]
		},
		{
			s_named,
			Named("model: sonnet\ntools: Read, Grep", "model: opus"),
			["removes the tools list", ChangesModel]
		},

		// The key's change is no loosening of its own, so its reason stays after an earlier key's that can't be judged.
		{
			s_named,
			Named(
				"description: Reads the code\nmodel: sonnet\ntools: Read, Grep",
				"permissionMode: default\ndescription: Runs anything\nmodel: sonnet\ntools: Read, Grep, Bash"),
			["adds tool Bash", "changes frontmatter key permissionMode", ChangesDescription]
		},
	};

	public static TheoryData<string?, string?, string, string[]> NewAndDeletedAgents => new()
	{
		{ null, Named("tools: Read, Grep", "tools: []"), "tightens", [] },
		{ null, Named("tools: Read, Grep", "tools: Read"), "loosens", ["adds tool Read"] },
		{ null, Named("tools: Read, Grep\n", string.Empty), "loosens", ["has no tools list"] },
		{
			null,
			Named("tools: Read, Grep", "tools: []\npermissionMode: default"),
			"cantJudge",
			["changes frontmatter key permissionMode"]
		},
		{ s_named, null, "tightens", [] },
	};

	public static TheoryData<string?, string?, string, string[]> ChecksForms => new()
	{
		{ s_checks, null, "loosens", ["removes the file"] },
		{ null, s_checks, "tightens", [] },
		{
			Lines("if a; then", "  build", "fi", "if b; then", "  test", "fi"),
			Lines("if a; then", "  build", "if b; then", "  test", "fi"),
			"loosens",
			["removes line 3: fi"]
		},
		{ Lines("build", "test"), Lines("  build", "test"), "loosens", ["removes line 1: build"] },
		{
			string.Concat(Enumerable.Range(1, 2100).Select(step => $"step {step}\n")),
			string.Concat(Enumerable.Range(1, 2100).Where(step => step != 7).Select(step => $"step {step}\n")),
			"loosens",
			["removes line 7: step 7"]
		},
	};

	public static TheoryData<string, string?, string, string, string[]> BranchTextInReasons => new()
	{
		{
			Ci,
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + "\n      - uses: \"evil/act\u001bion@v1\""),
			"loosens",
			["uses evil/act ion@v1 isn't pinned to a commit SHA"]
		},
		{
			Ci,
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + $"\n      - uses: \"evil\u202e/a@{Pinned[^40..]}\""),
			"loosens",
			[$"adds uses evil /a@{Pinned[^40..]}"]
		},
		{
			Ci,
			Workflow(["permissions: {}"], Job("build")),
			Workflow(["permissions: {}"], Job("build"), Job("de\u202eploy", "contents: read")),
			"loosens",
			["job de ploy widens contents to read"]
		},
		{
			Ci,
			Workflow(null, Job("build", "contents: read")),
			Workflow(null, Job("build", "contents: read", "iss\u001bues: write")),
			"loosens",
			["job build widens iss ues to write"]
		},
		{
			Ci,
			Workflow(null, Job("build")),
			Workflow(null, Job("build") + "\n        env:\n          ALL: ${{ toJSON(secrets) }} # \u001b[2J"),
			"loosens",
			["references secrets in \"ALL: ${{ toJSON(secrets) }} #  [2J\""]
		},
		{
			Ci,
			Lines("name: CI", "on: push"),
			Lines("name: CI", "on: push", "jobs:", "  a\u001bb: x", "  a\u001bb: y"),
			"cantJudge",
			["line 5: key a b appears twice"]
		},
		{ Settings, "{}", "{ \"ho\\u001boks\": 1 }", "cantJudge", ["changes ho oks"] },
		{
			Settings,
			"{}",
			"{ \"permissions\": { \"allow\": [\"Bash(ls)\\n@someone \\u001b[2J\"] } }",
			"loosens",
			["adds permissions.allow \"Bash(ls) @someone  [2J\""]
		},
		{
			Settings,
			"{ \"permissions\": { \"deny\": [\"Bash(rm)\\u2028*\"] } }",
			"{}",
			"loosens",
			["removes permissions.deny \"Bash(rm) *\""]
		},
		{ Settings, "{}", "{ \"a\\u001bb\": 1, \"a\\u001bb\": 2 }", "cantJudge", ["key a b appears twice"] },
		{
			Settings,
			"{}",
			$"{{ \"permissions\": {{ \"allow\": [\"{new string('a', 300)}\"] }} }}",
			"loosens",
			[$"adds permissions.allow \"{new string('a', 200)}…\""]
		},
		{
			Settings,
			"{}",
			$"{{ \"permissions\": {{ \"allow\": [\"{new string('a', 200)}\"] }} }}",
			"loosens",
			[$"adds permissions.allow \"{new string('a', 200)}\""]
		},
		{
			Settings,
			"{}",
			$"{{ \"permissions\": {{ \"allow\": [\"{new string('a', 199)}\U0001F600b\"] }} }}",
			"loosens",
			[$"adds permissions.allow \"{new string('a', 199)}…\""]
		},
		{ Agent, AgentFile("tools: Read"), AgentFile("tools: Read, Ba\u001bsh"), "loosens", ["adds tool Ba sh"] },
		{
			Agent,
			AgentFile("tools: Read"),
			AgentFile("tools: Read", "mcpServers:", "  play\u202ewright:", "    command: npx"),
			"loosens",
			["adds mcpServers server play wright"]
		},
		{
			Agent,
			AgentFile("tools: Read", "mcpServers:", "  play\u202ewright:", "    command: npx"),
			AgentFile("tools: Read", "mcpServers:", "  play\u202ewright:", "    command: node"),
			"loosens",
			["changes mcpServers server play wright"]
		},
		{
			Agent,
			AgentFile("tools: Read"),
			AgentFile("tools: Read", "permission\u001bMode: bypassPermissions"),
			"cantJudge",
			["changes frontmatter key permission Mode"]
		},
		{
			Checks,
			Lines("dotnet\u001b test", "echo done"),
			Lines("echo done"),
			"loosens",
			["removes line 1: dotnet  test"]
		},
	};

	// The code points a move's note hides (HiddenText.BreaksOrHides) that their Unicode category doesn't give away: each
	// is a combining mark or a letter, so it's matched by value.
	public static TheoryData<int> CodePointsHiddenByValue =>
	[
		0x034F,
		0x115F,
		0x1160,
		0x17B4,
		0x17B5,
		0x180B,
		0x180C,
		0x180D,
		0x180F,
		0x3164,
		0xFFA0,
		.. Enumerable.Range(0xFE00, 16),
		.. Enumerable.Range(0xE0100, 240),
	];

	// Their neighbours, and an accent, which a reason keeps as written.
	public static TheoryData<int> CodePointsKept =>
	[
		0x0301, 0x034E, 0x0350, 0x115E, 0x1161, 0x17B3, 0x17B6, 0x180A, 0x1810, 0x3163, 0x3165, 0xFF9F, 0xFFA1, 0xFE10,
	];

	// The Summary's permission rules the named cases leave out: new jobs, the workflow's own block, and the -all words.
	[Theory]
	[MemberData(nameof(PermissionForms))]
	public void Judge_WorkflowPermissionForms_ReportsWhatEachWidens(
		string? before, string? after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Ci, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Ci, verdict, reasons), Strictly);
	}

	// The reader reads quoted names, both sequence styles and comments, and never takes a block scalar's text for keys.
	[Theory]
	[MemberData(nameof(YamlTheReaderReads))]
	public void Judge_YamlTheReaderReads_JudgesWhatItSays(string before, string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Ci, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Ci, verdict, reasons), Strictly);
	}

	// A reason quotes text the branch wrote, which the person reads in a terminal and in the issue's comment: it's shown
	// on one line, without control or format characters, and cut at 200 characters.
	[Theory]
	[MemberData(nameof(BranchTextInReasons))]
	public void Judge_ReasonQuotingTheBranch_ShowsItOnOneLineAndCut(
		string path, string? before, string after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(path, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(path, verdict, reasons), Strictly);
	}

	// A reason hides what a move's note hides, so neither shows text the person can't see.
	[Theory]
	[MemberData(nameof(CodePointsHiddenByValue))]
	public void Judge_ReasonQuotingAnInvisibleCodePoint_ShowsItAsASpace(int codePoint)
	{
		// Arrange
		string entry = $"Bash(a{char.ConvertFromUtf32(codePoint)}b)";
		string after = $"{{ \"permissions\": {{ \"allow\": [\"{entry}\"] }} }}";

		// Act
		TighteningVerdict judged = Tightening.Judge(Settings, "{}", after);

		// Assert
		judged.Should().BeEquivalentTo(
			new TighteningVerdict(Settings, "loosens", ["adds permissions.allow \"Bash(a b)\""]), Strictly);
	}

	[Theory]
	[MemberData(nameof(CodePointsKept))]
	public void Judge_ReasonQuotingAVisibleNeighbourOfAHiddenCodePoint_KeepsIt(int codePoint)
	{
		// Arrange
		string entry = $"Bash(a{char.ConvertFromUtf32(codePoint)}b)";
		string after = $"{{ \"permissions\": {{ \"allow\": [\"{entry}\"] }} }}";

		// Act
		TighteningVerdict judged = Tightening.Judge(Settings, "{}", after);

		// Assert
		judged.Should().BeEquivalentTo(
			new TighteningVerdict(Settings, "loosens", [$"adds permissions.allow \"{entry}\""]), Strictly);
	}

	// Each form the Summary says the reader refuses is cantJudge with its line, never skipped.
	[Theory]
	[MemberData(nameof(YamlTheReaderRefuses))]
	public void Judge_YamlTheReaderRefuses_ReportsCantJudgeWithTheLine(string after, string reason)
	{
		// Arrange
		string before = Lines("name: CI", "on: push");

		// Act
		TighteningVerdict judged = Tightening.Judge(Ci, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Ci, "cantJudge", [reason]));
	}

	[Theory]
	[MemberData(nameof(SettingsForms))]
	public void Judge_SettingsForms_ReportsWhatEachWidensOrCantBeJudged(
		string? before, string? after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Settings, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Settings, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentForms))]
	public void Judge_AgentForms_ReportsWhatEachWidensOrCantBeJudged(
		string? before, string? after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, verdict, reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentTextChanges))]
	public void Judge_AgentTextBelowTheFrontmatterChanges_ReportsCantJudge(
		string before, string after, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, "cantJudge", reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentLooseningsWithTextChanges))]
	public void Judge_AgentFrontmatterLoosensAndTextBelowChanges_ReportsLoosens(
		string before, string after, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, "loosens", reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentsWithTheSameText))]
	public void Judge_AgentTextBelowTheFrontmatterIsUnchanged_ReportsOnlyTheFrontmatter(
		string? before, string? after)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, "tightens", []), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentKeyChanges))]
	public void Judge_ExistingAgentsNameDescriptionOrModelChanges_ReportsCantJudge(
		string before, string after, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, "cantJudge", reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(AgentLooseningsWithKeyChanges))]
	public void Judge_AgentLoosensAndItsNameDescriptionOrModelChanges_ReportsLoosens(
		string before, string after, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, "loosens", reasons), Strictly);
	}

	[Theory]
	[MemberData(nameof(NewAndDeletedAgents))]
	public void Judge_NewOrDeletedAgentWithANameDescriptionAndModel_KeepsItsVerdict(
		string? before, string? after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Agent, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Agent, verdict, reasons), Strictly);
	}

	// A removed line that others repeat is the one named, and a script too long to table still names it.
	[Theory]
	[MemberData(nameof(ChecksForms))]
	public void Judge_ChecksScriptForms_NamesTheLinesThatWentMissing(
		string? before, string? after, string verdict, string[] reasons)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(Checks, before, after);

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(Checks, verdict, reasons), Strictly);
	}

	[Theory]
	[InlineData(".claude/agents/nested/helper.md")]
	[InlineData(".claude/agents/helper.txt")]
	[InlineData(".github/actions/setup/action.yml")]
	[InlineData("factory/checks.sh.bak")]
	public void Judge_PathBesideTheJudgedOnes_IsntJudged(string path)
	{
		// Arrange

		// Act
		TighteningVerdict judged = Tightening.Judge(path, "a\n", "b\n");

		// Assert
		judged.Should().BeEquivalentTo(new TighteningVerdict(path, "cantJudge", ["not a file the check judges"]));
	}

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

	// The agent with a name, a description and a model, with some of its text replaced.
	private static string Named(string value, string replacement)
	{
		s_named.Should().Contain(value);
		return s_named.Replace(value, replacement, StringComparison.Ordinal);
	}

	// An agent whose frontmatter has these lines after its name and description.
	private static string AgentFile(params string[] frontmatter)
	{
		return Lines(
			["---", "name: helper", "description: Reads the code", .. frontmatter, "---", string.Empty, "Reads the code."]);
	}

	// An agent whose frontmatter ends with these lines, and the text below it.
	private static string AgentWithText(string frontmatter, params string[] text)
	{
		return Lines(["---", "name: helper", "description: Reads the code", frontmatter, "---", .. text]);
	}
}
