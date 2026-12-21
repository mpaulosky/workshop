// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ResearchQuestions.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;
using System.Xml;

namespace Workshop.Jobs;

/// <summary>
///   One question the spec-writer asks the researcher about a library.
/// </summary>
/// <param name="Package">The package it's about, one this repository depends on.</param>
/// <param name="Version">The version it's about.</param>
/// <param name="Question">The question, on one line.</param>
public sealed record ResearchQuestion(string Package, string Version, string Question);

/// <summary>
///   The checked questions of one job, as <c>research-questions.json</c> holds them.
/// </summary>
/// <param name="Questions">The questions, in the order they were asked.</param>
public sealed record ResearchQuestionSet(IReadOnlyList<ResearchQuestion> Questions);

/// <summary>
///   Checks the questions a spec-writer asks about the repository's libraries. The spec-writer reads untrusted issue
///   text and the researcher holds the network, so only a few short, one-line questions about packages the repository
///   itself names get from one to the other, rebuilt from their three fields rather than passed on as written.
/// </summary>
public static class ResearchQuestions
{
	private const int MaxQuestions = 5;
	private const int MaxQuestionLength = 200;
	private const int MaxVersionLength = 32;
	private const string Unparseable = "Research.Unparseable";
	private const string Malformed = "Research.MalformedQuestion";

	private static readonly JsonDocumentOptions s_noDuplicates = new() { AllowDuplicateProperties = false };

	private static readonly string[] s_skippedFolders = [".git", ".worktrees", ".claude", "node_modules", "bin", "obj"];

	private static readonly string[] s_dependencyKeys =
		["dependencies", "devDependencies", "peerDependencies", "optionalDependencies"];

	/// <summary>
	///   Reads a set of questions: one JSON object with a <c>questions</c> array of at most 5, each a <c>package</c>,
	///   a <c>version</c> and a one-line <c>question</c> of at most 200 characters. Any other field is dropped.
	/// </summary>
	/// <param name="json">The whole text, which must be the one JSON object.</param>
	/// <param name="packages">The packages this repository depends on, from <see cref="Packages" />.</param>
	/// <returns>
	///   The questions, or <c>Research.Unparseable</c>, <c>Research.TooMany</c>, <c>Research.MalformedQuestion</c>,
	///   <c>Research.QuestionTooLong</c>, <c>Research.QuestionNotOneLine</c> or <c>Research.UnknownPackage</c>. A refusal
	///   names a question by its place, never by its text.
	/// </returns>
	public static Outcome<ResearchQuestionSet> Read(string json, IReadOnlySet<string> packages)
	{
		ArgumentNullException.ThrowIfNull(json);
		ArgumentNullException.ThrowIfNull(packages);
		try
		{
			// A key given twice could have this check read one value and a later reader the other.
			using JsonDocument document = JsonDocument.Parse(json, s_noDuplicates);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return Fail(Unparseable, "The questions' JSON isn't an object.");
			}

			if (!root.TryGetProperty("questions", out JsonElement asked) || asked.ValueKind != JsonValueKind.Array)
			{
				return Fail(Unparseable, "The questions' JSON has no questions list.");
			}

			if (asked.GetArrayLength() > MaxQuestions)
			{
				return Fail(
					"Research.TooMany",
					string.Create(
						CultureInfo.InvariantCulture,
						$"There are {asked.GetArrayLength()} questions, and at most {MaxQuestions} are answered."));
			}

			List<ResearchQuestion> questions = [];
			foreach (JsonElement element in asked.EnumerateArray())
			{
				int place = questions.Count + 1;
				if (Text(element, "package") is not string package || Text(element, "version") is not string version
					|| Text(element, "question") is not string question || string.IsNullOrWhiteSpace(question)
					|| !IsVersion(version))
				{
					return Fail(
						Malformed,
						Place(place, "needs a package, a question and a version of 1 to 32 letters, digits and . - + ^ ~ *."));
				}

				if (question.Length > MaxQuestionLength)
				{
					return Fail("Research.QuestionTooLong", Place(place, $"is over {MaxQuestionLength} characters."));
				}

				if (question.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
				{
					return Fail("Research.QuestionNotOneLine", Place(place, "holds a line break or a control character."));
				}

				if (!packages.Contains(package))
				{
					return Fail("Research.UnknownPackage", Place(place, "names a package this repository doesn't depend on."));
				}

				questions.Add(new ResearchQuestion(package, version, question));
			}

			return Outcome<ResearchQuestionSet>.Ok(new ResearchQuestionSet(questions));
		}
		catch (JsonException exception)
		{
			return Fail(Unparseable, $"The questions' JSON doesn't parse: {exception.Message}");
		}
	}

