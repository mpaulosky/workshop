// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AwkwardFileNames.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text;

using Workshop.Issues;

namespace Workshop.Tests.Unit;

/// <summary>
///   File names a program can read as something else: an option, a pathspec, a pattern, two names or a quoted one. A
///   test of code that hands file names on takes its rows from here, so a name added here is tried everywhere. The
///   names Windows can't hold are left out there, and so is the one that starts with a space, which wasn't tried there.
/// </summary>
internal static class AwkwardFileNames
{
	private const string Extension = ".log";

	// "li", the byte 0xFF and "b", which is no UTF-8, as .NET reads it: with U+FFFD in the byte's place. .NET can't make
	// that file, so a shell's printf does.
	private const string NotUtf8 = "li\uFFFDb.log";

	private static readonly string[] s_everywhere = ["-q.log", "a b.log", "café.log", "a[b].log"];

	private static readonly string[] s_notOnWindows =
		[":x.log", ":!x.log", " x.log", "a\"b.log", "a\nb.log", "a -> b.log"];

	/// <summary>Every name that is UTF-8, one to a row.</summary>
	public static TheoryData<string> Utf8 => [.. Names()];

	/// <summary>Every name, one to a row, the one that isn't UTF-8 too.</summary>
	public static TheoryData<string> All => OperatingSystem.IsWindows() ? [.. Names()] : [.. Names(), NotUtf8];

	/// <summary>Every name with this extension in the place of its own.</summary>
	public static string[] WithExtension(string extension)
	{
		return [.. All.Select(row => row.Data[..^Extension.Length] + extension)];
	}

	/// <summary>
	///   A folder's name that holds a line break and a terminal escape, which a message shows as
	///   <c>odd  [31mfolder</c>, with a space for each. Windows can't hold it.
	/// </summary>
	public const string HiddenFolder = "odd\n\u001b[31mfolder";

	/// <summary>A new folder with that name in this one, skipping the test on Windows.</summary>
	public static string MakeHiddenFolder(string parent)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no name with a line break.");
		return Directory.CreateDirectory(Path.Combine(parent, HiddenFolder)).FullName;
	}

	/// <summary>Whether the name is UTF-8.</summary>
	public static bool IsUtf8(string name)
	{
		return !name.Contains('\uFFFD', StringComparison.Ordinal);
	}

	/// <summary>The name's own bytes, as a file system or a program that isn't .NET holds them.</summary>
	public static byte[] BytesOf(string name)
	{
		return [.. name.Split('\uFFFD').Select(Encoding.UTF8.GetBytes)
			.SelectMany((part, place) => place == 0 ? part : [0xFF, .. part])];
	}

	/// <summary>
	///   Writes a file with one of these names in a folder, which is made first. It answers whether the file is there:
	///   some file systems refuse a name that isn't UTF-8.
	/// </summary>
	public static async Task<bool> TryWriteAsync(string folder, string name, string text)
	{
		Directory.CreateDirectory(folder);
		if (IsUtf8(name))
		{
			await File.WriteAllTextAsync(Path.Combine(folder, name), text, TestContext.Current.CancellationToken);
			return true;
		}

		string[] parts = name.Split('\uFFFD');
		CommandResult made = await new ProcessCommandRunner("sh").RunAsync(
			["-c", "printf '%s' \"$1\" > \"$0/$2$(printf '\\377')$3\"", folder, text, parts[0], parts[1]],
			TestContext.Current.CancellationToken);
		return made.ExitCode == 0;
	}

	/// <summary>The same, skipping the test where the file system refuses the name.</summary>
	public static async Task WriteAsync(string folder, string name, string text)
	{
		Assert.SkipUnless(await TryWriteAsync(folder, name, text), "This file system refuses a name that isn't UTF-8.");
	}

	/// <summary>
	///   Removes the files whose names aren't UTF-8 from a folder and those in it, which .NET can't do as it deletes
	///   the folder.
	/// </summary>
	public static async Task RemoveNotUtf8Async(string folder)
	{
		if (!OperatingSystem.IsWindows())
		{
			await new ProcessCommandRunner("sh").RunAsync(
				["-c", "LC_ALL=C find \"$0\" -name \"li$(printf '\\377')b*\" -exec rm -f {} +", folder],
				CancellationToken.None);
		}
	}

	private static IEnumerable<string> Names()
	{
		return OperatingSystem.IsWindows() ? s_everywhere : s_everywhere.Concat(s_notOnWindows);
	}
}
