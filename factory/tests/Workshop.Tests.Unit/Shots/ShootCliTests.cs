// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShootCliTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;
using Workshop.Shots;
using Workshop.Tests.Unit.Jobs;

namespace Workshop.Tests.Unit.Shots;

public sealed class ShootCliTests : IDisposable
{
	private const string PagePath = "src/UI/Components/Features/Users/UsersPage.razor";

	private static readonly BrowserSettings s_browser = new(
		5100,
		10,
		["blue"],
		new PreviewSettings(
			"preview/UI.Preview",
			"src/UI/",
			"src/UI/Components/Features/",
			["/admin/users"],
			new AlertClicks("^Save$", "^Undo$"),
			[new OpenState("/admin/users", "filter-menu", "^Filters$", 390)]));

	private readonly TempDirectory _root = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly IBranchChanges _branches = Substitute.For<IBranchChanges>();
	private readonly IAppRunner _app = Substitute.For<IAppRunner>();
	private readonly IPageCamera _camera = Substitute.For<IPageCamera>();
	// A test double standing for the running app: the tests assert that ShootCli disposes it, so they don't.
#pragma warning disable CA2213
	private readonly IAsyncDisposable _running = Substitute.For<IAsyncDisposable>();
#pragma warning restore CA2213
	private readonly ShootCli _cli;

