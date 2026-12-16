#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's job state: dotnet run factory/bin/job.cs -- <command>. Workshop.Jobs.Pipeline makes every decision and
// JobCli parses and prints, where the tests cover them; this file only finds the repository and wires them up.
using Workshop;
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
GhIssueTracker issues = new(gh);
GhPullRequests pulls = new(gh);

// A merge writes the job's cost.json as cost.cs does, from Claude Code's sessions under CLAUDE_CONFIG_DIR or ~/.claude;
// a price list that won't load only turns that into a warning on the merge.
string configPath = Path.Combine(root.FullName, "factory", "config.json");
string claudeFolder = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } configured
	? configured
	: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
Outcome<PriceList> prices = PriceList.Load(configPath);
IJobCosts costs = prices.Value is PriceList list
	? new JobCosts(root.FullName, CostCli.ProjectsFolder(claudeFolder, root.FullName), list)
	: new NoPrices($"{prices.ErrorCode}: {prices.Message}");
Pipeline pipeline = new(
	folders, settings, issues, pulls, TimeProvider.System, new GitProtectedPatch(new ProcessCommandRunner("git")), costs);
return await new JobCli(pipeline, Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);

internal sealed class NoPrices(string reason) : IJobCosts
{
	public Task<Outcome<JobCost>> WriteAsync(int issue, CancellationToken cancellationToken)
	{
		return Task.FromResult(Outcome<JobCost>.Fail("Cost.NoPrices", reason));
	}
}
