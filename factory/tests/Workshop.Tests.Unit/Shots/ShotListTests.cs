// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotListTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class ShotListTests
{
	// A page's narrow layout is where it breaks, and a shot after a click can show it scrolled, so each page is also shot
	// narrow as it loads.
	[Fact]
	public void For_RoutesAndPalettes_ShootsEachRouteWideAndNarrowInBothThemesAndEveryPalette()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/", "/profile"], ["blue", "rose"], alertRoutes: ["/admin/users"]);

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

	// Each alert only shows after a click, and its row has broken on a narrow screen before. The clicks can change the preview's
	// made-up Roles, so every page is shot as it loads first.
	[Fact]
	public void For_UsersPage_AlsoShootsBothRoleChangeAlertsWideAndNarrowAfterEveryPage()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/admin/users", "/"], ["blue"], alertRoutes: ["/admin/users"]);

		// Assert
		shots.Should().Equal(
			new Shot("/admin/users", "light", "blue", "admin-users-light-blue.png"),
			new Shot("/admin/users", "light", "blue", "admin-users-narrow-light-blue.png", 390),
			new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"),
			new Shot("/admin/users", "dark", "blue", "admin-users-narrow-dark-blue.png", 390),
			new Shot("/", "light", "blue", "home-light-blue.png"),
			new Shot("/", "light", "blue", "home-narrow-light-blue.png", 390),
			new Shot("/", "dark", "blue", "home-dark-blue.png"),
			new Shot("/", "dark", "blue", "home-narrow-dark-blue.png", 390),
			new Shot("/admin/users", "light", "blue", "admin-users-change-failed-light-blue.png", 1280, "change-failed"),
			new Shot("/admin/users", "light", "blue", "admin-users-change-failed-narrow-light-blue.png", 390, "change-failed"),
			new Shot("/admin/users", "dark", "blue", "admin-users-change-failed-dark-blue.png", 1280, "change-failed"),
			new Shot("/admin/users", "dark", "blue", "admin-users-change-failed-narrow-dark-blue.png", 390, "change-failed"),
			new Shot("/admin/users", "light", "blue", "admin-users-reload-failed-light-blue.png", 1280, "reload-failed"),
			new Shot("/admin/users", "light", "blue", "admin-users-reload-failed-narrow-light-blue.png", 390, "reload-failed"),
			new Shot("/admin/users", "dark", "blue", "admin-users-reload-failed-dark-blue.png", 1280, "reload-failed"),
			new Shot("/admin/users", "dark", "blue", "admin-users-reload-failed-narrow-dark-blue.png", 390, "reload-failed"));
	}

	// Only the pages the repository names have alerts to click through to.
	[Fact]
	public void For_NoAlertRoutes_ShootsEachPageAsItLoadsOnly()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/admin/users"], ["blue"], alertRoutes: []);

		// Assert
		shots.Should().Equal(
			new Shot("/admin/users", "light", "blue", "admin-users-light-blue.png"),
			new Shot("/admin/users", "light", "blue", "admin-users-narrow-light-blue.png", 390),
			new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"),
			new Shot("/admin/users", "dark", "blue", "admin-users-narrow-dark-blue.png", 390));
	}

}
