// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobJson.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Win32.SafeHandles;

using Workshop.Costs;

namespace Workshop.Jobs;

/// <summary>
///   Reads and writes the files of the jobs folder, so every JSON file read fails the same two ways:
///   <c>JobFile.Missing</c> and <c>JobFile.Unreadable</c>, each naming the file.
/// </summary>
internal static class JobJson
{
	internal const string Missing = "JobFile.Missing";

	internal const string Unreadable = "JobFile.Unreadable";

	internal const string Unwritable = "JobFile.Unwritable";

	internal static Outcome<T> Read<T>(string path, JsonTypeInfo<T> type)
		where T : class
	{
		if (!File.Exists(path))
		{
			return Outcome<T>.Fail(Missing, $"There's no {path}.");
		}

		try
		{
			return JsonSerializer.Deserialize(File.ReadAllText(path), type) is T value
				? Outcome<T>.Ok(value)
				: Fail<T>(path, "it holds null");
		}
		catch (JsonException exception)
		{
			return Fail<T>(path, exception.Message);
		}
	}

	internal static Outcome<T> Fail<T>(string path, string why)
	{
		return Outcome<T>.Fail(Unreadable, $"{path} can't be read: {why}");
	}

	// Reads a file whose name an agent could have planted something else at. One that isn't a plain file, or a link to
	// one, fails as one that can't be opened does, before it's read: a read of a named pipe waits for a writer.
	internal static string ReadPlainText(string path)
	{
		RefuseUnlessPlain(path);
		return File.ReadAllText(path);
	}

	// Opened for reading and writing, though nothing is written: opening a pipe only to read it waits for a writer. The
	// open follows a link, so the handle tells what the read would get.
	private static void RefuseUnlessPlain(string path)
	{
		try
		{
			using SafeFileHandle handle = File.OpenHandle(
				path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
			if (handle.Type == FileHandleType.RegularFile)
			{
				return;
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// Most often a file its user may only read. An empty one can't be told from a pipe, so it's refused too.
			if (HasContent(path))
			{
				return;
			}

			throw;
		}

		throw new IOException("It isn't a plain file.");
	}

	// Whether the file, or the one a link leads to, has a length, which a pipe never has. Asking opens nothing.
	private static bool HasContent(string path)
	{
		try
		{
			// A link's Length is its own, not its target's.
			return new FileInfo(JobCosts.RealPath(path)).Length > 0;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	internal static void Write<T>(string path, T value, JsonTypeInfo<T> type)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // A path under the jobs folder always has a folder.
		WriteText(path, JsonSerializer.Serialize(value, type));
	}

	// Replaces the file whole, so a reader never sees half of it. Agents can write the folder, so the text first goes to
	// a new file under a name nobody can know: one planted at a known name could be a link to a file elsewhere. A write
	// that fails removes only that file. beforeReplacing runs once the text is written and before it's moved into place.
	internal static void WriteText(string path, string text, Action? beforeReplacing = null)
	{
		string temporary = $"{path}.{RandomNumberGenerator.GetHexString(32, lowercase: true)}.tmp";
		FileStream created = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
		try
		{
			using (StreamWriter writer = new(created))
			{
				writer.Write(text);
			}

			beforeReplacing?.Invoke();
			File.Move(temporary, path, overwrite: true);
		}
		catch
		{
			Remove(temporary);
			throw;
		}
	}

	// The write's own failure is the one to report, so one here is left out.
	private static void Remove(string temporary)
	{
		try
		{
			File.Delete(temporary);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The file stays behind under a name no reader looks for.
		}
	}
}
