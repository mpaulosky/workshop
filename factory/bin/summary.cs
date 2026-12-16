#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// The checks' summary: dotnet run --no-launch-profile factory/bin/summary.cs -- <results folder>. checks.sh runs it as
// it exits; the Markdown lives in Workshop.Ci, where the tests cover it.
using Workshop.Ci;

return await new SummaryCli(Console.Out, Console.Error).RunAsync(args, CancellationToken.None).ConfigureAwait(false);
