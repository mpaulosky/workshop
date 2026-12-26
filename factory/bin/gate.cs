#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's gate: dotnet run --no-launch-profile factory/bin/gate.cs -- <issue>, the flag keeping a launch profile
// beside it from setting its environment. The checks live in Workshop.Gates, where the tests cover them; this file only
// finds the repository and wires them up. checks.sh runs its other form,
// gate.cs -- --long-lines <tree>, from its own repository, so the width is that repository's gate.maxLineWidth and the
// files it leaves out are those its factory/workshop.json lists as owned; with no factory/config.json above, that form
// judges every file by the Gate's default width, and with no factory/workshop.json, as in the Workshop's own
// repository, it leaves none out.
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

bool longLines = args is ["--long-lines", ..];
if (root is null && !longLines)
{
	await Console.Error.WriteLineAsync("gate: run this inside the repository; no factory/config.json was found above here.")
		.ConfigureAwait(false);
	return 1;
}

string rootPath = root?.FullName ?? Environment.CurrentDirectory;
WorkshopConfig? settings = null;
if (root is not null)
{
	Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(rootPath, "factory", "config.json"));
	if (config.Value is null)
	{
		await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
		return 1;
	}

	settings = config.Value;
}

// The checks come from this checkout, never from the job's worktree.
ProcessCommandRunner git = new("git");
Gate gate = new(
	git,
	new GitBranchChanges(git),
	new ProcessCommandRunner(Path.Combine(rootPath, "factory", "checks.sh")),
	settings?.ProtectedPaths ?? [],
	settings?.HumanPaths ?? [],
	new JobFolders(rootPath),
	TimeProvider.System,
	new GitHubOriginCheck(
	git, new ProcessCommandRunner("gh"), settings?.Repository,
	TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable))),
	settings?.GateRules,
	settings?.UiPathRules,
	OwnedFiles.ForRepository(root?.FullName),
	// The checked repository and the push's are made in the person's cache folder, which sandboxed commands can't
	// write, never in the system's temporary folder.
	new GitProtectedPatch(git, GateFolder.Cache()),
	// The baseline counts in that cache folder too: without it every count is refused.
	scratchFolder: GateFolder.Cache(),
	trustedBuildFiles: TrustedBuildFiles.Parse(Environment.GetEnvironmentVariable(TrustedBuildFiles.Variable)),
	// The push goes to the configured repository only when the person's environment vouches for it, as the origin
	// check does: sandboxed commands can write the config, and the checkout's origin, but not that variable.
	branchPush: new GitBranchPush(
		git, settings?.Repository,
		TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)),
		GateFolder.Cache()),
	// Whether a person reviews a job's protected changes is this checkout's to say, never the job's worktree's.
	personReviewsProtected: settings?.PersonReviewsProtected ?? true,
	// A count a job's commands could write would lower the bar for every later job, so it's kept in that folder too.
	testedTreeFolder: GateFolder.Cache());
return await new GateCli(gate, Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
