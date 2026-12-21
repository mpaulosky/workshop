// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ReadmeTableTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Repository
// =============================================

namespace Workshop.Tests.Repository.Docs;

// README.md's "What's here" table, checked against this checkout and owned.txt: every path it names exists, a row that
// says apply.sh copies its paths names only paths owned.txt covers, and one that says it doesn't names none.
public sealed class ReadmeTableTests
{
	[Theory]
	[InlineData(
		"`.github/workflows/release.yml`, `codeql.yml`, `.github/scripts/`",
		new[] { ".github/workflows/release.yml", ".github/workflows/codeql.yml", ".github/scripts/" })]
	[InlineData(
		"`.github/workflows/release.yml`, `.github/scripts/`, `pre-push`",
		new[] { ".github/workflows/release.yml", ".github/scripts/", ".github/scripts/pre-push" })]
	[InlineData("`owned.txt`, `retired.txt`", new[] { "owned.txt", "retired.txt" })]
	[InlineData("`factory/bin/`", new[] { "factory/bin/" })]
	public void Paths_CellWithBareFileNames_ResolvesThemInTheFolderBeforeThem(string cell, string[] expected)
	{
		// Act
		IReadOnlyList<string> paths = WhatsHereTable.Paths(cell);

		// Assert
		paths.Should().Equal(expected);
	}

	[Theory]
	[InlineData(
		"How the Workshop works. `apply.sh` copies it over every repository's on every apply",
		"Copies")]
	[InlineData("Its files. `apply.sh` copies them on every apply", "Copies")]
	[InlineData(
		"This repository's own settings. `apply.sh` doesn't copy them to other repositories",
		"DoesNotCopy")]
	[InlineData("The files `apply.sh` copies over a repository's on every apply", "None")]
	[InlineData("The tests of the agents, copied to each repository", "None")]
	[InlineData("Owned files, copied to the same path in a repository on every apply", "None")]
	public void ClaimOf_Description_ReadsTheCopyClaim(string description, string expected)
	{
		// Act
		CopyClaim claim = WhatsHereTable.ClaimOf(description);

		// Assert
		claim.Should().Be(Enum.Parse<CopyClaim>(expected));
	}

	[Theory]
	[InlineData("factory/docs/", "factory/docs/workshop.md", true)]
	[InlineData("factory/docs/", "factory/docs/", true)]
	[InlineData("factory/checks.sh", "factory/checks.sh", true)]
	[InlineData("factory/CLAUDE.md", "factory/CLAUDE.md.bak", false)]
	[InlineData("factory/src/", "factory/srcx/a.cs", false)]
	[InlineData("# factory/config.json", "factory/config.json", false)]
	[InlineData(
		"factory/tests/Workshop.Tests.Repository/Agents/SkillText.cs",
		"factory/tests/Workshop.Tests.Repository/",
		false)]
	public void Covers_OwnedLineAndPath_CoversOnlyTheLineOrWhatItsFolderHolds(string owned, string path, bool expected)
	{
		// Act
		bool covers = WhatsHereTable.Covers(owned, path);

		// Assert
		covers.Should().Be(expected);
	}

	[Fact]
	public void Rows_ReadmeWithALaterTable_ReadsOnlyTheWhatsHereRows()
	{
		// Arrange
		const string readme = """
			# The Workshop

			Start with `intro/before.md`, which comes first.

			## What's here

			| Path | What it is |
			| --- | --- |
			| `factory/docs/workshop.md` | The design. `apply.sh` copies it over every repository's |
			| `factory/config.json`, `triage.md` | Its settings. `apply.sh` doesn't copy them to other repositories |

			## Releases

			| Path | What it is |
			| --- | --- |
			| `releases/later.md` | A later table. `apply.sh` copies it too |
			""";

		// Act
		IReadOnlyList<TableRow> rows = WhatsHereTable.Rows(readme);

		// Assert
		rows.Should().BeEquivalentTo(
			new[]
			{
				new TableRow(["factory/docs/workshop.md"], CopyClaim.Copies),
				new TableRow(["factory/config.json", "factory/triage.md"], CopyClaim.DoesNotCopy),
			},
			options => options.WithStrictOrdering());
	}

