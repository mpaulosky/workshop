// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     HiddenText.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;

namespace Workshop;

/// <summary>
///   The characters that break a line, or that reorder or hide the text around them, so a person doesn't see what a
///   text really holds.
/// </summary>
internal static class HiddenText
{
	/// <summary>
	///   Says whether a text holds such a character. It's read by code point, so one outside the BMP is judged whole
	///   rather than as two surrogate halves.
	/// </summary>
	/// <param name="text">The text, or <see langword="null" />, which holds none.</param>
	/// <returns><see langword="true" /> when at least one of its code points breaks the line or hides.</returns>
	public static bool IsIn(string? text)
	{
		return text is not null && text.EnumerateRunes().Any(BreaksOrHides);
	}

	/// <summary>
	///   Says whether a code point breaks the line, or reorders or hides text: a control character, a line or paragraph
	///   separator, a format character (a bidi override, a zero-width space, a tag character), an unassigned code point
	///   or another invisible one. Other combining marks don't count, so accented text reads as written.
	/// </summary>
	/// <param name="rune">The code point.</param>
	/// <returns><see langword="true" /> when it breaks the line or hides.</returns>
	public static bool BreaksOrHides(Rune rune)
	{
		// The other invisible code points are combining marks or letters by category, and so are matched by value: the
		// variation selectors (U+FE00..U+FE0F, U+E0100..U+E01EF), the combining grapheme joiner (U+034F), the Khmer
		// inherent vowels (U+17B4, U+17B5), the Mongolian free variation selectors (U+180B..U+180D, U+180F) and the
		// Hangul fillers (U+115F, U+1160, U+3164, U+FFA0).
		return rune.Value
				is (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF)
				or 0x034F
				or 0x17B4 or 0x17B5
				or (>= 0x180B and <= 0x180D) or 0x180F
				or 0x115F or 0x1160 or 0x3164 or 0xFFA0
			|| Rune.GetUnicodeCategory(rune)
				is UnicodeCategory.Control
				or UnicodeCategory.LineSeparator
				or UnicodeCategory.ParagraphSeparator
				or UnicodeCategory.Format
				or UnicodeCategory.OtherNotAssigned;
	}
}
