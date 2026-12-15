#:project ../src/Workshop/Workshop.csproj
#:package Microsoft.Playwright
#:property RestorePackagesWithLockFile=false
// Playwright for .NET talks to its driver through reflection-based JSON, which file-based apps turn off.
#:property JsonSerializerIsReflectionEnabledByDefault=true

// Screenshots a job's changed pages for the UI reviewer: dotnet run factory/bin/shoot.cs -- <issue>. What to shoot, the
// ports and the refusals live in Workshop.Shots.ShootCli, where the tests cover them; this file holds only the two
// adapters that need a real process and a real browser, and wires them up.
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.Playwright;

using Workshop;
using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Shots;

DirectoryInfo? root = new(Environment.CurrentDirectory);
while (root is not null && !File.Exists(Path.Combine(root.FullName, "factory", "config.json")))
{
	root = root.Parent;
}

if (root is null)
{
	await Console.Error.WriteLineAsync("shoot: run this inside the repository; no factory/config.json was found above here.").ConfigureAwait(false);
	return 1;
}

Outcome<WorkshopConfig> config = WorkshopConfig.Load(Path.Combine(root.FullName, "factory", "config.json"));
if (config.Value is not WorkshopConfig settings)
{
	await Console.Error.WriteLineAsync($"{config.ErrorCode}: {config.Message}").ConfigureAwait(false);
	return 1;
}

PlaywrightCamera camera = new();
await using (camera.ConfigureAwait(false))
{
	return await new ShootCli(
			new GitBranchChanges(new ProcessCommandRunner("git")), new DotnetAppRunner(settings.Browser.Preview?.Project ?? string.Empty), camera, new JobFolders(root.FullName), settings.Browser, Console.Out, Console.Error)
		.RunAsync(args, CancellationToken.None).ConfigureAwait(false);
}

// Runs the job's preview host with dotnet run on one port, and waits until its home page answers.
internal sealed class DotnetAppRunner(string project) : IAppRunner
{
	// The first run builds the app, which can take a while on a cold machine.
	private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(3);

	public async Task<Outcome<IAsyncDisposable>> StartAsync(string worktree, int port, CancellationToken cancellationToken)
	{
		string url = string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}");
		ProcessStartInfo start = new("dotnet")
		{
			ArgumentList = { "run", "--project", Path.Combine(worktree, project), "--no-launch-profile" },
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			Environment =
			{
				["ASPNETCORE_URLS"] = url,
				["ASPNETCORE_ENVIRONMENT"] = "Development",
			},
		};
		Process process = Process.Start(start)
			?? throw new InvalidOperationException("dotnet run didn't start.");

		// The app is stopped on every path but success, where the caller takes it over.
		Process? owned = process;
		try
		{
			Outcome<bool> answered = await WaitForAnswerAsync(process, url, cancellationToken).ConfigureAwait(false);
			if (answered.ErrorCode is not null)
			{
				return Outcome<IAsyncDisposable>.Fail(answered.ErrorCode, answered.Message ?? string.Empty);
			}

			owned = null;

			// The caller takes the running app over through the Outcome and stops it; the analyzer can't follow that.
#pragma warning disable CA2000
			return Outcome<IAsyncDisposable>.Ok(new RunningApp(process));
#pragma warning restore CA2000
		}
		finally
		{
			if (owned is not null)
			{
				await StopAsync(owned).ConfigureAwait(false);
			}
		}
	}

	private static async Task<Outcome<bool>> WaitForAnswerAsync(Process process, string url, CancellationToken cancellationToken)
	{
		using HttpClient client = new() { Timeout = TimeSpan.FromSeconds(5) };
		Stopwatch waited = Stopwatch.StartNew();
		while (waited.Elapsed < StartTimeout)
		{
			if (process.HasExited)
			{
				return Outcome<bool>.Fail(
					"Shoot.AppDidNotStart",
					string.Create(CultureInfo.InvariantCulture, $"dotnet run exited with {process.ExitCode} before the app answered."));
			}

			try
			{
				using HttpResponseMessage response = await client.GetAsync(new Uri(url + "/"), cancellationToken).ConfigureAwait(false);
				return Outcome<bool>.Ok(true);
			}
			catch (HttpRequestException)
			{
				// Not listening yet.
			}
			catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
			{
				// The request timed out while the app was still starting.
			}

			await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
		}

		return Outcome<bool>.Fail(
			"Shoot.AppDidNotStart",
			string.Create(CultureInfo.InvariantCulture, $"no answer on {url} within {StartTimeout.TotalMinutes} minutes"));
	}

	private static async Task StopAsync(Process process)
	{
		if (!process.HasExited)
		{
			process.Kill(entireProcessTree: true);
			await process.WaitForExitAsync().ConfigureAwait(false);
		}

		process.Dispose();
	}

	private sealed class RunningApp(Process process) : IAsyncDisposable
	{
		public async ValueTask DisposeAsync()
		{
			await StopAsync(process).ConfigureAwait(false);
		}
	}
}

