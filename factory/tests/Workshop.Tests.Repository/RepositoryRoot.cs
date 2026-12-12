// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RepositoryRoot.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository;

internal static class RepositoryRoot
{
	/// The folder above the test's output that holds factory/config.json, so the tests run in any repository.
	public static string Find()
	{
		DirectoryInfo? directory = new(AppContext.BaseDirectory);
		while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "factory", "config.json")))
		{
			directory = directory.Parent;
		}

		return directory?.FullName ?? throw new InvalidOperationException("factory/config.json wasn't found above the test's folder.");
	}
}
