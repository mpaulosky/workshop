// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     WorkshopConfigTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Gates;

namespace Workshop.Tests.Unit.Config;

public sealed class WorkshopConfigTests : IDisposable
{
	[Fact]
	public void Load_NoGateSettings_KeepsTheLineRule()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.GateRules.Should().Be(new GateSettings(MaxLineWidth: 120));
	}

	[Fact]
	public void Load_GateSettings_ReadsThem()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":", "\"gate\": { \"maxLineWidth\": 0 },\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.GateRules.Should().Be(new GateSettings(MaxLineWidth: 0));
	}

	// Where releases don't go by milestone, an issue without one is as ready as any other.
	[Fact]
	public void Load_NoQueueSettings_RequiresNoMilestone()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.QueueRules.RequireMilestone.Should().BeFalse();
	}

	[Fact]
	public void Load_QueueSettings_ReadsRequireMilestone()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":", "\"queue\": { \"requireMilestone\": true },\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.QueueRules.RequireMilestone.Should().BeTrue();
	}

	[Theory]
	[InlineData(null, 20, 5)]
	[InlineData("{ \"marginPercent\": 30, \"floorMinutes\": 10 }", 30, 10)]
	[InlineData("{ \"marginPercent\": 30 }", 30, 5)]
	public void Load_StallSetOrLeftOut_GivesItsSettings(string? stall, int marginPercent, int floorMinutes)
	{
		// Arrange
		string path = Write(stall is null
			? ValidJson
			: ValidJson.Replace("\"browser\":", $"\"stall\": {stall},\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.StallRules.Should().Be(new StallSettings(marginPercent, floorMinutes));
	}

	[Theory]
	[InlineData("marginPercent")]
	[InlineData("floorMinutes")]
	public void Load_NegativeStallSetting_FailsWithConfigInvalid(string key)
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":", $"\"stall\": {{ \"{key}\": -1 }},\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain($"stall.{key}");
	}

	[Fact]
	public void Load_NegativeMaxLineWidth_FailsWithConfigInvalid()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":", "\"gate\": { \"maxLineWidth\": -1 },\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("maxLineWidth");
	}

	[Fact]
	public void Load_NoExclusiveLabels_ExcludesNoIssue()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Labels.ExcludedLabels.Should().BeEmpty();
	}

	[Fact]
	public void Load_LabelsWithoutInProgress_NamesInProgressInTheMessage()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"inProgress\": \"workshop:in-progress\"", "\"inProgress\": \"\"", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("inProgress");
	}

	[Theory]
	[InlineData("\"\"")]
	[InlineData("\" \"")]
	[InlineData("null")]
	public void Load_BlankExclusiveLabel_FailsWithConfigInvalid(string label)
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"needsHuman\": \"workshop:needs-human\" }",
			$"\"needsHuman\": \"workshop:needs-human\", \"exclusive\": [\"Sandcastle\", {label}] }}",
			StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("labels.exclusive");
	}

	// A repository that writes a gate section without the width keeps the default, not 0.
	[Fact]
	public void Load_NoGateFolders_JudgesSrcAndTests()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.GateRules.Code.Should().Equal("src/");
		outcome.Value.GateRules.Tests.Should().Equal("tests/");
	}

	[Fact]
	public void Load_GateFolders_ReadsThem()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":",
			"\"gate\": { \"codeFolders\": [\"app/\"], \"testFolders\": [\"spec/\", \"testutils/\"] },\n\t\"browser\":",
			StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.GateRules.Code.Should().Equal("app/");
		outcome.Value.GateRules.Tests.Should().Equal("spec/", "testutils/");
	}

	// A folder without its slash would also match src.old/ or tests-data/, and an empty list would switch a rule off.
	[Theory]
	[InlineData("codeFolders", "[]")]
	[InlineData("codeFolders", "[\"src\"]")]
	[InlineData("testFolders", "[\" \"]")]
	[InlineData("testFolders", "[null]")]
	public void Load_BadGateFolders_FailsWithConfigInvalid(string key, string folders)
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":", $"\"gate\": {{ \"{key}\": {folders} }},\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain($"gate.{key}");
	}

	[Fact]
	public void Load_BrowserPreview_ReadsIt()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"palettes\":",
			"\"preview\": { \"project\": \"preview/Web.Preview\", \"pagesFolder\": \"src/Web/\","
				+ " \"alertRoutes\": [\"/admin\"],"
				+ " \"alerts\": { \"changeFailed\": \"^Save$\", \"reloadFailed\": \"^Undo$\" } },"
				+ "\n\t\t\"palettes\":",
			StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		PreviewSettings preview = outcome.Value!.Browser.Preview!;
		preview.Project.Should().Be("preview/Web.Preview");
		preview.PagesFolder.Should().Be("src/Web/");
		preview.FeaturesFolder.Should().BeNull();
		preview.AlertPages.Should().Equal("/admin");
		preview.Alerts.Should().Be(new AlertClicks("^Save$", "^Undo$"));
	}

	[Fact]
	public void Load_BrowserPreviewOpenStates_ReadsThem()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"palettes\":",
			"\"preview\": { \"project\": \"p\", \"pagesFolder\": \"src/\","
				+ " \"openStates\": [ { \"route\": \"/\", \"state\": \"mobile-menu\", \"control\": \"^Menu$\","
				+ " \"width\": 390 } ] },"
				+ "\n\t\t\"palettes\":",
			StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Browser.Preview!.Opens.Should().Equal(new OpenState("/", "mobile-menu", "^Menu$", 390));
	}

	// Each page can have its own state of the same name, such as a menu on two pages.
	[Fact]
	public void Load_SameOpenStateOnTwoPages_ReadsBoth()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"palettes\":",
			"\"preview\": { " + OpenPage
				+ "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \"^Menu$\", \"width\": 3840 },"
				+ " { \"route\": \"/cart\", \"state\": \"menu\", \"control\": \"^Menu$\", \"width\": 320 } ] },"
				+ "\n\t\t\"palettes\":",
			StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Browser.Preview!.Opens.Should().HaveCount(2);
	}

	[Fact]
	public void Load_NoBrowserPreview_HasNone()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Browser.Preview.Should().BeNull();
	}

	// A page with alerts and the buttons that bring them up, which these cases leave out or get wrong.
	private const string AlertPage = "\"project\": \"p\", \"pagesFolder\": \"src/\", \"alertRoutes\": [\"/admin\"], ";

	// A page whose open states these cases leave out or get wrong: the control, the route, the state or the width.
	private const string OpenPage = "\"project\": \"p\", \"pagesFolder\": \"src/\", \"openStates\": [ ";

	[Theory]
	[InlineData("\"project\": \" \", \"pagesFolder\": \"src/Web/\"")]
	[InlineData("\"project\": \"preview/Web.Preview\"")]
	[InlineData("\"project\": \"preview/Web.Preview\", \"pagesFolder\": \"src/Web\"")]
	[InlineData("\"project\": \"preview/Web.Preview\", \"pagesFolder\": \"src/Web/\", \"featuresFolder\": \"src/Web/Features\"")]
	[InlineData("\"project\": \"preview/Web.Preview\", \"pagesFolder\": \"src/Web/\", \"alertRoutes\": [\"admin\"]")]
	[InlineData("\"project\": \"preview/Web.Preview\", \"pagesFolder\": \"src/Web/\", \"alertRoutes\": [\"/admin\"]")]
	[InlineData(AlertPage + "\"alerts\": { }")]
	[InlineData(AlertPage + "\"alerts\": { \"changeFailed\": \" \" }")]
	[InlineData(AlertPage + "\"alerts\": { \"reloadFailed\": \"(\" }")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"width\": 390 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \" \", \"width\": 390 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \"(\", \"width\": 390 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"home\", \"state\": \"menu\", \"control\": \"^Menu$\", \"width\": 390 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"control\": \"^Menu$\", \"width\": 390 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"Menu!\", \"control\": \"^Menu$\", \"width\": 390 } ]")]
	[InlineData(OpenPage + "null ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \"^Menu$\" } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \"^Menu$\", \"width\": 100 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \"^Menu$\", \"width\": 4000 } ]")]
	[InlineData(OpenPage + "{ \"route\": \"/\", \"state\": \"menu\", \"control\": \"^Menu$\", \"width\": 390 },"
		+ " { \"route\": \"/\", \"state\": \"menu\", \"control\": \"^Nav$\", \"width\": 1280 } ]")]
	public void Load_BadBrowserPreview_FailsWithConfigInvalid(string preview)
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"palettes\":", $"\"preview\": {{ {preview} }},\n\t\t\"palettes\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("browser.preview");
	}

	[Fact]
	public void Load_GateWithoutMaxLineWidth_KeepsTheDefaultWidth()
	{
		// Arrange
		string path = Write(ValidJson.Replace(
			"\"browser\":", "\"gate\": { },\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.GateRules.Should().Be(new GateSettings(MaxLineWidth: 120));
	}

	[Fact]
	public void Load_Ci_ReadsIt()
	{
		// Arrange
		string path = Write(WithCi(
			"\"env\": { \"ASPIRE_ALLOW_UNSECURED_TRANSPORT\": \"true\" }, \"setup\": [ \"bash .github/ci/x.sh\" ], "
				+ "\"prePull\": [ { \"image\": \"registry.example/app:v{tag}\", "
				+ "\"tag\": { \"file\": \"tests/Versions.cs\", \"pattern\": \"Version = \\\"([^\\\"]+)\\\"\" } }, "
				+ "{ \"image\": \"redis:8\" } ], \"prePullTimeoutMinutes\": 5, \"testEnv\": true"));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		CiSettings ci = outcome.Value!.Ci!;
		ci.Env.Should().Equal(new Dictionary<string, string> { ["ASPIRE_ALLOW_UNSECURED_TRANSPORT"] = "true" });
		ci.Setup.Should().Equal("bash .github/ci/x.sh");
		ci.PrePull.Should().Equal(
			new PrePullImage("registry.example/app:v{tag}", new ImageTag("tests/Versions.cs", "Version = \"([^\"]+)\"")),
			new PrePullImage("redis:8"));
		ci.PrePullTimeoutMinutes.Should().Be(5);
		ci.TestEnv.Should().BeTrue();
	}

	[Fact]
	public void Load_NoCi_HasNone()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Ci.Should().BeNull();
	}

	[Fact]
	public void Load_EmptyCi_ReadsIt()
	{
		// Arrange
		string path = Write(WithCi(""));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.Ci.Should().Be(new CiSettings());
	}

	[Theory]
	[InlineData("\"env\": { \"1BAD\": \"x\" }")]
	[InlineData("\"env\": { \"A-B\": \"x\" }")]
	[InlineData("\"env\": { \"NAME\": \"two\\nlines\" }")]
	[InlineData("\"env\": { \"NAME\": null }")]
	[InlineData("\"env\": { \"NODE_OPTIONS\": \"--x\" }")]
	[InlineData("\"env\": { \"GITHUB_TOKEN\": \"x\" }")]
	[InlineData("\"env\": { \"RUNNER_TEMP\": \"x\" }")]
	[InlineData("\"setup\": [ \" \" ]")]
	[InlineData("\"setup\": [ \"one\\ntwo\" ]")]
	[InlineData("\"prePull\": [ { \"image\": \" \" } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"a b\" } ]")]
	[InlineData("\"prePull\": [ null ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:v{tag}\" } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:1\", \"tag\": { \"file\": \"v.txt\", \"pattern\": \"(.+)\" } } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:{tag}\", \"tag\": { \"file\": \" \", \"pattern\": \"(.+)\" } } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:{tag}\", \"tag\": { \"file\": \"/etc/v\", \"pattern\": \"(.)\" } } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:{tag}\", \"tag\": { \"file\": \"../v\", \"pattern\": \"(.+)\" } } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:{tag}\", \"tag\": { \"file\": \"v.txt\", \"pattern\": \".+\" } } ]")]
	[InlineData("\"prePull\": [ { \"image\": \"app:{tag}\", \"tag\": { \"file\": \"v.txt\", \"pattern\": \"((\" } } ]")]
	[InlineData("\"prePullTimeoutMinutes\": 0")]
	[InlineData("\"prePullTimeoutMinutes\": 16")]
	public void Load_BadCi_FailsWithConfigInvalid(string ci)
	{
		// Arrange
		string path = Write(WithCi(ci));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("ci.");
	}

	private static string WithCi(string ci)
	{
		return ValidJson.Replace("\"dashboard\":", $"\"ci\": {{ {ci} }},\n\t\"dashboard\":", StringComparison.Ordinal);
	}

	private const string ValidJson = """
		{
			"concurrency": 1,
			"maxBuildRounds": 3,
			"labels": { "queue": "workshop", "inProgress": "workshop:in-progress", "needsInfo": "workshop:needs-info", "needsHuman": "workshop:needs-human" },
			"protectedPaths": [ "factory/**", ".github/**" ],
			"humanPaths": [ "src/UI/Security/**" ],
			"uiPaths": [ "src/UI/Components/**" ],
			"routing": {
				"code": { "low": "haiku", "medium": "sonnet", "high": "sonnet" },
				"security": "opus",
				"ux": "sonnet",
				"ui": "haiku",
				"spec": { "default": "opus", "overrides": [ { "kind": "test-fix", "risk": "low", "model": "sonnet" } ] },
				"builder": { "low": "opus", "medium": "opus", "high": "fable" }
			},
			"browser": { "portBase": 5100, "portStride": 10, "palettes": [ "blue", "rose" ] },
			"dashboard": { "port": 5091 }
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
			new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"),
			["factory/**", ".github/**"],
			["src/UI/Security/**"],
			new ReviewRouting(
				new CodeReviewModels("haiku", "sonnet", "sonnet"),
				"opus",
				"sonnet",
				"haiku",
				new SpecRouting("opus", [new SpecOverride("test-fix", "low", "sonnet")]),
				new BuilderModels("opus", "opus", "fable")),
			new BrowserSettings(5100, 10, ["blue", "rose"]),
			Dashboard: new DashboardSettings(5091),
			UiPaths: ["src/UI/Components/**"]));
	}

	[Theory]
	[InlineData("\"port\": 5091", "\"port\": 5091", 5091)]
	[InlineData("\"dashboard\":", "\"unused11\":", 5090)]
	public void Load_DashboardPortSetOrLeftOut_GivesTheBoardsPort(string original, string replacement, int port)
	{
		// Arrange
		string path = Write(ValidJson.Replace(original, replacement, StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.DashboardPort.Should().Be(port);
	}

	[Fact]
	public void Load_BuilderLeftOut_LoadsWithoutBuilderRouting()
	{
		// Arrange
		string path = Write(ValidJson.Replace("\"builder\":", "\"unused12\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.Routing.Builder.Should().BeNull();
	}

	[Fact]
	public void Load_UiPaths_ReadsThem()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Value!.UiPaths.Should().Equal("src/UI/Components/**");
	}

	[Fact]
	public void Load_Repository_ReadsTheOwnerAndName()
	{
		// Arrange
		string path = Write(WithRepository("\"owner/app.web\""));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.Repository.Should().Be("owner/app.web");
	}

	[Fact]
	public void Load_RepositoryLeftOut_NamesNone()
	{
		// Arrange
		string path = Write(ValidJson);

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.Repository.Should().BeNull();
	}

	[Theory]
	[InlineData("\"\"")]
	[InlineData("\"app\"")]
	[InlineData("\"owner/app/extra\"")]
	[InlineData("\" owner/app\"")]
	[InlineData("\"owner/..\"")]
	[InlineData("\"owner/app?x=1\"")]
	public void Load_RepositoryNotOwnerSlashName_FailsNamingIt(string repository)
	{
		// Arrange
		string path = Write(WithRepository(repository));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("repository");
	}

	private static string WithRepository(string repository)
	{
		return ValidJson.Replace(
			"\"concurrency\": 1,", $"\"repository\": {repository},\n\t\"concurrency\": 1,", StringComparison.Ordinal);
	}

	[Fact]
	public void Load_UiPathsLeftOut_ListsNone()
	{
		// Arrange
		string path = Write(ValidJson.Replace("\"uiPaths\":", "\"unused14\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.UiPathRules.Should().BeEmpty();
	}

	// The files go into an agent's prompt as they're written here, so the load changes, drops and reorders none.
	[Theory]
	[InlineData(null)]
	[InlineData("null")]
	[InlineData("[]")]
	[InlineData("[\"docs/a.md\"]", "docs/a.md")]
	[InlineData("[\"docs/b.md\", \"a.md\"]", "docs/b.md", "a.md")]
	[InlineData("[\" b.md \", \"a.md\", \"a.md\"]", " b.md ", "a.md", "a.md")]
	[InlineData(
		"""["docs/a..b.md", "..docs/c.md", "docs\\d.md", "docs/é.md"]""",
		"docs/a..b.md", "..docs/c.md", @"docs\d.md", "docs/é.md")]
	[InlineData(
		"""["docs/~a.md", "ab:c.md", "1:a.md", "é:a.md", "docs/C:a.md", " ..docs/e.md "]""",
		"docs/~a.md", "ab:c.md", "1:a.md", "é:a.md", "docs/C:a.md", " ..docs/e.md ")]
	public void Load_ReadInFullSetOrLeftOut_GivesItsFiles(string? files, params string[] expected)
	{
		// Arrange
		string path = Write(files is null ? ValidJson : WithReadInFull(files));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.ReadInFullFiles.Should().Equal(expected);
	}

	// An entry goes into an agent's prompt, so none may lead out of the repository or out of the <files> block. Each bad
	// path breaks one rule only, and its hidden characters stay JSON escapes, so this file holds none.
	[Theory]
	[InlineData("[\"\"]")]
	[InlineData("[\" \"]")]
	[InlineData("[null]")]
	[InlineData("[\"a.md\", \" \"]")]
	[InlineData("\"a.md\"")]
	[InlineData("true")]
	[InlineData("[1]")]
	[InlineData("""["/etc/a.md"]""")]
	[InlineData("""["\\a.md"]""")]
	[InlineData("""["C:\\a.md"]""")]
	[InlineData("""["C:/a.md"]""")]
	[InlineData("""["c:a.md"]""")]
	[InlineData("""["~/a.md"]""")]
	[InlineData("""["~a/b.md"]""")]
	[InlineData("""["~"]""")]
	[InlineData("""[" /etc/a.md"]""")]
	[InlineData("""[" \\a.md"]""")]
	[InlineData("""[" C:\\a.md"]""")]
	[InlineData("""[" ~/a.md"]""")]
	[InlineData("""[" ../a.md"]""")]
	[InlineData("""["docs/.. "]""")]
	[InlineData("""["\u00A0/etc/a.md"]""")]
	[InlineData("""["../a.md"]""")]
	[InlineData("""["docs/../../a.md"]""")]
	[InlineData("""["docs/.."]""")]
	[InlineData("""["docs\\..\\a.md"]""")]
	[InlineData("""["a.md\nb.md"]""")]
	[InlineData("""["\na.md"]""")]
	[InlineData("""["a.md\n"]""")]
	[InlineData("""["a\u2028b.md"]""")]
	[InlineData("""["a\u200Bb.md"]""")]
	[InlineData("""["a\uDB40\uDC41b.md"]""")]
	[InlineData("""["a<b.md"]""")]
	[InlineData("""["a>b.md"]""")]
	[InlineData("""["a.md", "/etc/b.md"]""")]
	[InlineData("""["a.md", "../b.md"]""")]
	[InlineData("""["a.md", "b\nc.md"]""")]
	[InlineData("""["a.md", "b<c.md"]""")]
	[InlineData("""["a.md", "b>c.md"]""")]
	[InlineData("""["a.md", "\\b.md"]""")]
	[InlineData("""["a.md", "C:b.md"]""")]
	[InlineData("""["a.md", "~/b.md"]""")]
	[InlineData("""["/etc/a.md", "b.md"]""")]
	[InlineData("""["../a.md", "b.md"]""")]
	[InlineData("""["a\nb.md", "c.md"]""")]
	[InlineData("""["a<b.md", "c.md"]""")]
	[InlineData("""["a>b.md", "c.md"]""")]
	[InlineData("""["\\a.md", "b.md"]""")]
	[InlineData("""["C:a.md", "b.md"]""")]
	[InlineData("""["~/a.md", "b.md"]""")]
	public void Load_ReadInFullNotAListOfPaths_FailsNamingIt(string files)
	{
		// Arrange
		string path = Write(WithReadInFull(files));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("readInFull");
		outcome.Value.Should().BeNull();
	}

	// The entry goes nowhere: one that breaks a line would break the message too.
	[Theory]
	[InlineData("""["~/a.md"]""")]
	[InlineData("""["a.md\nb.md"]""")]
	public void Load_ReadInFullEntryItRefuses_SaysWhatAnEntryMayNotBe(string files)
	{
		// Arrange
		string path = Write(WithReadInFull(files));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.Message.Should().Be(
			$"{path} is invalid: readInFull needs paths inside the repository: none may start with ~, a slash, a "
			+ "backslash or a drive letter, have a .. part, or hold a line break, a hidden character, < or >.");
	}

	private static string WithReadInFull(string files)
	{
		return ValidJson.Replace(
			"\"browser\":", $"\"readInFull\": {files},\n\t\"browser\":", StringComparison.Ordinal);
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
	[InlineData("\"concurrency\": 1,", "\"concurrency\": 1,,")]
	[InlineData("\"concurrency\": 1,", "\"concurrency\": 0,")]
	[InlineData("\"maxBuildRounds\": 3,", "\"maxBuildRounds\": 0,")]
	[InlineData("\"labels\":", "\"unused\":")]
	[InlineData("\"queue\": \"workshop\"", "\"queue\": \"\"")]
	[InlineData("\"protectedPaths\":", "\"unused2\":")]
	[InlineData("\"humanPaths\":", "\"unused9\":")]
	[InlineData("[ \"src/UI/Security/**\" ]", "[ \" \" ]")]
	[InlineData("[ \"src/UI/Components/**\" ]", "[ \" \" ]")]
	[InlineData("[ \"src/UI/Components/**\" ]", "[ null ]")]
	[InlineData("\"routing\":", "\"unused3\":")]
	[InlineData("\"code\": {", "\"unused4\": {")]
	[InlineData("\"high\": \"sonnet\"", "\"unused5\": \"sonnet\"")]
	[InlineData("\"security\": \"opus\"", "\"security\": \"gpt\"")]
	[InlineData("\"ui\": \"haiku\"", "\"ui\": \" \"")]
	[InlineData("\"spec\":", "\"unused7\":")]
	[InlineData("\"default\": \"opus\"", "\"default\": \"gpt\"")]
	[InlineData("\"overrides\":", "\"unused8\":")]
	[InlineData("\"kind\": \"test-fix\"", "\"kind\": \"chore\"")]
	[InlineData("\"risk\": \"low\"", "\"risk\": \"none\"")]
	[InlineData("\"model\": \"sonnet\"", "\"model\": \"gpt\"")]
	[InlineData("\"high\": \"fable\"", "\"high\": \"gpt\"")]
	[InlineData("\"high\": \"fable\"", "\"unused13\": \"fable\"")]
	[InlineData("\"browser\":", "\"unused6\":")]
	[InlineData("\"portBase\": 5100", "\"portBase\": 80")]
	[InlineData("\"portStride\": 10", "\"portStride\": 2")]
	[InlineData("[ \"blue\", \"rose\" ]", "[]")]
	[InlineData("\"rose\" ]", "\"rose; x\" ]")]
	[InlineData("\"port\": 5091", "\"port\": 80")]
	[InlineData("\"port\": 5091", "\"port\": 70000")]
	[InlineData("\"port\": 5091", "\"unused10\": 5091")]
	public void Load_InvalidSettings_FailsWithConfigInvalid(string original, string replacement)
	{
		// Arrange
		ValidJson.Should().Contain(original);
		string path = Write(ValidJson.Replace(original, replacement, StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
	}

	[Theory]
	[InlineData(null, "sonnet", "opus")]
	[InlineData("null", "sonnet", "opus")]
	[InlineData("{ \"model\": \"fable\", \"alternate\": \"haiku\" }", "fable", "haiku")]
	public void Load_SpecReviewSetOrLeftOut_GivesItsModels(string? specReview, string model, string alternate)
	{
		// Arrange
		string path = Write(specReview is null ? ValidJson : WithSpecReview(specReview));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.Routing.SpecReviewRules.Should().Be(new SpecReviewRouting(model, alternate));
	}

	// With the same model twice, a job whose spec that model wrote would have it reviewed by its writer's model.
	[Theory]
	[InlineData("{ \"alternate\": \"opus\" }")]
	[InlineData("{ \"model\": \"sonnet\" }")]
	[InlineData("{ \"model\": \"gpt\", \"alternate\": \"opus\" }")]
	[InlineData("{ \"model\": \"sonnet\", \"alternate\": \"gpt\" }")]
	[InlineData("{ \"model\": \"sonnet\", \"alternate\": \"sonnet\" }")]
	public void Load_BadSpecReview_FailsNamingIt(string specReview)
	{
		// Arrange
		string path = Write(WithSpecReview(specReview));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("routing.specReview");
	}

	// A repository that never heard of the setting keeps the person's review of its protected changes.
	[Theory]
	[InlineData(null, true)]
	[InlineData("true", true)]
	[InlineData("false", false)]
	public void Load_PersonReviewsProtectedSetOrLeftOut_GivesIt(string? setting, bool expected)
	{
		// Arrange
		string path = Write(setting is null ? ValidJson : WithPersonReviewsProtected(setting));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.PersonReviewsProtected.Should().Be(expected);
	}

	// The setting lifts a person's review, so a value that only looks like one is refused, never guessed at.
	[Theory]
	[InlineData("\"false\"")]
	[InlineData("0")]
	[InlineData("null")]
	[InlineData("[]")]
	public void Load_PersonReviewsProtectedNotABoolean_FailsNamingIt(string setting)
	{
		// Arrange
		string path = Write(WithPersonReviewsProtected(setting));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("personReviewsProtected");
		outcome.Value.Should().BeNull();
	}

	[Theory]
	[InlineData(null, false)]
	[InlineData("{}", false)]
	[InlineData("{ \"jobsMayAddFiles\": true }", true)]
	[InlineData("{ \"jobsMayAddFiles\": false }", false)]
	public void Load_JobsMayAddFilesSetOrLeftOut_GivesIt(string? gate, bool expected)
	{
		// Arrange
		string path = Write(gate is null ? ValidJson : WithGate(gate));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value!.GateRules.JobsMayAddFiles.Should().Be(expected);
	}

	// The setting widens what a job may change, so a value that only looks like one is refused, never guessed at.
	[Theory]
	[InlineData("\"true\"")]
	[InlineData("1")]
	[InlineData("null")]
	[InlineData("[]")]
	public void Load_JobsMayAddFilesNotABoolean_FailsNamingIt(string setting)
	{
		// Arrange
		string path = Write(WithGate($"{{ \"jobsMayAddFiles\": {setting} }}"));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("jobsMayAddFiles");
		outcome.Value.Should().BeNull();
	}

	// A repository can only add to the paths an issue must name: the Claude Code settings and hooks, and the record of
	// the files the Workshop owns, are kept back whatever it lists.
	[Theory]
	[InlineData(null, "")]
	[InlineData("{}", "")]
	[InlineData("{ \"issueMustName\": [] }", "")]
	[InlineData("{ \"issueMustName\": [\"deploy/**\", \"me.json\"] }", ",deploy/**,me.json")]
	public void Load_IssueMustNameSetOrLeftOut_AddsItToThePathsAlwaysKeptBack(string? gate, string added)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(added);
		string path = Write(gate is null ? ValidJson : WithGate(gate));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		string.Join(',', outcome.Value!.GateRules.OnlyByIssue).Should().Be(
			".claude/settings.json,.claude/settings.local.json,.claude/hooks/**,factory/workshop.json" + added);
	}

	[Theory]
	[InlineData("null")]
	[InlineData("\"deploy/**\"")]
	[InlineData("true")]
	[InlineData("[1]")]
	[InlineData("[null]")]
	[InlineData("[\"\"]")]
	[InlineData("[\"deploy/**\", \" \"]")]
	public void Load_IssueMustNameNotAListOfGlobs_FailsNamingIt(string setting)
	{
		// Arrange
		string path = Write(WithGate($"{{ \"issueMustName\": {setting} }}"));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Message.Should().Contain("issueMustName");
		outcome.Value.Should().BeNull();
	}

	// The loader reads a key in any letter case and takes the last of a key written twice, so a null is looked for the
	// same way.
	[Theory]
	[InlineData("\"GATE\": { \"IssueMustName\": null }", "Config.Invalid")]
	[InlineData("\"gate\": { \"issueMustName\": [\"deploy/**\"], \"issueMustName\": null }", "Config.Invalid")]
	[InlineData("\"gate\": { \"issueMustName\": null, \"issueMustName\": [\"deploy/**\"] }", null)]
	[InlineData("\"gate\": { \"issueMustName\": null }, \"gate\": {}", null)]
	[InlineData("\"gate\": null", null)]
	public void Load_ANullIssueMustName_IsRefusedOnlyWhereTheLoaderWouldReadIt(string gate, string? expected)
	{
		// Arrange
		string path = Write(ValidJson.Replace("\"browser\":", $"{gate},\n\t\"browser\":", StringComparison.Ordinal));

		// Act
		Outcome<WorkshopConfig> outcome = WorkshopConfig.Load(path);

		// Assert
		outcome.ErrorCode.Should().Be(expected);
	}

	private static string WithGate(string gate)
	{
		return ValidJson.Replace("\"browser\":", $"\"gate\": {gate},\n\t\"browser\":", StringComparison.Ordinal);
	}

	private static string WithPersonReviewsProtected(string setting)
	{
		return ValidJson.Replace(
			"\"browser\":", $"\"personReviewsProtected\": {setting},\n\t\"browser\":", StringComparison.Ordinal);
	}

	private static string WithSpecReview(string specReview)
	{
		return ValidJson.Replace("\"spec\":", $"\"specReview\": {specReview},\n\t\t\"spec\":", StringComparison.Ordinal);
	}

	private string Write(string json)
	{
		string path = Path.Combine(_folder.Path, "config.json");
		File.WriteAllText(path, json);
		return path;
	}
}
