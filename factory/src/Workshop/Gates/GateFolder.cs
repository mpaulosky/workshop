// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateFolder.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Gates;

/// <summary>
///   The folders the Gate and <c>clean.cs</c> make their own git repositories in, and what those repositories share.
///   Both run outside the sandbox, and a sandboxed command can write the system's temporary folder (<c>TMPDIR</c>), so
///   the repositories are made under the person's <c>~/.cache</c>, which it can't write: each in a new folder only
///   its user can open, removed afterwards as well as it can be.
/// </summary>
public static class GateFolder
{
	private const string CacheName = ".cache";

	/// <summary>The person's <c>~/.cache</c>, or an empty string when their home can't be found.</summary>
	/// <returns>The folder's full path, or an empty string, which <see cref="Create" /> refuses.</returns>
	public static string Cache()
	{
		return CacheOf(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
	}

	/// <summary>
	///   The cache folder of a home: <c>.cache</c> directly in one that is a full path, and none (an empty string) for
	///   one that is blank or relative, never a path in the current directory.
	/// </summary>
	/// <param name="home">The person's home, as the system gives it.</param>
	/// <returns>The folder's path, or an empty string.</returns>
	internal static string CacheOf(string? home)
	{
		return string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home)
			? string.Empty
			: Path.Combine(home, CacheName);
	}

	/// <summary>
	///   Makes a new folder only its user can open, in a parent it makes too when that is missing. It's made here and
	///   not by <c>git init</c>, which would give it the usual mode.
	/// </summary>
	/// <param name="parent">The folder to make it in: <see cref="Cache" />, or a test's own.</param>
	/// <param name="prefix">What the folder's name starts with, before an id of its own.</param>
	/// <returns>
	///   The folder's full path, since git commands name it with <c>--git-dir</c>, or <c>Gate.GitFailed</c> with the
	///   error's own message when it can't be made: a blank parent, one that is a file, or one its user may not write.
	/// </returns>
	public static Outcome<string> Create(string parent, string prefix)
	{
		// A blank parent would make the folder in the current directory, which may be the checkout.
		if (string.IsNullOrWhiteSpace(parent))
		{
			return Outcome<string>.Fail(
				"Gate.GitFailed", "no folder to make it in was given, as when the person's home can't be found.");
		}

		try
		{
			string folder = Path.GetFullPath(Path.Combine(parent, prefix + Guid.NewGuid().ToString("N")));
			if (OperatingSystem.IsWindows())
			{
				Directory.CreateDirectory(folder);
			}
			else
			{
				Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
			}

			return Outcome<string>.Ok(folder);
		}
		catch (IOException e)
		{
			return Outcome<string>.Fail("Gate.GitFailed", e.Message);
		}
		catch (UnauthorizedAccessException e)
		{
			return Outcome<string>.Fail("Gate.GitFailed", e.Message);
		}
	}

	/// <summary>
	///   Removes a folder <see cref="Create" /> made, as well as it can: a file another process holds or a folder made
	///   read-only stays behind, as a killed process's folder does, and nothing is thrown for it. A link put in the
	///   folder's own place is removed as a link, and nothing behind it is looked at or changed.
	/// </summary>
	/// <param name="folder">The folder to remove.</param>
	public static void Remove(string folder)
	{
		Remove(folder, OperatingSystem.IsWindows(), beforeDelete: null);
	}

	/// <summary>The removal, told its platform, with a moment right before the delete itself.</summary>
	/// <param name="folder">The folder to remove.</param>
	/// <param name="windows">
	///   Whether read-only files are made writable first: git stores its objects read-only, which stops a delete on
	///   Windows and nowhere else.
	/// </param>
	/// <param name="beforeDelete">Runs after everything the removal looks at and right before the delete.</param>
	internal static void Remove(string folder, bool windows, Action? beforeDelete)
	{
		try
		{
			// The enumeration skips the links under the folder it's given, not that folder itself, so one that is a link
			// isn't entered at all. A link under it is left as it is: whatever it leads to isn't the removal's to change.
			DirectoryInfo own = new(folder);
			if (windows && own.LinkTarget is null && own.Exists)
			{
				EnumerationOptions inside = new()
				{
					RecurseSubdirectories = true,
					AttributesToSkip = FileAttributes.ReparsePoint,
					IgnoreInaccessible = false,
				};
				foreach (FileInfo file in own.EnumerateFiles("*", inside))
				{
					file.Attributes = FileAttributes.Normal;
				}
			}

			beforeDelete?.Invoke();

			// A path that is itself a link is removed as a link: the delete enters nothing behind it.
			Directory.Delete(folder, recursive: true);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	/// <summary>The address of a repository on GitHub, which no config of a worktree or a checkout names.</summary>
	/// <param name="repository">The repository, as <c>owner/name</c>.</param>
	/// <returns><c>https://github.com/&lt;repository&gt;.git</c>.</returns>
	internal static string Address(string repository)
	{
		return $"https://github.com/{repository}.git";
	}

	/// <summary>
	///   What every command on a repository of the scripts' own starts with. The repository is named outright, so git
	///   never looks for one around the folder or around where the script runs, and reads only its config and the
	///   person's own. Its hooks folder is nothing, whatever the person's config names, so no hook from a hooks folder
	///   runs: <c>--no-verify</c> would skip only <c>pre-push</c>, and a fetch and a push run the
	///   <c>reference-transaction</c> hook too. A hook the person's own config names by itself
	///   (<c>hook.&lt;name&gt;.command</c>) still runs, since the options turn off only the folder: that config is the
	///   person's, which a job's commands can't write. The command runs in the folder, not in the checkout.
	/// </summary>
	/// <param name="folder">The repository's folder.</param>
	/// <returns>The options, before the command.</returns>
	internal static string[] On(string folder)
	{
		return ["--git-dir=" + folder, "-c", "core.hooksPath=/dev/null", "-C", folder];
	}

	/// <summary>
	///   The command that makes a bare repository in a folder <see cref="Create" /> made. An empty template, so
	///   <c>init</c> copies no hook or config of the person's into it; with <c>core.sharedRepository</c> in the person's
	///   config, <c>init</c> would open the folder to its group or to everyone.
	/// </summary>
	/// <param name="folder">The repository's folder.</param>
	/// <returns>git's arguments.</returns>
	internal static string[] InitBare(string folder)
	{
		return [.. On(folder), "-c", "core.sharedRepository=false", "init", "--bare", "--quiet", "--template=", folder];
	}
}
