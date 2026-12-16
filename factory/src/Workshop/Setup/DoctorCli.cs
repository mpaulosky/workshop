// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DoctorCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Gates;
using Workshop.Issues;

namespace Workshop.Setup;

/// <summary>
///   The command of <c>factory/bin/doctor.cs</c>: finds the repository, runs the <see cref="Doctor" /> and prints one
///   line per check, with what to do under each one that's missing.
/// </summary>
/// <param name="currentDirectory">Where it runs; the repository is the nearest folder up with a <c>factory/config.json</c>.</param>
/// <param name="git">Runs <c>git</c>.</param>
/// <param name="gh">Runs <c>gh</c>.</param>
/// <param name="onCi">Whether it runs on CI, where a clone's hook and baseline aren't checked.</param>
/// <param name="trustedRepositories">
///   The person's <c>WORKSHOP_TRUSTED_REPOSITORIES</c>, as <see cref="TrustedRepositories.Parse" /> reads it, or null
///   when it isn't set.
/// </param>
/// <param name="output">Where the findings go.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class DoctorCli(
	string currentDirectory,
	ICommandRunner git,
	ICommandRunner gh,
	bool onCi,
	string? trustedRepositories,
	TextWriter output,
	TextWriter error)
{
	private const int AllThere = 0;
	private const int SomethingMissing = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: doctor [--fix] [--repo <path>]";

	/// <summary>
	///   Checks the repository, and with <c>--fix</c> makes what it can.
	/// </summary>
	/// <param name="args"><c>--fix</c>, and <c>--repo</c> with the repository's root, both optional.</param>
	/// <param name="cancellationToken">Cancels a call to git or GitHub.</param>
	/// <returns>0 when nothing is missing, 1 when something is or there's no repository, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		bool fix = false;
		string? repo = null;
		for (int i = 0; i < args.Count; i++)
		{
			switch (args[i])
			{
				case "--fix":
					fix = true;
					break;
				case "--repo" when i + 1 < args.Count:
					repo = Path.GetFullPath(args[++i], currentDirectory);
					break;
				default:
					await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
					return BadArguments;
			}
		}

		string? root = repo ?? FindRoot(currentDirectory);
		if (root is null)
		{
			await error.WriteLineAsync(
				"doctor: run this inside the repository, or name it with --repo; no factory/config.json was found above here."
					.AsMemory(), cancellationToken).ConfigureAwait(false);
			return SomethingMissing;
		}

		IReadOnlyList<DoctorFinding> findings = await new Doctor(
				root, git, gh, cloneChecks: !onCi,
				TrustedRepositories.Parse(trustedRepositories))
			.ExamineAsync(fix, cancellationToken).ConfigureAwait(false);
		await output.WriteLineAsync($"The Workshop's doctor, in {root}:".AsMemory(), cancellationToken).ConfigureAwait(false);
		int width = findings.Max(finding => finding.Check.Length);
		foreach (DoctorFinding finding in findings)
		{
			string line = string.Create(
				CultureInfo.InvariantCulture, $"  {Label(finding.Status),-8} {finding.Check.PadRight(width)}  {finding.Detail}");
			await output.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
			if (finding.Fix is not null)
			{
				await output.WriteLineAsync($"{new string(' ', 13 + width)}fix: {finding.Fix}".AsMemory(), cancellationToken)
					.ConfigureAwait(false);
			}
		}

		int missing = findings.Count(finding => finding.Status == DoctorStatus.Missing);
		int unknown = findings.Count(finding => finding.Status == DoctorStatus.Unknown);
		string summary = (missing, unknown) switch
		{
			(0, 0) => "Nothing is missing.",
			(0, _) => string.Create(CultureInfo.InvariantCulture, $"Nothing found missing; {unknown} couldn't be checked."),
			_ => string.Create(CultureInfo.InvariantCulture, $"{missing} missing, {unknown} couldn't be checked."),
		};
		await output.WriteLineAsync(summary.AsMemory(), cancellationToken).ConfigureAwait(false);
		return missing == 0 ? AllThere : SomethingMissing;
	}

	private static string? FindRoot(string start)
	{
		DirectoryInfo? folder = new(start);
		while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "factory", "config.json")))
		{
			folder = folder.Parent;
		}

		return folder?.FullName;
	}

	private static string Label(DoctorStatus status)
	{
		return status switch
		{
			DoctorStatus.Ok => "ok",
			DoctorStatus.Fixed => "FIXED",
			DoctorStatus.Missing => "MISSING",
			DoctorStatus.Unknown => "UNKNOWN",
			_ => "skipped",
		};
	}
}
