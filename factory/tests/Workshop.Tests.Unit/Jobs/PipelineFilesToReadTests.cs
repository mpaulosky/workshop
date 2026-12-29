// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     PipelineFilesToReadTests.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop.Tests.Unit
// =============================================

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Workshop.Config;
using Workshop.Gates;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Tests.Unit.Gates;

namespace Workshop.Tests.Unit.Jobs;

/// The list of files some agents read in full, as job.cs files hands it over.
public sealed class PipelineFilesToReadTests : IDisposable
{
	private const string UnverifiedMessage = "The gate couldn't reach GitHub.";
	private const string MismatchMessage = "The local origin/main is missing.";

	private readonly TempDirectory _folder = new();
	private readonly string _root;
	private readonly string _outside;
	private FixedOrigin? _origin;

	public PipelineFilesToReadTests()
	{
		// The repository is a folder below the temporary one, so a link can lead out of it to a folder the test removes.
		_root = Path.Combine(_folder.Path, "repository");
		_outside = Path.Combine(_folder.Path, "outside");
		Directory.CreateDirectory(_root);
		Directory.CreateDirectory(_outside);
	}

	public void Dispose()
	{
		_folder.Dispose();
	}

	[Theory]
	[InlineData(null, "as it is")]
	[InlineData("null", "as it is")]
	[InlineData("[]", "as it is")]
	[InlineData("""["docs/a.md"]""", "as it is", "docs/a.md")]
	[InlineData("""[" b.md ", "a.md", "a.md"]""", "as it is", " b.md ", "a.md", "a.md")]
	[InlineData("""["b.md", "a.md"]""", "with CRLF endings", "b.md", "a.md")]
	[InlineData("""["b.md", "a.md"]""", "with a byte order mark", "b.md", "a.md")]
	public async Task ListFilesToReadAsync_ConfigIsGitHubs_GivesItsList(
		string? files, string checkedOut, params string[] expected)
	{
		// Arrange
		string text = GitHubsConfig.With(files);
		byte[] onGitHub = Encoding.UTF8.GetBytes(checkedOut == "with a byte order mark" ? "\uFEFF" + text : text);
		byte[] onDisk = checkedOut == "with CRLF endings"
			? Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n", StringComparison.Ordinal))
			: onGitHub;
		await GitHubsConfig.WriteAsync(_root, onDisk);
		Pipeline pipeline = PipelineOver(_root, GitHubsConfig.Origin(onGitHub));

		// Act
		Outcome<IReadOnlyList<string>> outcome =
			await pipeline.ListFilesToReadAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().Equal(expected);
		OriginWasAskedOnceAbout(_root);
	}

	[Theory]
	[InlineData("an entry added")]
	[InlineData("another setting changed")]
	[InlineData("a space added at the end")]
	[InlineData("no config on GitHub")]
	[InlineData("only a config.json at the root on GitHub")]
	[InlineData("nothing")]
	[InlineData("an empty file")]
	[InlineData("a folder")]
	[InlineData("a link to a file with GitHub's bytes")]
	[InlineData("a named pipe")]
	[InlineData("a file its user may not read")]
	public async Task ListFilesToReadAsync_ConfigIsNotGitHubs_GivesNoList(string what)
	{
		// Arrange
		string text = GitHubsConfig.With("""["a.md"]""");
		byte[] onGitHub = Encoding.UTF8.GetBytes(text);
		FixedOrigin origin = what switch
		{
			"no config on GitHub" => FixedOrigin.At("c0"),
			"only a config.json at the root on GitHub" => GitHubsConfig.Origin(onGitHub, "config.json"),
			_ => GitHubsConfig.Origin(onGitHub),
		};
		string onDisk = what switch
		{
			"an entry added" => GitHubsConfig.With("""["a.md", "planted.md"]"""),
			"another setting changed" => text.Replace("\"concurrency\": 1", "\"concurrency\": 2", StringComparison.Ordinal),
			"a space added at the end" => text + " ",
			_ => text,
		};
		await GitHubsConfig.WriteAsync(_root, Encoding.UTF8.GetBytes(onDisk));
		await ReplaceConfigAsync(what);
		Pipeline pipeline = PipelineOver(_root, origin);

		// Act
		Outcome<IReadOnlyList<string>> outcome = await await PlantedFiles.WithinPipeWaitAsync(
			() => pipeline.ListFilesToReadAsync(TestContext.Current.CancellationToken));

		// Assert
		outcome.ErrorCode.Should().Be("Files.ConfigNotGitHubs");
		outcome.Value.Should().BeNull();
		OriginWasAskedOnceAbout(_root);
	}

