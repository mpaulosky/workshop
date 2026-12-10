#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's dashboard: dotnet run factory/bin/dashboard.cs writes factory/jobs/dashboard.html, and
// dotnet run factory/bin/dashboard.cs -- --serve [port] [--open] serves it live on http://127.0.0.1:5090/ until Ctrl+C,
// and --open shows it in the default browser. The page
// lives in Workshop.Dashboards, where the tests cover it; this file only finds the repository and wires it up.
using Workshop.Dashboards;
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

using CancellationTokenSource stop = new();
Console.CancelKeyPress += (_, press) =>
{
	press.Cancel = true;
	stop.Cancel();
};

return await new DashboardCli(new JobFolders(root.FullName), TimeProvider.System, Console.Out, Console.Error, new ShellBrowserLauncher())
	.RunAsync(args, stop.Token).ConfigureAwait(false);
