#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// Removes merged branches and worktrees: dotnet run --no-launch-profile factory/bin/clean.cs -- [--dry-run]. The
// command lives in Workshop.Cleanup.CleanCli, where the tests cover it; this file only finds the repository and wires
// it up.
using Workshop;
using Workshop.Cleanup;
using Workshop.Config;
using Workshop.Gates;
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

// A config that can't be read names no repository clean.cs could trust, so it's refused as job.cs refuses it.
Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
	return 1;
}

// Remote branches are read and deleted only at the repository the config names, and only when the person's own
// variable lists it; the pull requests are asked for in that same repository; and clean.cs's own repository is made
// in the person's cache folder, which sandboxed commands can't write.
return await new CleanCli(
	root.FullName, new ProcessCommandRunner("git"),
	CleanCli.PullRequests(
		new ProcessCommandRunner("gh"), settings.Repository,
		TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable))),
	Console.Out, Console.Error, settings.Repository,
	TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)),
	GateFolder.Cache())
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