	[Theory]
	[InlineData("Gate.OriginMismatch", MismatchMessage)]
	[InlineData("Gate.OriginUnverified", UnverifiedMessage)]
	[InlineData("Gate.OriginUnverified", null)]
	public async Task ListFilesToReadAsync_MainCantBeVerified_GivesNoList(string code, string? message)
	{
		// Arrange
		await GitHubsConfig.WriteAsync(_root, Encoding.UTF8.GetBytes(GitHubsConfig.With("""["a.md"]""")));
		Pipeline pipeline = PipelineOver(
			_root, message is null ? null : new FixedOrigin(Outcome<OriginMain>.Fail(code, message)));

		// Act
		Outcome<IReadOnlyList<string>> outcome =
			await pipeline.ListFilesToReadAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be(code);
		outcome.Message.Should().NotBeNullOrWhiteSpace();
		if (message is not null)
		{
			outcome.Message.Should().Be(message, "the check's own message says why");
			OriginWasAskedOnceAbout(_root);
		}

		outcome.Value.Should().BeNull();
	}

	[Theory]
	[InlineData("a list with a bad entry")]
	[InlineData("a text in the list's place")]
	[InlineData("not JSON")]
	[InlineData("another setting that is refused")]
	public async Task ListFilesToReadAsync_ConfigTheLoadRefuses_GivesNoList(string what)
	{
		// Arrange
		string text = what switch
		{
			"a list with a bad entry" => GitHubsConfig.With("""["a.md", "../b.md"]"""),
			"a text in the list's place" => GitHubsConfig.With("\"a.md\""),
			"not JSON" => "readInFull: a.md\n",
			_ => GitHubsConfig.With("""["a.md"]""")
				.Replace("\"concurrency\": 1", "\"concurrency\": 0", StringComparison.Ordinal),
		};
		Pipeline pipeline = await PipelineWithAsync(text);

		// Act
		Outcome<IReadOnlyList<string>> outcome =
			await pipeline.ListFilesToReadAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().Be("Config.Invalid");
		outcome.Value.Should().BeNull();
		OriginWasAskedOnceAbout(_root);
	}

	// A plain file stands wherever a check that judges too little would look, so only the link can refuse the entry.
	[Theory]
	[InlineData("a link to a file", "out.md")]
	[InlineData("a linked folder", "docs/a.md")]
	[InlineData("a linked folder two levels up", "docs/sub/a.md")]
	[InlineData("a link to a second link", "out.md")]
	[InlineData("a relative target through a linked folder and up", "out.md")]
	[InlineData("a link to the sibling folder", "out.md")]
	[InlineData("a link to nothing", "out.md")]
	[InlineData("two links that name each other", "a.md")]
	[InlineData("a link to a name that isn't UTF-8", "out.md")]
	[InlineData("a folder that can't be searched", "locked/a.md")]
	[InlineData("the second entry", "out.md")]
	[InlineData("a link at out.md", " out.md ")]
	[InlineData("a link at docs/out.md", @"docs\out.md")]
	[InlineData("only a link at ' out.md '", " out.md ")]
	[InlineData(@"only a link at 'docs\out.md'", @"docs\out.md")]
	[InlineData("only a link at 'docs/out.md'", @" docs\out.md ")]
	[InlineData(@"only a link at 'docs\out.md'", @" docs\out.md ")]
	[InlineData(@"only a link at ' docs\out.md '", @" docs\out.md ")]
	[InlineData("only a link at ' docs/out.md '", @" docs\out.md ")]
	public async Task ListFilesToReadAsync_EntryALinkLeadsOutside_IsRefused(string what, string entry)
	{
		// Arrange
		ArgumentNullException.ThrowIfNull(entry);
		string[] entries = what == "the second entry" ? ["a.md", entry] : [entry];
		Pipeline pipeline = await PipelineWithAsync(GitHubsConfig.Listing(entries));
		try
		{
			await LeadOutsideAsync(what, entry);

			// Act
			Outcome<IReadOnlyList<string>> outcome =
				await pipeline.ListFilesToReadAsync(TestContext.Current.CancellationToken);

			// Assert
			outcome.ErrorCode.Should().Be("Files.LeadsOutside");
			outcome.Message.Should().Contain(entry);
			outcome.Value.Should().BeNull();
			OriginWasAskedOnceAbout(_root);
		}
		finally
		{
			Unlock();
			await AwkwardFileNames.RemoveNotUtf8Async(_root);
		}
	}

