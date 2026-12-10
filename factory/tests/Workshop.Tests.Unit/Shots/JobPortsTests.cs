// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     JobPortsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class JobPortsTests
{
	private static readonly BrowserSettings s_settings = new(5100, 10, ["blue", "rose"]);

	[Theory]
	[InlineData(BrowserRole.Builder, 5440)]
	[InlineData(BrowserRole.Ux, 5441)]
	[InlineData(BrowserRole.Ui, 5442)]
	public void For_Role_GivesEachRoleOfAJobItsOwnPort(BrowserRole role, int expected)
	{
		// Arrange

		// Act
		Outcome<int> port = JobPorts.For(s_settings, 34, role);

		// Assert
		port.Value.Should().Be(expected);
	}

	[Fact]
	public void For_IssuePastTheLastPort_FailsWithPortOutOfRange()
	{
		// Arrange

		// Act
		Outcome<int> port = JobPorts.For(s_settings, 6100, BrowserRole.Ui);

		// Assert
		port.ErrorCode.Should().Be("Shoot.PortOutOfRange");
	}
}
