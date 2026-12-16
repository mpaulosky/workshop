#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// Removes merged branches and worktrees: dotnet run --no-launch-profile factory/bin/clean.cs -- [--dry-run]. The
// command lives in Workshop.Cleanup.CleanCli, where the tests cover it; this file only finds the repository and wires
// it up.
using Workshop.Cleanup;
using Workshop.Issues;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync("clean: run this inside the repository; no factory/config.json was found above here.").ConfigureAwait(false);
	return 1;
}

return await new CleanCli(
	root.FullName, new ProcessCommandRunner("git"), new GhPullRequests(new ProcessCommandRunner("gh")), Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