// Shoots each page in a fresh headless Chromium context, so no cookie or state carries from one shot to the next.
internal sealed class PlaywrightCamera : IPageCamera, IAsyncDisposable
{
	private IPlaywright? _playwright;
	private IBrowser? _browser;

	public async Task<Outcome<bool>> ShootAsync(Uri page, Shot shot, string path, CancellationToken cancellationToken)
	{
		if (_browser is null)
		{
			// WORKSHOP_CHROMIUM names a Chromium already on the machine, for one that can't download Playwright's own.
			// Otherwise Playwright installs the build it needs, once; a no-op when it's already there.
			string? chromium = Environment.GetEnvironmentVariable("WORKSHOP_CHROMIUM");
			if (string.IsNullOrEmpty(chromium) && Microsoft.Playwright.Program.Main(["install", "chromium"]) != 0)
			{
				return Outcome<bool>.Fail(
					"Shoot.Failed", "Playwright couldn't install Chromium; set WORKSHOP_CHROMIUM to a Chromium on this machine.");
			}

			_playwright = await Playwright.CreateAsync().ConfigureAwait(false);
			_browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
			{
				Headless = true,
				ExecutablePath = string.IsNullOrEmpty(chromium) ? null : chromium,
			}).ConfigureAwait(false);
		}

