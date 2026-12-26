// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestedTreeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;

namespace Workshop.Tests.Unit.Gates;

// The record a passed merge gate leaves for the next baseline, as a real file on disk.
public sealed class TestedTreeTests : IDisposable
{
	private const string FileName = "workshop-tested-tree";
	private const string Sha1 = "0123456789abcdef0123456789abcdef01234567";
	private const string Sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

	private readonly TempDirectory _folder = new();

	private string Record => Path.Combine(_folder.Path, FileName);

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" \n")]
	[InlineData(Sha1)]
	[InlineData(Sha1 + " ")]
	[InlineData("57")]
	[InlineData("0123456789abcdef0123456789abcdef0123456 57\n")]
	[InlineData("0123456789abcdef0123456789abcdef012345678 57\n")]
	[InlineData("g123456789abcdef0123456789abcdef01234567 57\n")]
	[InlineData(Sha1 + " -1\n")]
	[InlineData(Sha1 + " +1\n")]
	[InlineData(Sha1 + " 2147483648\n")]
	[InlineData(Sha1 + " 1.5\n")]
	[InlineData(Sha1 + " 57 more\n")]
	[InlineData(Sha1 + " 57\n" + Sha1 + " 58\n")]
	public void Read_FileThatIsNoWholeRecord_GivesNone(string? content)
	{
		// Arrange
		if (content is not null)
		{
			File.WriteAllText(Record, content);
		}

		// Act
		TestedTree? read = TestedTree.Read(_folder.Path);

		// Assert
		read.Should().BeNull();
	}

	[Theory]
	[InlineData(Sha1 + " 1234", Sha1, 1234)]
	[InlineData(Sha256 + " 1234", Sha256, 1234)]
	public void Read_WholeRecordWithoutTheNewline_GivesItsTreeAndCount(string content, string tree, int tests)
	{
		// Arrange
		File.WriteAllText(Record, content);

		// Act
		TestedTree? read = TestedTree.Read(_folder.Path);

		// Assert
		read.Should().Be(new TestedTree(tree, tests));
	}

	// Each over an earlier record that is longer or shorter, in a folder the first write has to make.
	[Theory]
	[InlineData(Sha256, 2147483647, Sha1, 0, Sha1 + " 0\n")]
	[InlineData(Sha1, 0, Sha256, 2147483647, Sha256 + " 2147483647\n")]
	public void Write_SecondRecord_ReplacesTheFirstInOneFile(
		string firstTree, int firstTests, string tree, int tests, string content)
	{
		// Arrange
		string folder = Path.Combine(_folder.Path, "home", ".cache");
		TestedTree.Write(folder, new TestedTree(firstTree, firstTests));

		// Act
		TestedTree.Write(folder, new TestedTree(tree, tests));

		// Assert
		Directory.EnumerateFileSystemEntries(folder).Should().Equal(Path.Combine(folder, FileName));
		File.ReadAllText(Path.Combine(folder, FileName)).Should().Be(content);
		TestedTree.Read(folder).Should().Be(new TestedTree(tree, tests));
	}

	// A bare file name resolves in the current directory, and " " names a folder in it: a record there, or in the
	// temporary folder, is one a job's commands could have written.
	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" ")]
	public void ReadAndWrite_NoFolder_NeverFallBackToAnother(string? folder)
	{
		// Arrange
		const string Planted = Sha1 + " 57\n";
		string blank = Path.Combine(Directory.GetCurrentDirectory(), " ");
		string[] places =
		[
			Path.Combine(Directory.GetCurrentDirectory(), FileName),
			Path.Combine(Path.GetTempPath(), FileName),
			Path.Combine(blank, FileName),
		];
		try
		{
			Directory.CreateDirectory(blank);
			foreach (string place in places)
			{
				File.WriteAllText(place, Planted);
			}

			// Act
			TestedTree? read = TestedTree.Read(folder);
			TestedTree.Write(folder, new TestedTree(Sha256, 99));

			// Assert
			read.Should().BeNull();
			places.Select(File.ReadAllText).Should().AllBe(Planted);
		}
		finally
		{
			foreach (string place in places)
			{
				File.Delete(place);
			}

			Directory.Delete(blank, recursive: true);
		}
	}
}
