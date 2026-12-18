// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TelemetryCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Jobs;

namespace Workshop.Telemetry;

/// <summary>
///   The command of <c>factory/bin/telemetry.cs</c>: writes a job's <c>report.md</c> from its <c>job.json</c> and the
///   OTLP JSON lines an OpenTelemetry Collector keeps of Claude Code's telemetry. Only records of this repository's
///   sessions count: those Claude Code keeps a transcript of in <paramref name="projectsFolder" />, found as
///   <c>cost.cs</c> finds them.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="projectsFolder">Claude Code's folder of this repository's sessions.</param>
/// <param name="telemetryFolder">
///   The collector's folder of <c>*.jsonl</c> files (<c>WORKSHOP_TELEMETRY_DIR</c>), or <see langword="null" />.
/// </param>
/// <param name="output">Where the report's path goes.</param>
/// <param name="error">Where usage goes, and why no report was written.</param>
public sealed class TelemetryCli(
	string repositoryRoot, string projectsFolder, string? telemetryFolder, TextWriter output, TextWriter error)
{
	private const int Done = 0;
	private const int NotFound = 1;
	private const int BadArguments = 2;

	/// <summary>
	///   Writes the report.
	/// </summary>
	/// <param name="args">The issue number.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   0 when it wrote the report, 1 when there's no job to report on, 2 when the arguments were wrong.
	/// </returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is not [string text]
			|| !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue)
			|| issue <= 0)
		{
			await error.WriteLineAsync("usage: telemetry <issue>".AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		JobFolders folders = new(repositoryRoot);
		Outcome<Job> read = folders.For(issue).ReadJob();
		if (read.Value is not Job job)
		{
			await error.WriteLineAsync($"{read.ErrorCode}: {read.Message}".AsMemory(), cancellationToken)
				.ConfigureAwait(false);
			return NotFound;
		}

		JobActivity? activity = null;
		string? noTelemetry = null;
		if (telemetryFolder is not { Length: > 0 })
		{
			noTelemetry = "WORKSHOP_TELEMETRY_DIR isn't set. Set it to the folder where the OpenTelemetry Collector "
				+ "writes Claude Code's telemetry as JSON lines.";
		}
		else if (!Directory.Exists(telemetryFolder))
		{
			noTelemetry = $"there's no folder at {telemetryFolder}, which WORKSHOP_TELEMETRY_DIR names.";
		}
		else
		{
			activity = JobActivity.Collect(job, Read(telemetryFolder));
		}

		string path = folders.ReportPath(issue);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // The path always has a folder: docs/reports.
		await File.WriteAllTextAsync(path, JobReport.Write(job, activity, noTelemetry), cancellationToken)
			.ConfigureAwait(false);
		int agents = activity?.Agents.Count ?? 0;
		int scripts = activity?.Scripts.Count ?? 0;
		string done = string.Create(
			CultureInfo.InvariantCulture,
			$"REPORT {issue} {path} ({agents} agent runs, {scripts} script calls)");
		await output.WriteLineAsync(done.AsMemory(), cancellationToken).ConfigureAwait(false);
		return Done;
	}

	private TelemetryData Read(string folder)
	{
		HashSet<string> sessions = new(StringComparer.Ordinal);
		if (Directory.Exists(projectsFolder))
		{
			sessions.UnionWith(Directory.EnumerateFiles(projectsFolder, "*.jsonl").Select(Path.GetFileNameWithoutExtension)
				.OfType<string>());
		}
		IEnumerable<string> lines = Directory.EnumerateFiles(folder, "*.jsonl")
			.Order(StringComparer.Ordinal)
			.SelectMany(ReadShared);
		return OtlpLines.Read(lines, sessions);
	}

	// The collector may be writing the newest file, or rotating it away, while this reads: open it so the writer can
	// go on, and leave out a file that can't be opened, saying so, rather than failing the report.
	private IEnumerable<string> ReadShared(string path)
	{
		using StreamReader? reader = Open(path);
		while (reader?.ReadLine() is string line)
		{
			yield return line;
		}
	}

	private StreamReader? Open(string path)
	{
		try
		{
			return new StreamReader(
				new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			error.WriteLine($"SKIPPED {path}: {exception.Message}");
			return null;
		}
	}
}
