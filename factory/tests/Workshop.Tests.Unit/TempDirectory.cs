// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TempDirectory.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

namespace Workshop.Tests.Unit;

/// A fresh folder under the system temp folder, deleted when the test ends.
internal sealed class TempDirectory : IDisposable
{
	public TempDirectory()
	{
		Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"workshop-tests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(Path);
	}

	public string Path { get; }

	public void Dispose()
	{
		Directory.Delete(Path, recursive: true);
	}
}
