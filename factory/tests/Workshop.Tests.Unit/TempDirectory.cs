// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TempDirectory.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

namespace Workshop.Tests.Unit;

/// A fresh folder under the system temp folder, deleted when the test ends. It isn't made while a build file stands in
/// that folder or above it: every build and Gate under there would read the file, and hundreds of tests would fail
/// without naming it.
internal sealed class TempDirectory : IDisposable
{
	// What the Gate looks for above a worktree, whatever the letter case.
	private static readonly HashSet<string> s_buildFiles = new(
		[
			"Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Solution.props",
			"Directory.Solution.targets", "Directory.Packages.props", "global.json", "dotnet-tools.json",
			"pnpm-workspace.yaml", "nuget.config", ".editorconfig", ".globalconfig",
		],
		StringComparer.OrdinalIgnoreCase);

	public TempDirectory()
	{
		string temporary = System.IO.Path.GetTempPath();
		RefuseBuildFileAbove(temporary);
		Path = System.IO.Path.Combine(temporary, $"workshop-tests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(Path);
	}

	public string Path { get; }

	public void Dispose()
	{
		Directory.Delete(Path, recursive: true);
	}

	private static void RefuseBuildFileAbove(string temporary)
	{
		DirectoryInfo physical = new(PhysicalPath(temporary));
		for (DirectoryInfo? folder = physical; folder is not null; folder = folder.Parent)
		{
			if (FirstBuildFileIn(folder) is { } file)
			{
				throw new InvalidOperationException(
					$"{file} would be read by every build under the temporary folder {physical.FullName}, so the tests can't "
					+ "run there. Remove it, or set TMPDIR to a folder with no build file above it.");
			}
		}
	}

	// The first by ordinal order, a tool manifest in .config included. A folder that can't be read is passed over.
	private static string? FirstBuildFileIn(DirectoryInfo folder)
	{
		try
		{
			IEnumerable<FileInfo> files = folder.EnumerateFiles().Where(file => s_buildFiles.Contains(file.Name));
			DirectoryInfo config = new(System.IO.Path.Combine(folder.FullName, ".config"));
			if (config.Exists)
			{
				files = files.Concat(config.EnumerateFiles()
					.Where(file => file.Name.Equals("dotnet-tools.json", StringComparison.OrdinalIgnoreCase)));
			}

			return files.Select(file => file.FullName).Order(StringComparer.Ordinal).FirstOrDefault();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// The path a build sees, with every link in it followed. A loop of links ends in an IOException.
	private static string PhysicalPath(string path)
	{
		string full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
		string? parent = System.IO.Path.GetDirectoryName(full);
		if (parent is null)
		{
			return full;
		}

		string here = System.IO.Path.Combine(PhysicalPath(parent), System.IO.Path.GetFileName(full));
		return new DirectoryInfo(here).LinkTarget is null
			? here
			: PhysicalPath(Directory.ResolveLinkTarget(here, returnFinalTarget: true)!.FullName);
	}
}
