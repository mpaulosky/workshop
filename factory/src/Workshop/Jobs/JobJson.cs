// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobJson.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop
// =============================================

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Workshop.Jobs;

/// <summary>
///   Reads and writes the JSON files of the jobs folder, so every file fails the same two ways: <c>JobFile.Missing</c>
///   and <c>JobFile.Unreadable</c>, each naming the file.
/// </summary>
internal static class JobJson
{
	internal const string Missing = "JobFile.Missing";

	internal const string Unreadable = "JobFile.Unreadable";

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

	// Replaces the file whole, so a reader never sees half of it.
	internal static void Write<T>(string path, T value, JsonTypeInfo<T> type)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // A path under the jobs folder always has a folder.
		string temporary = $"{path}.tmp";
		File.WriteAllText(temporary, JsonSerializer.Serialize(value, type));
		File.Move(temporary, path, overwrite: true);
	}
}
