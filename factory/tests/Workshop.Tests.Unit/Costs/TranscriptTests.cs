// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     TranscriptTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Costs;

namespace Workshop.Tests.Unit.Costs;

public sealed class TranscriptTests
{
	[Fact]
	public void ReadUsage_MessageOverSeveralLines_CountsItOnceWithItsLargestOutput()
	{
		// Arrange
		string[] lines =
		[
			Assistant("msg_1", "claude-opus-5-5", input: 10, output: 3),
			Assistant("msg_1", "claude-opus-5-5", input: 10, output: 40),
			Assistant("msg_1", "claude-opus-5-5", input: 10, output: 12),
			Assistant("msg_2", "claude-opus-5-5", input: 5, output: 7),
		];

		// Act
		IReadOnlyList<TokenUsage> usage = Transcript.ReadUsage(lines);

		// Assert
		usage.Should().Equal(
			new TokenUsage("claude-opus-5-5", 10, 40, 0, 0, 0),
			new TokenUsage("claude-opus-5-5", 5, 7, 0, 0, 0));
	}

	[Fact]
	public void ReadUsage_CacheWrites_SplitsThemByTheirLifetime()
	{
		// Arrange
		string line = """
			{"type":"assistant","message":{"id":"m","model":"claude-sonnet-5-5","usage":{"input_tokens":1,"output_tokens":2,"cache_creation_input_tokens":30,"cache_read_input_tokens":4,"cache_creation":{"ephemeral_5m_input_tokens":10,"ephemeral_1h_input_tokens":20}}}}
			""";

		// Act
		IReadOnlyList<TokenUsage> usage = Transcript.ReadUsage([line]);

		// Assert
		usage.Should().Equal(new TokenUsage("claude-sonnet-5-5", 1, 2, 10, 20, 4));
	}

	[Fact]
	public void ReadUsage_CacheWritesWithoutTheirLifetimes_CountsThemAsFiveMinuteWrites()
	{
		// Arrange
		string line = """
			{"type":"assistant","message":{"id":"m","model":"claude-sonnet-5-5","usage":{"input_tokens":1,"output_tokens":2,"cache_creation_input_tokens":30}}}
			""";

		// Act
		IReadOnlyList<TokenUsage> usage = Transcript.ReadUsage([line]);

		// Assert
		usage.Should().Equal(new TokenUsage("claude-sonnet-5-5", 1, 2, 30, 0, 0));
	}

	[Fact]
	public void ReadUsage_LinesThatAreNotModelReplies_AreSkipped()
	{
		// Arrange
		string[] lines =
		[
			"""{"type":"user","message":{"role":"user","content":"hi"}}""",
			"not json",
			string.Empty,
			"""{"type":"assistant","message":{"id":"s","model":"<synthetic>","usage":{"input_tokens":0,"output_tokens":0}}}""",
			"""{"type":"assistant","message":{"id":"n","model":"claude-opus-5-5"}}""",
			Assistant("msg_1", "claude-opus-5-5", input: 1, output: 1),
		];

		// Act
		IReadOnlyList<TokenUsage> usage = Transcript.ReadUsage(lines);

		// Assert
		usage.Should().Equal(new TokenUsage("claude-opus-5-5", 1, 1, 0, 0, 0));
	}

	private static string Assistant(string id, string model, int input, int output)
	{
		string usage =
			$$"""{"input_tokens":{{input}},"output_tokens":{{output}},"cache_creation_input_tokens":0,"cache_read_input_tokens":0}""";
		string message = $$"""{"id":"{{id}}","model":"{{model}}","usage":{{usage}}""";
		return $$"""{"type":"assistant","isSidechain":true,"message":{{message}}}""" + "}";
	}
}
