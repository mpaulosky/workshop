#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's dashboard: dotnet run --no-launch-profile factory/bin/dashboard.cs writes factory/jobs/dashboard.html,
// and dotnet run --no-launch-profile factory/bin/dashboard.cs -- --serve [port] [--open] serves it live on
// http://127.0.0.1:<dashboard.port>/ (5090 without one in factory/config.json) until Ctrl+C, and --open shows it in the
// default browser. The page lives in Workshop.Dashboards, where the tests cover it; this file only finds the repository
// and wires it up.
using Workshop;
using Workshop.Cleanup;
using Workshop.Config;
using Workshop.Dashboards;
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
	await Console.Error.WriteLineAsync("dashboard: run this inside the repository; no factory/config.json was found above here.")
		.ConfigureAwait(false);
	return 1;
}

Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
	return 1;
}

using CancellationTokenSource stop = new();
Console.CancelKeyPress += (_, press) =>
{
	press.Cancel = true;
	stop.Cancel();
};

ProcessCommandRunner git = new("git");
string repository = await RepositoryName.ReadAsync(git, root.FullName, stop.Token).ConfigureAwait(false);
JobFolders folders = new(root.FullName);

// The board runs outside the sandbox, and gh fills {owner}/{repo} from the checkout's origin, which sandboxed commands
// can change: the checks are asked only of the repository the person's environment vouches for, as job.cs asks. With
// none, each call is refused and gh never runs, so the board still shows, with the checks unknown.
ICommandRunner github = CleanCli.Gh(
	new ProcessCommandRunner("gh"), settings.Repository,
	TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable)));
LiveApproveProbe probe = new(folders, git, new GhPullRequests(github), TimeProvider.System);
LiveBuildProbe build = new(folders, git, settings.GateRules, TimeProvider.System);
return await new DashboardCli(
		folders, repository, settings.DashboardPort, TimeProvider.System, Console.Out, Console.Error,
		new ShellBrowserLauncher(), probe, settings.Repository, build, settings.StallRules)
	.RunAsync(args, stop.Token).ConfigureAwait(false);