	[Theory]
	[InlineData("a link by its full path", "in.md")]
	[InlineData("a link by a relative path", "docs/in.md")]
	[InlineData("a linked folder", "linked/a.md")]
	[InlineData("a link to a link outside that leads back", "in.md")]
	[InlineData("nothing", "gone.md")]
	[InlineData("no folder", "gone/a.md")]
	[InlineData("a repository reached through a link", "a.md")]
	public async Task ListFilesToReadAsync_NoLinkLeadsOutside_GivesTheEntryAsWritten(string what, string entry)
	{
		// Arrange
		string plain = await WriteFileAsync(_root, "a.md");
		string root = _root;
		switch (what)
		{
			case "a link by its full path":
				Link("in.md", plain);
				break;
			case "a link by a relative path":
				Link("docs/in.md", "../a.md");
				break;
			case "a linked folder":
				await WriteFileAsync(_root, "docs/a.md");
				Link("linked", "docs");
				break;
			case "a link to a link outside that leads back":
				string back = Path.Combine(_outside, "back.md");
				File.CreateSymbolicLink(back, plain);
				Link("in.md", back);
				break;
			case "a repository reached through a link":
				root = Path.Combine(_folder.Path, "reached");
				Directory.CreateSymbolicLink(root, _root);
				break;
		}

		byte[] config = Encoding.UTF8.GetBytes(GitHubsConfig.Listing(entry));
		await GitHubsConfig.WriteAsync(_root, config);
		Pipeline pipeline = PipelineOver(root, GitHubsConfig.Origin(config));

		// Act
		Outcome<IReadOnlyList<string>> outcome =
			await pipeline.ListFilesToReadAsync(TestContext.Current.CancellationToken);

		// Assert
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().Equal(entry);
		OriginWasAskedOnceAbout(root);
	}

	[Fact]
	public async Task ListFilesToReadAsync_ConfigReplacedAfterTheComparison_GivesTheComparedList()
	{
		// Arrange
		Pipeline pipeline = await PipelineWithAsync(GitHubsConfig.With("""["a.md"]"""));
		string path = Path.Combine(_root, "factory", "config.json");
		string planted = GitHubsConfig.With("""["planted.md"]""");

		// Act
		Outcome<IReadOnlyList<string>> outcome = await pipeline.ListFilesToReadAsync(
			() => File.WriteAllText(path, planted), TestContext.Current.CancellationToken);

		// Assert
		(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).Should().Be(planted);
		outcome.ErrorCode.Should().BeNull();
		outcome.Value.Should().Equal("a.md");
		OriginWasAskedOnceAbout(_root);
	}

