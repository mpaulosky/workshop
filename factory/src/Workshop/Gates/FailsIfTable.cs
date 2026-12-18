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
///   mutation no test caught leaves its criterion unproven, and so, on a Workshop job, does a criterion the spec names
///   a test for that the table has no row for.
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
	///   no row for a criterion, when <c>spec.md</c> names a test for that criterion.
	/// </summary>
	/// <param name="notes">The text of <c>build.md</c>, or <see langword="null" /> when the job has none.</param>
	/// <param name="spec">The text of <c>spec.md</c>, or <see langword="null" /> when the job has none.</param>
	/// <param name="manual">
	///   Whether a person runs the job, whose notes needn't have the table: then the spec asks for nothing.
	/// </param>
	/// <returns>
	///   One <c>Gate.UnprovenCriterion</c> failure naming every mutation that failed no test, in table order, and one
	///   more for each row or heading it can't read; one <c>Gate.NoFailsIfTable</c> or <c>Gate.NoFailsIfRow</c> naming
	///   the criteria the table leaves out; on a Workshop job, <c>Gate.UnreadableSpec</c> when there's no spec, or it
	///   lists no criterion the gate can read. Each failure about criteria lists them in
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
			string[] cells = Cells(row);
			if (IsHeaderOrSeparator(cells))
			{
				continue;
			}

			if (cells.Length != 4
				|| !int.TryParse(cells[0], NumberStyles.None, CultureInfo.InvariantCulture, out int criterion)
				|| criterion < 1
				|| !int.TryParse(cells[3], NumberStyles.None, CultureInfo.InvariantCulture, out int failed))
			{
				unreadable.Add(
					new GateFailure(Code, $"build.md's Fails if table has a row the gate can't read: {Shorten(row)}."));
				continue;
			}

			recorded.Add(criterion);
			if (failed == 0)
			{
				unproven.Add((criterion, cells[2]));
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

	// The failure for the criteria the spec names a test for that the table leaves out, or the table itself. A spec the
	// gate can't read fails too, so a missing or reworded one can't turn the rule off.
	private static GateFailure? Missing(string? spec, List<string>? rows, HashSet<int> recorded)
	{
		if (spec is null)
		{
			return new GateFailure(
				SpecCode,
				"The job has no spec.md, so the gate can't tell which criteria build.md's Fails if table needs rows for.");
		}

		if (TestedCriteria(spec) is not List<int> tested)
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
				$"build.md has no {Heading} table, though spec.md names a test for criteria {string.Join(", ", tested)}: "
				+ "record each criterion's mutation there.",
				tested);
		}

		List<int> left = [.. tested.Where(criterion => !recorded.Contains(criterion))];
		return left.Count == 0
			? null
			: new GateFailure(
				NoRowCode,
				$"build.md's Fails if table has no row for criteria {string.Join(", ", left)}, though spec.md names a test "
				+ "for each: record its mutation there.",
				left);
	}

	// The numbers of the criteria under the spec's "## Acceptance criteria" that ask for a row, in order, or null when
	// it lists none. Every criterion asks for one unless a line under it says the tests the job may touch can't prove it,
	// so a Test: line written another way still does. Only an unindented "<n>. " starts a criterion, so a numbered
	// sub-list doesn't, and a fenced block is never read.
	private static List<int>? TestedCriteria(string spec)
	{
		SortedDictionary<int, bool> criteria = [];
		bool inSection = false;
		bool fenced = false;
		int? criterion = null;
		foreach (string raw in spec.ReplaceLineEndings("\n").Split('\n'))
		{
			string line = raw.Trim();
			if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
			{
				fenced = !fenced;
				continue;
			}

			if (fenced)
			{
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
			else if (criterion is int current && line.Contains(Unproven, StringComparison.OrdinalIgnoreCase))
			{
				criteria[current] = false;
			}
		}

		return criteria.Count == 0 ? null : [.. criteria.Where(pair => pair.Value).Select(pair => pair.Key)];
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
