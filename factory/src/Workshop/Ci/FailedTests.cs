// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FailedTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Xml.Linq;

namespace Workshop.Ci;

/// <summary>
///   The tests a test project's TRX report says failed, named as xUnit's <c>--filter-method</c> takes them, so
///   <c>checks.sh</c> can rerun just those.
/// </summary>
public static class FailedTests
{
	/// <summary>
	///   Reads the failed tests' methods from a TRX report: a test that didn't pass and wasn't skipped. A theory's
	///   cases share one method, which is named once.
	/// </summary>
	/// <param name="trxPath">The TRX report.</param>
	/// <returns>Each failed test's class and method, as <c>Namespace.Class+Nested.Method</c>, in the report's order.</returns>
	public static IReadOnlyList<string> Read(string trxPath)
	{
		XElement run = XDocument.Load(trxPath).Root
			?? throw new InvalidDataException($"{trxPath} has no root element.");
		IReadOnlyDictionary<string, string> methods = TrxMethods.Read(run);
		return run.Descendants(TrxMethods.Namespace + "UnitTestResult")
			.Where(TrxMethods.Failed)
			.Select(result => TrxMethods.Of(result, methods))
			.Distinct(StringComparer.Ordinal)
			.ToList();
	}
}

// The method behind each test in a TRX report: the definition's class and method, found through the result's testId.
internal static class TrxMethods
{
	public static readonly XNamespace Namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

	public static IReadOnlyDictionary<string, string> Read(XElement run)
	{
		Dictionary<string, string> methods = new(StringComparer.Ordinal);
		foreach (XElement test in run.Descendants(Namespace + "UnitTest"))
		{
			if ((string?)test.Attribute("id") is string id
				&& test.Element(Namespace + "TestMethod") is { } method
				&& (string?)method.Attribute("className") is string className
				&& (string?)method.Attribute("name") is string name)
			{
				methods[id] = $"{className}.{name}";
			}
		}

		return methods;
	}

	public static bool Failed(XElement result)
	{
		return (string?)result.Attribute("outcome") is not ("Passed" or "NotExecuted");
	}

	// Without a definition, the test's name less a theory's arguments.
	public static string Of(XElement result, IReadOnlyDictionary<string, string> methods)
	{
		if ((string?)result.Attribute("testId") is string id && methods.TryGetValue(id, out string? method))
		{
			return method;
		}

		string name = (string?)result.Attribute("testName") ?? string.Empty;
		int arguments = name.IndexOf('(', StringComparison.Ordinal);
		return arguments < 0 ? name : name[..arguments];
	}
}
