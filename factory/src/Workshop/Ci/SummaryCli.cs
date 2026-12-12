// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SummaryCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Xml;

namespace Workshop.Ci;

/// <summary>
///   The command of <c>factory/bin/summary.cs</c>: writes <c>summary.md</c> into a <c>checks.sh</c> run's results
///   folder (see <see cref="ChecksSummary" />). <c>checks.sh</c> runs it as it exits, and CI shows the file on the run's
///   page. With <c>--failed &lt;trx&gt;</c> it prints the failed tests' methods instead (see
///   <see cref="FailedTests" />), which <c>checks.sh</c> reruns once.
/// </summary>
/// <param name="output">Where the failed tests go.</param>
/// <param name="error">Where usage and failures go.</param>
public sealed class SummaryCli(TextWriter output, TextWriter error)
{
	private const int Done = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: summary <results folder> | summary --failed <trx>";

	/// <summary>
	///   Writes the summary of the run in the results folder.
	/// </summary>
	/// <param name="args">The results folder, or <c>--failed</c> and a TRX report.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   0 when it wrote the summary or the failed tests, 1 when the folder or a report couldn't be read, 2 when the
	///   arguments were wrong.
	/// </returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is ["--failed", string trx])
		{
			return await FailedAsync(trx, cancellationToken).ConfigureAwait(false);
		}

		if (args is not [string folder] || folder == "--failed")
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		if (!Directory.Exists(folder))
		{
			await error.WriteLineAsync($"There's no results folder at {folder}.".AsMemory(), cancellationToken)
				.ConfigureAwait(false);
			return Failed;
		}

		string summary;
		try
		{
			summary = ChecksSummary.Build(folder);
		}
		catch (XmlException exception)
		{
			await error.WriteLineAsync(
				$"A TRX report couldn't be read: {exception.SourceUri} ({exception.Message})".AsMemory(), cancellationToken)
				.ConfigureAwait(false);
			return Failed;
		}

		await File.WriteAllTextAsync(Path.Combine(folder, "summary.md"), summary, cancellationToken).ConfigureAwait(false);
		return Done;
	}
	private async Task<int> FailedAsync(string trx, CancellationToken cancellationToken)
	{
		IReadOnlyList<string> methods;
		try
		{
			methods = FailedTests.Read(trx);
		}
		catch (Exception exception) when (exception is IOException or XmlException or InvalidDataException
			or UnauthorizedAccessException)
		{
			await error.WriteLineAsync(
				$"The TRX report {trx} couldn't be read: {exception.Message}".AsMemory(), cancellationToken)
				.ConfigureAwait(false);
			return Failed;
		}

		foreach (string method in methods)
		{
			await output.WriteLineAsync(method.AsMemory(), cancellationToken).ConfigureAwait(false);
		}

		return Done;
	}
}
