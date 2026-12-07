using System.Text.Json;

namespace Workshop.Config;

/// <summary>
///   The Workshop's settings, read from <c>factory/config.json</c>.
/// </summary>
/// <param name="Concurrency">How many jobs may be active at once.</param>
/// <param name="MaxBuildRounds">How many build rounds a job gets before a person is asked.</param>
/// <param name="Labels">The issue labels.</param>
/// <param name="ProtectedPaths">Globs of the paths no job may change.</param>
/// <param name="Routing">Which model each reviewer runs on.</param>
public sealed record WorkshopConfig(
	int Concurrency,
	int MaxBuildRounds,
	WorkshopLabels Labels,
	IReadOnlyList<string> ProtectedPaths,
	ReviewRouting Routing)
{
	// The aliases the agent runner accepts for a model.
	private static readonly string[] ModelAliases = ["haiku", "sonnet", "opus", "fable"];

	/// <summary>
	///   Reads and checks the settings in <paramref name="path" />.
	/// </summary>
	/// <param name="path">The path of the config file.</param>
	/// <returns>The settings, or <c>Config.Missing</c> or <c>Config.Invalid</c>.</returns>
	public static Outcome<WorkshopConfig> Load(string path)
	{
		if (!File.Exists(path))
		{
			return Outcome<WorkshopConfig>.Fail("Config.Missing", $"There's no Workshop config at {path}.");
		}

		WorkshopConfig? config;
		try
		{
			config = JsonSerializer.Deserialize(File.ReadAllText(path), WorkshopJson.Default.WorkshopConfig);
		}
		catch (JsonException exception)
		{
			return Outcome<WorkshopConfig>.Fail("Config.Invalid", $"{path} isn't valid JSON: {exception.Message}");
		}

		string? problem = config is null ? "it's empty" : FindProblem(config);
		return problem is null && config is not null
			? Outcome<WorkshopConfig>.Ok(config)
			: Outcome<WorkshopConfig>.Fail("Config.Invalid", $"{path} is invalid: {problem}.");
	}

	private static string? FindProblem(WorkshopConfig config)
	{
		// Deserialization leaves a missing member null whatever its declared type, so each is checked here.
		if (config.Concurrency < 1)
		{
			return "concurrency must be at least 1";
		}

		if (config.MaxBuildRounds < 1)
		{
			return "maxBuildRounds must be at least 1";
		}

		if (config.Labels is null
			|| string.IsNullOrWhiteSpace(config.Labels.Queue)
			|| string.IsNullOrWhiteSpace(config.Labels.NeedsInfo)
			|| string.IsNullOrWhiteSpace(config.Labels.NeedsHuman))
		{
			return "labels needs queue, needsInfo and needsHuman";
		}

		if (config.ProtectedPaths is null)
		{
			return "protectedPaths is missing";
		}

		ReviewRouting? routing = config.Routing;
		string?[] models = routing?.Code is null
			? []
			: [routing.Code.Low, routing.Code.Medium, routing.Code.High, routing.Security, routing.Ux, routing.Ui];
		return models.Length == 0 || models.Any(model => !ModelAliases.Contains(model))
			? $"routing needs code (low, medium, high), security, ux and ui, each one of {string.Join(", ", ModelAliases)}"
			: null;
	}
}
