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
}
