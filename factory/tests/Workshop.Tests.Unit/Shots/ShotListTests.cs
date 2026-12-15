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

	// A menu or a drawer shows only after a click, so the repository names the control that opens it and the width it
	// shows at. Each is shot once per Theme and Palette, after every page as it loads, with the control to click. An
	// entry for a page the branch didn't change is left out, as its page is.
	[Fact]
	public void For_OpenState_ShootsItInEachThemeAndPaletteAtItsWidthAfterEveryPage()
	{
		// Arrange
		OpenState[] opens =
		[
			new("/", "palette-menu", "^Palette$", 1280),
			new("/", "mobile-menu", "^Menu$", 390),
			new("/profile", "avatar-menu", "^Account$", 1280),
		];

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/"], ["blue", "rose"], alertRoutes: [], s_clicks, opens);

		// Assert
		shots.Should().HaveCount(16);
		shots.Skip(8).Should().Equal(
			Open("home_palette-menu-light-blue.png", "light", "blue", 1280, "palette-menu", "^Palette$"),
			Open("home_palette-menu-light-rose.png", "light", "rose", 1280, "palette-menu", "^Palette$"),
			Open("home_palette-menu-dark-blue.png", "dark", "blue", 1280, "palette-menu", "^Palette$"),
			Open("home_palette-menu-dark-rose.png", "dark", "rose", 1280, "palette-menu", "^Palette$"),
			Open("home_mobile-menu-light-blue.png", "light", "blue", 390, "mobile-menu", "^Menu$"),
			Open("home_mobile-menu-light-rose.png", "light", "rose", 390, "mobile-menu", "^Menu$"),
			Open("home_mobile-menu-dark-blue.png", "dark", "blue", 390, "mobile-menu", "^Menu$"),
			Open("home_mobile-menu-dark-rose.png", "dark", "rose", 390, "mobile-menu", "^Menu$"));
	}

	// A state's name joins its page's with "_", which no page's name has, so a state never takes a page's file: the
	// settings state of /profile isn't the page /profile/settings.
	[Fact]
	public void For_OpenStateNamedLikeASubpage_WritesItsOwnFile()
	{
		// Arrange
		OpenState[] opens = [new("/profile", "settings", "^Settings$", 1280)];

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/profile", "/profile/settings"], ["blue"], [], s_clicks, opens);

		// Assert
		shots.Select(shot => shot.File).Should().OnlyHaveUniqueItems()
			.And.Contain("profile_settings-light-blue.png").And.Contain("profile-settings-light-blue.png");
	}

	// A control that isn't on the page fails the shoot with a code naming the page and the control, as a missing alert
	// button does, so the repository fixes its config instead of the reviewer missing the state.
	[Fact]
	public void ControlMissing_OpenShot_FailsWithNoControlNamingThePageAndTheControl()
	{
		// Arrange
		Shot shot = Open("home_palette-menu-light-blue.png", "light", "blue", 1280, "palette-menu", "^Palette$");

		// Act
		Outcome<bool> outcome = shot.ControlMissing(new Uri("http://127.0.0.1:5442/"));

		// Assert
		outcome.ErrorCode.Should().Be("Shoot.NoControl");
		outcome.Message.Should().Contain("http://127.0.0.1:5442/").And.Contain("^Palette$").And.Contain("palette-menu")
			.And.Contain("browser.preview.openStates");
	}

	private static Shot Open(string file, string theme, string palette, int width, string state, string control) =>
		new("/", theme, palette, file, width, state, control, Opens: true);
}
