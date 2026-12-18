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
///   mutation no test caught leaves its criterion unproven.
/// </summary>
public static class FailsIfTable
{
	private const string Heading = "## Fails if";
	private const string Code = "Gate.UnprovenCriterion";

	/// <summary>
	///   Reads the table under <c>## Fails if</c>, up to the next heading of level 2 or above, and fails each mutation
	///   that failed no test and each row it can't read.
	/// </summary>
	/// <param name="notes">The text of <c>build.md</c>, or <see langword="null" /> when the job has none.</param>
	/// <returns>
	///   One <c>Gate.UnprovenCriterion</c> failure naming every mutation that failed no test, in table order, and one
	///   more for each row it can't read; none when there's no such table.
	/// </returns>
	public static IReadOnlyList<GateFailure> Judge(string? notes)
	{
		if (notes is null)
		{
			return [];
		}

		List<string> unproven = [];
		List<GateFailure> unreadable = [];
		foreach (string row in Rows(notes, unreadable))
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
				unreadable.Add(new GateFailure(Code, $"build.md's Fails if table has a row the gate can't read: {row}."));
				continue;
			}

			if (failed == 0)
			{
				unproven.Add($"criterion {criterion}: {cells[2]}");
			}
		}

		List<GateFailure> failures = [];
		if (unproven.Count > 0)
		{
			failures.Add(new GateFailure(
				Code,
				"Mutations build.md records as failing no test, so their criteria are unproven: "
				+ $"{string.Join("; ", unproven)}."));
		}

		failures.AddRange(unreadable);
		return failures;
	}

	// The table rows under the heading, each trimmed, until a heading of level 1 or 2 ends the section. A level-2
	// heading that's nearly the one, such as "## Fails If", fails rather than letting its table go unjudged.
	private static List<string> Rows(string notes, List<GateFailure> unreadable)
	{
		List<string> rows = [];
		bool inSection = false;
		foreach (string raw in notes.ReplaceLineEndings("\n").Split('\n'))
		{
			string line = raw.Trim();
			if (line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal)
				|| line is "#" or "##")
			{
				inSection = line == Heading;
				if (!inSection && line.StartsWith("## ", StringComparison.Ordinal)
					&& line[2..].TrimStart().StartsWith("fails if", StringComparison.OrdinalIgnoreCase))
				{
					unreadable.Add(new GateFailure(
						Code, $"build.md has a heading the gate can't read as its Fails if table: {line}."));
				}

				continue;
			}

			if (inSection && line is ['|', ..])
			{
				rows.Add(line);
			}
		}

		return rows;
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