	[Fact]
	public void Rows_TheReadme_NameOnlyPathsThatExist()
	{
		// Arrange
		string root = RepositoryRoot.Find();

		// Act
		string[] missing = [.. RealRows().SelectMany(row => row.Paths).Where(path => !WhatsHereTable.Exists(root, path))];

		// Assert
		missing.Should().BeEmpty("README.md's What's here table names only paths the checkout has");
	}

	[Fact]
	public void Rows_TheReadme_CopyClaimsMatchOwnedTxt()
	{
		// Arrange
		string owned = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "owned.txt"));

		// Act
		string[] wrong =
		[
			.. RealRows()
				.SelectMany(row => row.Paths.Select(path => (path, row.Claim)))
				.Where(item => item.Claim switch
				{
					CopyClaim.Copies => !WhatsHereTable.Covers(owned, item.path),
					CopyClaim.DoesNotCopy => WhatsHereTable.Covers(owned, item.path),
					_ => false,
				})
				.Select(item => $"{item.path} ({item.Claim})"),
		];

		// Assert
		wrong.Should().BeEmpty("a row that says apply.sh copies its paths names only paths owned.txt covers, and the reverse");
	}

	[Theory]
	[InlineData("factory/docs/workshop.md", "Copies")]
	[InlineData("factory/config.json", "DoesNotCopy")]
	public void Rows_TheReadme_ReadTheCopyClaimsOfTheDocsAndTheSettings(string path, string expected)
	{
		// Act
		CopyClaim[] claims = [.. RealRows().Where(row => row.Paths.Contains(path)).Select(row => row.Claim)];

		// Assert
		claims.Should().Equal(Enum.Parse<CopyClaim>(expected));
	}

	[Theory]
	[InlineData("factory/config.json")]
	[InlineData("factory/triage.md")]
	[InlineData("factory/review.md")]
	[InlineData("factory/docs/workshop.md")]
	[InlineData("docs/agents/")]
	[InlineData("docs/blogs/")]
	public void Rows_TheReadme_NameTheRepositorysOwnFilesAndDocs(string path)
	{
		// Act
		string[] paths = [.. RealRows().SelectMany(row => row.Paths)];

		// Assert
		paths.Should().Contain(path);
	}

	private static IReadOnlyList<TableRow> RealRows() =>
		WhatsHereTable.Rows(File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "README.md")));
}

/// What a row's description says about whether apply.sh copies its paths.
internal enum CopyClaim
{
	None,
	Copies,
	DoesNotCopy,
}

/// One row of the What's here table: the paths its Path cell names, and its copy claim.
internal sealed record TableRow(IReadOnlyList<string> Paths, CopyClaim Claim);

// Reads README.md's What's here table and owned.txt, as the spec for #299 defines them.
internal static class WhatsHereTable
{
	/// The paths a Path cell names, with each bare file name resolved in the folder of the nearest earlier path.
	public static IReadOnlyList<string> Paths(string cell) => throw new NotImplementedException();

	/// The copy claim a row's description makes.
	public static CopyClaim ClaimOf(string description) => throw new NotImplementedException();

	/// Whether a line of owned.txt covers the path.
	public static bool Covers(string owned, string path) => throw new NotImplementedException();

	/// The rows of the table between "## What's here" and the next "## " heading, header and separator left out.
	public static IReadOnlyList<TableRow> Rows(string readme) => throw new NotImplementedException();

	/// Whether the path is in the checkout: a folder for a trailing /, a file matching a glob, or a file.
	public static bool Exists(string root, string path) => throw new NotImplementedException();
}
