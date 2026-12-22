// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     FailsIfTable.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;

namespace Workshop.Gates;

/// <summary>
///   Judges the <c>## Fails if</c> table in a job's <c>build.md</c>: one row per mutation the builder made, as
///   <c>| Criterion | Test | Mutation | Failed |</c>, where Failed counts the tests that failed with it in place. A
///   mutation no test caught leaves its criterion unproven, and so, on a Workshop job, does a criterion the spec
///   doesn't mark unproven that the table has no row for.
/// </summary>
public static class FailsIfTable
{
	private const string Heading = "## Fails if";
	private const string CriteriaHeading = "## Acceptance criteria";
	private const string Unproven = "unproven by the tests this job may touch";
	private const string Code = "Gate.UnprovenCriterion";
	private const string NoTableCode = "Gate.NoFailsIfTable";
	private const string NoRowCode = "Gate.NoFailsIfRow";
	private const string SpecCode = "Gate.UnreadableSpec";
	private const int MaxEcho = 80;

	/// <summary>
	///   Reads the table under <c>## Fails if</c>, up to the next heading of level 2 or above, and fails each mutation
	///   that failed no test and each row it can't read. On a Workshop job it also fails a table that's missing, or has
	///   no row for a criterion <c>spec.md</c> doesn't mark unproven by the tests the job may touch.
	/// </summary>
	/// <param name="notes">The text of <c>build.md</c>, or <see langword="null" /> when the job has none.</param>
	/// <param name="spec">The text of <c>spec.md</c>, or <see langword="null" /> when the job has none.</param>
	/// <param name="manual">
	///   Whether a person runs the job, whose notes needn't have the table: then the spec asks for nothing.
	/// </param>
	/// <returns>
	///   One <c>Gate.UnprovenCriterion</c> failure naming every mutation that failed no test, in table order, and one
	///   more for each row or heading it can't read; one <c>Gate.NoFailsIfTable</c> or <c>Gate.NoFailsIfRow</c> naming
	///   the criteria the table leaves out; on a Workshop job, <c>Gate.UnreadableSpec</c> when there's no spec, it lists
	///   no criterion the gate can read, or a fenced block in it never closes. Each failure about criteria lists them in
	///   <see cref="GateFailure.Criteria" />, and each cell or line of the builder's it echoes is cut to 80 characters.
	/// </returns>
	public static IReadOnlyList<GateFailure> Judge(string? notes, string? spec, bool manual)
	{
		List<(int Criterion, string Mutation)> unproven = [];
		List<GateFailure> unreadable = [];
		HashSet<int> recorded = [];
		List<string>? rows = notes is null ? null : Rows(notes, unreadable);
		foreach (string row in rows ?? [])
		{
			if (IsHeaderOrSeparator(Cells(row)))
			{
				continue;
			}

			if (ReadRow(row) is not (int criterion, string mutation, int failed))
			{
				unreadable.Add(
					new GateFailure(Code, $"build.md's Fails if table has a row the gate can't read: {Shorten(row)}."));
				continue;
			}

			recorded.Add(criterion);
			if (failed == 0)
			{
				unproven.Add((criterion, mutation));
			}
		}

		List<GateFailure> failures = [];
		if (unproven.Count > 0)
		{
			failures.Add(new GateFailure(
				Code,
				"Mutations build.md records as failing no test, so their criteria are unproven: "
				+ $"{string.Join("; ", unproven.Select(row => $"criterion {row.Criterion}: {Shorten(row.Mutation)}"))}.",
				[.. unproven.Select(row => row.Criterion).Distinct().Order()]));
		}

		failures.AddRange(unreadable);
		if (!manual && Missing(spec, rows, recorded) is GateFailure missing)
		{
			failures.Add(missing);
		}

		return failures;
	}

	/// <summary>
	///   Counts the criteria <c>spec.md</c> lists under <c>## Acceptance criteria</c>, read as <see cref="Judge" /> reads
	///   them: only an unindented <c>&lt;n&gt;. </c> starts one, a fenced block is never read, and a criterion the tests
	///   the job may touch can't prove still counts.
	/// </summary>
	/// <param name="spec">The text of <c>spec.md</c>.</param>
	/// <returns>
	///   How many criteria it lists, or <see langword="null" /> when the gate can't read it: it lists none, or a fenced
	///   block in it never closes.
	/// </returns>
	public static int? CountCriteria(string spec)
	{
		ArgumentNullException.ThrowIfNull(spec);
		SortedDictionary<int, bool>? criteria = Criteria(spec, out bool unclosed);
		return unclosed ? null : criteria?.Count;
	}

