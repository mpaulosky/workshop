#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The Workshop's retro: dotnet run --no-launch-profile factory/bin/retro.cs -- [--since <issue> | --since
// <yyyy-mm-dd>]. It counts what happened to the jobs, from their folders, and prints Markdown for /workshop retro. The
// counting lives in Workshop.Retros, where the tests cover it; this file only finds the repository and wires it up.
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Retros;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync("retro: run this inside the repository; no factory/config.json was found above here.")
		.ConfigureAwait(false);
	return 1;
}

return await new RetroCli(
		new JobFolders(root.FullName), new ProcessCommandRunner("git"), Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
