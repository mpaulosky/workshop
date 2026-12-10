// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShootCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Shots;

/// <summary>
///   The command of <c>factory/bin/shoot.cs</c>: screenshots the pages a job changed, in each Theme and Palette, to
///   <c>factory/jobs/&lt;issue&gt;/shots/</c> for the UI reviewer.
/// </summary>
/// <param name="git">Runs git.</param>
/// <param name="app">Starts the job's app.</param>
/// <param name="camera">Takes the screenshots.</param>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="settings">The ports and Palettes.</param>
/// <param name="output">Where the result goes.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class ShootCli(
	ICommandRunner git,
	IAppRunner app,
	IPageCamera camera,
	string repositoryRoot,
	BrowserSettings settings,
	TextWriter output,
	TextWriter error)
{
	/// <summary>
	///   The project <c>shoot.cs</c> and the UX review run, relative to a job's worktree: the app with a made-up Admin and
	///   made-up Users, so both can see Admin pages without an Auth0 Tenant.
	/// </summary>
	public const string AppProject = "preview/UI.Preview";

	private const int Succeeded = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: shoot <issue>";

	/// <summary>
	///   Runs the command.
	/// </summary>
	/// <param name="args">The issue number.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>0 when it shot the pages or had none to shoot, 1 when it failed, 2 when the arguments were wrong.</returns>
	public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(args);
		if (args is not [string text]
			|| !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int issue)
			|| issue <= 0)
		{
			await error.WriteLineAsync(Usage.AsMemory(), cancellationToken).ConfigureAwait(false);
			return BadArguments;
		}

		JobFolder folder = new JobFolders(repositoryRoot).For(issue);
		string worktree = folder.Worktree;
		if (!Directory.Exists(worktree))
		{
			return await RefuseAsync("Shoot.NoWorktree", $"There's no worktree at {worktree}.", cancellationToken)
				.ConfigureAwait(false);
		}

		// Shots from an earlier round must never outlive a run, so the reviewer sees only this head's.
		string shotsFolder = folder.ShotsFolder;
		if (Directory.Exists(shotsFolder))
		{
			Directory.Delete(shotsFolder, recursive: true);
		}

		CommandResult diff = await git.RunAsync(
			["-C", worktree, "diff", "-z", "--name-status", "--no-renames", "origin/main...HEAD"],
			cancellationToken).ConfigureAwait(false);
		if (diff.ExitCode != 0)
		{
			return await RefuseAsync("Shoot.GitFailed", diff.Error.Trim(), cancellationToken).ConfigureAwait(false);
		}

		ShotPages pages = ShotPages.Find(GitDiff.ParseNameStatus(diff.Output), ComponentsIn(worktree), path => ReadFromWorktree(worktree, path));
		if (pages.Routes.Count == 0)
		{
			await WriteAsync($"NONE {issue}", cancellationToken).ConfigureAwait(false);
			return Succeeded;
		}

		Outcome<int> port = JobPorts.For(settings, issue, BrowserRole.Ui);
		if (port.ErrorCode is not null)
		{
			return await RefuseAsync(port.ErrorCode, port.Message ?? string.Empty, cancellationToken).ConfigureAwait(false);
		}

		Outcome<IAsyncDisposable> started = await app.StartAsync(worktree, port.Value, cancellationToken).ConfigureAwait(false);
		if (started.Value is not IAsyncDisposable running)
		{
			return await RefuseAsync(started.ErrorCode ?? "Shoot.AppDidNotStart", started.Message ?? string.Empty, cancellationToken)
				.ConfigureAwait(false);
		}

		IReadOnlyList<Shot> shots = ShotList.For(pages.Routes, settings.Palettes);
		await using (running.ConfigureAwait(false))
		{
			Directory.CreateDirectory(shotsFolder);
			Uri site = new(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port.Value}"));
			foreach (Shot shot in shots)
			{
				Outcome<bool> taken = await camera.ShootAsync(
					new Uri(site, shot.Route), shot, Path.Combine(shotsFolder, shot.File), cancellationToken).ConfigureAwait(false);
				if (taken.ErrorCode is not null)
				{
					return await RefuseAsync(taken.ErrorCode, taken.Message ?? string.Empty, cancellationToken).ConfigureAwait(false);
				}
			}
		}

		await File.WriteAllTextAsync(
			Path.Combine(shotsFolder, "shots.json"),
			JsonSerializer.Serialize(new ShotReport(issue, shots, pages.Skipped), WorkshopJson.Default.ShotReport),
			cancellationToken).ConfigureAwait(false);
		await WriteAsync(
			string.Create(CultureInfo.InvariantCulture, $"SHOT {issue}: {shots.Count} shots in factory/jobs/{issue}/shots"),
			cancellationToken).ConfigureAwait(false);
		foreach (string route in pages.Skipped)
		{
			await WriteAsync($"SKIPPED {route}", cancellationToken).ConfigureAwait(false);
		}

		return Succeeded;
	}

	// The app's components, as repository-relative paths, to find which pages use a changed one. Links aren't followed.
	private static IEnumerable<string> ComponentsIn(string worktree)
	{
		string ui = Path.Combine(worktree, "src", "UI");
		EnumerationOptions options = new()
		{
			RecurseSubdirectories = true,
			AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
		};
		return Directory.Exists(ui)
			? Directory.EnumerateFiles(ui, "*.razor", options)
				.Select(path => Path.GetRelativePath(worktree, path).Replace(Path.DirectorySeparatorChar, '/'))
				.Order(StringComparer.Ordinal)
			: [];
	}

	// A path from git's diff is repository-relative and can't leave the worktree, but a changed file can be a link to
	// anywhere, so only a plain file inside the worktree is read.
	private static string? ReadFromWorktree(string worktree, string path)
	{
		string full = Path.GetFullPath(Path.Combine(worktree, path));
		FileInfo file = new(full);
		return full.StartsWith(Path.GetFullPath(worktree) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
			&& file.Exists
			&& file.LinkTarget is null
			? File.ReadAllText(full)
			: null;
	}

	private async Task WriteAsync(string line, CancellationToken cancellationToken)
	{
		await output.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
	}

	private async Task<int> RefuseAsync(string code, string message, CancellationToken cancellationToken)
	{
		await error.WriteLineAsync($"{code}: {message}".AsMemory(), cancellationToken).ConfigureAwait(false);
		return Failed;
	}
}
