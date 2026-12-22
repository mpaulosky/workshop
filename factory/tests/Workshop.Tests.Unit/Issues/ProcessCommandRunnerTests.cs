// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ProcessCommandRunnerTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Issues;

namespace Workshop.Tests.Unit.Issues;

// These run sh, which the Workshop's Linux runners and the CI image have; gh itself is never called from a test.
public sealed class ProcessCommandRunnerTests
{
	[Fact]
	public async Task RunAsync_Program_ReturnsItsExitCodeOutputAndError()
	{
		// Arrange
		ProcessCommandRunner sut = new("sh");

		// Act
		CommandResult result = await sut.RunAsync(
			["-c", "printf 'out'; printf 'err' >&2; exit 3"], TestContext.Current.CancellationToken);

		// Assert
		result.Should().Be(new CommandResult(3, "out", "err"));
	}

	[Fact]
	public async Task RunAsync_Arguments_PassesEachOneUnsplit()
	{
		// Arrange
		ProcessCommandRunner sut = new("sh");

		// Act
		CommandResult result = await sut.RunAsync(
			["-c", "printf '%s|' \"$@\"", "sh", "two words", "{owner}"], TestContext.Current.CancellationToken);

		// Assert
		result.Output.Should().Be("two words|{owner}|");
	}

	[Fact]
	public async Task RunAsync_Input_HandsItToTheProgramAndEndsIt()
	{
		// Arrange
		ProcessCommandRunner sut = new("sh");

		// Act
		CommandResult result = await sut.RunAsync(
			["-c", "cat; printf '|end'"], "line one\nline two\n", TestContext.Current.CancellationToken);

		// Assert
		result.Should().Be(new CommandResult(0, "line one\nline two\n|end", string.Empty));
	}

	[Fact]
	public async Task RunAsync_Environment_SetsItBesideTheInheritedVariables()
	{
		// Arrange
		ProcessCommandRunner sut = new("sh");
		Dictionary<string, string> environment = new()
		{
			["WORKSHOP_TESTS_VARIABLE"] = "two words",
			["HOME"] = "/made-up/home",
		};

		// Act
		CommandResult result = await sut.RunAsync(
			["-c", "printf '%s|%s|%s' \"$WORKSHOP_TESTS_VARIABLE\" \"$HOME\" \"$PATH\""],
			environment,
			TestContext.Current.CancellationToken);

		// Assert
		string path = Environment.GetEnvironmentVariable("PATH")!;
		result.Should().Be(new CommandResult(0, $"two words|/made-up/home|{path}", string.Empty));
	}

	[Fact]
	public async Task RunAsync_MissingProgram_ReturnsAFailureNamingIt()
	{
		// Arrange
		ProcessCommandRunner sut = new("no-such-program-for-workshop-tests");

		// Act
		CommandResult result = await sut.RunAsync(["--version"], TestContext.Current.CancellationToken);

		// Assert
		result.ExitCode.Should().Be(127);
		result.Error.Should().Contain("no-such-program-for-workshop-tests");
	}
}
