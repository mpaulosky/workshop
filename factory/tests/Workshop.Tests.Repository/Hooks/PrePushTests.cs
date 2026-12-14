// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PrePushTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Diagnostics;

namespace Workshop.Tests.Repository.Hooks;

// .github/hooks/pre-push runs factory/checks.sh. A check that runs git in a temp folder with the hook's GIT_DIR still
// set changes the repository itself: a git init there flips core.bare to true and breaks the main checkout. Each test
// copies the real hook into a scratch repository, with a stand-in checks.sh, and pushes from a linked worktree, where
// that happens. The hook watches only the shared config and the checked-out branch, so other sessions can work on.
public sealed class PrePushTests
{
	// What such a check does: git init in a temp folder, with the hook's GIT_DIR and GIT_INDEX_FILE inherited.
	private const string InitInTempFolder = "cd \"$(mktemp -d)\" && git init -q";

	[Fact]
	public async Task PrePush_ChecksThatChangeTheRepositorysConfig_RefusesThePush()
	{
		// Arrange
		string checks = InitInTempFolder;

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.ExitCode.Should().NotBe(0);
		result.RemoteHasBranch.Should().BeFalse();
	}

	[Fact]
	public async Task PrePush_ChecksThatChangeTheRepositorysConfig_NamesTheChangeAndHowToRestoreIt()
	{
		// Arrange
		string checks = InitInTempFolder;

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.Output.Should().Contain("core.bare=true");
		result.Output.Should().Contain("git config core.bare false");
	}

	[Fact]
	public async Task PrePush_FailingChecksThatChangeTheRepositorysConfig_StillNamesTheChange()
	{
		// Arrange
		string checks = InitInTempFolder + "; exit 1";

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.ExitCode.Should().NotBe(0);
		result.Output.Should().Contain("core.bare=true");
	}

	[Fact]
	public async Task PrePush_ChecksThatCommitOnTheCheckedOutBranch_RefusesThePush()
	{
		// Arrange
		string checks = "git commit -q --allow-empty -m stray";

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.ExitCode.Should().NotBe(0);
		result.Output.Should().Contain("+ HEAD refs/heads/feature/1-test");
	}

	// Another session in the same repository, with its own environment: it moves main, tags, adds a branch with
	// tracking config and a worktree while this push's checks run. None of that is the checks' doing.
	[Fact]
	public async Task PrePush_AnotherSessionChangingOtherBranchesTagsAndWorktrees_Pushes()
	{
		// Arrange
		string checks = """
			(unset GIT_DIR GIT_INDEX_FILE GIT_WORK_TREE; cd "$SCRATCH/main" && git commit -q --allow-empty -m other &&
				git tag v9 && git worktree add -q ../wt2 -b feature/2-other && git config branch.feature/2-other.remote origin)
			""";

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.ExitCode.Should().Be(0, result.Output);
		result.RemoteHasBranch.Should().BeTrue();
	}

	[Fact]
	public async Task PrePush_ChecksThatChangeNothing_Pushes()
	{
		// Arrange
		string checks = "exit 0";

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.ExitCode.Should().Be(0, result.Output);
		result.RemoteHasBranch.Should().BeTrue();
	}

	[Fact]
	public async Task PrePush_FailingChecksThatChangeNothing_RefusesThePushWithoutAGuardMessage()
	{
		// Arrange
		string checks = "exit 1";

		// Act
		PushResult result = await PushAsync(checks);

		// Assert
		result.ExitCode.Should().NotBe(0);
		result.Output.Should().NotContain("changed this repository");
	}

	[Fact]
	public async Task PrePush_DeletingABranch_PushesWithoutRunningTheChecks()
	{
		// Arrange
		string checks = "exit 1";

		// Act
		PushResult result = await PushAsync(checks, deleteBranch: true);

		// Assert
		result.ExitCode.Should().Be(0, result.Output);
		result.RemoteHasBranch.Should().BeFalse();
	}

	private sealed record PushResult(int ExitCode, string Output, bool RemoteHasBranch);

	// Builds a repository whose factory/checks.sh runs the given commands, pushes a feature branch from a linked worktree
	// through the real hook, and reports the push's exit code and output, and whether the branch reached the remote. With
	// deleteBranch the branch reaches the remote without the hook first, and the push through the hook deletes it.
	private static async Task<PushResult> PushAsync(string checks, bool deleteBranch = false)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		string hook = Path.Combine(RepositoryRoot.Find(), ".github", "hooks", "pre-push");
		string scratch = Directory.CreateTempSubdirectory("pre-push-test-").FullName;

		try
		{
			const string script = """
				set -euo pipefail
				cd "$SCRATCH"
				git init -q --bare remote.git
				git init -q -b main main
				cd main
				mkdir -p .github/hooks factory
				cp "$HOOK" .github/hooks/pre-push
				printf '#!/usr/bin/env bash\n%s\n' "$CHECKS" > factory/checks.sh
				chmod +x .github/hooks/pre-push factory/checks.sh
				git add -A
				git commit -q -m init
				git config core.hooksPath .github/hooks
				git remote add origin ../remote.git
				git worktree add -q ../wt -b feature/1-test
				cd ../wt
				set +e
				if [[ -n "$DELETE" ]]; then
					git push -q --no-verify origin feature/1-test
					git push -q origin --delete feature/1-test 2>&1
				else
					git push -q origin feature/1-test 2>&1
				fi
				echo "PUSH_EXIT=$?"
				git --git-dir=../remote.git rev-parse -q --verify refs/heads/feature/1-test >/dev/null && echo REMOTE_HAS_BRANCH
				""";

			ProcessStartInfo start = new("bash")
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			start.ArgumentList.Add("-c");
			start.ArgumentList.Add(script);

			// The scratch repository is the only one these commands may touch: drop any repository the test run inherited,
			// and any user or system git config.
			foreach (string name in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.Ordinal)).ToList())
			{
				start.Environment.Remove(name);
			}

			start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
			start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
			start.Environment["GIT_AUTHOR_NAME"] = "test";
			start.Environment["GIT_AUTHOR_EMAIL"] = "test@example.invalid";
			start.Environment["GIT_COMMITTER_NAME"] = "test";
			start.Environment["GIT_COMMITTER_EMAIL"] = "test@example.invalid";
			start.Environment["SCRATCH"] = scratch;
			start.Environment["HOOK"] = hook;
			start.Environment["CHECKS"] = checks;
			start.Environment["DELETE"] = deleteBranch ? "1" : "";

			using Process process = Process.Start(start) ?? throw new InvalidOperationException("bash didn't start.");
			Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
			Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
			await process.WaitForExitAsync(cancellationToken);
			string output = await stdout + await stderr;

			string exitLine = output.Split('\n').LastOrDefault(line => line.StartsWith("PUSH_EXIT=", StringComparison.Ordinal))
				?? throw new InvalidOperationException($"The scratch repository wasn't set up:\n{output}");
			int exitCode = int.Parse(exitLine["PUSH_EXIT=".Length..], System.Globalization.CultureInfo.InvariantCulture);
			bool remoteHasBranch = output.Split('\n').Contains("REMOTE_HAS_BRANCH");

			return new PushResult(exitCode, output, remoteHasBranch);
		}
		finally
		{
			Directory.Delete(scratch, recursive: true);
		}
	}
}
