// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotListTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class ShotListTests
{
	private static readonly AlertClicks s_clicks = new("^Save$", "^Undo$");

	// A page's narrow layout is where it breaks, and a shot after a click can show it scrolled, so each page is also shot
	// narrow as it loads.
	[Fact]
	public void For_RoutesAndPalettes_ShootsEachRouteWideAndNarrowInBothThemesAndEveryPalette()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/", "/profile"], ["blue", "rose"], ["/admin/users"], s_clicks);

		// Assert
		shots.Should().Equal(
			new Shot("/", "light", "blue", "home-light-blue.png"),
			new Shot("/", "light", "blue", "home-narrow-light-blue.png", 390),
			new Shot("/", "light", "rose", "home-light-rose.png"),
			new Shot("/", "light", "rose", "home-narrow-light-rose.png", 390),
			new Shot("/", "dark", "blue", "home-dark-blue.png"),
			new Shot("/", "dark", "blue", "home-narrow-dark-blue.png", 390),
			new Shot("/", "dark", "rose", "home-dark-rose.png"),
			new Shot("/", "dark", "rose", "home-narrow-dark-rose.png", 390),
			new Shot("/profile", "light", "blue", "profile-light-blue.png"),
			new Shot("/profile", "light", "blue", "profile-narrow-light-blue.png", 390),
			new Shot("/profile", "light", "rose", "profile-light-rose.png"),
			new Shot("/profile", "light", "rose", "profile-narrow-light-rose.png", 390),
			new Shot("/profile", "dark", "blue", "profile-dark-blue.png"),
			new Shot("/profile", "dark", "blue", "profile-narrow-dark-blue.png", 390),
			new Shot("/profile", "dark", "rose", "profile-dark-rose.png"),
			new Shot("/profile", "dark", "rose", "profile-narrow-dark-rose.png", 390));
	}

	// Each alert only shows after a click, and its row has broken on a narrow screen before. The clicks can change the
	// preview's made-up data, so every page is shot as it loads first. Each alert shot carries the button the repository
	// names for it, since shoot.cs knows no repository's buttons.
	[Fact]
	public void For_AlertRoute_AlsoShootsEachAlertWideAndNarrowWithItsClickAfterEveryPage()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/cart", "/"], ["blue"], alertRoutes: ["/cart"], s_clicks);

		// Assert
		shots.Should().Equal(
			new Shot("/cart", "light", "blue", "cart-light-blue.png"),
			new Shot("/cart", "light", "blue", "cart-narrow-light-blue.png", 390),
			new Shot("/cart", "dark", "blue", "cart-dark-blue.png"),
			new Shot("/cart", "dark", "blue", "cart-narrow-dark-blue.png", 390),
			new Shot("/", "light", "blue", "home-light-blue.png"),
			new Shot("/", "light", "blue", "home-narrow-light-blue.png", 390),
			new Shot("/", "dark", "blue", "home-dark-blue.png"),
			new Shot("/", "dark", "blue", "home-narrow-dark-blue.png", 390),
			new Shot("/cart", "light", "blue", "cart-change-failed-light-blue.png", 1280, "change-failed", "^Save$"),
			new Shot("/cart", "light", "blue", "cart-change-failed-narrow-light-blue.png", 390, "change-failed", "^Save$"),
			new Shot("/cart", "dark", "blue", "cart-change-failed-dark-blue.png", 1280, "change-failed", "^Save$"),
			new Shot("/cart", "dark", "blue", "cart-change-failed-narrow-dark-blue.png", 390, "change-failed", "^Save$"),
			new Shot("/cart", "light", "blue", "cart-reload-failed-light-blue.png", 1280, "reload-failed", "^Undo$"),
			new Shot("/cart", "light", "blue", "cart-reload-failed-narrow-light-blue.png", 390, "reload-failed", "^Undo$"),
			new Shot("/cart", "dark", "blue", "cart-reload-failed-dark-blue.png", 1280, "reload-failed", "^Undo$"),
			new Shot("/cart", "dark", "blue", "cart-reload-failed-narrow-dark-blue.png", 390, "reload-failed", "^Undo$"));
	}

	// Only the pages the repository names have alerts to click through to.
	[Fact]
	public void For_NoAlertRoutes_ShootsEachPageAsItLoadsOnly()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/admin/users"], ["blue"], alertRoutes: [], s_clicks);

		// Assert
		shots.Should().Equal(
			new Shot("/admin/users", "light", "blue", "admin-users-light-blue.png"),
			new Shot("/admin/users", "light", "blue", "admin-users-narrow-light-blue.png", 390),
			new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"),
			new Shot("/admin/users", "dark", "blue", "admin-users-narrow-dark-blue.png", 390));
	}

	// A repository whose page has only one of the alerts names only its click, and gets no shot of the other.
	[Fact]
	public void For_AlertRouteWithOnlyAChangeFailedClick_ShootsNoReloadFailedState()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/cart"], ["blue"], ["/cart"], new AlertClicks("^Save$"));

		// Assert
		shots.Where(shot => shot.State is not null).Should().Equal(
			new Shot("/cart", "light", "blue", "cart-change-failed-light-blue.png", 1280, "change-failed", "^Save$"),
			new Shot("/cart", "light", "blue", "cart-change-failed-narrow-light-blue.png", 390, "change-failed", "^Save$"),
			new Shot("/cart", "dark", "blue", "cart-change-failed-dark-blue.png", 1280, "change-failed", "^Save$"),
			new Shot("/cart", "dark", "blue", "cart-change-failed-narrow-dark-blue.png", 390, "change-failed", "^Save$"));
	}
}