		IBrowserContext context = await _browser.NewContextAsync(new BrowserNewContextOptions
		{
			ColorScheme = shot.Theme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
			ViewportSize = new ViewportSize { Width = shot.Width, Height = 800 },
		}).ConfigureAwait(false);
		await using (context.ConfigureAwait(false))
		{
			return await ShootInAsync(context, page, shot, path).ConfigureAwait(false);
		}
	}

	private static async Task<Outcome<bool>> ShootInAsync(IBrowserContext context, Uri page, Shot shot, string path)
	{
		string site = page.GetLeftPart(UriPartial.Authority);
		await context.AddCookiesAsync(
		[
			new Cookie { Name = "theme", Value = shot.Theme, Url = site },
			new Cookie { Name = "palette", Value = shot.Palette, Url = site },
		]).ConfigureAwait(false);

		// The app runs in Development, where Blazor's hot-reload module fetches its settings and the browser never
		// finishes that fetch, so the page would never reach network idle (#138). Hot reload has no place in a shot.
		await context.RouteAsync(
			url => DevelopmentRequests.Routes(new Uri(url)),
			route => DevelopmentRequests.HandleAsync(new PlaywrightRoute(route))).ConfigureAwait(false);

		IPage tab = await context.NewPageAsync().ConfigureAwait(false);
		IResponse? response = await tab.GotoAsync(page.ToString(), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle })
			.ConfigureAwait(false);
		if (response is null || response.Status >= 400)
		{
			return Outcome<bool>.Fail(
				"Shoot.Failed",
				string.Create(CultureInfo.InvariantCulture, $"{page} answered {response?.Status.ToString(CultureInfo.InvariantCulture) ?? "nothing"}."));
		}

		if (shot is { Opens: true, Click: { } control })
		{
			// The state is open, so the page is shot as it stands: a scroll could close a menu that watches for one.
			Outcome<bool> opened = await OpenAsync(tab, page, shot, control).ConfigureAwait(false);
			if (opened.ErrorCode is not null)
			{
				return opened;
			}

			await tab.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true }).ConfigureAwait(false);
			return Outcome<bool>.Ok(true);
		}

		if (shot is { State: { } state, Click: { } click } && !await BringUpAlertAsync(tab, click).ConfigureAwait(false))
		{
			return Outcome<bool>.Fail(
				"Shoot.Failed",
				$"{page} showed no {state} alert after a click on the button named {click} (browser.preview.alerts).");
		}

		// A click scrolls the page, which would leave the sticky header over the middle of it, and scrolls a sideways
		// region, such as a table on a narrow screen, to the button, which would hide its first columns.
		await tab.EvaluateAsync(
			"window.scrollTo(0, 0); document.querySelectorAll('*').forEach(e => { if (e.scrollLeft) e.scrollLeft = 0; })")
			.ConfigureAwait(false);
		await tab.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = true }).ConfigureAwait(false);
		return Outcome<bool>.Ok(true);
	}

	// Clicks the button the repository's config names for the alert (browser.preview.alerts), which its preview host's
	// made-up data makes fail. A click before the page turns interactive does nothing, so it's repeated until the alert
	// shows.
	private static async Task<bool> BringUpAlertAsync(IPage tab, string click)
	{
		ILocator button = tab.GetByRole(AriaRole.Button, new PageGetByRoleOptions
		{
			NameRegex = new Regex(click, RegexOptions.None, TimeSpan.FromSeconds(1)),
		});
		ILocator alert = tab.GetByRole(AriaRole.Alert);
		for (int attempt = 0; attempt < 5; attempt++)
		{
			try
			{
				await button.ClickAsync(new LocatorClickOptions { Timeout = 5000 }).ConfigureAwait(false);
				await alert.WaitForAsync(new LocatorWaitForOptions { Timeout = 3000 }).ConfigureAwait(false);
				return true;
			}
			catch (TimeoutException)
			{
				// Not interactive yet, or the page has no such button.
			}
		}

		return false;
	}

		// Clicks the control the repository's config names to open the state (browser.preview.openStates), such as a menu.
	// A page without it fails the shoot, naming the page and the control. A click before the page turns interactive
	// does nothing, so when the control says whether it's open (aria-expanded), the click is repeated until it says so;
	// a control that doesn't say gets one click and a moment for the state to draw.
	private static async Task<Outcome<bool>> OpenAsync(IPage tab, Uri page, Shot shot, string control)
	{
		ILocator button = tab.GetByRole(AriaRole.Button, new PageGetByRoleOptions
		{
			NameRegex = new Regex(control, RegexOptions.None, TimeSpan.FromSeconds(1)),
		}).First;
		try
		{
			await button.WaitForAsync(new LocatorWaitForOptions { Timeout = 5000 }).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			return shot.ControlMissing(page);
		}

		for (int attempt = 0; attempt < 5; attempt++)
		{
			try
			{
				await button.ClickAsync(new LocatorClickOptions { Timeout = 5000 }).ConfigureAwait(false);
				if (await button.GetAttributeAsync("aria-expanded").ConfigureAwait(false) is null)
				{
					await tab.WaitForTimeoutAsync(500).ConfigureAwait(false);
					return Outcome<bool>.Ok(true);
				}

				for (int check = 0; check < 10; check++)
				{
					await tab.WaitForTimeoutAsync(300).ConfigureAwait(false);
					if (await button.GetAttributeAsync("aria-expanded").ConfigureAwait(false) == "true")
					{
						return Outcome<bool>.Ok(true);
					}
				}
			}
			catch (Exception exception) when (exception is TimeoutException or PlaywrightException)
			{
				// Not interactive yet, so the click didn't open it.
			}
		}

		return Outcome<bool>.Fail(
			"Shoot.Failed",
			$"{page} didn't open {shot.State} after a click on the control named {control} (browser.preview.openStates).");
	}

	public async ValueTask DisposeAsync()
	{
		if (_browser is not null)
		{
			await _browser.DisposeAsync().ConfigureAwait(false);
		}

		_playwright?.Dispose();
	}
}

// Playwright's route as the camera's, so DevelopmentRequests decides what it answers.
internal sealed class PlaywrightRoute(IRoute route) : ICameraRoute
{
	public Uri Url => new(route.Request.Url);

	public Task FulfillAsync(CameraAnswer answer) =>
		route.FulfillAsync(new RouteFulfillOptions { Status = answer.Status, Body = answer.Body });

	public Task ContinueAsync() => route.ContinueAsync();
}