	/// <summary>
	///   Counts the criteria <see cref="CountCriteria" /> counts that the table under <c>## Fails if</c> proves: each has
	///   a row <see cref="Judge" /> can read, and none whose Failed is <c>0</c>. A row for a number the spec doesn't list
	///   doesn't count, and neither does a row it can't read.
	/// </summary>
	/// <param name="notes">The text of <c>build.md</c>.</param>
	/// <param name="spec">The text of <c>spec.md</c>.</param>
	/// <returns>
	///   How many criteria the table proves, or <see langword="null" /> when the notes have no <c>## Fails if</c> heading
	///   or <see cref="CountCriteria" /> can't read the spec.
	/// </returns>
	public static int? CountProven(string notes, string spec)
	{
		ArgumentNullException.ThrowIfNull(notes);
		ArgumentNullException.ThrowIfNull(spec);
		SortedDictionary<int, bool>? criteria = Criteria(spec, out bool unclosed);
		List<string>? rows = Rows(notes, []);
		if (unclosed || criteria is null || rows is null)
		{
			return null;
		}

		HashSet<int> recorded = [];
		HashSet<int> caught = [];
		foreach (string row in rows)
		{
			if (!IsHeaderOrSeparator(Cells(row)) && ReadRow(row) is (int criterion, _, int failed))
			{
				recorded.Add(criterion);
				if (failed == 0)
				{
					caught.Add(criterion);
				}
			}
		}

		return criteria.Keys.Count(criterion => recorded.Contains(criterion) && !caught.Contains(criterion));
	}

	// A row's criterion, mutation and Failed count, or null when the gate can't read it.
	private static (int Criterion, string Mutation, int Failed)? ReadRow(string row)
	{
		string[] cells = Cells(row);
		return cells.Length == 4
			&& int.TryParse(cells[0], NumberStyles.None, CultureInfo.InvariantCulture, out int criterion)
			&& criterion >= 1
			&& int.TryParse(cells[3], NumberStyles.None, CultureInfo.InvariantCulture, out int failed)
				? (criterion, cells[2], failed)
				: null;
	}

	// The failure for the criteria the spec doesn't mark unproven that the table leaves out, or the table itself. A spec
	// the gate can't read fails too, so a missing or reworded one can't turn the rule off.
	private static GateFailure? Missing(string? spec, List<string>? rows, HashSet<int> recorded)
	{
		if (spec is null)
		{
			return new GateFailure(
				SpecCode,
				"The job has no spec.md, so the gate can't tell which criteria build.md's Fails if table needs rows for.");
		}

		List<int>? tested = TestedCriteria(spec, out bool unclosed);
		if (unclosed)
		{
			return new GateFailure(
				SpecCode,
				"spec.md has a fenced block that never closes, so the gate can't tell which criteria build.md's Fails if "
				+ "table needs rows for.");
		}

		if (tested is null)
		{
			return new GateFailure(
				SpecCode,
				$"spec.md has no numbered criterion under {CriteriaHeading} that the gate can read, so it can't tell which "
				+ "criteria build.md's Fails if table needs rows for.");
		}

		if (tested.Count == 0)
		{
			return null;
		}

		if (rows is null)
		{
			return new GateFailure(
				NoTableCode,
				$"build.md has no {Heading} table, though spec.md's criteria {string.Join(", ", tested)} each need a row: "
				+ "record each criterion's mutation there.",
				tested);
		}

		List<int> left = [.. tested.Where(criterion => !recorded.Contains(criterion))];
		return left.Count == 0
			? null
			: new GateFailure(
				NoRowCode,
				$"build.md's Fails if table has no row for criteria {string.Join(", ", left)}, which spec.md doesn't mark "
				+ "unproven: record each one's mutation there.",
				left);
	}

	// The numbers of the criteria under the spec's "## Acceptance criteria" that ask for a row, in order, or null when
	// it lists none. Every criterion asks for one unless its Test: line says the tests the job may touch can't prove it,
	// so a Test: line written another way still does.
	private static List<int>? TestedCriteria(string spec, out bool unclosed)
	{
		SortedDictionary<int, bool>? criteria = Criteria(spec, out unclosed);
		return criteria is null ? null : [.. criteria.Where(pair => pair.Value).Select(pair => pair.Key)];
	}

