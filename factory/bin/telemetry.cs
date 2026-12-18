#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// A job's readable report: dotnet run --no-launch-profile factory/bin/telemetry.cs -- <issue>. It writes
// factory/jobs/<issue>/report.md from the job's history and, when WORKSHOP_TELEMETRY_DIR names the OpenTelemetry
// Collector's folder of Claude Code's telemetry, its agent runs and script calls. The work lives in Workshop.Telemetry,
// where the tests cover it; this file only finds the repository and Claude Code's sessions, and wires them up.
using Workshop.Costs;
using Workshop.Telemetry;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync(
		"telemetry: run this inside the repository; no factory/config.json was found above here.").ConfigureAwait(false);
	return 1;
}

string claudeFolder = CostCli.ClaudeFolder(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"));
string projects = CostCli.ProjectsFolder(claudeFolder, root.FullName);
return await new TelemetryCli(
		root.FullName, projects, Environment.GetEnvironmentVariable("WORKSHOP_TELEMETRY_DIR"), Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
