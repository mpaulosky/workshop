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
	[InlineData("http://127.0.0.1:5442/_framework/dotnet-browser-tools/hot-reload-settings.json?v=3")]
	public void AnswerFor_HotReloadSettings_IsAnEmpty404(string request)
	{
		// Arrange

		// Act
		CameraAnswer? answer = DevelopmentRequests.AnswerFor(new Uri(request));

		// Assert
		answer.Should().Be(new CameraAnswer(404, string.Empty));
	}

	[Theory]
	[InlineData("http://127.0.0.1:5442/")]
	[InlineData("http://127.0.0.1:5442/_framework/blazor.web.js")]
	[InlineData("http://127.0.0.1:5442/_framework/dotnet-browser-tools/other.json")]
	[InlineData("http://127.0.0.1:5442/hot-reload-settings.json")]
	public void AnswerFor_TheAppsOwnRequest_IsNone(string request)
	{
		// Arrange

		// Act
		CameraAnswer? answer = DevelopmentRequests.AnswerFor(new Uri(request));

		// Assert
		answer.Should().BeNull();
	}

	[Fact]
	public void Routes_HotReloadSettings_IsTrue()
	{
		// Arrange

		// Act
		bool routed = DevelopmentRequests.Routes(
			new Uri("http://127.0.0.1:5442/_framework/dotnet-browser-tools/hot-reload-settings.json"));

		// Assert
		routed.Should().BeTrue();
	}

	[Fact]
	public void Routes_TheAppsOwnRequest_IsFalse()
	{
		// Arrange

		// Act
		bool routed = DevelopmentRequests.Routes(new Uri("http://127.0.0.1:5442/_framework/blazor.web.js"));

		// Assert
		routed.Should().BeFalse();
	}

	[Fact]
	public async Task HandleAsync_HotReloadSettings_FulfilsWithTheAnswer()
	{
		// Arrange
		FakeRoute route = new("http://127.0.0.1:5442/_framework/dotnet-browser-tools/hot-reload-settings.json");

		// Act
		await DevelopmentRequests.HandleAsync(route);

		// Assert
		route.Fulfilled.Should().Be(new CameraAnswer(404, string.Empty));
		route.Continued.Should().BeFalse();
	}

	[Fact]
	public async Task HandleAsync_TheAppsOwnRequest_Continues()
	{
		// Arrange
		FakeRoute route = new("http://127.0.0.1:5442/_framework/blazor.web.js");

		// Act
		await DevelopmentRequests.HandleAsync(route);

		// Assert
		route.Continued.Should().BeTrue();
		route.Fulfilled.Should().BeNull();
	}

	private sealed class FakeRoute(string url) : ICameraRoute
	{
		public Uri Url { get; } = new(url);

		public CameraAnswer? Fulfilled { get; private set; }

		public bool Continued { get; private set; }

		public Task FulfillAsync(CameraAnswer answer)
		{
			Fulfilled = answer;
			return Task.CompletedTask;
		}

		public Task ContinueAsync()
		{
			Continued = true;
			return Task.CompletedTask;
		}
	}
}
