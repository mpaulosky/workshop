// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RouteCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Config;

namespace Workshop.Routing;

/// <summary>
///   The command of <c>factory/bin/route.cs</c>: reads intake's triage from <c>&lt;jobs&gt;/&lt;issue&gt;/intake.json</c>
///   and writes the job's reviewers to <c>route.json</c> beside it.
/// </summary>
/// <param name="jobsFolder">The Workshop's jobs folder, <c>factory/jobs</c>.</param>
/// <param name="routing">The routing table.</param>
/// <param name="output">Where the reviewers go, one <c>reviewer&lt;TAB&gt;model</c> line each.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class RouteCli(string jobsFolder, ReviewRouting routing, TextWriter output, TextWriter error)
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
	/// <returns>0 when it was routed, 1 when its triage is missing or unreadable, 2 when the arguments were wrong.</returns>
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

		string jobFolder = Path.Combine(jobsFolder, text);
		string intakePath = Path.Combine(jobFolder, "intake.json");
		if (!File.Exists(intakePath))
		{
			return await RefuseAsync("Route.NoIntake", $"There's no {intakePath}; intake hasn't triaged the job.", cancellationToken)
				.ConfigureAwait(false);
		}

		Outcome<Triage> triage = Read(
			await File.ReadAllTextAsync(intakePath, cancellationToken).ConfigureAwait(false), intakePath);
		if (triage.Value is not Triage read)
		{
			return await RefuseAsync(triage.ErrorCode ?? "Route.BadIntake", triage.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		JobRoute route = new(issue, Router.Assign(read, routing));
		await File.WriteAllTextAsync(
			Path.Combine(jobFolder, "route.json"), JsonSerializer.Serialize(route, WorkshopJson.Default.JobRoute), cancellationToken)
			.ConfigureAwait(false);
		foreach (ReviewerAssignment reviewer in route.Reviewers)
		{
			await WriteAsync(output, $"{Name(reviewer.Reviewer)}\t{reviewer.Model}", cancellationToken).ConfigureAwait(false);
		}

		return Routed;
	}

	private static Outcome<Triage> Read(string json, string path)
	{
		IntakeTriage? intake;
		try
		{
			intake = JsonSerializer.Deserialize(json, WorkshopJson.Default.IntakeTriage);
		}
		catch (JsonException exception)
		{
			return BadIntake($"{path} isn't valid JSON: {exception.Message}");
		}

		if (intake?.Risk is null || !TryParse(intake.Risk, out Risk risk))
		{
			return BadIntake($"{path} needs a risk of low, medium or high.");
		}

		string surfacesNeeded = $"{path} needs surfaces, a list of ui and security (empty for neither).";
		if (intake.Surfaces is null)
		{
			return BadIntake(surfacesNeeded);
		}

		List<Surface> surfaces = [];
		foreach (string? name in intake.Surfaces)
		{
			if (name is null || !TryParse(name, out Surface surface))
			{
				return BadIntake(surfacesNeeded);
			}

			surfaces.Add(surface);
		}

		return Outcome<Triage>.Ok(new Triage(risk, surfaces));
	}

	// Enum.TryParse also takes numbers and comma lists, so only a plain name is let through to it.
	private static bool TryParse<TEnum>(string name, out TEnum value)
		where TEnum : struct, Enum
	{
		value = default;
		return name.Length > 0 && name.All(char.IsAsciiLetter) && Enum.TryParse(name, ignoreCase: true, out value);
	}

	private static Outcome<Triage> BadIntake(string message)
	{
		return Outcome<Triage>.Fail("Route.BadIntake", message);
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