	public ShootCliTests()
	{
		_cli = new ShootCli(
			_branches, _app, _camera, new JobFolders(_root.Path), s_browser, _output, _error);
		_app.StartAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<IAsyncDisposable>.Ok(_running));
		_camera.ShootAsync(Arg.Any<Uri>(), Arg.Any<Shot>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Ok(true));
	}

	private string Worktree => Path.Combine(_root.Path, ".worktrees", "34");

	private JobFolder Folder => new JobFolders(_root.Path).For(34);

	private string ShotsFolder => Folder.ShotsFolder;

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_root.Dispose();
	}

	[Theory]
	[InlineData]
	[InlineData("abc")]
	[InlineData("34", "extra")]
	public async Task RunAsync_BadArguments_PrintsUsage(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(args, TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: shoot <issue>");
	}

	// A repository without a preview host has nothing to shoot, which isn't a failure.
	[Fact]
	public async Task RunAsync_NoPreviewHost_PrintsNoneWithoutStartingAnApp()
	{
		// Arrange
		Directory.CreateDirectory(Worktree);
		ShootCli sut = new(
			_branches, _app, _camera, new JobFolders(_root.Path), new BrowserSettings(5100, 10, ["blue"]), _output, _error);

		// Act
		int exitCode = await sut.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"NONE 34: no preview host (browser.preview in factory/config.json){Environment.NewLine}");
		await _app.DidNotReceiveWithAnyArgs().StartAsync(default!, default, TestContext.Current.CancellationToken);
	}

	[Fact]
	public async Task RunAsync_NoWorktree_FailsWithNoWorktree()
	{
		// Arrange

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Shoot.NoWorktree");
	}

	[Fact]
	public async Task RunAsync_GitFails_FailsWithGitFailed()
	{
		// Arrange
		Directory.CreateDirectory(Worktree);
		_branches.ReadAsync(Worktree, "origin/main", Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Fail("Git.Failed", "fatal: bad revision"));

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Shoot.GitFailed: fatal: bad revision");
	}

	[Fact]
	public async Task RunAsync_NoUiChange_PrintsNoneClearsOldShotsAndStartsNoApp()
	{
		// Arrange
		Directory.CreateDirectory(Worktree);
		Folder.WriteShots(new ShotReport(34, [], []));
		await File.WriteAllTextAsync(Path.Combine(ShotsFolder, "old.png"), "x", TestContext.Current.CancellationToken);
		Diff("M\0src/Domain/Constants/ApplicationConstants.cs\0");

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"NONE 34{Environment.NewLine}");
		Directory.Exists(ShotsFolder).Should().BeFalse();
		await _app.DidNotReceive().StartAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
	}

	[Fact]
	public async Task RunAsync_AppDoesNotStart_FailsWithItsReason()
	{
		// Arrange
		await PageChangedAsync();
		_app.StartAsync(Worktree, 5442, Arg.Any<CancellationToken>())
			.Returns(Outcome<IAsyncDisposable>.Fail("Shoot.AppDidNotStart", "no answer on port 5442 within 60 seconds"));

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Shoot.AppDidNotStart: no answer on port 5442 within 60 seconds");
	}

	[Fact]
	public async Task RunAsync_PageChanged_ShootsEachShotOnTheUiPortAndWritesTheList()
	{
		// Arrange
		await PageChangedAsync();

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _camera.Received(1).ShootAsync(
			new Uri("http://127.0.0.1:5442/admin/users"),
			new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"),
			Path.Combine(ShotsFolder, "admin-users-dark-blue.png"),
			Arg.Any<CancellationToken>());
		await _camera.Received(14)
			.ShootAsync(Arg.Any<Uri>(), Arg.Any<Shot>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
		await _running.Received(1).DisposeAsync();
		ShotReport report = Folder.ReadShots().Value!; // The run passed, so it wrote shots.json.
		report.Shots.Should().HaveCount(14);
		report.Skipped.Should().Equal("/admin/users/{Id}");
		_output.ToString().Should().Be(
			$"SHOT 34: 14 shots in factory/jobs/34/shots{Environment.NewLine}"
			+ $"SKIPPED /admin/users/{{Id}}{Environment.NewLine}");
	}

	// The camera clicks the button the repository's config names to bring each alert up; shoot.cs names none itself.
	[Fact]
	public async Task RunAsync_AlertRouteChanged_HandsTheCameraEachAlertWithItsConfiguredClick()
	{
		// Arrange
		await PageChangedAsync();

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _camera.Received(1).ShootAsync(
			new Uri("http://127.0.0.1:5442/admin/users"),
			new Shot(
				"/admin/users", "dark", "blue", "admin-users-change-failed-dark-blue.png", 1280, "change-failed", "^Save$"),
			Path.Combine(ShotsFolder, "admin-users-change-failed-dark-blue.png"),
			Arg.Any<CancellationToken>());
		await _camera.Received(1).ShootAsync(
			new Uri("http://127.0.0.1:5442/admin/users"),
			new Shot(
				"/admin/users",
				"light",
				"blue",
				"admin-users-reload-failed-narrow-light-blue.png",
				390,
				"reload-failed",
				"^Undo$"),
			Path.Combine(ShotsFolder, "admin-users-reload-failed-narrow-light-blue.png"),
			Arg.Any<CancellationToken>());
	}

	// A state only a click opens, such as a menu, is shot in each Theme and Palette at the width the config names, with
	// the control to click; the camera opens it rather than waiting for an alert.
	[Fact]
	public async Task RunAsync_OpenStateRouteChanged_HandsTheCameraEachOpenStateWithItsControlAndWidth()
	{
		// Arrange
		await PageChangedAsync();

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _camera.Received(1).ShootAsync(
			new Uri("http://127.0.0.1:5442/admin/users"),
			new Shot(
				"/admin/users", "dark", "blue", "admin-users_filter-menu-dark-blue.png", 390, "filter-menu", "^Filters$", true),
			Path.Combine(ShotsFolder, "admin-users_filter-menu-dark-blue.png"),
			Arg.Any<CancellationToken>());
		await _camera.Received(2).ShootAsync(
			Arg.Any<Uri>(), Arg.Is<Shot>(shot => shot.Opens), Arg.Any<string>(), Arg.Any<CancellationToken>());
	}

	// A control that isn't on the page fails the shoot with a code naming the page and the control, as a missing alert
	// button does, and stops the app.
	[Fact]
	public async Task RunAsync_OpenStateControlMissing_FailsWithNoControlNamingThePageAndTheControl()
	{
		// Arrange
		await PageChangedAsync();
		_camera.ShootAsync(
				Arg.Any<Uri>(), Arg.Is<Shot>(shot => shot.Opens), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(call => call.Arg<Shot>().ControlMissing(call.Arg<Uri>()));

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Shoot.NoControl: ").And.Contain("http://127.0.0.1:5442/admin/users")
			.And.Contain("^Filters$");
		await _running.Received(1).DisposeAsync();
		Folder.ReadShots().ErrorCode.Should().Be("JobFile.Missing");
	}

	[Fact]
	public async Task RunAsync_CameraFails_FailsAndStopsTheApp()
	{
		// Arrange
		await PageChangedAsync();
		_camera.ShootAsync(Arg.Any<Uri>(), Arg.Any<Shot>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
			.Returns(Outcome<bool>.Fail("Shoot.Failed", "page answered 500"));

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Shoot.Failed: page answered 500");
		await _running.Received(1).DisposeAsync();
		await _camera.ReceivedWithAnyArgs(1).ShootAsync(default!, default!, default!, TestContext.Current.CancellationToken);
		Folder.ReadShots().ErrorCode.Should().Be("JobFile.Missing");
	}

	[Fact]
	public async Task RunAsync_PageChanged_StartsTheAppShootsThenStopsItBeforeWritingTheList()
	{
		// Arrange
		await PageChangedAsync();
		List<string> calls = [];
		_app.StartAsync(Worktree, 5442, Arg.Any<CancellationToken>()).Returns(_ =>
		{
			calls.Add("start");
			return Outcome<IAsyncDisposable>.Ok(_running);
		});
		_camera.ShootAsync(Arg.Any<Uri>(), Arg.Any<Shot>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
		{
			calls.Add("shoot");
			return Outcome<bool>.Ok(true);
		});
		// Configuring the substitute's answer, not disposing it: the ValueTask is NSubstitute's to keep.
#pragma warning disable CA2012
		_running.DisposeAsync().Returns(_ =>
		{
			calls.Add(Folder.ReadShots().Value is null ? "stop" : "stop after the list");
			return ValueTask.CompletedTask;
		});
#pragma warning restore CA2012

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		calls.Should().Equal(["start", .. Enumerable.Repeat("shoot", 14), "stop"]);
		Folder.ReadShots().Value.Should().NotBeNull();
	}

	[Fact]
	public async Task RunAsync_ComponentChanged_ShootsThePageThatHostsIt()
	{
		// Arrange
		await PageChangedAsync();
		string folder = Path.Combine(Worktree, "src", "UI", "Components", "Features", "Users");
		await File.WriteAllTextAsync(
			Path.Combine(folder, "UsersList.razor"), "<table></table>\n", TestContext.Current.CancellationToken);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "UsersPage.razor"),
			"@page \"/admin/users\"\n<UsersList />\n",
			TestContext.Current.CancellationToken);
		Diff("M\0src/UI/Components/Features/Users/UsersList.razor\0");

		// Act
		int exitCode = await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(0);
		await _camera.Received(1).ShootAsync(
			new Uri("http://127.0.0.1:5442/admin/users"),
			new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"),
			Path.Combine(ShotsFolder, "admin-users-dark-blue.png"),
			Arg.Any<CancellationToken>());
	}

	// route.cs writes in the same folder, and refuses the same way.
	[Theory]
	[InlineData("route", "factory")]
	[InlineData("route", "factory/jobs")]
	[InlineData("route", "factory/jobs/34")]
	[InlineData("shoot", "factory")]
	[InlineData("shoot", "factory/jobs")]
	[InlineData("shoot", "factory/jobs/34")]
	[InlineData("shoot", "factory/jobs/34/shots")]
	[InlineData("shoot with no UI change", "factory/jobs/34")]
	public async Task RunAsync_LinkedJobFolder_ExitsOneAndChangesNothing(string script, string linked)
	{
		// Arrange
		await PageChangedAsync();
		if (script == "shoot with no UI change")
		{
			Diff("M\0src/Domain/Constants/ApplicationConstants.cs\0");
		}

		Directory.CreateDirectory(ShotsFolder);
		foreach ((string name, string text) in ((string, string)[])
			[
				("intake.json", """{ "kind": "feature", "risk": "medium", "surfaces": ["ui"] }"""),
				("route.json", "the earlier route"),
				("shots/old.png", "an old shot"),
			])
		{
			await File.WriteAllTextAsync(Path.Combine(Folder.Path, name), text, TestContext.Current.CancellationToken);
		}

		string folder = Path.Combine(_root.Path, linked);
		_ = new LinkedFolder(folder, Path.Combine(_root.Path, "elsewhere"));
		string[] before = LinkedFolder.Contents(_root.Path);
		RouteCli route = new(
			new JobFolders(_root.Path),
			new ReviewRouting(
				new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
			_output, _error);

		// Act
		int exitCode = script == "route"
			? await route.RunAsync(["34"], TestContext.Current.CancellationToken)
			: await _cli.RunAsync(["34"], TestContext.Current.CancellationToken);

		// Assert
		exitCode.Should().Be(1);
		string[] lines = _error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
		lines.Should().ContainSingle().Which.Should().StartWith($"JobFile.Unwritable: {folder} is a link");
		_output.ToString().Should().BeEmpty();
		LinkedFolder.Contents(_root.Path).Should().Equal(before);
		await _app.DidNotReceiveWithAnyArgs().StartAsync(default!, default, TestContext.Current.CancellationToken);
		await _camera.DidNotReceiveWithAnyArgs()
			.ShootAsync(default!, default!, default!, TestContext.Current.CancellationToken);
	}

	private async Task PageChangedAsync()
	{
		string folder = Path.Combine(Worktree, "src", "UI", "Components", "Features", "Users");
		Directory.CreateDirectory(folder);
		await File.WriteAllTextAsync(
			Path.Combine(folder, "UsersPage.razor"),
			"@page \"/admin/users\"\n@page \"/admin/users/{Id}\"\n",
			TestContext.Current.CancellationToken);
		Diff($"M\0{PagePath}\0");
	}

	// The worktree's branch, with its changed files written as git diff -z --name-status prints them.
	private void Diff(string nameStatus)
	{
		_branches.ReadAsync(Worktree, "origin/main", Arg.Any<CancellationToken>())
			.Returns(Outcome<BranchChanges>.Ok(new BranchChanges(
				"c7695bfe075a996eb6059c6d2713d42fcef2bf2e",
				"3a45be5d1c0e8f6a1b2c3d4e5f60718293a4b5c6",
				Clean: true,
				GitDiff.ParseNameStatus(nameStatus),
				[],
				[])));
	}
}
