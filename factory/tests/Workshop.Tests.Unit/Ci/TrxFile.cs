// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TrxFile.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Security;

namespace Workshop.Tests.Unit.Ci;

// One test in a TRX report as xUnit writes it: its result names the test (arguments and all), and its definition
// names the class and method. A null class leaves the definition out.
internal sealed record TrxTest(string Id, string? ClassName, string? Method, string TestName, string Outcome);

internal static class TrxFile
{
	public static void Write(string path, params TrxTest[] tests)
	{
		string definitions = string.Concat(tests
			.Where(test => test.ClassName is not null)
			.Select(test =>
				$"""<UnitTest id="{test.Id}" name="{SecurityElement.Escape(test.TestName)}">"""
				+ $"""<TestMethod className="{SecurityElement.Escape(test.ClassName)}" name="{test.Method}" /></UnitTest>"""));
		string results = string.Concat(tests.Select(test =>
			$"""<UnitTestResult testId="{test.Id}" testName="{SecurityElement.Escape(test.TestName)}" """
			+ $"""outcome="{test.Outcome}" />"""));
		File.WriteAllText(
			path,
			$"""
			<?xml version="1.0" encoding="utf-8"?>
			<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
				<Times start="2026-12-10T10:00:00.0000000+00:00" finish="2026-12-10T10:00:01.0000000+00:00" />
				<Results>{results}</Results>
				<TestDefinitions>{definitions}</TestDefinitions>
			</TestRun>
			""");
	}
}
