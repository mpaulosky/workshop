// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateFolderTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Runtime.Versioning;

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

// No test writes to the person's own cache folder: each makes its folders in a temporary one of its own.
public sealed class GateFolderTests : IDisposable
{
	private const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
	private const UnixFileMode ReadAndEnter = UnixFileMode.UserRead | UnixFileMode.UserExecute;

	private readonly TempDirectory _folder = new();

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Theory]
	[InlineData("a full path")]
	[InlineData("empty")]
	[InlineData("blank")]
	[InlineData("none")]
	[InlineData("a relative path")]
	[InlineData("a relative path that starts with a dot")]
	public void CacheOf_Home_IsItsCacheFolderOrNone(string home)
	{
		// Arrange
		(string? given, string expected) = home switch
		{
			"a full path" => (_folder.Path, Path.Combine(_folder.Path, ".cache")),
			"empty" => (string.Empty, string.Empty),
			"blank" => ("  ", string.Empty),
			"none" => (null, string.Empty),
			"a relative path" => (Path.Combine("home", "someone"), string.Empty),
			_ => (Path.Combine(".", "someone"), string.Empty),
		};

		// Act
		string cache = GateFolder.CacheOf(given);

		// Assert
		cache.Should().Be(expected);
	}

	[Fact]
	public void Cache_PersonsHome_IsTheCacheFolderInIt()
	{
		// Arrange
		string? home = Environment.GetEnvironmentVariable("HOME");
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows names the home another way.");
		Assert.SkipUnless(Directory.Exists(home), "HOME names no folder here.");

		// Act
		string cache = GateFolder.Cache();

		// Assert
		cache.Should().Be(Path.Combine(home!, ".cache"));
	}

	[Fact]
	public void Create_ParentThatIsMissing_MakesAFolderOfItsOwnOnlyItsUserCanOpen()
	{
		// Arrange
		const string Prefix = "workshop-made-";
		string parent = Path.Combine(_folder.Path, "missing", "cache");

		// Act
		Outcome<string> first = GateFolder.Create(parent, Prefix);
		Outcome<string> second = GateFolder.Create(parent, Prefix);

		// Assert
		first.ErrorCode.Should().BeNull(first.Message);
		second.ErrorCode.Should().BeNull(second.Message);
		foreach (string made in new[] { first.Value!, second.Value! })
		{
			Directory.Exists(made).Should().BeTrue();
			Path.GetDirectoryName(made).Should().Be(parent, "the folder is made directly in the parent, as a full path");
			Path.GetFileName(made).Should().StartWith(Prefix).And.NotBe(Prefix);
			if (!OperatingSystem.IsWindows())
			{
				File.GetUnixFileMode(made).Should().Be(UserOnly);
			}
		}

		second.Value.Should().NotBe(first.Value);
	}

	[Theory]
	[InlineData("")]
	[InlineData("  ")]
	public void Create_BlankParent_IsRefusedAndMakesNothing(string parent)
	{
		// Arrange
		string prefix = $"workshop-blank-{Guid.NewGuid():N}-";

		// Act
		Outcome<string> made = GateFolder.Create(parent, prefix);

		// Assert
		made.ErrorCode.Should().Be("Gate.GitFailed");
		made.Value.Should().BeNull();
		made.Message.Should().NotBeNullOrWhiteSpace();
		Directory.EnumerateFileSystemEntries(Environment.CurrentDirectory, prefix + "*").Should().BeEmpty();
		Directory.EnumerateFileSystemEntries(Path.GetTempPath(), prefix + "*").Should().BeEmpty();
	}

	// A job's commands can't write the cache folder, but the removal is still the one both repositories share, and the
	// baseline's own stays in the temporary folder: a link in the folder's place is removed as a link. The removal runs
	// as on Windows, where it looks at the folder's files before the delete.
	[Theory]
	[InlineData("before the removal starts")]
	[InlineData("at the last moment before the delete")]
	[UnsupportedOSPlatform("windows")]
	public void Remove_FolderSwappedForALink_RemovesOnlyTheLink(string swapped)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		string folder = GateFolder.Create(_folder.Path, "workshop-swapped-").Value!;
		File.WriteAllText(Path.Combine(folder, "own"), "own\n");
		string behind = Path.Combine(_folder.Path, "behind");
		string kept = Path.Combine(behind, "kept");
		Directory.CreateDirectory(behind);
		File.WriteAllText(kept, "kept\n");
		File.SetUnixFileMode(kept, UnixFileMode.UserRead);
		void Swap()
		{
			Directory.Move(folder, Path.Combine(_folder.Path, "moved"));
			Directory.CreateSymbolicLink(folder, behind);
		}

		bool before = swapped == "before the removal starts";
		if (before)
		{
			Swap();
		}

		// Act
		GateFolder.Remove(folder, windows: true, before ? null : (Action)Swap);

		// Assert
		new DirectoryInfo(folder).LinkTarget.Should().BeNull("the link is removed");
		Path.Exists(folder).Should().BeFalse();
		File.ReadAllText(kept).Should().Be("kept\n");
		File.GetUnixFileMode(kept).Should().Be(UnixFileMode.UserRead);
	}

	// git stores its objects read-only, which stops a delete on Windows only: elsewhere nothing in the folder is
	// changed before the delete. The delete fails here, so what the removal did to the file can be looked at.
	[Theory]
	[InlineData("as this platform runs it")]
	[InlineData("told it isn't on Windows")]
	[InlineData("told it is on Windows")]
	[UnsupportedOSPlatform("windows")]
	public void Remove_ReadOnlyFile_IsMadeWritableOnWindowsOnly(string platform)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
		bool windows = platform == "told it is on Windows";
		string folder = GateFolder.Create(_folder.Path, "workshop-read-only-").Value!;
		string sub = Path.Combine(folder, "objects");
		string file = Path.Combine(sub, "object");
		Directory.CreateDirectory(sub);
		File.WriteAllText(file, "object\n");
		File.SetUnixFileMode(file, UnixFileMode.UserRead);
		string outside = Path.Combine(_folder.Path, "outside");
		string inOutside = Path.Combine(outside, "kept");
		string alone = Path.Combine(_folder.Path, "alone");
		Directory.CreateDirectory(outside);
		foreach (string kept in new[] { inOutside, alone })
		{
			File.WriteAllText(kept, "kept\n");
			File.SetUnixFileMode(kept, UnixFileMode.UserRead);
		}

		if (windows)
		{
			Directory.CreateSymbolicLink(Path.Combine(folder, "to-a-folder"), outside);
			File.CreateSymbolicLink(Path.Combine(folder, "to-a-file"), alone);
		}

		File.SetUnixFileMode(sub, ReadAndEnter);
		try
		{
			// Act
			Action remove = platform == "as this platform runs it"
				? () => GateFolder.Remove(folder)
				: () => GateFolder.Remove(folder, windows, beforeDelete: null);

			// Assert
			remove.Should().NotThrow();
			File.Exists(file).Should().BeTrue("the subfolder may not be written, so the delete fails");
			File.GetUnixFileMode(file).Should().Be(
				windows ? UnixFileMode.UserRead | UnixFileMode.UserWrite : UnixFileMode.UserRead);
			File.GetUnixFileMode(sub).Should().Be(ReadAndEnter);
			foreach (string kept in new[] { inOutside, alone })
			{
				File.ReadAllText(kept).Should().Be("kept\n");
				File.GetUnixFileMode(kept).Should().Be(UnixFileMode.UserRead);
			}
		}
		finally
		{
			// So the test's own folder can be removed.
			File.SetUnixFileMode(sub, UserOnly);
		}
	}
}
