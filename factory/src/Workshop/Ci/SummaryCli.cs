// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SummaryCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Xml;

namespace Workshop.Ci;

/// <summary>
///   The command of <c>factory/bin/summary.cs</c>: writes <c>summary.md</c> into a <c>checks.sh</c> run's results
///   folder (see <see cref="ChecksSummary" />). <c>checks.sh</c> runs it as it exits, and CI shows the file on the run's
///   page.
/// </summary>
/// <param name="error">Where usage and failures go.</param>
public sealed class SummaryCli(TextWriter error)
{
	private const int Done = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;

	/// <summary>
	///   Writes the summary of the run in the results folder.
	/// </summary>
	/// <param name="args">The results folder.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>0 when it wrote the summary, 1 when the folder or a report couldn't be read, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is not [string folder])
		{
			await error.WriteLineAsync("usage: summary <results folder>".AsMemory(), cancellationToken).ConfigureAwait(false);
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
}
