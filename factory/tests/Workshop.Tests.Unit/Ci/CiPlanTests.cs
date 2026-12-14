// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CiPlanTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Ci;
using Workshop.Config;

namespace Workshop.Tests.Unit.Ci;

public sealed class CiPlanTests : IDisposable
{
	private readonly TempDirectory _root = new();

	public void Dispose()
	{
		_root.Dispose();
	}

	[Fact]
	public void For_NoCiSection_PlansNothing()
	{
		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, null);

		// Assert
		outcome.Value.Should().BeEquivalentTo(
			new CiPlan([], [], [], CiSettings.DefaultPrePullTimeoutMinutes));
	}

	[Fact]
	public void For_EnvAndSetup_KeepsThemInOrder()
	{
		// Arrange
		CiSettings ci = new(
			Env: new Dictionary<string, string> { ["B_NAME"] = "2", ["A_NAME"] = "1" },
			Setup: ["bash .github/ci/one.sh", "echo two"]);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.Value!.Env.Should().Equal(
			new KeyValuePair<string, string>("B_NAME", "2"), new KeyValuePair<string, string>("A_NAME", "1"));
		outcome.Value.Setup.Should().Equal("bash .github/ci/one.sh", "echo two");
	}

	[Fact]
	public void For_ImageWithTag_ReadsTheTagFromTheFile()
	{
		// Arrange
		Directory.CreateDirectory(Path.Combine(_root.Path, "tests"));
		File.WriteAllText(
			Path.Combine(_root.Path, "tests", "Server.cs"), "\tprivate const string PlaywrightVersion = \"1.65.2\";\n");
		CiSettings ci = new(
			PrePull:
			[
				new PrePullImage(
					"mcr.microsoft.com/playwright:v{tag}-noble",
					new ImageTag("tests/Server.cs", "PlaywrightVersion = \"([^\"]+)\"")),
				new PrePullImage("redis:8"),
			],
			PrePullTimeoutMinutes: 4);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.Value!.Images.Should().Equal("mcr.microsoft.com/playwright:v1.65.2-noble", "redis:8");
		outcome.Value.PullTimeoutMinutes.Should().Be(4);
	}

	[Fact]
	public void For_TagFileMissing_FailsWithCiNoTagFile()
	{
		// Arrange
		CiSettings ci = new(PrePull: [new PrePullImage("app:{tag}", new ImageTag("tests/Gone.cs", "(.+)"))]);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.ErrorCode.Should().Be("Ci.NoTagFile");
		outcome.Message.Should().Contain("tests/Gone.cs");
	}

	[Fact]
	public void For_PatternMatchesNothing_FailsWithCiNoTag()
	{
		// Arrange
		File.WriteAllText(Path.Combine(_root.Path, "versions.txt"), "nothing here\n");
		CiSettings ci = new(PrePull: [new PrePullImage("app:{tag}", new ImageTag("versions.txt", "Version=(\\d+)"))]);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.ErrorCode.Should().Be("Ci.NoTag");
		outcome.Message.Should().Contain("versions.txt").And.Contain("Version=(\\d+)");
	}

	[Fact]
	public void For_PatternTimesOut_FailsWithCiNoTag()
	{
		// Arrange: a pattern that backtracks past the match timeout.
		File.WriteAllText(Path.Combine(_root.Path, "v.txt"), new string('a', 40_000) + "!");
		CiSettings ci = new(PrePull: [new PrePullImage("app:{tag}", new ImageTag("v.txt", "^((a+)+)$"))]);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.ErrorCode.Should().Be("Ci.NoTag");
		outcome.Message.Should().Contain("v.txt").And.Contain("^((a+)+)$");
	}

	[Theory]
	[InlineData("1.0 attacker/img:latest")]
	[InlineData("1.0\nsetup=true")]
	[InlineData("-1.0")]
	public void For_TagThatIsNoDockerTag_FailsWithCiBadTag(string tag)
	{
		// Arrange
		File.WriteAllText(Path.Combine(_root.Path, "v.txt"), $"Version = \"{tag}\"\n");
		CiSettings ci = new(PrePull: [new PrePullImage("app:{tag}", new ImageTag("v.txt", "Version = \"([^\"]+)\""))]);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.ErrorCode.Should().Be("Ci.BadTag");
		outcome.Message.Should().Contain("v.txt");
	}

	[Theory]
	[InlineData("link.txt")]
	[InlineData("linked/v.txt")]
	public void For_TagFileThroughASymlink_FailsWithCiNoTagFile(string file)
	{
		// Arrange
		using TempDirectory outside = new();
		File.WriteAllText(Path.Combine(outside.Path, "v.txt"), "Version = \"1.0\"\n");
		File.CreateSymbolicLink(Path.Combine(_root.Path, "link.txt"), Path.Combine(outside.Path, "v.txt"));
		Directory.CreateSymbolicLink(Path.Combine(_root.Path, "linked"), outside.Path);
		CiSettings ci = new(PrePull: [new PrePullImage("app:{tag}", new ImageTag(file, "Version = \"([^\"]+)\""))]);

		// Act
		Outcome<CiPlan> outcome = CiPlan.For(_root.Path, ci);

		// Assert
		outcome.ErrorCode.Should().Be("Ci.NoTagFile");
		outcome.Message.Should().Contain("link");
	}
}
