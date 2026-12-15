// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     StateOpenerTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class StateOpenerTests
{
	private static readonly Uri s_page = new("http://127.0.0.1:5442/");

	private static readonly Shot s_shot =
		new("/", "light", "blue", "home_mobile-menu-light-blue.png", 390, "mobile-menu", "^Menu$", Opens: true);

	private readonly StateOpener _opener = new((_, _) => Task.CompletedTask);

	[Fact]
	public async Task OpenAsync_ControlOpensOnTheFirstClick_ClicksItOnce()
	{
		// Arrange
		FakeControl control = new(opensAfterClicks: 1);

		// Act
		Outcome<bool> outcome = await _opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeTrue();
		control.Clicks.Should().Be(1);
	}

	// A click before the page turns interactive does nothing, so the control is clicked again while it says it's closed,
	// and never once it says it's open, since a second click on a toggle would close it.
	[Fact]
	public async Task OpenAsync_ControlStillClosedAfterAClick_ClicksAgainUntilItSaysOpen()
	{
		// Arrange
		FakeControl control = new(opensAfterClicks: 3);

		// Act
		Outcome<bool> outcome = await _opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeTrue();
		control.Clicks.Should().Be(3);
	}

	// A control can take a moment to say it's open, so the opener waits after a click rather than clicking again, which
	// would close a toggle that was opening.
	[Fact]
	public async Task OpenAsync_ControlSaysOpenASecondAfterAClick_WaitsAndClicksItOnce()
	{
		// Arrange
		TimeSpan waited = TimeSpan.Zero;
		StateOpener opener = new((wait, _) =>
		{
			waited += wait;
			return Task.CompletedTask;
		});
		SlowControl control = new(TimeSpan.FromSeconds(1), () => waited);

		// Act
		Outcome<bool> outcome = await opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeTrue();
		control.Clicks.Should().Be(1);
	}

	[Fact]
	public async Task OpenAsync_ControlAlreadyOpen_DoesNotClickIt()
	{
		// Arrange
		FakeControl control = new(opensAfterClicks: 0);

		// Act
		Outcome<bool> outcome = await _opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.Value.Should().BeTrue();
		control.Clicks.Should().Be(0);
	}

	// The repository's config names a control the page doesn't have, so the shoot fails naming both.
	[Fact]
	public async Task OpenAsync_NoSuchControl_FailsWithNoControlWithoutClicking()
	{
		// Arrange
		FakeControl control = new(opensAfterClicks: 1, found: false);

		// Act
		Outcome<bool> outcome = await _opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Shoot.NoControl");
		outcome.Message.Should().Contain("http://127.0.0.1:5442/").And.Contain("^Menu$");
		control.Clicks.Should().Be(0);
	}

	[Fact]
	public async Task OpenAsync_ControlNeverSaysOpen_FailsAfterFiveClicks()
	{
		// Arrange
		FakeControl control = new(opensAfterClicks: int.MaxValue);

		// Act
		Outcome<bool> outcome = await _opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Shoot.Failed");
		outcome.Message.Should().Contain("didn't open mobile-menu").And.Contain("^Menu$");
		control.Clicks.Should().Be(5);
	}

	// A control that doesn't say whether it's open can't be told from one whose click did nothing yet, so its shot could
	// show the closed page under the open state's name. The shoot fails instead, saying what the control needs.
	[Fact]
	public async Task OpenAsync_ControlSaysNothingAboutBeingOpen_FailsWithoutClicking()
	{
		// Arrange
		FakeControl control = new(opensAfterClicks: 1, says: false);

		// Act
		Outcome<bool> outcome = await _opener.OpenAsync(control, s_page, s_shot, TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Shoot.Failed");
		outcome.Message.Should().Contain("aria-expanded").And.Contain("<details>");
		control.Clicks.Should().Be(0);
	}

	// A control that opens after a number of clicks, reporting through aria-expanded or <details open> unless it says
	// nothing.
	private sealed class FakeControl(int opensAfterClicks, bool found = true, bool says = true) : IOpenControl
	{
		public int Clicks { get; private set; }

		public Task<bool> FindAsync(CancellationToken cancellationToken) => Task.FromResult(found);

		public Task ClickAsync(CancellationToken cancellationToken)
		{
			Clicks++;
			return Task.CompletedTask;
		}

		public Task<bool?> IsOpenAsync(CancellationToken cancellationToken) =>
			Task.FromResult<bool?>(says ? Clicks >= opensAfterClicks : null);
	}

	// A control that says it's open only once <paramref name="opening" /> has passed on the clock since its last click.
	private sealed class SlowControl(TimeSpan opening, Func<TimeSpan> clock) : IOpenControl
	{
		private TimeSpan? _clickedAt;

		public int Clicks { get; private set; }

		public Task<bool> FindAsync(CancellationToken cancellationToken) => Task.FromResult(true);

		public Task ClickAsync(CancellationToken cancellationToken)
		{
			Clicks++;
			_clickedAt = clock();
			return Task.CompletedTask;
		}

		public Task<bool?> IsOpenAsync(CancellationToken cancellationToken) =>
			Task.FromResult<bool?>(_clickedAt is { } clickedAt && clock() - clickedAt >= opening);
	}
}
