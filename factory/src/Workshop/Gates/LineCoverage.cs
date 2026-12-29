// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     LineCoverage.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Workshop.Gates;

/// <summary>
///   Line coverage per file, read from the merged Cobertura report <c>checks.sh</c> writes.
/// </summary>
internal static class LineCoverage
{
	/// <summary>
	///   Reads the report. A file can appear under several classes (partial and generic types repeat its lines), so each
	///   line counts once, covered if any class hit it.
	/// </summary>
	/// <param name="path">The report.</param>
	/// <param name="root">The tree it covers; file names are made relative to it, with <c>/</c> separators.</param>
	/// <returns>Covered and total lines per relative path.</returns>
	public static Dictionary<string, (int Covered, int Total)> Read(string path, string root)
	{
		XDocument report = Load(path);
		Dictionary<string, Dictionary<int, bool>> files = new(StringComparer.Ordinal);
		foreach (XElement @class in report.Descendants("class"))
		{
			string file = Path.GetRelativePath(root, (string?)@class.Attribute("filename") ?? string.Empty)
				.Replace(Path.DirectorySeparatorChar, '/');
			Dictionary<int, bool> lines = files.TryGetValue(file, out Dictionary<int, bool>? known) ? known : files[file] = [];
			foreach (XElement line in @class.Elements("lines").Elements("line"))
			{
				int number = int.Parse((string?)line.Attribute("number") ?? "0", CultureInfo.InvariantCulture);
				bool hit = int.Parse((string?)line.Attribute("hits") ?? "0", CultureInfo.InvariantCulture) > 0;
				lines[number] = (lines.TryGetValue(number, out bool earlier) && earlier) || hit;
			}
		}

		return files.ToDictionary(
			entry => entry.Key, entry => (entry.Value.Values.Count(hit => hit), entry.Value.Count), StringComparer.Ordinal);
	}

	/// <summary>
	///   Loads the report, with the DTD it names ignored.
	/// </summary>
	/// <param name="path">The report.</param>
	/// <returns>The report.</returns>
	internal static XDocument Load(string path)
	{
		// The report names a DTD on the web; it's never fetched.
		XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
		using XmlReader reader = XmlReader.Create(path, settings);
		return XDocument.Load(reader);
	}
}
