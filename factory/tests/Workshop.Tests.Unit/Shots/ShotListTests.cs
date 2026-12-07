using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class ShotListTests
{
	[Fact]
	public void For_RoutesAndPalettes_ShootsEachRouteInBothThemesAndEveryPalette()
	{
		// Arrange

		// Act
		IReadOnlyList<Shot> shots = ShotList.For(["/", "/admin/users"], ["blue", "rose"]);

		// Assert
		shots.Should().Equal(
			new Shot("/", "light", "blue", "home-light-blue.png"),
			new Shot("/", "light", "rose", "home-light-rose.png"),
			new Shot("/", "dark", "blue", "home-dark-blue.png"),
			new Shot("/", "dark", "rose", "home-dark-rose.png"),
			new Shot("/admin/users", "light", "blue", "admin-users-light-blue.png"),
			new Shot("/admin/users", "light", "rose", "admin-users-light-rose.png"),
			new Shot("/admin/users", "dark", "blue", "admin-users-dark-blue.png"),
			new Shot("/admin/users", "dark", "rose", "admin-users-dark-rose.png"));
	}
}
