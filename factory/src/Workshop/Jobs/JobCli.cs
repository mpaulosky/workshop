using System.Globalization;
using System.Text.Json;

using Workshop.Config;

namespace Workshop.Jobs;

/// <summary>
///   The commands of <c>factory/bin/job.cs</c>, the only writer of <c>job.json</c>.
/// </summary>
/// <param name="store">Where the jobs are kept.</param>
/// <param name="config">The Workshop's settings.</param>
/// <param name="time">The clock for the history.</param>
/// <param name="output">Where results go.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class JobCli(JobStore store, WorkshopConfig config, TimeProvider time, TextWriter output, TextWriter error)
{
	private const int Succeeded = 0;
	private const int Refused = 1;
	private const int BadArguments = 2;

	private const string Usage = """
		usage: job new <issue> <title>
		       job move <issue> <stage> [--note <text>]
		       job show <issue>
		       job list
		""";

	/// <summary>
	///   Runs one command.
	/// </summary>
	/// <param name="args">The command and its arguments.</param>
	/// <returns>0 when it succeeded, 1 when it was refused, 2 when the arguments were wrong.</returns>
	public int Run(IReadOnlyList<string> args)
	{
		ArgumentNullException.ThrowIfNull(args);
		return args switch
		{
			["new", string issue, string title] when TryParseIssue(issue, out int number) => New(number, title),
			["move", string issue, string stage] when TryParseIssue(issue, out int number) => Move(number, stage, null),
			["move", string issue, string stage, "--note", string note] when TryParseIssue(issue, out int number) =>
				Move(number, stage, note),
			["show", string issue] when TryParseIssue(issue, out int number) => Show(number),
			["list"] => List(),
			_ => PrintUsage(),
		};
	}

	private static bool TryParseIssue(string text, out int issue)
	{
		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out issue) && issue > 0;
	}

	private int New(int issue, string title)
	{
		if (store.Load(issue).Value is not null)
		{
			return Refuse("Job.AlreadyExists", $"There's already a job for issue {issue}.");
		}

		store.Save(Job.Start(issue, title));
		return Succeeded;
	}

	private int Move(int issue, string stageName, string? note)
	{
		// Enum.TryParse also accepts numbers, which would let "3" name a stage.
		if (!Enum.TryParse(stageName, ignoreCase: true, out JobStage stage) || char.IsDigit(stageName[0]))
		{
			return Refuse("Job.UnknownStage", $"There's no stage called '{stageName}'.");
		}

		Outcome<Job> loaded = store.Load(issue);
		if (loaded.Value is not Job job)
		{
			return Refuse(loaded);
		}

		Outcome<Job> moved = job.MoveTo(stage, config.MaxBuildRounds, time.GetUtcNow(), note);
		if (moved.Value is not Job next)
		{
			return Refuse(moved);
		}

		store.Save(next);
		return Succeeded;
	}

	private int Show(int issue)
	{
		Outcome<Job> loaded = store.Load(issue);
		if (loaded.Value is not Job job)
		{
			return Refuse(loaded);
		}

		output.WriteLine(JsonSerializer.Serialize(job, WorkshopJson.Default.Job));
		return Succeeded;
	}

	private int List()
	{
		foreach (Job job in store.List())
		{
			output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{job.Issue}\t{job.Stage}\t{job.Round}\t{job.Title}"));
		}

		return Succeeded;
	}

	private int Refuse(Outcome<Job> outcome)
	{
		return Refuse(outcome.ErrorCode ?? "Job.Unknown", outcome.Message ?? string.Empty);
	}

	private int Refuse(string errorCode, string message)
	{
		error.WriteLine($"{errorCode}: {message}");
		return Refused;
	}

	private int PrintUsage()
	{
		error.WriteLine(Usage);
		return BadArguments;
	}
}
