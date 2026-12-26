// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobQuestion.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

namespace Workshop.Jobs;

/// <summary>
///   One answer a person can give to a <see cref="JobQuestion" />.
/// </summary>
/// <param name="Label">What the option is called, or <see langword="null" /> when it has no name.</param>
/// <param name="Say">The exact words the person types in the lead's session to choose it.</param>
public sealed record QuestionOption(string? Label, string Say);

/// <summary>
///   A question a job waits on its person to answer, as <c>question.json</c> holds it. The board shows it and copies an
///   option's words; it's never an answer or a go-ahead, which count only from the person in the lead's session.
/// </summary>
/// <param name="Question">The question.</param>
/// <param name="Options">The answers to choose from, at least one.</param>
/// <param name="Suggested">The place of the suggested option in <paramref name="Options" />, from 0.</param>
/// <param name="Why">Why that option is suggested, or <see langword="null" /> when no reason was given.</param>
public sealed record JobQuestion(string Question, IReadOnlyList<QuestionOption> Options, int Suggested, string? Why)
{
	private const string Unparseable = "Question.Unparseable";

	private const int MaxQuestion = 2000;

	private const int MaxWhy = 1000;

	private const int MaxSay = 1000;

	private const int MaxLabel = 200;

	private const int MaxOptions = 10;

	private static readonly JsonDocumentOptions s_noDuplicates = new() { AllowDuplicateProperties = false };

	/// <summary>
	///   Says whether the other question is this one, option by option: a record's own equality would compare the two
	///   lists by reference, and a question read twice would never be the same.
	/// </summary>
	/// <param name="other">The question to compare with.</param>
	/// <returns><see langword="true" /> when every field and every option is the same.</returns>
	public bool Equals(JobQuestion? other)
	{
		return other is not null
			&& Question == other.Question
			&& Suggested == other.Suggested
			&& Why == other.Why
			&& Options.SequenceEqual(other.Options);
	}

	/// <inheritdoc />
	public override int GetHashCode()
	{
		return HashCode.Combine(Question, Suggested, Why, Options.Count);
	}

