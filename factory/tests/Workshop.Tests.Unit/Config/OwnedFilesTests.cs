// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     OwnedFilesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;

namespace Workshop.Tests.Unit.Config;

public sealed class OwnedFilesTests : IDisposable
{
	private readonly TempDirectory _folder = new();

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Fact]
	public void Load_WorkshopJsonWithOwned_ReadsTheList()
	{
		// Arrange
		string path = Write("""
			{
				"source": "mpaulosky/workshop", "version": "v1.2.3", "commit": "abc",
				"owned": ["factory/src/", "factory/checks.sh"]
			}
			""");

		// Act
		IReadOnlyList<string> owned = OwnedFiles.Load(path);

		// Assert
		owned.Should().Equal("factory/src/", "factory/checks.sh");
	}

	[Fact]
	public void Load_OwnedListWithEmptyEntries_LeavesThemOut()
	{
		// Arrange
		string path = Write("""{ "owned": [null, "", "factory/src/"] }""");

		// Act
		IReadOnlyList<string> owned = OwnedFiles.Load(path);

		// Assert
		owned.Should().Equal("factory/src/");
	}

	// A file another process holds open can't be read; it owns nothing rather than stopping the Gate. On Linux .NET
	// enforces FileShare.None with an advisory flock, which conflicts within one process too.
	[Fact]
	public void Load_FileThatCantBeRead_OwnsNothing()
	{
		// Arrange
		string path = Write("""{ "owned": ["factory/src/"] }""");
		using FileStream held = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

		// Act
		IReadOnlyList<string> owned = OwnedFiles.Load(path);

		// Assert
		owned.Should().BeEmpty();
	}

	[Fact]
	public void ForRepository_RepositoryRoot_ReadsItsFactoryWorkshopJson()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_folder.Path, "factory"));
		File.WriteAllText(Path.Combine(_folder.Path, "factory", "workshop.json"), """{ "owned": ["factory/src/"] }""");

		// Act
		IReadOnlyList<string> owned = OwnedFiles.ForRepository(_folder.Path);

		// Assert
		owned.Should().Equal("factory/src/");
	}

	// gate.cs passes null when no factory/config.json is above it, as in the Workshop's own repository, where every
	// line is judged.
	[Fact]
	public void ForRepository_NoRepository_OwnsNothing()
	{
		// Arrange
		File.WriteAllText(Path.Combine(_folder.Path, "workshop.json"), """{ "owned": ["factory/src/"] }""");

		// Act
		IReadOnlyList<string> owned = OwnedFiles.ForRepository(null);

		// Assert
		owned.Should().BeEmpty();
	}

	// No file is the Workshop's own repository; no owned is a repository last applied before apply.sh recorded it; a
	// file that isn't JSON can't say what's owned. Each judges every line, the stricter rule.
	[Theory]
	[InlineData(null)]
	[InlineData("""{ "source": "mpaulosky/workshop", "version": "v1.2.3", "commit": "abc" }""")]
	[InlineData("not json")]
	[InlineData("null")]
	public void Load_NoUsableOwnedList_OwnsNothing(string? json)
	{
		// Arrange
		string path = json is null ? Path.Combine(_folder.Path, "workshop.json") : Write(json);

		// Act
		IReadOnlyList<string> owned = OwnedFiles.Load(path);

		// Assert
		owned.Should().BeEmpty();
	}

	[Theory]
	[InlineData("factory/src/Workshop/Gates/Gate.cs", true)]
	[InlineData(".github/scripts/ReleasePost.cs", true)]
	[InlineData("factory/checks.sh", true)]
	[InlineData("factory/srcs/Other.cs", false)]
	[InlineData("factory/checks.sh.bak", false)]
	[InlineData("src/UI/Program.cs", false)]
	public void Contains_Path_MatchesAFolderByPrefixAndAFileExactly(string path, bool expected)
	{
		// Arrange
		string[] owned = ["factory/src/", ".github/scripts/", "factory/checks.sh"];

		// Act
		bool contains = OwnedFiles.Contains(owned, path);

		// Assert
		contains.Should().Be(expected);
	}

	private string Write(string json)
	{
		string path = Path.Combine(_folder.Path, "workshop.json");
		File.WriteAllText(path, json);
		return path;
	}
}
