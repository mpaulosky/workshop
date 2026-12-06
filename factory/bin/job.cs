#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's job state: dotnet run factory/bin/job.cs -- <command>. The commands live in Workshop.Jobs.JobCli,
// where the tests cover them; this file only finds the repository and wires them up.
using Workshop;
using Workshop.Config;
using Workshop.Jobs;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	Console.Error.WriteLine("job: run this inside the repository; no factory/config.json was found above here.");
	return 1;
}

Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	Console.Error.WriteLine($"{config.ErrorCode}: {config.Message}");
	return 1;
}

JobStore store = new(Path.Combine(root.FullName, "factory", "jobs"));
return new JobCli(store, settings, TimeProvider.System, Console.Out, Console.Error).Run(args);
