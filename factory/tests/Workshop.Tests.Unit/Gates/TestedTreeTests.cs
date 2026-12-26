// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TestedTreeTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Issues;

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

	[Fact]
	public void Read_LinkToAWholeRecord_GivesNone()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a link only for some users.");
		string elsewhere = Directory.CreateDirectory(Path.Combine(_folder.Path, "elsewhere")).FullName;
		TestedTree.Write(elsewhere, new TestedTree(Sha1, 57));
		File.CreateSymbolicLink(Record, Path.Combine(elsewhere, FileName));
		File.ReadAllText(Record).Should().Be(Sha1 + " 57\n", "the link leads to a whole record");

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

	// Each expected id is the one real git gave the same files: git write-tree after git add, with core.autocrlf=false,
	// and with core.fileMode=false for the row asked as Windows.
	[Theory]
	[InlineData("nested folders", "0bc613e7f5decf3fcd8056574fd280a4b813e1b2")]
	[InlineData("a folder that sorts as if it ended in a slash", "3d7dde2948d860f424b91765d898516519b5f71a")]
	[InlineData("names whose UTF-8 and UTF-16 orders differ", "93617a01d5434f1ed4748efe372f8c6e54137a6f")]
	[InlineData("files with execute permissions", "4c841b06b7628c88979b7d4961dbbd83a8ae7f23")]
	[InlineData("files with execute permissions, asked as Windows", "2d273c0f507ed4cf8f3d370b356af5f22af22d08")]
	[InlineData("links", "dd7f60c9eec098ff66e25853f714b0f80f0ea2ab")]
	[InlineData("an empty file", "46d6467c9e2533a5bc7f51ad3b0acbddd1b05661")]
	[InlineData("bytes that aren't UTF-8 and CRLF line endings", "9ad2336f76dee439c675dbb63b73a9b1828d27ba")]
	[InlineData("names that start with a dot, beside a .git file", "08d40ee41f83afee9363b25f61102cb3877776d9")]
	[InlineData("names that start with a dot, beside a .git folder", "08d40ee41f83afee9363b25f61102cb3877776d9")]
	[InlineData("folders with no file in them", "0c394242b22a912a41ced870f7a9fcc01cac7997")]
	[InlineData("nothing", "4b825dc642cb6eb9a060e54bf8d69288fbee4904")]
	[InlineData("a SHA-256 tree", "a13415dce66d2729592787ef97fc482451db17f98708ba08ff6389edef168580")]
	public void IdOf_Folder_GivesTheIdGitGivesItsTree(string holds, string expected)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(expected);
		string folder = Directory.CreateDirectory(Path.Combine(_folder.Path, "tree")).FullName;
		Fill(folder, holds);

		// Act
		string? id = holds == "files with execute permissions, asked as Windows"
			? TestedTree.IdOf(folder, expected.Length, windows: true)
			: TestedTree.IdOf(folder, expected.Length);

		// Assert
		id.Should().Be(expected);
	}

	private static void Fill(string folder, string holds)
	{
		switch (holds)
		{
			case "nested folders":
				FillNested(folder);
				break;
			case "a SHA-256 tree":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
				FillNested(folder);
				Write(folder, "run.sh", "run\n");
				SetMode(folder, "run.sh", ReadWrite | UnixFileMode.UserExecute);
				break;
			case "a folder that sorts as if it ended in a slash":
				Write(folder, "a.b", "1\n");
				Write(folder, "a/x", "2\n");
				Write(folder, "a0", "3\n");
				break;
			case "names whose UTF-8 and UTF-16 orders differ":
				Write(folder, "\uff5e.txt", "1\n");
				Write(folder, "\U0001f600.txt", "2\n");
				Write(folder, "\u00e9.txt", "3\n");
				break;
			case "files with execute permissions":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");
				FillModes(folder);
				break;
			case "files with execute permissions, asked as Windows":
				FillModes(folder);
				break;
			case "links":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a link only for some users.");
				Write(folder, "dir/file.txt", "file\n");
				File.CreateSymbolicLink(Path.Combine(folder, "to-file"), "dir/file.txt");
				Directory.CreateSymbolicLink(Path.Combine(folder, "to-folder"), "dir");
				File.CreateSymbolicLink(Path.Combine(folder, "dangling"), "../nowhere/gone");
				break;
			case "an empty file":
				Write(folder, "empty.txt", string.Empty);
				Write(folder, "full.txt", "full\n");
				break;
			case "bytes that aren't UTF-8 and CRLF line endings":
				File.WriteAllBytes(Path.Combine(folder, "binary.bin"), [0xff, 0xfe, 0x00, 0x0d, 0x0a, 0x80]);
				Write(folder, "crlf.txt", "a\r\nb\r\n");
				break;
			case "names that start with a dot, beside a .git file":
				FillDots(folder);
				Write(folder, ".git", "gitdir: /elsewhere\n");
				break;
			case "names that start with a dot, beside a .git folder":
				FillDots(folder);
				Write(folder, ".git/HEAD", "ref: refs/heads/main\n");
				Write(folder, ".git/objects/info/packs", "\n");
				break;
			case "folders with no file in them":
				Write(folder, "kept.txt", "kept\n");
				Directory.CreateDirectory(Path.Combine(folder, "bare"));
				Directory.CreateDirectory(Path.Combine(folder, "hollow", "inner"));
				break;
			case "nothing":
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(holds), holds, "No such row.");
		}
	}

	private static void FillNested(string folder)
	{
		Write(folder, "src/App/Program.cs", "class Program;\n");
		Write(folder, "src/App/Data/Db.cs", "class Db;\n");
		Write(folder, "tests/AppTests.cs", "class AppTests;\n");
	}

	private static void FillModes(string folder)
	{
		Write(folder, "owner.sh", "owner\n");
		Write(folder, "group.sh", "group\n");
		Write(folder, "plain.sh", "plain\n");
		SetMode(folder, "owner.sh", ReadWrite | UnixFileMode.UserExecute);
		SetMode(folder, "group.sh", ReadWrite | UnixFileMode.GroupExecute);
		SetMode(folder, "plain.sh", ReadWrite);
	}

	private static void FillDots(string folder)
	{
		Write(folder, ".editorconfig", "root = true\n");
		Write(folder, ".gitignore", "obj/\n");
		Write(folder, ".github/x.yml", "on: push\n");
	}

	private static void Write(string folder, string path, string content)
	{
		string file = Path.Combine(folder, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, content);
	}

	private const UnixFileMode ReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;

	private static void SetMode(string folder, string path, UnixFileMode mode)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(Path.Combine(folder, path), mode);
		}
	}

	// Each beside a file that can be read, so an entry that is skipped would leave an id. Only a shell can make a name
	// or a link's target that isn't UTF-8, or remove such a name: the byte 0xFF between "li" and "b".
	[Theory]
	[InlineData("no folder")]
	[InlineData("an unreadable file")]
	[InlineData("an unreadable file in a subfolder")]
	[InlineData("an unreadable subfolder")]
	[InlineData("a file whose name isn't UTF-8", "printf bytes > \"$1/$2\"")]
	[InlineData("an empty file whose name isn't UTF-8", ": > \"$1/$2\"")]
	[InlineData("a file in a subfolder whose name isn't UTF-8", "printf bytes > \"$1/sub/$2\"")]
	[InlineData(
		"a file whose name isn't UTF-8, beside the name .NET gives it",
		"printf bytes > \"$1/$2\" && printf bytes > \"$1/$(printf 'li\\357\\277\\275b')\"")]
	[InlineData("a link whose target isn't UTF-8", "ln -s \"$2\" \"$1/link\"")]
	[InlineData("a folder whose name isn't UTF-8", "mkdir \"$1/$2\" && printf bytes > \"$1/$2/inner.txt\"")]
	public async Task IdOf_FolderItCantReadWhole_GivesNone(string what, string? makes = null)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes and no names of bytes.");
		string folder = Path.Combine(_folder.Path, "tree");
		string? locked = what switch
		{
			"an unreadable file" => "locked.txt",
			"an unreadable file in a subfolder" => "sub/locked.txt",
			"an unreadable subfolder" => "locked",
			_ => null,
		};
		Assert.SkipWhen(
			locked is not null && Environment.IsPrivilegedProcess, "Root reads a file without the permission too.");
		if (what != "no folder")
		{
			Write(folder, "kept.txt", "kept\n");
			Write(folder, "sub/kept.txt", "kept\n");
			Write(folder, "sub/locked.txt", "locked\n");
			Write(folder, "locked.txt", "locked\n");
			Write(folder, "locked/inner.txt", "inner\n");
			TestedTree.IdOf(folder, 40).Should().NotBeNull("only what the row adds or takes away can't be read");
		}

		try
		{
			if (locked is not null)
			{
				SetMode(folder, locked, UnixFileMode.None);
			}

			if (makes is not null)
			{
				Assert.SkipUnless(await ShellAsync(makes, folder), "The file system refuses a name that isn't UTF-8.");
			}

			// Act
			string? id = TestedTree.IdOf(folder, 40);

			// Assert
			id.Should().BeNull();
		}
		finally
		{
			if (locked is not null)
			{
				SetMode(folder, locked, ReadWrite | UnixFileMode.UserExecute);
			}

			await ShellAsync("rm -rf \"$1\"/li*b \"$1\"/sub/li*b", folder);
		}
	}

	// Runs a shell command with the folder as $1 and that name as $2, and tells whether it succeeded.
	private static async Task<bool> ShellAsync(string command, string folder)
	{
		CommandResult run = await new ProcessCommandRunner("sh").RunAsync(
			["-c", $"set -- \"$0\" \"$(printf 'li\\377b')\"; {command}", folder],
			TestContext.Current.CancellationToken);
		return run.ExitCode == 0;
	}
}
