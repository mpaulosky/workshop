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
