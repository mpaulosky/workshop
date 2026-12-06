using Workshop.Config;

namespace Workshop.Tests.Unit.Config;

public sealed class WorkshopConfigTests : IDisposable
{
	private const string ValidJson = """
		{
			"concurrency": 1,
			"maxBuildRounds": 3,
			"labels": { "queue": "workshop", "needsInfo": "workshop:needs-info", "needsHuman": "workshop:needs-human" },
			"protectedPaths": [ "factory/**", ".github/**" ]
		}
		""";

	private readonly TempDirectory _folder = new();

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public void Load_ValidFile_ReadsEverySetting()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value.Should().BeEquivalentTo(new WorkshopConfig(
			1,
			3,
			new WorkshopLabels("workshop", "workshop:needs-info", "workshop:needs-human"),
			["factory/**", ".github/**"]));
	}

	[Fact]
	public void Load_NoFile_FailsWithConfigMissing()
	{
		// Arrange
		string path = Path.Combine(_folder.Path, "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Missing");
	}

	[Theory]
	[InlineData("not json")]
	[InlineData("""{ "concurrency": 0, "maxBuildRounds": 3, "labels": { "queue": "q", "needsInfo": "i", "needsHuman": "h" }, "protectedPaths": [] }""")]
	[InlineData("""{ "concurrency": 1, "maxBuildRounds": 0, "labels": { "queue": "q", "needsInfo": "i", "needsHuman": "h" }, "protectedPaths": [] }""")]
	[InlineData("""{ "concurrency": 1, "maxBuildRounds": 3, "protectedPaths": [] }""")]
	[InlineData("""{ "concurrency": 1, "maxBuildRounds": 3, "labels": { "queue": "", "needsInfo": "i", "needsHuman": "h" }, "protectedPaths": [] }""")]
	public void Load_InvalidSettings_FailsWithConfigInvalid(string json)
	{
		// Arrange
		string path = Write(json);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
	}

	[Fact]
	public void Load_TheRepositorysConfig_IsValid()
	{
		// Arrange
		string path = Path.Combine(RepositoryRoot.Find(), "factory", "config.json");

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
	}

	private string Write(string json)
	{
		string path = Path.Combine(_folder.Path, "config.json");
		File.WriteAllText(path, json);
		return path;
	}
}
