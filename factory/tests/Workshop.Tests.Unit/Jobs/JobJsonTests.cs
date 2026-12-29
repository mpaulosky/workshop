// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobJsonTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Gates;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobJsonTests : IDisposable
{
	private readonly TempDirectory _root = new();

	private string FilePath => Path.Combine(_root.Path, "judged.json");

	public void Dispose()
	{
		_root.Dispose();
	}

	[Theory]
	[InlineData("a pipe")]
	[InlineData("a file")]
	public async Task ReadPlainText_FileSwappedAfterTheLook_GivesTheJudgedFilesText(string with)
	{
		// Arrange
		await File.WriteAllTextAsync(FilePath, "the judged text", TestContext.Current.CancellationToken);
		Action swap = await PlantedFiles.SwapAsync(FilePath, with, "another text", _root.Path);

		// Act
		string text = await PlantedFiles.WithinPipeWaitAsync(() => JobJson.ReadPlainText(FilePath, swap));

		// Assert
		text.Should().Be("the judged text");
	}

	[Theory]
	[InlineData("a pipe")]
	[InlineData("a file")]
	public async Task Read_FileSwappedAfterTheLook_GivesTheJudgedFilesValue(string with)
	{
		// Arrange
		await File.WriteAllTextAsync(
			FilePath, """{ "head": "abc123", "tests": 10 }""", TestContext.Current.CancellationToken);
		Action swap = await PlantedFiles.SwapAsync(
			FilePath, with, """{ "head": "def456", "tests": 99 }""", _root.Path);

		// Act
		Outcome<TestBaseline> read = await PlantedFiles.WithinPipeWaitAsync(
			() => JobJson.Read(FilePath, WorkshopJson.Default.TestBaseline, swap));

		// Assert
		read.Value!.Head.Should().Be("abc123");
	}

	// The look can't open the file, since its user may not write it, so the read opens the name again.
	[Theory]
	[InlineData("a pipe", false)]
	[InlineData("a pipe of mode 0444", false)]
	[InlineData("a link to a pipe", false)]
	[InlineData("a pipe", true)]
	[InlineData("a socket", false)]
	public async Task ReadPlainText_ReadOnlyFileSwappedForAPipeAfterTheLook_IsRefusedWithoutWaitingForEver(
		string with, bool hasWriter)
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no named pipes in a folder.");
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root writes to any file, so the look opens it.");
		await File.WriteAllTextAsync(FilePath, "the judged text", TestContext.Current.CancellationToken);
		SetMode(UnixFileMode.UserRead);
		Action swap = await PlantedFiles.SwapAsync(FilePath, with, string.Empty, _root.Path);
		FileStream? writer = null;

		// Act
		Func<Task<string>> read = () => PlantedFiles.WithinPipeWaitAsync(() => JobJson.ReadPlainText(
			FilePath,
			() =>
			{
				swap();
				writer = hasWriter ? OpenBothEnds() : null;
			}));

		// Assert
		try
		{
			await read.Should().ThrowAsync<InvalidDataException>();
		}
		finally
		{
			// An open or a read that still waits on the pipe ends once its other end was opened and is closed.
			if (with != "a socket")
			{
				SetMode(UnixFileMode.UserRead | UnixFileMode.UserWrite);
				await (writer ?? OpenBothEnds()).DisposeAsync();
			}
		}
	}

	[Fact]
	public void OpenLock_LinkPlantedBeforeTheLockIsMade_ThrowsAndMakesNoTarget()
	{
		// Arrange
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
		string path = Path.Combine(_root.Path, "job.lock");
		string target = Path.Combine(_root.Path, "missing");

		// Act
		Action open = () => JobJson.OpenLock(path, () => File.CreateSymbolicLink(path, target)).Dispose();

		// Assert
		open.Should().Throw<IOException>();
		Path.Exists(target).Should().BeFalse();
		new FileInfo(path).LinkTarget.Should().Be(target);
	}

	// Opening a pipe for reading and writing never waits.
	private FileStream OpenBothEnds()
	{
		return new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
	}

	private void SetMode(UnixFileMode mode)
	{
		if (!OperatingSystem.IsWindows())
		{
			File.SetUnixFileMode(FilePath, mode);
		}
	}
}
