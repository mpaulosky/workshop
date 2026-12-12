// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SecretListingHookTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Workshop.Tests.Repository.Agents;

// A session once printed secret values by masking them by key name (#90), so the hook lets only the names-only form of
// the listing through.
public sealed class SecretListingHookTests
{
	private const string HookPath = ".claude/hooks/block-secret-listing.sh";

	[Theory]
	[InlineData("dotnet user-secrets list")]
	[InlineData("dotnet user-secrets list --project src/UI")]
	[InlineData("dotnet user-secrets --project src/UI list")]
	[InlineData("dotnet user-secrets list --project src/UI | sed -E 's/(Secret = ).*/\\1<set>/'")]
	[InlineData("for p in src/AppHost src/UI; do dotnet user-secrets list --project $p 2>&1 | grep Auth0; done")]
	[InlineData("dotnet user-secrets list --json")]
	[InlineData("dotnet user-secrets list > secrets.txt")]
	[InlineData("dotnet user-secrets list | tee secrets.txt | sed -n 's/ = .*//p'")]
	[InlineData("dotnet user-secrets list | sed -n 's/ = .*//p'; dotnet user-secrets list")]
	[InlineData("dotnet user-secrets \\\n  list")]
	public async Task Hook_CommandThatWouldPrintValues_BlocksIt(string command)
	{
		// Arrange

		// Act
		(int exitCode, string error) = await RunHookAsync(command);

		// Assert
		exitCode.Should().Be(2);
		error.Should().Contain("sed -n 's/ = .*//p'");
	}

	[Theory]
	[InlineData("dotnet user-secrets list --project src/UI | sed -n 's/ = .*//p'")]
	[InlineData("dotnet user-secrets list -p src/UI 2>&1 | sed -n 's/ = .*//p' | sort")]
	[InlineData("dotnet user-secrets set Auth0:RoleClaimType https://example/roles --project src/UI")]
	[InlineData("dotnet user-secrets remove Auth0:RoleClaimType --project src/UI")]
	[InlineData("git status")]
	public async Task Hook_CommandThatPrintsNoValues_AllowsIt(string command)
	{
		// Arrange

		// Act
		(int exitCode, string error) = await RunHookAsync(command);

		// Assert
		exitCode.Should().Be(0, error);
	}

	[Fact]
	public void Settings_BashToolCalls_RunTheHook()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), ".claude", "settings.json");

		// Act
		using JsonDocument settings = JsonDocument.Parse(File.ReadAllText(path));

		// Assert
		settings.RootElement.GetProperty("hooks").GetProperty("PreToolUse").EnumerateArray()
			.Where(entry => entry.GetProperty("matcher").GetString() == "Bash")
			.SelectMany(entry => entry.GetProperty("hooks").EnumerateArray())
			.Select(hook => hook.GetProperty("command").GetString())
			.Should().ContainSingle(command => command!.EndsWith(HookPath, StringComparison.Ordinal));
	}

	// Runs the hook as Claude Code does: the tool call as JSON on stdin, with exit code 2 refusing it.
	private static async Task<(int ExitCode, string Error)> RunHookAsync(string command)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		ProcessStartInfo start = new("bash")
		{
			RedirectStandardInput = true,
			RedirectStandardError = true,
		};
		start.ArgumentList.Add(Path.Combine(RepositoryRoot.Find(), HookPath));

		using Process process = Process.Start(start) ?? throw new InvalidOperationException("bash didn't start.");
		string input = new JsonObject { ["tool_name"] = "Bash", ["tool_input"] = new JsonObject { ["command"] = command } }
			.ToJsonString();
		await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
		process.StandardInput.Close();
		string error = await process.StandardError.ReadToEndAsync(cancellationToken);
		await process.WaitForExitAsync(cancellationToken);

		return (process.ExitCode, error);
	}
}