	// Its own settings list a file no config on disk does, so a list that comes from them shows.
	private Pipeline PipelineOver(string root, FixedOrigin? origin)
	{
		_origin = origin;
		WorkshopConfig own = new(
			1, 3,
			new WorkshopLabels("workshop", "workshop:in-progress", "workshop:needs-info", "workshop:needs-human"), [], [],
			new ReviewRouting(
				new CodeReviewModels("haiku", "sonnet", "sonnet"), "opus", "sonnet", "haiku", new SpecRouting("opus", [])),
			new BrowserSettings(5100, 10, ["blue"]),
			ReadInFull: ["planted.md"]);
		return new Pipeline(
			new JobFolders(root), own, Substitute.For<IIssueTracker>(), Substitute.For<IPullRequests>(),
			new FixedTime(FixedTime.Noon), origin: origin);
	}

	// GitHub's main was asked for once, about the main checkout at this root and with the caller's own token.
	private void OriginWasAskedOnceAbout(string root)
	{
		_origin!.Calls.Should().Equal((root, TestContext.Current.CancellationToken));
	}

	// A pipeline whose config on disk holds this text, which is GitHub's.
	private async Task<Pipeline> PipelineWithAsync(string text)
	{
		byte[] config = Encoding.UTF8.GetBytes(text);
		await GitHubsConfig.WriteAsync(_root, config);
		return PipelineOver(_root, GitHubsConfig.Origin(config));
	}

	private async Task ReplaceConfigAsync(string what)
	{
		string path = Path.Combine(_root, "factory", "config.json");
		switch (what)
		{
			case "nothing":
				File.Delete(path);
				break;
			case "an empty file":
				await File.WriteAllBytesAsync(path, [], TestContext.Current.CancellationToken);
				break;
			case "a folder":
				File.Delete(path);
				Directory.CreateDirectory(path);
				break;
			case "a link to a file with GitHub's bytes":
				Assert.SkipWhen(OperatingSystem.IsWindows(), "Making a link needs a privilege on Windows.");
				string moved = Path.Combine(_folder.Path, "moved.json");
				File.Move(path, moved);
				File.CreateSymbolicLink(path, moved);
				break;
			case "a named pipe":
				File.Delete(path);
				await PlantedFiles.PipeAsync(path);
				break;
			case "a file its user may not read":
				SkipWhereEveryFileOpens();
				if (!OperatingSystem.IsWindows())
				{
					File.SetUnixFileMode(path, UnixFileMode.None);
				}

				break;
		}
	}

