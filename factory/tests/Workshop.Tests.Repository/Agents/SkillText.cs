// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     SkillText.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository.Agents;

// Cuts a skill's text down to one step, so a pinned sentence holds where the step says it, not anywhere in the file.
internal static class SkillText
{
	// The text from the first <start> to the next <end> after it.
	public static string Between(string text, string start, string end)
	{
		int from = text.IndexOf(start, StringComparison.Ordinal);
		from.Should().BeGreaterThanOrEqualTo(0, $"the skill should have {start}");
		int to = text.IndexOf(end, from, StringComparison.Ordinal);
		to.Should().BeGreaterThan(from, $"the skill should have {end} after {start}");
		return text[from..to];
	}
}