	/// <summary>
	///   Gives the JSON a set is saved as: its typed records, so nothing of the text they were read from is kept.
	/// </summary>
	/// <param name="questions">The checked questions.</param>
	/// <returns>The JSON of <c>research-questions.json</c>.</returns>
	public static string Write(ResearchQuestionSet questions)
	{
		ArgumentNullException.ThrowIfNull(questions);
		return JsonSerializer.Serialize(questions, WorkshopJson.Default.ResearchQuestionSet);
	}

	/// <summary>
	///   Gathers the names of the packages the repository depends on: each <c>Directory.Packages.props</c>'s
	///   <c>PackageVersion</c>, each <c>*.csproj</c>'s <c>PackageReference</c>, and each <c>package.json</c>'s
	///   dependencies of any kind. Folders named <c>.git</c>, <c>.worktrees</c>, <c>.claude</c>, <c>node_modules</c>,
	///   <c>bin</c> or <c>obj</c> aren't read, so a job's worktree or a build's output never adds a name, and a file
	///   that can't be read or parsed adds none.
	/// </summary>
	/// <param name="repositoryRoot">The main checkout.</param>
	/// <returns>The names, compared ordinally.</returns>
	public static IReadOnlySet<string> Packages(string repositoryRoot)
	{
		ArgumentNullException.ThrowIfNull(repositoryRoot);
		HashSet<string> packages = new(StringComparer.Ordinal);
		Stack<string> folders = new([repositoryRoot]);
		while (folders.TryPop(out string? folder))
		{
			try
			{
				foreach (string file in Directory.EnumerateFiles(folder))
				{
					packages.UnionWith(Named(file));
				}

				foreach (string child in Directory.EnumerateDirectories(folder))
				{
					// A link could lead back up the tree, or out of the repository.
					if (!s_skippedFolders.Contains(Path.GetFileName(child), StringComparer.Ordinal)
						&& new DirectoryInfo(child).LinkTarget is null)
					{
						folders.Push(child);
					}
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				// A folder that can't be listed names no package.
			}
		}

		return packages;
	}

	// The packages one file names, or none when it isn't a dependency file or can't be read as one.
	private static List<string> Named(string file)
	{
		string name = Path.GetFileName(file);
		try
		{
			if (name == "Directory.Packages.props")
			{
				return Included(file, "PackageVersion");
			}

			if (name.EndsWith(".csproj", StringComparison.Ordinal))
			{
				return Included(file, "PackageReference");
			}

			if (name == "package.json")
			{
				return Dependencies(file);
			}
		}
		catch (Exception exception)
			when (exception is XmlException or JsonException or IOException or UnauthorizedAccessException)
		{
			// Half a file is no dependency file: it adds nothing.
		}

		return [];
	}

	// The Include of each <element> in an MSBuild file.
	private static List<string> Included(string file, string element)
	{
		List<string> included = [];
		XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
		using XmlReader reader = XmlReader.Create(file, settings);
		while (reader.Read())
		{
			if (reader.NodeType == XmlNodeType.Element && reader.LocalName == element
				&& reader.GetAttribute("Include") is { Length: > 0 } include)
			{
				included.Add(include);
			}
		}

		return included;
	}

	// The names under each kind of dependency in a package.json.
	private static List<string> Dependencies(string file)
	{
		List<string> dependencies = [];
		using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file));
		if (document.RootElement.ValueKind != JsonValueKind.Object)
		{
			return dependencies;
		}

		foreach (string key in s_dependencyKeys)
		{
			if (document.RootElement.TryGetProperty(key, out JsonElement kind) && kind.ValueKind == JsonValueKind.Object)
			{
				dependencies.AddRange(kind.EnumerateObject().Select(dependency => dependency.Name));
			}
		}

		return dependencies;
	}

	private static bool IsVersion(string version)
	{
		return version.Length is >= 1 and <= MaxVersionLength
			&& version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+' or '^' or '~' or '*');
	}

	private static string? Text(JsonElement element, string name)
	{
		return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
			&& value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
	}

	private static string Place(int place, string what)
	{
		return string.Create(CultureInfo.InvariantCulture, $"Question {place} {what}");
	}

	private static Outcome<ResearchQuestionSet> Fail(string errorCode, string message)
	{
		return Outcome<ResearchQuestionSet>.Fail(errorCode, message);
	}
}
