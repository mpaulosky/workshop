// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FailedTestsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Ci;

namespace Workshop.Tests.Unit.Ci;

// checks.sh reruns a test project's failed tests once, naming each with xUnit's --filter-method, which takes the
// test's class (nested classes joined with +) and method.
public sealed class FailedTestsTests : IDisposable
{
	private readonly TempDirectory _results = new();

	private string TrxPath => Path.Combine(_results.Path, "Fx.Tests.trx");

	public void Dispose()
	{
		_results.Dispose();
	}

	[Fact]
	public void Read_FailedTests_NamesEachMethodOnceInTheOrderTheyFailed()
	{
		// Arrange
		TrxFile.Write(
			TrxPath,
			new TrxTest("1", "Fx.Tests.Outer", "Passes", "Fx.Tests.Outer.Passes", "Passed"),
			new TrxTest("2", "Fx.Tests.Outer+Inner", "Fails", "Fx.Tests.Outer+Inner.Fails", "Failed"),
			new TrxTest("3", "Fx.Tests.Outer", "Theory", "Fx.Tests.Outer.Theory(n: 1)", "Failed"),
			new TrxTest("4", "Fx.Tests.Outer", "Theory", "Fx.Tests.Outer.Theory(n: 2)", "Failed"),
			new TrxTest("5", "Fx.Tests.Outer", "Skipped", "Fx.Tests.Outer.Skipped", "NotExecuted"),
			new TrxTest("6", "Fx.Tests.Outer", "TimesOut", "Fx.Tests.Outer.TimesOut", "Timeout"));

		// Act
		IReadOnlyList<string> methods = FailedTests.Read(TrxPath);

		// Assert
		methods.Should().Equal("Fx.Tests.Outer+Inner.Fails", "Fx.Tests.Outer.Theory", "Fx.Tests.Outer.TimesOut");
	}

	[Fact]
	public void Read_NoFailedTests_NamesNone()
	{
		// Arrange
		TrxFile.Write(TrxPath, new TrxTest("1", "Fx.Tests.Outer", "Passes", "Fx.Tests.Outer.Passes", "Passed"));

		// Act
		IReadOnlyList<string> methods = FailedTests.Read(TrxPath);

		// Assert
		methods.Should().BeEmpty();
	}

	[Fact]
	public void Read_FailedTestWithNoDefinition_NamesItByItsNameWithoutArguments()
	{
		// Arrange
		TrxFile.Write(TrxPath, new TrxTest("1", null, null, "Fx.Tests.Outer.Theory(n: 1)", "Failed"));

		// Act
		IReadOnlyList<string> methods = FailedTests.Read(TrxPath);

		// Assert
		methods.Should().Equal("Fx.Tests.Outer.Theory");
	}
}
