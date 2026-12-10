// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DashboardTabsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Auth0Management
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Dashboards;

namespace Workshop.Tests.Unit.Dashboards;

public sealed class DashboardTabsTests
{
	private readonly MovableTime _time = new();

	[Theory]
	[InlineData(0, true)]
	[InlineData(90, true)]
	[InlineData(91, false)]
	public void TabOpen_PageLoaded_IsOpenForNinetySeconds(int secondsLater, bool open)
	{
		// Arrange
		DashboardTabs tabs = new(_time);
		tabs.PageLoaded();
		_time.Now = _time.Now.AddSeconds(secondsLater);

		// Act
		bool tabOpen = tabs.TabOpen;

		// Assert
		tabOpen.Should().Be(open);
	}

	[Fact]
	public void TabOpen_PageNeverLoaded_IsClosed()
	{
		// Arrange
		DashboardTabs tabs = new(_time);

		// Act
		bool tabOpen = tabs.TabOpen;

		// Assert
		tabOpen.Should().BeFalse();
	}

	[Fact]
	public void TabOpen_LoadedAgain_CountsFromTheLastLoad()
	{
		// Arrange
		DashboardTabs tabs = new(_time);
		tabs.PageLoaded();
		_time.Now = _time.Now.AddSeconds(60);
		tabs.PageLoaded();
		_time.Now = _time.Now.AddSeconds(60);

		// Act
		bool tabOpen = tabs.TabOpen;

		// Assert
		tabOpen.Should().BeTrue();
	}

	[Theory]
	[InlineData(false, false, TakenPort.Refuse)]
	[InlineData(false, true, TakenPort.Refuse)]
	[InlineData(true, false, TakenPort.OpenTab)]
	[InlineData(true, true, TakenPort.LeaveTab)]
	public void WhenPortTaken_OpenAskedAndATabOpenThere_DecidesWhatToDo(bool open, bool tabOpen, TakenPort expected)
	{
		// Arrange

		// Act
		TakenPort decision = DashboardTabs.WhenPortTaken(open, tabOpen);

		// Assert
		decision.Should().Be(expected);
	}

	private sealed class MovableTime : TimeProvider
	{
		public DateTimeOffset Now { get; set; } = FixedTime.Noon;

		public override DateTimeOffset GetUtcNow() => Now;
	}
}