	private async Task LeadOutsideAsync(string what, string entry)
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows lacks such a name or mode, or the right to link.");
		string secret = await WriteFileAsync(_outside, "a.md");
		switch (what)
		{
			case "a linked folder":
				Link("docs", _outside);
				break;
			case "a linked folder two levels up":
				await WriteFileAsync(_outside, "sub/a.md");
				Link("docs", _outside);
				break;
			case "a link to a second link":
				Link("between.md", secret);
				Link("out.md", Path.Combine(_root, "between.md"));
				break;
			case "a relative target through a linked folder and up":
				await WriteFileAsync(_root, "a.md");
				await WriteFileAsync(_outside, "deep/b.md");
				Link("jump", Path.Combine(_outside, "deep"));
				Link("out.md", "jump/../a.md");
				break;
			case "a link to the sibling folder":
				Link("out.md", await WriteFileAsync(_root + "-other", "a.md"));
				break;
			case "a link to nothing":
				Link("out.md", Path.Combine(_outside, "gone.md"));
				break;
			case "two links that name each other":
				Link("a.md", "b.md");
				Link("b.md", "a.md");
				break;
			case "a link to a name that isn't UTF-8":
				await LinkThroughAnOddNameAsync("out.md", secret);
				break;
			case "a folder that can't be searched":
				SkipWhereEveryFileOpens();
				await WriteFileAsync(_root, entry);
				if (!OperatingSystem.IsWindows())
				{
					File.SetUnixFileMode(
						Path.Combine(_root, "locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
				}

				break;
			case "the second entry":
				await WriteFileAsync(_root, "a.md");
				Link("out.md", secret);
				break;
			case string only when only.StartsWith("only a link at ", StringComparison.Ordinal):
				string at = only.Split('\'')[1];
				string[] forms = [entry, entry.Trim(), entry.Replace('\\', '/'), entry.Trim().Replace('\\', '/')];
				forms.Should().Contain(at, "the link stands at one of the entry's own forms");
				foreach (string form in forms.Distinct().Where(form => form != at))
				{
					await WriteFileAsync(_root, form);
				}

				Link(at, secret);
				break;
			default:
				Link(what == "a link to a file" ? entry : what["a link at ".Length..], secret);
				break;
		}
	}

	// Puts a link in the repository, its target as it's given.
	private void Link(string at, string target)
	{
		string path = Path.Combine(_root, at);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.CreateSymbolicLink(path, target);
	}

	// A link to a second one, in the repository under a name that isn't UTF-8, which leads to the target. .NET can't
	// make that name, so a shell does.
	private async Task LinkThroughAnOddNameAsync(string at, string target)
	{
		CommandResult made = await new ProcessCommandRunner("sh").RunAsync(
			[
				"-c", "odd=\"$0/li$(printf '\\377')b.md\"; ln -s \"$2\" \"$odd\" && ln -s \"$odd\" \"$0/$1\"",
				_root, at, target,
			],
			TestContext.Current.CancellationToken);
		Assert.SkipUnless(made.ExitCode == 0, "This file system refuses a name that isn't UTF-8.");
	}

	private static async Task<string> WriteFileAsync(string folder, string name)
	{
		string path = Path.Combine(folder, name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		await File.WriteAllTextAsync(path, "text\n", TestContext.Current.CancellationToken);
		return path;
	}

	private static void SkipWhereEveryFileOpens()
	{
		Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such mode.");
		Assert.SkipWhen(Environment.IsPrivilegedProcess, "Root reads a file without the permission too.");
	}

	// The folder can only be removed once its user may search it again.
	private void Unlock()
	{
		string locked = Path.Combine(_root, "locked");
		if (!OperatingSystem.IsWindows() && Directory.Exists(locked))
		{
			File.SetUnixFileMode(
				locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
		}
	}
}

/// A factory/config.json as GitHub's main holds it.
internal static class GitHubsConfig
{
	/// The text of a valid config that lists these files.
	public static string Listing(params string[] files)
	{
		IEnumerable<string> entries = files.Select(file => $"\"{JsonEncodedText.Encode(file)}\"");
		return With($"[{string.Join(", ", entries)}]");
	}

	/// The text of a valid config with this JSON as its readInFull, which is left out without one.
	public static string With(string? readInFull)
	{
		string setting = readInFull is null ? "" : $",\n\t\"readInFull\": {readInFull}";
		return $$"""
			{
				"concurrency": 1,
				"maxBuildRounds": 3,
				"labels": {
					"queue": "workshop",
					"inProgress": "workshop:in-progress",
					"needsInfo": "workshop:needs-info",
					"needsHuman": "workshop:needs-human"
				},
				"protectedPaths": [],
				"humanPaths": [],
				"routing": {
					"code": { "low": "haiku", "medium": "sonnet", "high": "sonnet" },
					"security": "opus",
					"ux": "sonnet",
					"ui": "haiku",
					"spec": { "default": "opus", "overrides": [] }
				},
				"browser": { "portBase": 5100, "portStride": 10, "palettes": [ "blue" ] }{{setting}}
			}

			""".ReplaceLineEndings("\n");
	}

	/// Writes these bytes as the config of the main checkout at this root.
	public static async Task WriteAsync(string root, byte[] content)
	{
		string folder = Path.Combine(root, "factory");
		Directory.CreateDirectory(folder);
		await File.WriteAllBytesAsync(
			Path.Combine(folder, "config.json"), content, TestContext.Current.CancellationToken);
	}

	/// An origin whose main holds these bytes at this path, under the id git gives them.
	public static FixedOrigin Origin(byte[] content, string path = "factory/config.json")
	{
#pragma warning disable CA5350 // git names a blob by its SHA-1.
		string id = Convert.ToHexStringLower(
			SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]));
#pragma warning restore CA5350
		return FixedOrigin.At("c0", new Dictionary<string, string> { [path] = id });
	}
}
