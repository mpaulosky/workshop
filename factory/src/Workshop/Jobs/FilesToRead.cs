// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FilesToRead.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using Workshop.Config;
using Workshop.Costs;
using Workshop.Gates;

namespace Workshop.Jobs;

/// <summary>
///   The files a repository has some agents read in full, as <c>job.cs files</c> hands them over. Commands a job runs
///   can write the main checkout, so its <c>factory/config.json</c> counts only while it's the file GitHub's
///   <c>main</c> holds, and an entry a link leads out of the repository refuses the whole list.
/// </summary>
/// <param name="repositoryRoot">The main checkout.</param>
/// <param name="origin">Reads GitHub's <c>main</c>; with none, no list is given.</param>
internal sealed class FilesToRead(string repositoryRoot, IOriginCheck? origin)
{
	private const string ConfigFile = "factory/config.json";

	/// <summary>
	///   Lists the files, as <see cref="Pipeline.ListFilesToReadAsync(CancellationToken)" /> says.
	/// </summary>
	/// <param name="afterComparison">
	///   Runs once the config's bytes were found to be GitHub's, and before the list is taken from them.
	/// </param>
	/// <param name="cancellationToken">Cancels the calls to GitHub.</param>
	/// <returns>The files, none when the setting is left out, or the refusal.</returns>
	public async Task<Outcome<IReadOnlyList<string>>> ListAsync(
		Action? afterComparison, CancellationToken cancellationToken)
	{
		if (origin is null)
		{
			return Refused("Gate.OriginUnverified", "Nothing here checks GitHub's main, so no file is listed.");
		}

		Outcome<OriginMain> github = await origin.ReadAsync(repositoryRoot, cancellationToken).ConfigureAwait(false);
		if (github.Value is not OriginMain main)
		{
			return Refused(github.ErrorCode!, github.Message!);
		}

		string path = Path.Combine(repositoryRoot, "factory", "config.json");
		if (!main.RootBlobs.TryGetValue(ConfigFile, out string? blob)
			|| ReadPlain(path) is not byte[] content
			|| !Gate.Matches(content, blob))
		{
			return Refused(
				"Files.ConfigNotGitHubs",
				$"The main checkout's {ConfigFile} isn't the file GitHub's main holds, so no file is listed.");
		}

		afterComparison?.Invoke();

		// The settings come from the bytes just compared: a second read could give a file put there since.
		Outcome<WorkshopConfig> config = WorkshopConfig.Read(content, path);
		if (config.Value is not WorkshopConfig settings)
		{
			return Refused(config.ErrorCode!, config.Message!);
		}

		return settings.ReadInFullFiles.FirstOrDefault(LeadsOutside) is string entry
			? Refused(
				"Files.LeadsOutside",
				$"readInFull lists \"{entry}\", which a link leads out of the repository, or whose place can't be told, so "
				+ "no file is listed.")
			: Outcome<IReadOnlyList<string>>.Ok(settings.ReadInFullFiles);
	}

	// The file's bytes, or null when a plain file with something in it doesn't stand there or can't be read. It's judged
	// before it's opened, since a named pipe, which says its length is 0, would hold the read for ever.
	private static byte[]? ReadPlain(string path)
	{
		try
		{
			return new FileInfo(path) is { Exists: true, LinkTarget: null, Length: > 0 }
				? JobJson.ReadPlainBytes(path)
				: null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
		{
			return null;
		}
	}

	// An agent may open an entry as it's written, without the spaces at its ends, or with a backslash read as a slash, so
	// each form is judged, and one that leads outside is enough.
	private bool LeadsOutside(string entry)
	{
		string trimmed = entry.Trim();
		string[] forms = [entry, trimmed, entry.Replace('\\', '/'), trimmed.Replace('\\', '/')];
		return !forms.All(IsInside);
	}

	// Whether the place the path really names, with every link on the way followed, is in the repository. A place that
	// can't be told isn't: a loop of links, one through a name that isn't UTF-8, or a folder that can't be searched.
	private bool IsInside(string file)
	{
		try
		{
			string root = JobCosts.RealPlace(repositoryRoot, LinkTarget);
			string place = JobCosts.RealPlace(Path.Combine(root, file), LinkTarget);
			string below = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
			return place == root || place.StartsWith(below, StringComparison.Ordinal);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	// Where the link at this path leads as written, or null when no link stands there. LinkTarget is null as well for a
	// path in a folder that can't be searched; asking for its attributes throws there.
	private static string? LinkTarget(string path)
	{
		if (new FileInfo(path).LinkTarget is string target)
		{
			return target;
		}

		try
		{
			_ = File.GetAttributes(path);
		}
		catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
		{
			// Nothing is there, so no link is.
		}

		return null;
	}

	private static Outcome<IReadOnlyList<string>> Refused(string code, string message)
	{
		return Outcome<IReadOnlyList<string>>.Fail(code, message);
	}
}
