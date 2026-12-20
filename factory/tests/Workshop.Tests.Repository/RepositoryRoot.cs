// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     RepositoryRoot.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository;

// The Workshop's own: a target finds its root by its factory/config.json (seed/'s RepositoryRoot.cs). The Workshop has
// one too, but this one looks for owned.txt, which only the Workshop has, so these tests never run against a target.
internal static class RepositoryRoot
{
	/// The folder above the test's output that holds owned.txt: the Workshop's checkout.
	public static string Find()
	{
		DirectoryInfo? directory = new(AppContext.BaseDirectory);
		while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "owned.txt")))
		{
			directory = directory.Parent;
		}

		return directory?.FullName
			?? throw new InvalidOperationException("owned.txt wasn't found above the test's folder.");
	}
}