	/// <summary>
	///   Reads a question: one JSON object with a <c>question</c>, an <c>options</c> array whose entries each have a
	///   <c>say</c> and may have a <c>label</c>, a <c>suggested</c> index into it, and maybe a <c>why</c>. Text that is
	///   missing, <c>null</c> or blank counts as missing. Any other field is dropped. <c>job.cs ask</c> and the read of
	///   <c>question.json</c> both go through here, so the file is held to the rules it was saved by. A text that holds
	///   a line break or a hidden character is refused, never stripped, even when it's otherwise blank: the board's
	///   Copy button would copy words the person never saw. One over its limit is refused too, never cut: 2000 characters
	///   for <c>question</c>, 1000 for <c>why</c> and each <c>say</c>, 200 for each <c>label</c>, and 10 options.
	/// </summary>
	/// <param name="json">The whole text, which must be the one JSON object.</param>
	/// <returns>
	///   The question, or <c>Question.Unparseable</c>, <c>Question.HiddenText</c>, <c>Question.TooLong</c>,
	///   <c>Question.NoText</c>, <c>Question.NoOptions</c>, <c>Question.TooManyOptions</c>, <c>Question.NoSay</c> or
	///   <c>Question.SuggestedOutOfRange</c>. A refusal never quotes the text it read.
	/// </returns>
	public static Outcome<JobQuestion> Read(string json)
	{
		ArgumentNullException.ThrowIfNull(json);
		try
		{
			// A key given twice could have this check read one value and a later reader the other.
			using JsonDocument document = JsonDocument.Parse(json, s_noDuplicates);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object
				|| !TryText(root, "question", out string? question)
				|| !TryText(root, "why", out string? why)
				|| !TryValue(root, "options", JsonValueKind.Array, out JsonElement? listed)
				|| !TryValue(root, "suggested", JsonValueKind.Number, out JsonElement? index))
			{
				return Malformed();
			}

			// Before the tests for missing text: a line feed alone is blank too.
			if (HiddenText.IsIn(question) || HiddenText.IsIn(why))
			{
				return Hidden();
			}

			if (question?.Length > MaxQuestion || why?.Length > MaxWhy)
			{
				return TooLong();
			}

			if (string.IsNullOrWhiteSpace(question))
			{
				return Outcome<JobQuestion>.Fail("Question.NoText", "The question has no text.");
			}

			if (listed is not JsonElement array || array.GetArrayLength() == 0)
			{
				return Outcome<JobQuestion>.Fail("Question.NoOptions", "The question has no options.");
			}

			if (array.GetArrayLength() > MaxOptions)
			{
				return Outcome<JobQuestion>.Fail(
					"Question.TooManyOptions",
					string.Create(CultureInfo.InvariantCulture, $"The question has more than {MaxOptions} options."));
			}

			List<QuestionOption> options = [];
			foreach (JsonElement element in array.EnumerateArray())
			{
				if (element.ValueKind != JsonValueKind.Object
					|| !TryText(element, "label", out string? label)
					|| !TryText(element, "say", out string? say))
				{
					return Malformed();
				}

				if (HiddenText.IsIn(label) || HiddenText.IsIn(say))
				{
					return Hidden();
				}

				if (label?.Length > MaxLabel || say?.Length > MaxSay)
				{
					return TooLong();
				}

				if (string.IsNullOrWhiteSpace(say))
				{
					return Outcome<JobQuestion>.Fail(
						"Question.NoSay",
						string.Create(CultureInfo.InvariantCulture, $"Option {options.Count + 1} has no say text."));
				}

				options.Add(new QuestionOption(NullIfBlank(label), say));
			}

			// A number that's no whole one, or too big for one, names no option either.
			if (index is not JsonElement number || !number.TryGetInt32(out int suggested)
				|| suggested < 0 || suggested >= options.Count)
			{
				return Outcome<JobQuestion>.Fail(
					"Question.SuggestedOutOfRange",
					string.Create(CultureInfo.InvariantCulture, $"suggested must be a number from 0 to {options.Count - 1}."));
			}

			return Outcome<JobQuestion>.Ok(new JobQuestion(question, options, suggested, NullIfBlank(why)));
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException)
		{
			// Half a character, such as "\ud800", is valid JSON that no text can hold: reading it is the second exception.
			return Malformed();
		}
	}

	// One fixed line, whatever the parser said: its message can quote the text, which other people wrote.
	private static Outcome<JobQuestion> Malformed()
	{
		return Outcome<JobQuestion>.Fail(
			Unparseable, "The question isn't a JSON object of the shape job.cs ask reads.");
	}

	// One fixed line, whichever text holds the character, so it never repeats what the text hides.
	private static Outcome<JobQuestion> Hidden()
	{
		return Outcome<JobQuestion>.Fail(
			"Question.HiddenText", "The question holds a line break or a hidden character.");
	}

	// One fixed line, whichever text it is, so it never repeats any of it.
	private static Outcome<JobQuestion> TooLong()
	{
		return Outcome<JobQuestion>.Fail(
			"Question.TooLong",
			string.Create(
				CultureInfo.InvariantCulture,
				$"The question holds a text that's too long: question takes at most {MaxQuestion} characters, "
				+ $"why and say {MaxSay} each, and label {MaxLabel}."));
	}

	private static string? NullIfBlank(string? text)
	{
		return string.IsNullOrWhiteSpace(text) ? null : text;
	}

	// A text field as written, blank or not: missing and null both read as null. False when it holds anything but text.
	private static bool TryText(JsonElement parent, string name, out string? text)
	{
		bool isText = TryValue(parent, name, JsonValueKind.String, out JsonElement? value);
		text = isText ? value?.GetString() : null;
		return isText;
	}

	// A field of the kind asked for: missing and null both read as null. False when it holds another kind.
	private static bool TryValue(JsonElement parent, string name, JsonValueKind kind, out JsonElement? value)
	{
		value = null;
		if (!parent.TryGetProperty(name, out JsonElement found) || found.ValueKind == JsonValueKind.Null)
		{
			return true;
		}

		value = found;
		return found.ValueKind == kind;
	}
}
