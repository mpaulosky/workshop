// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     ShotPagesTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Config;
using Workshop.Gates;
using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class ShotPagesTests
{
	private static readonly PreviewSettings s_preview = new(
		"preview/UI.Preview", "src/UI/", "src/UI/Components/Features/", ["/admin/users"]);

	private static readonly Dictionary<string, string> s_files = new(StringComparer.Ordinal)
	{
		["src/UI/Components/Features/Users/UsersPage.razor"] = "@page \"/admin/users\"\n@page \"/users\"\n\n<h1>Users</h1>\n",
		["src/UI/Components/Features/Users/UserPage.razor"] = "@page \"/admin/users/{Id}\"\n<h1>User</h1>\n",
		["src/UI/Components/Shared/Card.razor"] = "<div>@ChildContent</div>\n",
		["src/UI/Styles/app.tailwind.css"] = "@import \"tailwindcss\";\n",
		["src/Domain/Constants/ApplicationConstants.cs"] = "namespace Domain.Constants;\n",
		["tests/UI.Tests.Unit/Pages/Fake.razor"] = "@page \"/fake\"\n",
		["src/UI/Components/Features/Roles/RolesPage.razor"] = "@page \"/admin/roles\"\n<RoleList @rendermode=\"InteractiveServer\"/>\n",
		["src/UI/Components/Features/Roles/RoleList.razor"] = "<ul><RoleRow></RoleRow></ul>\n",
		["src/UI/Components/Features/Roles/RoleRow.razor"] = "<li/>\n",
		["src/UI/Components/Features/Roles/RoleDetailPage.razor"] = "@page \"/admin/roles/{Id}\"\n<RoleEditor />\n",
		["src/UI/Components/Features/Roles/RoleEditor.razor"] = "<form></form>\n",
		["src/UI/Components/Layout/MainLayout.razor"] = "<NavMenu/>\n@Body\n",
		["src/UI/Components/Layout/NavMenu.razor"] = "<nav></nav>\n",
		["src/UI/Components/Features/Home/HomePage.razor"] = "@page \"/\"\n<NavMenuHint />\n",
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
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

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
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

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
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

		// Assert
		pages.Routes.Should().BeEmpty();
		pages.Skipped.Should().BeEmpty();
	}

	[Theory]
	[InlineData("src/UI/Components/Features/Roles/RoleList.razor")]
	[InlineData("src/UI/Components/Features/Roles/RoleList.razor.cs")]
	[InlineData("src/UI/Components/Features/Roles/RoleList.razor.css")]
	[InlineData("src/UI/Components/Features/Roles/RoleRow.razor")]
	public void Find_ChangedComponent_ReturnsThePagesThatHostIt(string path)
	{
		// Arrange
		ChangedFile[] changed = [new("M", path)];

		// Act
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

		// Assert
		pages.Routes.Should().Equal("/admin/roles");
	}

	[Fact]
	public void Find_ComponentHostedOnlyByAPageWithParameters_SkipsThatRoute()
	{
		// Arrange
		ChangedFile[] changed = [new("M", "src/UI/Components/Features/Roles/RoleEditor.razor")];

		// Act
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

		// Assert
		pages.Routes.Should().BeEmpty();
		pages.Skipped.Should().Equal("/admin/roles/{Id}");
	}

	// The layout uses NavMenu; HomePage's NavMenuHint only starts with the same letters.
	[Fact]
	public void Find_ComponentHostedByNoPage_ReturnsTheHomePage()
	{
		// Arrange
		ChangedFile[] changed = [new("M", "src/UI/Components/Layout/NavMenu.razor")];

		// Act
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

		// Assert
		pages.Routes.Should().Equal("/");
		pages.Skipped.Should().BeEmpty();
	}

	// A slice's handlers and messages are plain C#, but the slice's pages show what they say.
	[Fact]
	public void Find_ChangedSliceCodeThatIsNoComponent_ReturnsTheSlicesPages()
	{
		// Arrange
		ChangedFile[] changed = [new("M", "src/UI/Components/Features/Users/RoleChangeErrors.cs")];

		// Act
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

		// Assert
		pages.Routes.Should().Equal("/admin/users", "/users");
		pages.Skipped.Should().Equal("/admin/users/{Id}");
	}

	[Fact]
	public void Find_ChangedCodeOfASliceWithNoPage_ReturnsTheHomePage()
	{
		// Arrange
		ChangedFile[] changed = [new("M", "src/UI/Components/Features/Themes/ThemeCookie.cs")];

		// Act
		ShotPages pages = ShotPages.Find(s_preview, changed, s_files.Keys, Read);

		// Assert
		pages.Routes.Should().Equal("/");
	}

	private static readonly PreviewSettings s_otherPreview = new("preview/Web.Preview", "src/Web/", FeaturesFolder: null);

	private static readonly Dictionary<string, string> s_otherFiles = new(StringComparer.Ordinal)
	{
		["src/Web/Pages/Articles.razor"] = "@page \"/articles\"\n<h1>Articles</h1>\n",
		["src/Web/Pages/Index.razor"] = "@page \"/\"\n",
		["src/UI/Components/Features/Users/UsersPage.razor"] = "@page \"/admin/users\"\n",
	};

	// Another repository keeps its pages elsewhere: a page outside its pages folder isn't one of its pages.
	[Fact]
	public void Find_OtherPagesFolder_FindsItsPagesOnly()
	{
		// Arrange
		ChangedFile[] changed =
		[
			new("M", "src/Web/Pages/Articles.razor"),
			new("M", "src/UI/Components/Features/Users/UsersPage.razor"),
		];

		// Act
		ShotPages pages = ShotPages.Find(s_otherPreview, changed, s_otherFiles.Keys, s_otherFiles.GetValueOrDefault);

		// Assert
		pages.Routes.Should().Equal("/articles");
	}

	// Without feature folders, a changed file that isn't a component can't be traced to a page.
	[Fact]
	public void Find_NoFeaturesFolderAndNoComponentChanged_ReturnsTheHomePage()
	{
		// Arrange
		ChangedFile[] changed = [new("M", "src/Web/Services/ArticleService.cs")];

		// Act
		ShotPages pages = ShotPages.Find(s_otherPreview, changed, s_otherFiles.Keys, s_otherFiles.GetValueOrDefault);

		// Assert
		pages.Routes.Should().Equal("/");
	}

	private static string? Read(string path)
	{
		return s_files.GetValueOrDefault(path);
	}
}
