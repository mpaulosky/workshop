#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's cost: dotnet run factory/bin/cost.cs -- <issue>, or -- --run <session id> for an orchestrator's own.
// The adding up lives in Workshop.Costs, where the tests cover it; this file only finds the repository and Claude
// Code's sessions, and wires them up.
using Workshop;
using Workshop.Costs;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync("cost: run this inside the repository; no factory/config.json was found above here.")
		.ConfigureAwait(false);
	return 1;
}

Outcome<PriceList> prices = PriceList.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (prices.Value is not PriceList list)
{
	await Console.Error.WriteLineAsync($"{prices.ErrorCode}: {prices.Message}").ConfigureAwait(false);
	return 1;
}

// Claude Code keeps its sessions under CLAUDE_CONFIG_DIR when it's set, otherwise under ~/.claude.
string claudeFolder = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } configured
	? configured
	: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
string projects = CostCli.ProjectsFolder(claudeFolder, root.FullName);
return await new CostCli(root.FullName, projects, list, Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
