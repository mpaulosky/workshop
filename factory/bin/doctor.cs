#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// Checks a repository has what the Workshop needs beyond its files, and with --fix makes what it can: dotnet run
// --no-launch-profile factory/bin/doctor.cs -- [--fix] [--repo <path>]. The checks live in Workshop.Setup.Doctor, where
// the tests cover them; this file only wires it up. On CI (CI=true) the clone's hook and test baseline aren't checked.
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Setup;

bool onCi = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
return await new DoctorCli(
	Environment.CurrentDirectory, new ProcessCommandRunner("git"), new ProcessCommandRunner("gh"), onCi,
	Environment.GetEnvironmentVariable(TrustedRepositories.Variable), Console.Out, Console.Error)
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
