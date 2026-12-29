// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RouteCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Jobs;

namespace Workshop.Routing;

/// <summary>
///   The command of <c>factory/bin/route.cs</c>: reads intake's triage from the job's <c>intake.json</c>, and any
///   protected paths the Manual Gate listed in its <c>gate.json</c>, and writes the job's spec-writer, spec
///   reviewer and builder models and its reviewers to <c>route.json</c> beside it.
/// </summary>
/// <param name="jobs">The Workshop's jobs.</param>
/// <param name="routing">The routing table.</param>
/// <param name="output">
///   Where the route goes: a <c>spec-writer&lt;TAB&gt;model</c> line, a <c>spec-reviewer&lt;TAB&gt;model</c> line, a
///   <c>builder&lt;TAB&gt;model</c> line when <c>routing.builder</c> names one, then one
///   <c>reviewer&lt;TAB&gt;model</c> line each.
/// </param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class RouteCli(JobFolders jobs, ReviewRouting routing, TextWriter output, TextWriter error)
{
	private const int Routed = 0;
	private const int Refused = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: route <issue>";

	/// <summary>
	///   Routes one job.
	/// </summary>
	/// <param name="args">The issue number.</param>
	/// <param name="cancellationToken">Cancels the file reads and writes.</param>
	/// <returns>
	///   0 when it was routed; 1 when its triage is missing or unreadable, or when the job's folder, or one between the
	///   repository root and it, is a link; 2 when the arguments were wrong.
	/// </returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is not [string text]
			|| !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue)
			|| issue <= 0)
		{
			await WriteAsync(error, Usage, cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		JobFolder folder = jobs.For(issue);
		Outcome<bool> writable = jobs.CheckFolder(folder.Path);
		if (writable.ErrorCode is string linked)
		{
			// A failed outcome always has both.
			return await RefuseAsync(linked, writable.Message!, cancellationToken).ConfigureAwait(false);
		}

		Outcome<Intake> intake = folder.ReadIntake();
		if (intake.Value is not Intake read)
		{
			return await RefuseAsync(intake.ErrorCode ?? "JobFile.Unreadable", intake.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		if (read.Kind is not JobKind kind)
		{
			return await RefuseAsync(
				"Route.BadIntake",
				$"intake.json in {folder.Path} needs a kind of feature, change, fix, refactor or test-fix.",
				cancellationToken).ConfigureAwait(false);
		}

		if (read.Risk is not Risk risk)
		{
			return await RefuseAsync(
				"Route.BadIntake", $"intake.json in {folder.Path} needs a risk of low, medium or high.", cancellationToken)
				.ConfigureAwait(false);
		}

		if (read.Surfaces is not IReadOnlyList<Surface> surfaces)
		{
			return await RefuseAsync(
				"Route.BadIntake",
				$"intake.json in {folder.Path} needs surfaces, a list of ui and security (empty for neither).",
				cancellationToken).ConfigureAwait(false);
		}

		Triage triage = new(kind, risk, surfaces);
		// Once the gate has run, it lists the protected paths a person changed and the humanPaths the branch touched; a
		// security review looks at each of them, whatever intake rated the job. The uiPaths it touched get the UX and UI
		// reviewers the same way.
		GateReport? gate = folder.ReadGate().Value;
		bool protectedChanged = gate?.ProtectedChanged is { Count: > 0 } || gate?.HumanPaths is { Count: > 0 };
		JobRoute route = new(
			issue,
			Router.SpecWriter(triage, routing),
			Router.Assign(triage, routing, protectedChanged, gate?.UiPaths is { Count: > 0 }),
			Router.Builder(triage, routing),
			Router.SpecReviewer(triage, routing));
		folder.WriteRoute(route);
		await WriteAsync(output, $"spec-writer\t{route.SpecWriter}", cancellationToken).ConfigureAwait(false);
		await WriteAsync(output, $"spec-reviewer\t{route.SpecReviewer}", cancellationToken).ConfigureAwait(false);
		if (route.Builder is string builder)
		{
			await WriteAsync(output, $"builder\t{builder}", cancellationToken).ConfigureAwait(false);
		}

		foreach (ReviewerAssignment reviewer in route.Reviewers)
		{
			await WriteAsync(output, $"{Name(reviewer.Reviewer)}\t{reviewer.Model}", cancellationToken).ConfigureAwait(false);
		}

		return Routed;
	}

	private static string Name(Reviewer reviewer)
	{
		return reviewer switch
		{
			Reviewer.Code => "code",
			Reviewer.Security => "security",
			Reviewer.Ux => "ux",
			_ => "ui",
		};
	}

	private static Task WriteAsync(TextWriter writer, string line, CancellationToken cancellationToken)
	{
		return writer.WriteLineAsync(line.AsMemory(), cancellationToken);
	}

	private async Task<int> RefuseAsync(string code, string message, CancellationToken cancellationToken)
	{
		await WriteAsync(error, $"{code}: {message}", cancellationToken).ConfigureAwait(false);
		return Refused;
	}
}
