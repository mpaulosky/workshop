#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's job state: dotnet run --no-launch-profile factory/bin/job.cs -- <command>. Workshop.Jobs.Pipeline
// makes every decision and JobCli parses and prints, where the tests cover them; this file only finds the repository
// and wires them up.
using Workshop;
using Workshop.Cleanup;
using Workshop.Config;
using Workshop.Costs;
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
	await Console.Error.WriteLineAsync("job: run this inside the repository; no factory/config.json was found above here.").ConfigureAwait(false);
	return 1;
}

Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
	return 1;
}

JobFolders folders = new(root.FullName);
ProcessCommandRunner gh = new("gh");

// gh fills {owner}/{repo} from the checkout's origin, which sandboxed commands can change: for a repository the
// person's environment vouches for, both adapters name it themselves, as clean.cs does. With no trusted repository
// every GitHub call is refused (GitHub.Failed) and gh never runs, while a command that calls no GitHub still works.
ICommandRunner github = CleanCli.Gh(
	gh, settings.Repository,
	TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)));
GhIssueTracker issues = new(github);
GhPullRequests pulls = new(github);

// A merge writes the job's cost.json as cost.cs does, from Claude Code's sessions.
string claudeFolder = CostCli.ClaudeFolder(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"));
IJobCosts costs = JobCosts.For(root.FullName, claudeFolder);
ProcessCommandRunner git = new("git");
// A go-ahead's protected changes are read against GitHub's main, checked as gate.cs checks it.
GitHubOriginCheck origin = new(
	git, new ProcessCommandRunner("gh"), settings.Repository,
	TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)));
Pipeline pipeline = new(
	folders, settings, issues, pulls, TimeProvider.System, new GitProtectedPatch(git, GateFolder.Cache()), costs,
	new GitWorktreeBranch(git), origin: origin);
StallCheck stalls = new(folders, settings.StallRules, TimeProvider.System);
return await new JobCli(pipeline, Console.Out, Console.Error, stalls: stalls)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
