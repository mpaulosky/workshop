// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     OtlpLinesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Telemetry;

namespace Workshop.Tests.Unit.Telemetry;

public sealed class OtlpLinesTests
{
	private static readonly HashSet<string> s_sessions = [Otlp.Session];

	[Fact]
	public void Read_Span_KeepsItsTimesParentAndTheAttributesTheReportNeeds()
	{
		// Arrange
		string line = Otlp.Spans(Otlp.Span(
			"t1", "s2", "s1", "claude_code.llm_request", 1, 3,
			("session.id", Otlp.Session), ("cost_usd", 0.25), ("input_tokens", 1200L), ("success", true),
			("user.email", "someone@example.com")));

		// Act
		TelemetryData data = OtlpLines.Read([line], s_sessions);

		// Assert
		TelemetrySpan span = data.Spans.Should().ContainSingle().Subject;
		span.TraceId.Should().Be("t1");
		span.SpanId.Should().Be("s2");
		span.ParentSpanId.Should().Be("s1");
		span.Name.Should().Be("claude_code.llm_request");
		span.Start.Should().Be(Otlp.At(1));
		span.End.Should().Be(Otlp.At(3));
		span.Attributes.Should().Contain("cost_usd", "0.25")
			.And.Contain("input_tokens", "1200")
			.And.Contain("success", "true");
		span.Attributes.Should().NotContainKey("user.email");
	}

	[Fact]
	public void Read_SpanFromAnotherSession_IsLeftOut()
	{
		// Arrange
		string line = Otlp.Spans(
			Otlp.Span("t1", "s1", null, "claude_code.tool", 0, 1, ("session.id", "another-session")),
			Otlp.Span("t1", "s2", null, "claude_code.tool", 0, 1, ("session.id", Otlp.Session)));

		// Act
		TelemetryData data = OtlpLines.Read([line], s_sessions);

		// Assert
		data.Spans.Select(span => span.SpanId).Should().Equal("s2");
	}

	[Fact]
	public void Read_AgentResult_KeepsTheDescriptionTheOrchestratorGaveIt()
	{
		// Arrange
		string line = Otlp.Logs(
			Otlp.AgentResult("toolu_1", "#42 reviewer-code", 5),
			Otlp.AgentResult("toolu_2", "#42 builder round 1", 5, session: "another-session"),
			Otlp.Log("claude_code.tool_result", 6, ("session.id", Otlp.Session), ("tool_name", "Bash")),
			Otlp.Log("claude_code.api_request", 7, ("session.id", Otlp.Session)));

		// Act
		TelemetryData data = OtlpLines.Read([line], s_sessions);

		// Assert
		data.AgentCalls.Should().Equal(new AgentCall("toolu_1", "#42 reviewer-code"));
	}

	[Fact]
	public void Read_LineThatIsNotOtlpJson_IsCountedAndSkipped()
	{
		// Arrange
		string good = Otlp.Spans(Otlp.Span("t1", "s1", null, "claude_code.tool", 0, 1, ("session.id", Otlp.Session)));

		// Act
		TelemetryData data = OtlpLines.Read(["{\"resourceSpans\":[{", good, "", "[1,2]"], s_sessions);

		// Assert
		data.Spans.Should().ContainSingle();
		data.SkippedLines.Should().Be(2);
	}
}
