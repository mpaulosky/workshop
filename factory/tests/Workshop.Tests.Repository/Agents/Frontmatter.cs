// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Frontmatter.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository.Agents;

// Reads the top-level keys of a Markdown file's YAML frontmatter, enough to pin an agent's or skill's settings.
internal static class Frontmatter
{
	public static Dictionary<string, string> Read(string path)
	{
		string[] lines = File.ReadAllLines(path);
		lines[0].Should().Be("---");
		int end = Array.IndexOf(lines, "---", 1);
		end.Should().BePositive();
		return lines[1..end]
			.Where(line => line.Contains(':', StringComparison.Ordinal) && !char.IsWhiteSpace(line[0]))
			.Select(line => line.Split(':', 2))
			.ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.Ordinal);
	}
}
