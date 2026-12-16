#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's router: dotnet run --no-launch-profile factory/bin/route.cs -- <issue>. The routing lives in
// Workshop.Routing, where the tests cover it; this file only finds the repository and wires it up.
using Workshop;
using Workshop.Config;
using Workshop.Jobs;
using Workshop.Routing;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync("route: run this inside the repository; no factory/config.json was found above here.")
		.ConfigureAwait(false);
	return 1;
}

Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
	return 1;
}

return await new RouteCli(new JobFolders(root.FullName), settings.Routing, Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
