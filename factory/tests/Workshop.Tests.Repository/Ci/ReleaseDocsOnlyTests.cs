// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ReleaseDocsOnlyTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

using System.Diagnostics;

namespace Workshop.Tests.Repository.Ci;

// CI builds and tests nothing for a pull request that factory/release-docs-only.sh accepts, so it must accept only the
// files the release workflow writes.
public sealed class ReleaseDocsOnlyTests
{
	[Theory]
	[InlineData("docs/blogs/2026-12-07-pr-88-fix-auth.md\ndocs/blogs/README.md\ndocs/index.html\nREADME.md\n")]
	[InlineData("README.md\n")]
	[InlineData("docs/index.html")]
	public async Task ReleaseDocsOnly_FilesTheReleaseWorkflowWrites_Accepts(string files)
	{
		// Arrange

		// Act
		int exitCode = await RunAsync(files);

		// Assert
		exitCode.Should().Be(0);
	}

	[Theory]
	[InlineData("")]
	[InlineData("\n")]
	[InlineData("src/UI/Program.cs\n")]
	[InlineData("README.md\nsrc/UI/Program.cs\n")]
	[InlineData("docs/plans/releases.md\n")]
	[InlineData("docs/blogs/run.sh\n")]
	[InlineData("docs/blogs/nested/post.md\n")]
	[InlineData("src/README.md\n")]
	[InlineData(".github/workflows/ci.yml\n")]
	public async Task ReleaseDocsOnly_AnyOtherFileOrNone_Refuses(string files)
	{
		// Arrange

		// Act
		int exitCode = await RunAsync(files);

		// Assert
		exitCode.Should().Be(1);
	}

	// Runs the script as CI does: the pull request's file names on stdin, one a line.
	private static async Task<int> RunAsync(string files)
	{
		CancellationToken cancellationToken = TestContext.Current.CancellationToken;
		ProcessStartInfo start = new("bash") { RedirectStandardInput = true };
		start.ArgumentList.Add(Path.Combine(RepositoryRoot.Find(), "factory", "release-docs-only.sh"));

		using Process process = Process.Start(start) ?? throw new InvalidOperationException("bash didn't start.");
		await process.StandardInput.WriteAsync(files.AsMemory(), cancellationToken);
		process.StandardInput.Close();
		await process.WaitForExitAsync(cancellationToken);

		return process.ExitCode;
	}
}
