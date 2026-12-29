// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShootCli.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;

namespace Workshop.Shots;

/// <summary>
///   The command of <c>factory/bin/shoot.cs</c>: screenshots the pages a job changed, in each Theme and Palette, to
///   <c>factory/jobs/&lt;issue&gt;/shots/</c> for the UI reviewer.
/// </summary>
/// <param name="branches">Reads what the job's branch changed.</param>
/// <param name="app">Starts the job's app.</param>
/// <param name="camera">Takes the screenshots.</param>
/// <param name="folders">The jobs' folders, which own the shots and their list.</param>
/// <param name="settings">The ports, the Palettes and the preview host.</param>
/// <param name="output">Where the result goes.</param>
/// <param name="error">Where refusals and usage go.</param>
public sealed class ShootCli(
	IBranchChanges branches,
	IAppRunner app,
	IPageCamera camera,
	JobFolders folders,
	BrowserSettings settings,
	TextWriter output,
	TextWriter error)
{
	private const int Succeeded = 0;
	private const int Failed = 1;
	private const int BadArguments = 2;
	private const string Usage = "usage: shoot <issue>";

	/// <summary>
	///   Runs the command.
	/// </summary>
	/// <param name="args">The issue number.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   0 when it shot the pages or had none to shoot; 1 when it failed, or when the shots folder, or one between the
	///   repository root and it, is a link; 2 when the arguments were wrong.
	/// </returns>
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

		JobFolder folder = folders.For(issue);
		string worktree = folder.Worktree;
		if (!Directory.Exists(worktree))
		{
			return await RefuseAsync("Shoot.NoWorktree", $"There's no worktree at {worktree}.", cancellationToken)
				.ConfigureAwait(false);
		}

		Outcome<bool> writable = folders.CheckFolder(folder.ShotsFolder);
		if (writable.ErrorCode is string linked)
		{
			// A failed outcome always has both.
			return await RefuseAsync(linked, writable.Message!, cancellationToken).ConfigureAwait(false);
		}

		// Shots from an earlier round must never outlive a run, so the reviewer sees only this head's.
		folder.ClearShots();
		if (settings.Preview is not PreviewSettings preview)
		{
			await WriteAsync($"NONE {issue}: no preview host (browser.preview in factory/config.json)", cancellationToken)
				.ConfigureAwait(false);
			return Succeeded;
		}

		Outcome<BranchChanges> read = await branches.ReadAsync(worktree, "origin/main", cancellationToken)
			.ConfigureAwait(false);
		if (read.Value is not BranchChanges branch)
		{
			return await RefuseAsync("Shoot.GitFailed", read.Message ?? string.Empty, cancellationToken).ConfigureAwait(false);
		}

		ShotPages pages = ShotPages.Find(
			preview, branch.Changed, ComponentsIn(worktree, preview.PagesFolder), path => ReadFromWorktree(worktree, path));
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

		IReadOnlyList<Shot> shots =
			ShotList.For(pages.Routes, settings.Palettes, preview.AlertPages, preview.Clicks, preview.Opens);
		await using (running.ConfigureAwait(false))
		{
			Uri site = new(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port.Value}"));
			foreach (Shot shot in shots)
			{
				Outcome<bool> taken = await camera.ShootAsync(
					new Uri(site, shot.Route), shot, folder.ShotPath(shot), cancellationToken).ConfigureAwait(false);
				if (taken.ErrorCode is not null)
				{
					return await RefuseAsync(taken.ErrorCode, taken.Message ?? string.Empty, cancellationToken).ConfigureAwait(false);
				}
			}
		}

		folder.WriteShots(new ShotReport(issue, shots, pages.Skipped));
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
	private static IEnumerable<string> ComponentsIn(string worktree, string pagesFolder)
	{
		string ui = Path.Combine(worktree, pagesFolder);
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
