#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's gate: dotnet run factory/bin/gate.cs -- <issue>. The checks live in Workshop.Gates, where the tests
// cover them; this file only finds the repository and wires them up.
using Workshop;
using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync("gate: run this inside the repository; no factory/config.json was found above here.")
		.ConfigureAwait(false);
	return 1;
}

Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
	return 1;
}

// The checks come from this checkout, never from the job's worktree.
ProcessCommandRunner git = new("git");
Gate gate = new(
	git,
	new GitBranchChanges(git),
	new ProcessCommandRunner(Path.Combine(root.FullName, "factory", "checks.sh")),
	settings.ProtectedPaths,
	settings.HumanPaths,
	new JobFolders(root.FullName),
	TimeProvider.System,
	settings.GateRules);
return await new GateCli(gate, Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
