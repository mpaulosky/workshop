using Workshop.Gates;
using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class ShotPagesTests
{
	private static readonly Dictionary<string, string> s_files = new(StringComparer.Ordinal)
	{
		["src/UI/Components/Features/Users/UsersPage.razor"] = "@page \"/admin/users\"\n@page \"/users\"\n\n<h1>Users</h1>\n",
		["src/UI/Components/Features/Users/UserPage.razor"] = "@page \"/admin/users/{Id}\"\n<h1>User</h1>\n",
		["src/UI/Components/Shared/Card.razor"] = "<div>@ChildContent</div>\n",
		["src/UI/Styles/app.tailwind.css"] = "@import \"tailwindcss\";\n",
		["src/Domain/Constants/ApplicationConstants.cs"] = "namespace Domain.Constants;\n",
		["tests/UI.Tests.Unit/Pages/Fake.razor"] = "@page \"/fake\"\n",
	};

	[Fact]
	public void Find_ChangedPages_ReturnsEachRouteAndSkipsThoseWithParameters()
	{
		// Arrange
		ChangedFile[] changed =
		[
			new("M", "src/UI/Components/Features/Users/UsersPage.razor"),
			new("A", "src/UI/Components/Features/Users/UserPage.razor"),
			new("M", "src/UI/Components/Shared/Card.razor"),
		];

		// Act
		ShotPages pages = ShotPages.Find(changed, Read);

		// Assert
		pages.Routes.Should().Equal("/admin/users", "/users");
		pages.Skipped.Should().Equal("/admin/users/{Id}");
	}

	[Fact]
	public void Find_UiChangedButNoPage_ReturnsTheHomePage()
	{
		// Arrange
		ChangedFile[] changed =
		[
			new("M", "src/UI/Components/Shared/Card.razor"),
			new("M", "src/UI/Styles/app.tailwind.css"),
		];

		// Act
		ShotPages pages = ShotPages.Find(changed, Read);

		// Assert
		pages.Routes.Should().Equal("/");
	}

	[Fact]
	public void Find_NoUiChange_ReturnsNoRoutes()
	{
		// Arrange
		ChangedFile[] changed =
		[
			new("M", "src/Domain/Constants/ApplicationConstants.cs"),
			new("A", "tests/UI.Tests.Unit/Pages/Fake.razor"),
			new("D", "src/UI/Components/Features/Home/HomePage.razor"),
		];

		// Act
		ShotPages pages = ShotPages.Find(changed, Read);

		// Assert
		pages.Routes.Should().BeEmpty();
		pages.Skipped.Should().BeEmpty();
	}

	private static string? Read(string path)
	{
		return s_files.GetValueOrDefault(path);
	}
}