	// Each criterion under the spec's "## Acceptance criteria" by number, true unless its Test: line says the tests the
	// job may touch can't prove it, or null when it lists none. Only an unindented "<n>. " starts a criterion, so a
	// numbered sub-list doesn't, and a fenced block is never read; one that never closes sets unclosed.
	private static SortedDictionary<int, bool>? Criteria(string spec, out bool unclosed)
	{
		SortedDictionary<int, bool> criteria = [];
		bool inSection = false;
		(char Mark, int Length)? fence = null;
		int? criterion = null;
		foreach (string raw in spec.ReplaceLineEndings("\n").Split('\n'))
		{
			string line = raw.Trim();
			if (fence is (char mark, int length))
			{
				// Only a line of the same mark, at least as long, closes it, as in CommonMark.
				if (line.Length >= length && line.All(c => c == mark))
				{
					fence = null;
				}

				continue;
			}

			if (Fence(line) is (char, int) opened)
			{
				fence = opened;
				continue;
			}

			if (IsSectionHeading(line))
			{
				inSection = line == CriteriaHeading;
				criterion = null;
				continue;
			}

			if (!inSection)
			{
				continue;
			}

			int dot = raw.IndexOf(". ", StringComparison.Ordinal);
			if (dot > 0 && int.TryParse(raw[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
			{
				criterion = number;
				criteria.TryAdd(number, true);
			}
			else if (criterion is int current && IsUnprovenTestLine(line))
			{
				criteria[current] = false;
			}
		}

		unclosed = fence is not null;
		return criteria.Count == 0 ? null : criteria;
	}

	// The mark and length of the fence a line opens: three or more backticks or tildes, where a backtick fence's info
	// string holds no backtick, so a line starting with inline code opens none.
	private static (char Mark, int Length)? Fence(string line)
	{
		if (line is not ['`' or '~', ..])
		{
			return null;
		}

		char mark = line[0];
		int length = line.TakeWhile(c => c == mark).Count();
		return length < 3 || (mark == '`' && line[length..].Contains('`', StringComparison.Ordinal))
			? null
			: (mark, length);
	}

	// Whether a line is a criterion's Test: line, as a list item or in bold or not, saying the job's tests can't prove
	// it.
	private static bool IsUnprovenTestLine(string line)
	{
		string test = line.TrimStart('-', '+', '*', ' ');
		return test.StartsWith("Test:", StringComparison.OrdinalIgnoreCase)
			&& test[5..].TrimStart('*', ' ').StartsWith(Unproven, StringComparison.OrdinalIgnoreCase);
	}

	// The table rows under the heading, each trimmed, until a heading of level 1 or 2 ends the section, or null when
	// there's no such heading. A level-2 heading that's nearly the one, such as "## Fails If", fails rather than
	// letting its table go unjudged.
	private static List<string>? Rows(string notes, List<GateFailure> unreadable)
	{
		List<string> rows = [];
		bool found = false;
		bool inSection = false;
		foreach (string raw in notes.ReplaceLineEndings("\n").Split('\n'))
		{
			string line = raw.Trim();
			if (IsSectionHeading(line))
			{
				inSection = line == Heading;
				found |= inSection;
				if (!inSection && line.StartsWith("## ", StringComparison.Ordinal)
					&& line[2..].TrimStart().StartsWith("fails if", StringComparison.OrdinalIgnoreCase))
				{
					unreadable.Add(new GateFailure(
						Code, $"build.md has a heading the gate can't read as its Fails if table: {Shorten(line)}."));
				}

				continue;
			}

			if (inSection && line is ['|', ..])
			{
				rows.Add(line);
			}
		}

		return found ? rows : null;
	}

	private static bool IsSectionHeading(string line)
	{
		return line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal)
			|| line is "#" or "##";
	}

	// The builder's text, cut so one long cell can't swell gate.json and gate.md.
	private static string Shorten(string text)
	{
		if (text.Length <= MaxEcho)
		{
			return text;
		}

		// Never between the two halves of a character outside the Basic Multilingual Plane.
		int kept = char.IsHighSurrogate(text[MaxEcho - 2]) ? MaxEcho - 2 : MaxEcho - 1;
		return string.Concat(text.AsSpan(0, kept), "…");
	}

	// A row's cells, without the pipes that open and close it. A pipe written as \| is part of its cell, as in GitHub's
	// Markdown, so a mutation such as `a \|\| b` stays one cell.
	private static string[] Cells(string row)
	{
		List<string> cells = [];
		StringBuilder cell = new();
		for (int i = 1; i < row.Length; i++)
		{
			if (row[i] == '\\' && i + 1 < row.Length && row[i + 1] == '|')
			{
				cell.Append('|');
				i++;
			}
			else if (row[i] == '|')
			{
				cells.Add(cell.ToString().Trim());
				cell.Clear();
			}
			else
			{
				cell.Append(row[i]);
			}
		}

		// Text after the last pipe is a cell too, when the row doesn't close with one.
		if (cell.ToString().Trim().Length > 0)
		{
			cells.Add(cell.ToString().Trim());
		}

		return [.. cells];
	}

	private static bool IsHeaderOrSeparator(string[] cells)
	{
		return cells.SequenceEqual(["Criterion", "Test", "Mutation", "Failed"], StringComparer.Ordinal)
			|| cells.All(cell => cell.Length > 0 && cell.Trim(':').Length > 0 && cell.Trim(':').All(c => c == '-'));
	}
}
