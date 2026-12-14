// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     DevelopmentRequestsTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using Workshop.Shots;

namespace Workshop.Tests.Unit.Shots;

public sealed class DevelopmentRequestsTests
{
	// The .NET 11 SDK's Blazor hot-reload module fetches this in Development, and the browser never finishes it, so a
	// page that loads the module never reaches network idle (#138).
	[Theory]
	[InlineData("http://127.0.0.1:5442/_framework/dotnet-browser-tools/hot-reload-settings.json")]
	[InlineData("http://127.0.0.1:5442/app/_framework/dotnet-browser-tools/hot-reload-settings.json")]
	public void IsAnsweredByTheCamera_HotReloadSettings_IsTrue(string request)
	{
		// Arrange

		// Act
		bool answered = DevelopmentRequests.IsAnsweredByTheCamera(new Uri(request));

		// Assert
		answered.Should().BeTrue();
	}

	[Theory]
	[InlineData("http://127.0.0.1:5442/")]
	[InlineData("http://127.0.0.1:5442/_framework/blazor.web.js")]
	[InlineData("http://127.0.0.1:5442/_framework/dotnet-browser-tools/other.json")]
	[InlineData("http://127.0.0.1:5442/hot-reload-settings.json")]
	public void IsAnsweredByTheCamera_TheAppsOwnRequest_IsFalse(string request)
	{
		// Arrange

		// Act
		bool answered = DevelopmentRequests.IsAnsweredByTheCamera(new Uri(request));

		// Assert
		answered.Should().BeFalse();
	}
}
