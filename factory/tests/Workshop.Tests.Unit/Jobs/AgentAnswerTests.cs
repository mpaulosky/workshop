// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     AgentAnswerTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Text.Json;

using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class AgentAnswerTests
{
	private const string Review = """{ "issue": 42, "reviewer": "code", "verdict": "pass", "findings": [] }""";

	[Fact]
	public void Read_SeveralFencedBlocks_TakesTheLast()
	{
		// Arrange
		string answer = $$"""
			Here is a sketch:

			```json
			{ "issue": 7, "reviewer": "code", "verdict": "changes", "findings": [] }
			```

			And my answer:

			```json
			{{Review}}
			```
			""";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(answer, 42, "code", 3);

		// Assert
		read.Value.Should().NotBeNull();
		read.Value!.FileName.Should().Be("review-code.json");
		JsonElement.Parse(read.Value.Json).GetProperty("verdict").GetString().Should().Be("pass");
	}

	[Fact]
	public void Read_NoFenceButOneObject_TakesTheObject()
	{
		// Arrange
		string answer = $"No problems found.\n\n{Review}\n";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(answer, 42, "code", 3);

		// Assert
		read.Value!.Json.Should().Be(Review);
	}

	[Fact]
	public void Read_NoFenceAndTwoObjects_Refuses()
	{
		// Arrange
		string answer = $"{Review}\nor\n{Review}";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(answer, 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.Unparseable");
	}

	[Fact]
	public void Read_NoJsonAtAll_RefusesWithNoJson()
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read("I ran out of time.", 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.NoJson");
	}

	[Fact]
	public void Read_LastFenceUnparseable_RefusesRatherThanTakingAnEarlierOne()
	{
		// Arrange
		string answer = $"```json\n{Review}\n```\n\n```json\n{{ \"issue\": 42, \n```\n";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(answer, 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.Unparseable");
	}

	[Theory]
	[InlineData("""{ "issue": 42, "reviewer": "code", "verdict": "pass", "verdict": "changes", "findings": [] }""")]
	[InlineData("""{ "issue": 42, "reviewer": "code", "verdict": "pass", "findings": [{ "a": 1, "a": 2 }] }""")]
	public void Read_KeyGivenTwice_Refuses(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.Unparseable");
	}

	[Fact]
	public void Read_FenceHoldingAnArray_Refuses()
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read("```json\n[1, 2]\n```", 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.Unparseable");
	}

	[Theory]
	[InlineData("""{ "issue": 43, "reviewer": "code", "verdict": "pass", "findings": [] }""", "Answer.WrongIssue")]
	[InlineData("""{ "issue": "42", "reviewer": "code", "verdict": "pass", "findings": [] }""", "Answer.WrongIssue")]
	[InlineData("""{ "reviewer": "code", "verdict": "pass", "findings": [] }""", "Answer.WrongIssue")]
	[InlineData("""{ "issue": 42, "reviewer": "security", "verdict": "pass", "findings": [] }""", "Answer.WrongRole")]
	[InlineData("""{ "issue": 42, "verdict": "pass", "findings": [] }""", "Answer.WrongRole")]
	[InlineData("""{ "issue": 42, "reviewer": "code", "findings": [] }""", "Answer.MissingField")]
	[InlineData("""{ "issue": 42, "reviewer": "code", "verdict": "pass" }""", "Answer.MissingField")]
	[InlineData("""{ "issue": 42, "reviewer": "code", "verdict": "pass", "findings": {} }""", "Answer.MissingField")]
	public void Read_ReviewThatIsWrong_Refuses(string json, string errorCode)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read($"```json\n{json}\n```", 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be(errorCode);
	}

	[Theory]
	[InlineData("critical")]
	[InlineData("Warning")]
	public void Read_BlockingFindingWithoutSpecForbidsFix_Refuses(string severity)
	{
		// Arrange
		string json = $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [ { "severity": "{{severity}}", "problem": "x", "specForbidsFix": null } ] }
			""";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.MissingField");
		read.Message.Should().Contain("specForbidsFix");
	}

	// A fix that needs a criterion or test the spec doesn't name goes back to Spec, so every blocking finding must say
	// whether it does, or the job would go back to Build and the spec drift from the code.
	[Theory]
	[InlineData("critical", "")]
	[InlineData("Warning", ", \"needsSpec\": null")]
	[InlineData("critical", ", \"needsSpec\": \"yes\"")]
	public void Read_BlockingFindingWithoutNeedsSpec_Refuses(string severity, string needsSpec)
	{
		// Arrange
		string json = $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [ { "severity": "{{severity}}", "problem": "x", "specForbidsFix": false{{needsSpec}} } ] }
			""";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.MissingField");
		read.Message.Should().Contain("needsSpec");
	}

	[Theory]
	[InlineData("true")]
	[InlineData("false")]
	public void Read_BlockingFindingWithNeedsSpec_IsSaved(string needsSpec)
	{
		// Arrange
		string json = $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [ { "severity": "critical", "problem": "x",
			      "specForbidsFix": false, "needsSpec": {{needsSpec}} } ] }
			""";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", 3);

		// Assert
		read.Value!.FileName.Should().Be("review-code.json");
	}

	[Fact]
	public void Read_AdvisoryWithoutSpecForbidsFix_IsSaved()
	{
		// Arrange
		string json = """
			{ "issue": 42, "reviewer": "ui", "verdict": "pass",
			  "findings": [ { "severity": "advisory", "problem": "x" } ] }
			""";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "ui", 3);

		// Assert
		read.Value!.FileName.Should().Be("review-ui.json");
	}

	[Theory]
	[InlineData("critical", """ "specForbidsFix": false, "needsSpec": false, "instances": "src/A.cs:12" """)]
	[InlineData("critical", """ "specForbidsFix": false, "needsSpec": false, "instances": 3 """)]
	[InlineData("critical", """ "specForbidsFix": false, "needsSpec": false, "instances": true """)]
	[InlineData("critical", """ "specForbidsFix": false, "needsSpec": false, "instances": {} """)]
	[InlineData("critical", """ "specForbidsFix": false, "needsSpec": false, "instances": [3, "src/A.cs:12"] """)]
	[InlineData("critical", """ "specForbidsFix": false, "needsSpec": false, "instances": [null] """)]
	[InlineData("advisory", """ "instances": [3, "src/A.cs:12"] """)]
	public void Read_FindingWithMalformedInstances_RefusesNamingTheFinding(string severity, string fields)
	{
		// Arrange
		string json = SecondFinding(severity, fields);

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.MalformedFinding");
		read.Message.Should().Be("Finding 2 has an instances that isn't a list of text.");
	}

	[Theory]
	[InlineData("\"two\"", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("\"2\"", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("0", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("-1", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("3", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("4", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("1.5", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("[1]", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("true", 3, "Finding 2 has a repeats that isn't a Round before Round 3.")]
	[InlineData("1", 1, "Finding 2 has a repeats that isn't a Round before Round 1.")]
	public void Read_FindingWithMalformedRepeats_RefusesNamingTheFinding(string repeats, int round, string message)
	{
		// Arrange
		string json = SecondFinding("critical", $""" "specForbidsFix": false, "needsSpec": false, "repeats": {repeats} """);

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", round);

		// Assert
		read.ErrorCode.Should().Be("Answer.MalformedFinding");
		read.Message.Should().Be(message);
	}

	[Theory]
	[InlineData("""
		{ "issue": 42, "reviewer": "code", "verdict": "changes",
		  "findings": [ { "severity": "critical", "problem": "x", "specForbidsFix": false, "needsSpec": false } ] }
		""")]
	[InlineData("""
		{ "issue": 42, "reviewer": "code", "verdict": "changes",
		  "findings": [ { "severity": "critical", "problem": "x", "specForbidsFix": false, "needsSpec": false,
		    "instances": null, "repeats": null } ] }
		""")]
	[InlineData("""
		{ "issue": 42, "reviewer": "code", "verdict": "changes",
		  "findings": [ { "severity": "critical", "problem": "x",
		      "specForbidsFix": false, "needsSpec": false, "instances": [] } ] }
		""")]
	[InlineData("""
		{ "issue": 42, "reviewer": "code", "verdict": "changes",
		  "findings": [ { "severity": "critical", "problem": "x", "specForbidsFix": false, "needsSpec": false,
		    "instances": ["src/A.cs:12", "Kestrel:Endpoints"], "repeats": 1 } ] }
		""")]
	[InlineData("""
		{ "issue": 42, "reviewer": "code", "verdict": "changes",
		  "findings": [ { "severity": "critical", "problem": "x",
		      "specForbidsFix": false, "needsSpec": false, "repeats": 2 } ] }
		""")]
	public void Read_FindingWithWellFormedOrNoInstancesAndRepeats_IsSaved(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "code", 3);

		// Assert
		read.Value.Should().NotBeNull();
		read.Value!.FileName.Should().Be("review-code.json");
		read.Value.Json.Should().Be(json);
	}

	[Theory]
	[InlineData("""{ "issue": 42, "decision": "needs-info", "reason": "r", "questions": ["q"] }""")]
	[InlineData("""{ "issue": 42, "decision": "reject", "reason": "r" }""")]
	[InlineData("""{ "issue": 42, "decision": "accept", "risk": "low", "surfaces": [], "kind": "fix" }""")]
	public void Read_GoodIntake_SavesIntakeJson(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "intake", 3);

		// Assert
		read.Value!.FileName.Should().Be("intake.json");
	}

	[Theory]
	[InlineData("""{ "issue": 42, "decision": "maybe" }""")]
	[InlineData("""{ "issue": 42 }""")]
	[InlineData("""{ "issue": 42, "decision": "accept", "surfaces": [], "kind": "fix" }""")]
	[InlineData("""{ "issue": 42, "decision": "accept", "risk": "low", "kind": "fix" }""")]
	[InlineData("""{ "issue": 42, "decision": "accept", "risk": "low", "surfaces": "ui", "kind": "fix" }""")]
	[InlineData("""{ "issue": 42, "decision": "accept", "risk": "low", "surfaces": [] }""")]
	public void Read_IntakeMissingWhatItsDecisionNeeds_Refuses(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "intake", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.MissingField");
	}

	[Theory]
	[InlineData("approve")]
	[InlineData("changes")]
	[InlineData("escalate")]
	public void Read_GoodApproval_SavesApprovalJson(string decision)
	{
		// Arrange
		string json = $$"""{ "issue": 42, "decision": "{{decision}}", "mustFix": [], "followUps": [], "risks": [] }""";

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "approver", 3);

		// Assert
		read.Value!.FileName.Should().Be("approval.json");
	}

	// An approval that sends a job back for its in-scope follow-ups says whether their fix needs the spec.
	[Theory]
	[InlineData("""{ "issue": 42, "decision": "changes", "mustFix": ["x"], "needsSpec": true }""")]
	[InlineData("""{ "issue": 42, "decision": "changes", "mustFix": ["x"], "needsSpec": false }""")]
	[InlineData("""{ "issue": 42, "decision": "approve", "needsSpec": false }""")]
	[InlineData("""{ "issue": 42, "decision": "changes", "mustFix": ["x"] }""")]
	public void Read_ApprovalWithAUsableNeedsSpec_SavesIt(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "approver", 3);

		// Assert
		read.Value!.FileName.Should().Be("approval.json");
	}

	// needsSpec routes a send-back to Spec, so it means something only on changes, and only as a boolean.
	[Theory]
	[InlineData("""{ "issue": 42, "decision": "approve", "needsSpec": true }""")]
	[InlineData("""{ "issue": 42, "decision": "escalate", "needsSpec": true }""")]
	[InlineData("""{ "issue": 42, "decision": "changes", "needsSpec": "true" }""")]
	[InlineData("""{ "issue": 42, "decision": "changes", "needsSpec": null }""")]
	[InlineData("""{ "issue": 42, "decision": "changes", "needsSpec": 1 }""")]
	public void Read_ApprovalWithAnUnusableNeedsSpec_RefusesNamingIt(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(json, 42, "approver", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.MalformedApproval");
		read.Message.Should().Contain("needsSpec");
	}

	[Fact]
	public void Read_ApprovalWithAnotherDecision_Refuses()
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read("""{ "issue": 42, "decision": "accept" }""", 42, "approver", 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.MissingField");
	}

	[Theory]
	[InlineData("builder")]
	[InlineData("Code")]
	[InlineData("../code")]
	[InlineData("")]
	public void Read_RoleItDoesntKnow_Refuses(string role)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(Review, 42, role, 3);

		// Assert
		read.ErrorCode.Should().Be("Answer.UnknownRole");
	}

	// The spec review comes before the diff, so its findings carry none of the marks a review of the diff needs.
	[Theory]
	[InlineData("""{ "issue": 42, "role": "spec-review", "verdict": "pass", "findings": [] }""")]
	[InlineData("""
		{ "issue": 42, "role": "spec-review", "verdict": "changes",
		  "findings": [ { "severity": "critical", "problem": "No criterion covers an empty search." } ] }
		""")]
	public void Read_GoodSpecReview_SavesSpecReviewJson(string json)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read($"```json\n{json}\n```", 42, "spec-review", 1);

		// Assert
		read.Value.Should().Be(new AgentAnswerFile("spec-review.json", json));
	}

	[Theory]
	[InlineData("""{ "issue": 43, "role": "spec-review", "verdict": "pass", "findings": [] }""", "Answer.WrongIssue")]
	[InlineData("""{ "role": "spec-review", "verdict": "pass", "findings": [] }""", "Answer.WrongIssue")]
	[InlineData("""{ "issue": 42, "verdict": "pass", "findings": [] }""", "Answer.WrongRole")]
	[InlineData("""{ "issue": 42, "role": "code", "verdict": "pass", "findings": [] }""", "Answer.WrongRole")]
	[InlineData(
		"""{ "issue": 42, "reviewer": "spec-review", "verdict": "pass", "findings": [] }""", "Answer.WrongRole")]
	[InlineData("""{ "issue": 42, "role": "spec-review", "findings": [] }""", "Answer.MissingField")]
	[InlineData(
		"""{ "issue": 42, "role": "spec-review", "verdict": "approve", "findings": [] }""", "Answer.MissingField")]
	[InlineData("""{ "issue": 42, "role": "spec-review", "verdict": "pass" }""", "Answer.MissingField")]
	[InlineData("""{ "issue": 42, "role": "spec-review", "verdict": "pass", "findings": {} }""", "Answer.MissingField")]
	[InlineData(
		"""{ "issue": 42, "role": "spec-review", "verdict": "changes", "findings": ["x"] }""", "Answer.MissingField")]
	[InlineData(
		"""{ "issue": 42, "role": "spec-review", "verdict": "pass", "findings": [ { "problem": "x" } ] }""",
		"Answer.MissingField")]
	[InlineData(
		"""{ "issue": 42, "role": "spec-review", "verdict": "changes", "findings": [] }""", "Answer.MissingField")]
	public void Read_SpecReviewThatIsWrong_Refuses(string json, string errorCode)
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read($"```json\n{json}\n```", 42, "spec-review", 1);

		// Assert
		read.ErrorCode.Should().Be(errorCode);
	}

	[Fact]
	public void Read_UnknownRole_ListsSpecReviewAmongTheRoles()
	{
		// Arrange

		// Act
		Outcome<AgentAnswerFile> read = AgentAnswer.Read(Review, 42, "builder", 3);

		// Assert
		read.Message.Should().Be(
			"There's no role called 'builder': intake, spec-review, approver, code, security, ux, ui.");
	}

	// A review whose first finding is valid and whose second has the severity and the fields a case gives.
	private static string SecondFinding(string severity, string fields)
	{
		return $$"""
			{ "issue": 42, "reviewer": "code", "verdict": "changes",
			  "findings": [
			    { "severity": "critical", "problem": "x", "specForbidsFix": false, "needsSpec": false },
			    { "severity": "{{severity}}", "problem": "y", {{fields}} } ] }
			""";
	}
}
