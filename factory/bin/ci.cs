#:project ../src/Workshop/Workshop.csproj
#:property RestorePackagesWithLockFile=false

// This repository's CI needs, from the ci section of factory/config.json: dotnet run --no-launch-profile
// factory/bin/ci.cs -- --env "$GITHUB_ENV" --output "$GITHUB_OUTPUT" --setup <script>. ci.yml runs it before Run
// checks; the rules live in Workshop.Ci, where the tests cover them.
using Workshop.Ci;

return await new CiCli(Console.Out, Console.Error, Directory.GetCurrentDirectory())
	.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
