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

	// afterLook runs between the look that judged the file and its read.
	internal static Outcome<T> Read<T>(string path, JsonTypeInfo<T> type, Action? afterLook = null)
		where T : class
	{
		if (!File.Exists(path))
		{
			return Outcome<T>.Fail(Missing, $"There's no {path}.");
		}

		try
		{
			return JsonSerializer.Deserialize(ReadPlainText(path, afterLook), type) is T value
				? Outcome<T>.Ok(value)
				: Fail<T>(path, "it holds null");
		}
		catch (Exception exception) when (exception is JsonException or InvalidDataException)
		{
			return Fail<T>(path, exception.Message);
		}
	}

	internal static Outcome<T> Fail<T>(string path, string why)
	{
		return Outcome<T>.Fail(Unreadable, $"{path} can't be read: {why}");
	}

	// Reads a file whose name an agent could have planted something else at. One that isn't a plain file, or a link to
	// one, is an InvalidDataException before it's read: a read of a named pipe waits for a writer. afterLook runs between
	// the look that judged the file and its read.
	internal static string ReadPlainText(string path, Action? afterLook = null)
	{
		using StreamReader reader = new(OpenPlain(path, afterLook));
		return reader.ReadToEnd();
	}

	// The same for the file's bytes as they are, a byte order mark included.
	internal static byte[] ReadPlainBytes(string path, Action? afterLook = null)
	{
		using FileStream file = OpenPlain(path, afterLook);
		using MemoryStream bytes = new();
		file.CopyTo(bytes);
		return bytes.ToArray();
	}

	// The read goes through the handle the look judged, so a file put at the name since isn't read.
	private static FileStream OpenPlain(string path, Action? afterLook)
	{
		SafeFileHandle? judged = null;
		try
		{
			judged = OpenToJudge(path);
			if (judged is { Type: not FileHandleType.RegularFile })
			{
				throw new InvalidDataException("It isn't a plain file.");
			}

			afterLook?.Invoke();
			FileStream file = judged is null
				? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)
				: new FileStream(judged, FileAccess.Read);
			judged = null; // The stream's to close now.
			return file;
		}
		finally
		{
			judged?.Dispose();
		}
	}

	// Opened for reading and writing, though nothing is written: opening a pipe only to read it waits for a writer. The
	// open follows a link, so the handle tells what the read would get. Null for a file that can't be opened that way,
	// though its length shows it's a plain one: most often one its user may only read, so it's opened again for that. An
	// empty one can't be told from a pipe, so it's refused too.
	private static SafeFileHandle? OpenToJudge(string path)
	{
		try
		{
			return File.OpenHandle(
				path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
		}
		catch (Exception exception) when ((exception is IOException or UnauthorizedAccessException) && HasContent(path))
		{
			return null;
		}
		catch (UnauthorizedAccessException exception)
		{
			throw new InvalidDataException(exception.Message, exception);
		}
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

	// Opens a lock for this command alone, making it when there's none, and never through a link: one at its name would
	// lock, or make, a file elsewhere. A lock that's missing is made only where nothing stands, so a link planted since
	// the look fails as a lock another command just made does. A link is an UnauthorizedAccessException, as a lock its
	// user may not open is: neither frees by waiting, which an IOException would ask for. beforeMaking runs right before
	// the lock is made.
	internal static FileStream OpenLock(string path, Action? beforeMaking = null)
	{
		if (IsLink(path))
		{
			throw new UnauthorizedAccessException("It's a link.");
		}

		try
		{
			return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
		}
		catch (FileNotFoundException)
		{
			beforeMaking?.Invoke();
			return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
		}
	}

	// Whether a link stands at the path, whatever it leads to.
	internal static bool IsLink(string path)
	{
		return new FileInfo(path).LinkTarget is not null;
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
