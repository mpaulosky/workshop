// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     Gate.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using Workshop.Cleanup;
using Workshop.Config;
using Workshop.Issues;
using Workshop.Jobs;
using Workshop.Routing;

namespace Workshop.Gates;

/// <summary>
///   Gates a job (factory/docs/workshop.md, "Gate"): reads what intake said about it and <c>main</c>'s test count, judges
///   its commits, writes the report to its folder, and pushes its branch only after a pass.
/// </summary>
/// <param name="git">Runs <c>git</c> for the baseline and the read of the branch a push goes to.</param>
/// <param name="branches">
///   Reads what a job's branch changed, which every rule judges. A <c>--merge</c> run that may record its tested tree
///   reads it once more, right before the record.
/// </param>
/// <param name="checks">
///   Runs the main checkout's <c>factory/checks.sh</c>, so a job can't weaken the checks it's held to: in the job's
///   worktree, or for a <c>--merge</c> run that may record its count, in a fresh checkout with the judged commit's
///   exact files.
/// </param>
/// <param name="protectedPaths">
///   The patterns a Workshop job may change only in the files intake's <c>protectedFiles</c> names, and the ones
///   <see cref="GateSettings.JobsMayAddFiles" /> lets it add, and only with a person's go-ahead before the
///   push, unless <paramref name="personReviewsProtected" /> is <see langword="false" />.
/// </param>
/// <param name="humanPaths">
///   The patterns whose change a person decides on, or the reviewers and the approver when
///   <paramref name="personReviewsProtected" /> is <see langword="false" />, which the report lists without failing the
///   job. These and <paramref name="protectedPaths" /> are matched as <see cref="ProtectedPaths.Touched" /> does, and
///   on a Workshop job, while the handed settings or GitHub's config have <see cref="GateSettings.JobsMayAddFiles" />
///   on, as <see cref="ProtectedPaths.StandingFor" /> does.
/// </param>
/// <param name="folders">Where the jobs and <c>main</c>'s test count are kept.</param>
/// <param name="time">The clock for the report.</param>
/// <param name="origin">
///   Checks the local <c>origin/main</c> against GitHub's <c>main</c> before a job or the baseline is judged by it,
///   and reads the root build files' blob ids there.
/// </param>
/// <param name="settings">The line limit and the code and test folders; <see cref="GateSettings.Default" /> when left out.</param>
/// <param name="uiPaths">
///   The patterns of files a person sees, which the report lists so routing adds the UX and UI reviewers; none when
///   left out.
/// </param>
/// <param name="ownedFiles">
///   The folders and files the Workshop owns here (<see cref="OwnedFiles" />), whose lines the line rule leaves to the
///   Workshop and which no Workshop job may change, even when intake lists them; none when left out.
/// </param>
/// <param name="protectedPatch">
///   Reads the id of a branch's protected changes, which a person's go-ahead must still match for a push with them to
///   go ahead; with none, every such push is held.
/// </param>
/// <param name="scripts">
///   Runs a script by its path, as the baseline runs <c>origin/main</c>'s own <c>checks.sh</c>; bash when left out.
/// </param>
/// <param name="scratchFolder">
///   Where the baseline, and a <c>--merge</c> run that may record its count, make the folder of their fresh checkout,
///   and where that run's results are copied before they're moved into the job's worktree: the person's cache folder
///   (<see cref="GateFolder.Cache" />), or a test's own. Left out or blank, every baseline count is refused with
///   <c>Gate.GitFailed</c>, and a <c>--merge</c> run's checks run in the job's worktree and record nothing: the
///   system's temporary folder, which sandboxed commands can write, is never a fallback.
/// </param>
/// <param name="trustedBuildFiles">
///   The build files above the repository a person keeps on purpose (<see cref="TrustedBuildFiles" />), which a job's
///   build may read; none when left out.
/// </param>
/// <param name="branchPush">
///   Pushes a judged commit to the job's branch in the configured repository, when the person trusts it
///   (<see cref="GitBranchPush" />); with none, every push is refused with <c>Gate.OriginUnverified</c>.
/// </param>
/// <param name="personReviewsProtected">
///   Whether a person reviews a Workshop job's protected changes before the push, as the main checkout's
///   <c>factory/config.json</c> says, never the job's own; <see langword="true" /> when left out. With
///   <see langword="false" />, a passing push isn't held and rests on no go-ahead, and the report says that no person
///   reviews (<see cref="GateReport.NoPersonReview" />). A protected file intake didn't name fails the job either
///   way, unless <see cref="GateSettings.JobsMayAddFiles" /> lets the job add it.
/// </param>
/// <param name="testedTreeFolder">
///   Where a passed <c>--merge</c> run records the files it tested and their test count (<see cref="TestedTree" />),
///   for a baseline of the same files: the person's cache folder (<see cref="GateFolder.Cache" />), or a test's own.
///   It does so only when the checks passed in a fresh checkout of the judged commit whose files' own tree id was that
///   commit's before anything ran there, the <c>checks.sh</c> that ran is GitHub's <c>main</c>'s and that commit's,
///   and the worktree is still clean at it. Left out or blank, nothing is
///   recorded or reused, no fresh checkout is made and nothing more is read for it.
/// </param>
/// <param name="gh">
///   Runs <c>gh</c>, which the Gate asks whether the issue's author can write when a job would add a protected file;
///   the person's own <c>gh</c> when left out.
/// </param>
/// <param name="trustedRepositories">
///   The repositories a person vouches for (<see cref="TrustedRepositories" />), the only ones <paramref name="gh" />
///   is asked about; the ones the person's <c>WORKSHOP_TRUSTED_REPOSITORIES</c> names when left out.
/// </param>
public sealed partial class Gate(
	ICommandRunner git,
	IBranchChanges branches,
	ICommandRunner checks,
	IReadOnlyList<string> protectedPaths,
	IReadOnlyList<string> humanPaths,
	JobFolders folders,
	TimeProvider time,
	IOriginCheck origin,
	GateSettings? settings = null,
	IReadOnlyList<string>? uiPaths = null,
	IReadOnlyList<string>? ownedFiles = null,
	IProtectedPatch? protectedPatch = null,
	ICommandRunner? scripts = null,
	string? scratchFolder = null,
	IReadOnlyList<string>? trustedBuildFiles = null,
	GitBranchPush? branchPush = null,
	bool personReviewsProtected = true,
	string? testedTreeFolder = null,
	ICommandRunner? gh = null,
	IReadOnlyList<string>? trustedRepositories = null)
{
	private readonly GateSettings _settings = settings ?? GateSettings.Default;
	private readonly IReadOnlyList<string> _owned = ownedFiles ?? [];
	private readonly IReadOnlyList<string> _trusted = trustedBuildFiles ?? [];
	private readonly ICommandRunner _gh = gh ?? new ProcessCommandRunner("gh");
	private readonly IReadOnlyList<string> _trustedRepositories = trustedRepositories
		?? TrustedRepositories.Parse(Environment.GetEnvironmentVariable(TrustedRepositories.Variable));

	private const double MinimumLineCoverage = 0.8;
	private const int TabWidth = 2;

	/// <summary>
	///   Gates a job's worktree and writes the report, <c>gate.log</c> and <c>gate.md</c> to its folder. Every rule runs
	///   even after one fails, so a builder sees everything to fix in one round. The last run's report is removed first,
	///   so none outlives a run that couldn't judge the job. Besides the checks, it judges the <c>## Fails if</c> table
	///   in the job's <c>build.md</c> (<see cref="FailsIfTable" />): a mutation no test caught fails the job, and so, on
	///   a Workshop job, does a table that leaves out a criterion its <c>spec.md</c> names a test for.
	/// </summary>
	/// <param name="issue">The job's issue number.</param>
	/// <param name="merge">Whether to run the slow tier too (<c>checks.sh --merge</c>), as before a merge.</param>
	/// <param name="push">
	///   Whether to push the judged commit to the job's own branch in the trusted repository once it passes
	///   (<see cref="GitBranchPush" />). A worktree on any other branch, or on none, keeps the pass and pushes nothing:
	///   the run's error is <c>Gate.NotJobBranch</c>.
	/// </param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <param name="head">
	///   The full commit to judge and push, the one the job's reviewers saw, or none for the worktree's own head. The
	///   worktree's head is compared with it before the checks and again after them.
	/// </param>
	/// <returns>
	///   How it went, or <c>JobFile.Unwritable</c>, with nothing written or pushed, when a folder between the repository
	///   root and the report is a link, before the checks or after them;
	///   <c>Gate.NoWorktree</c>, <c>JobFile.Unreadable</c> (its <c>intake.json</c>),
	///   <c>Gate.DirtyWorktree</c> or <c>Gate.GitFailed</c> when it couldn't judge the job; <c>Gate.HeadMoved</c> when
	///   the worktree isn't at the commit given, before any check runs; <c>Gate.OriginMismatch</c>
	///   or <c>Gate.OriginUnverified</c> when the local <c>origin/main</c> isn't GitHub's <c>main</c> or couldn't be
	///   checked against it; <c>Gate.BuildFileAbove</c> when a build in the worktree would read a file above it that no
	///   diff shows, before the checks or after them. A run that passed and pushed nothing carries why as its own
	///   error: <c>Gate.OriginUnverified</c> when no repository is trusted for the push; <c>Gate.GitFailed</c> when the
	///   judged commit can't be fetched for it; <c>Gate.PushFailed</c> when git refuses it; <c>Gate.Stopped</c> when a
	///   person stopped the job, dropped or ended since included, or stopped and resumed it under a push that rests on
	///   a go-ahead; <c>JobFile.Unreadable</c> when <c>job.json</c> can't be read right before the push; and
	///   <c>Job.NotFound</c> when it was there at the first read and is gone by then; <c>Gate.HeadMoved</c> when the
	///   worktree left the commit given while the checks ran, or its head couldn't be read after them; and
	///   <c>Gate.JobMoved</c> when another command moved the
	///   job since this one first read it, while the checks ran or later, whether or not the push rests on a go-ahead.
	///   A job both stopped and moved under a push that rested on a go-ahead is <c>Gate.Stopped</c>, never held.
	/// </returns>
	public async Task<Outcome<GateRun>> GateJobAsync(
		int issue, bool merge, bool push, CancellationToken cancellationToken, string? head = null)
	{
		JobFolder folder = folders.For(issue);
		ChecksRun? lastChecks = LastPassingChecks(folder, merge);
		// A linked gates folder is refused now, and not only once the checks have run, with the last report gone.
		Outcome<bool> writable = folder.DeleteGate();
		writable = writable.ErrorCode is null ? folder.CheckGateFolders() : writable;
		if (writable.ErrorCode is string unwritable)
		{
			return Outcome<GateRun>.Fail(unwritable, writable.Message!); // A failed outcome always has both.
		}

		if (!Directory.Exists(folder.Worktree))
		{
			return Outcome<GateRun>.Fail("Gate.NoWorktree", $"There's no worktree at {WorktreeGit.Shown(folder.Worktree)}.");
		}

		// No intake leaves the kind unknown and no surfaces flagged: the job is then held to test-first and to the snapshot
		// baselines. One that can't be read is refused, so a broken file is fixed rather than judged around.
		Outcome<Intake> intake = folder.ReadIntake();
		if (intake.ErrorCode is string intakeError && intakeError != "JobFile.Missing")
		{
			return Outcome<GateRun>.Fail(intakeError, intake.Message ?? string.Empty);
		}

		// A missing or unreadable baseline is the same as none: the job then fails with Gate.NoBaseline.
		TestBaseline? baseline = folders.ReadBaseline().Value;
		// A job.json that's missing or can't be read is held to the Gate, never the Manual Gate's laxer rule, and lets it
		// change no protected file. A manual job's person decides, so nothing it changes is listed as added.
		Outcome<Job> first = folder.ReadJob();
		Job? read = first.Value;
		bool manual = read?.Track == JobTrack.Manual;
		IReadOnlyList<string> listed = intake.Value?.ProtectedFiles ?? [];
		IReadOnlyList<string> protectedFiles = read?.TrustedProtectedFiles(listed) ?? [];
		GateJob job = new(
			issue, intake.Value?.Kind, intake.Value?.Surfaces?.Contains(Surface.Ui) == true, merge, manual, protectedFiles,
			head, MayAddFiles: _settings.JobsMayAddFiles && read is { Track: JobTrack.Workshop });
		string? intakeId = folder.IntakeFingerprint();
		Outcome<JudgedRun> judged = await JudgeAsync(
				folder.Worktree, baseline, job, lastChecks, folder.ReadBuildNotes(), folder.ReadSpec(), cancellationToken)
			.ConfigureAwait(false);
		if (judged.Value is not (GateResult result, var recordable, var configOnGitHub, var freshRunExitCode))
		{
			return Outcome<GateRun>.Fail(judged.ErrorCode ?? "Gate.Unknown", judged.Message ?? string.Empty);
		}

		// Sandboxed commands can write the config gate.cs read the setting from, so false counts only while the main
		// checkout's file is the one GitHub's main holds and says so itself. Otherwise a person reviews.
		bool personReviews = personReviewsProtected
			|| await ReadTrustedConfigAsync(configOnGitHub, cancellationToken).ConfigureAwait(false)
				is not { PersonReviewsProtected: false };

		// A Workshop job's protected changes are pushed only once a person has seen them: CI runs the branch's own
		// workflows with the repository's secrets. A go-ahead whose protected changes still match lets the push go on.
		// A repository whose config says no person reviews them holds nothing.
		bool needsPersonReview = personReviews && !manual && result.ProtectedChanged.Count > 0;
		// The go-ahead such a push rests on is the one the first read held, before the checks: a job another command
		// moved while they ran is no longer the job its person gave it on, so nothing is pushed and nothing is held,
		// whatever its go-ahead says now. When it was stopped too, the stop is the answer. A job only stopped, or one
		// whose first read held no go-ahead, is held or not by the go-ahead it has now, as one nobody moved.
		Job? movedTo = push && result.Passed && needsPersonReview && read is { GoAhead.ProtectedPatch: not null }
			&& folder.ReadJob().Value is Job now && now.MovedSince(read)
				? now
				: null;
		bool moved = movedTo is not null;
		bool held = push && result.Passed && needsPersonReview && !moved
			&& !await GoAheadCoversAsync(
				folder, result.Main, result.Head, read?.GoAheadFiles(listed, result.AddedFiles) ?? [], cancellationToken)
				.ConfigureAwait(false);
		// It's said of every passing Workshop job there, pushed or not and whatever it changed, so /workshop and the
		// approver skip a stop for a path only on the Gate's word. A manual job's person still decides its merge.
		bool noPersonReview = result.Passed && !manual && !personReviews;
		// Looked at again, as the checks, or a command a job left running, can have linked a folder since.
		writable = folder.CheckGateFolders();
		if (writable.ErrorCode is string linkedSince)
		{
			return Outcome<GateRun>.Fail(linkedSince, writable.Message!); // A failed outcome always has both.
		}

		folder.WriteGate(
			new GateReport(issue, result.Head, result.Passed, time.GetUtcNow(), result.Failures, result.HumanPaths,
				result.ProtectedChanged, folder.ReadFlakyTests(), result.UiPaths, held, result.Main, merge, intakeId,
				result.ChecksFrom, result.Tightening ?? [], noPersonReview, result.AddedFiles, freshRunExitCode),
			result.Log,
			folder.ReadChecksSummary());
		if (merge && result.Passed)
		{
			await RecordTestedTreeAsync(folder.Worktree, result, recordable, cancellationToken).ConfigureAwait(false);
		}

		GateRun run = new(
			issue, result.Head, result.Failures, result.Tests, Pushed: false, ErrorCode: null, Message: null, held,
			result.ChecksFrom, noPersonReview);
		// A push of protected changes a person reviews, when it isn't held, got through on the person's go-ahead.
		PushedJob pushing = new(
			folder, read?.Stops?.Count ?? 0, OnGoAhead: needsPersonReview,
			WasThere: first.ErrorCode != "Job.NotFound", read);
		if (held)
		{
			return Outcome<GateRun>.Ok(run);
		}

		if (movedTo is not null)
		{
			return Outcome<GateRun>.Ok(StoppedSince(movedTo, pushing.Stops, pushing.OnGoAhead)
				? run with { ErrorCode = "Gate.Stopped", Message = StoppedMessage(movedTo) }
				: run with { ErrorCode = "Gate.JobMoved", Message = MovedMessage(issue) });
		}

		// The checks ran for minutes on a worktree a job's commands can write: only the commit given is pushed, and
		// only while the worktree is still at it.
		if (push && result.Passed && head is not null
			&& await HeadLeftAsync(folder.Worktree, head, cancellationToken).ConfigureAwait(false) is string why)
		{
			return Outcome<GateRun>.Ok(run with { ErrorCode = "Gate.HeadMoved", Message = why });
		}

		return await PushIfAskedAsync(pushing, run, push, cancellationToken).ConfigureAwait(false);
	}

	// Records the files a passed merge gate tested and their count, for a baseline of the same files, whatever the push
	// does. The count is one a baseline would give only when it came from a fresh checkout with exactly the judged
	// commit's files, so there's nothing recordable from any other run: one that reused checks, whose count comes from
	// gate.log, which a job's commands can write, one with a slow test project, and one whose checks ran in the job's
	// worktree. The tree is the one the checkout's files were compared with, never read again. A baseline also runs the
	// tree's own checks.sh, so the judged commit's and the running one must both be the blob GitHub's main holds. The
	// worktree is read again last of all: it must still be clean at the judged commit. What can't be told records
	// nothing, and nothing here changes the run.
	private async Task RecordTestedTreeAsync(
		string worktree, GateResult result, RecordableRun? recordable, CancellationToken cancellationToken)
	{
		if (recordable is not (string mainsChecks, string tree))
		{
			return;
		}

		// The judged commit by its id: the worktree's HEAD can have moved while the checks ran.
		string? script = await ReadIdAsync(worktree, $"{result.Head}:{SteeringScript}", cancellationToken)
			.ConfigureAwait(false);
		if (!string.Equals(script, mainsChecks, StringComparison.OrdinalIgnoreCase)
			|| !await RunsChecksAsync(mainsChecks, cancellationToken).ConfigureAwait(false))
		{
			return;
		}

		Outcome<BranchChanges> now = await branches.ReadAsync(worktree, result.Main, cancellationToken)
			.ConfigureAwait(false);
		if (now.Value is { Clean: true } branch && branch.Head == result.Head)
		{
			TestedTree.Write(testedTreeFolder, new TestedTree(tree, result.Tests));
		}
	}

	// The main checkout's factory/config.json when it's a plain file with this blob's bytes, as they are or with LF
	// endings. With no blob from GitHub, a missing file, a link, or bytes that are no config, there's none: a person
	// reviews, and a job adds no protected file. A byte order mark at their start is skipped for reading.
	private async Task<WorkshopConfig?> ReadTrustedConfigAsync(string? blob, CancellationToken cancellationToken)
	{
		if (blob is null)
		{
			return null;
		}

		try
		{
			return await ReadCheckoutsFileAsync(ConfigFile, blob, cancellationToken).ConfigureAwait(false) is byte[] bytes
				? JsonSerializer.Deserialize(WithoutMark(bytes), WorkshopJson.Default.WorkshopConfig)
				: null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	// The files the Workshop owns by the factory/workshop.json GitHub's main holds: none when it holds no such file, and
	// null when that can't be told, so a job changes no protected file. The main checkout's file has to be that blob and
	// list them. The blob's id comes from the trees below the one GitHub names for main, each of which counts only once
	// its entries hash to its id, since sandboxed commands can write the checkout's .git too.
	private async Task<IReadOnlyList<string>?> ReadTrustedOwnedAsync(string? tree, CancellationToken cancellationToken)
	{
		if (tree is null || await ReadTreeAsync(tree, cancellationToken).ConfigureAwait(false) is not { } root)
		{
			return null;
		}

		if (!root.TryGetValue("factory", out string? factory))
		{
			return [];
		}

		if (await ReadTreeAsync(factory, cancellationToken).ConfigureAwait(false) is not { } inFactory)
		{
			return null;
		}

		if (!inFactory.TryGetValue("workshop.json", out string? blob))
		{
			return [];
		}

		try
		{
			return await ReadCheckoutsFileAsync("factory/workshop.json", blob, cancellationToken).ConfigureAwait(false)
					is byte[] bytes
				&& JsonSerializer.Deserialize(WithoutMark(bytes), WorkshopJson.Default.WorkshopStamp)
					is { Owned: { } owned }
				? [.. owned.OfType<string>().Where(entry => entry.Length > 0)]
				: null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	// The ids in a tree of the main checkout's repository, by the names there, or null when git can't list it or its
	// entries don't hash to its id, which is checked here and not left to git. A name that isn't UTF-8 doesn't come back
	// as it was, so its tree hashes to another id.
	private async Task<Dictionary<string, string>?> ReadTreeAsync(string tree, CancellationToken cancellationToken)
	{
		CommandResult listed = await WorktreeGit
			.ReadAsync(git, folders.RepositoryRoot, ["ls-tree", "--full-tree", "-z", tree], cancellationToken)
			.ConfigureAwait(false);
		if (listed.ExitCode != 0)
		{
			return null;
		}

		Dictionary<string, string> ids = new(StringComparer.Ordinal);
		List<byte> content = [];
		foreach (string line in listed.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
		{
			Match entry = TreeEntry().Match(line);
			if (!entry.Success)
			{
				return null;
			}

			// The object holds "<mode> <name>\0" and the id's bytes for each entry, a folder's mode without the zero
			// ls-tree pads it with.
			string name = entry.Groups["name"].Value;
			string id = entry.Groups["id"].Value;
			content.AddRange(Encoding.UTF8.GetBytes($"{entry.Groups["mode"].Value} {name}\0"));
			content.AddRange(Convert.FromHexString(id));
			ids[name] = id;
		}

		string hashed = Convert.ToHexStringLower(TestedTree.ObjectId("tree", [.. content], tree.Length));
		return string.Equals(hashed, tree, StringComparison.OrdinalIgnoreCase) ? ids : null;
	}

	// An entry as ls-tree -z prints it: "<mode> <type> <id>\t<name>", with a name that may hold a line break.
	[GeneratedRegex(
		@"^0*(?<mode>[0-7]+) [a-z]+ (?<id>(?:[0-9a-f]{2})+)\t(?<name>.+)\z",
		RegexOptions.CultureInvariant | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
	private static partial Regex TreeEntry();

	// The bytes of a file of the main checkout when it's a plain file that is this blob, as it is or with LF endings,
	// and null otherwise. It's judged before it's opened: a named pipe, which says its length is 0, would hold the read
	// for ever. A byte order mark is part of what is hashed.
	private async Task<byte[]?> ReadCheckoutsFileAsync(string path, string blob, CancellationToken cancellationToken)
	{
		try
		{
			FileInfo file = new(Path.Combine(folders.RepositoryRoot, path));
			if (file is not { Exists: true, LinkTarget: null, Length: > 0 })
			{
				return null;
			}

			byte[] bytes = await File.ReadAllBytesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
			return Matches(bytes, blob) ? bytes : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	// The protected and human paths of the config GitHub's main holds, with its gate section, or null when the paths
	// can't be read. They come from the main checkout's file when that is the blob, and otherwise from the object with
	// that id in the main checkout, which is never fetched and counts only once its bytes hash to the id: sandboxed
	// commands can write the checkout's .git as they can the file.
	private async Task<PathLists?> ReadGitHubsListsAsync(string blob, CancellationToken cancellationToken)
	{
		if (await ReadCheckoutsFileAsync(ConfigFile, blob, cancellationToken).ConfigureAwait(false) is byte[] own
			&& PathLists.Read(WithoutMark(own)) is PathLists lists)
		{
			return lists;
		}

		CommandResult read = await WorktreeGit
			.ReadAsync(git, folders.RepositoryRoot, ["cat-file", "blob", blob], cancellationToken).ConfigureAwait(false);
		if (read.ExitCode != 0)
		{
			return null;
		}

		// The runner hands the blob over as text, without a byte order mark it started with, so the text is the blob
		// with the mark put back too. Bytes that aren't UTF-8 don't come back as they were, and hash to another id.
		byte[] text = Encoding.UTF8.GetBytes(read.Output);
		bool isTheBlob = string.Equals(BlobId(text, blob.Length), blob, StringComparison.OrdinalIgnoreCase)
			|| string.Equals(BlobId([.. s_mark, .. text], blob.Length), blob, StringComparison.OrdinalIgnoreCase);
		return isTheBlob ? PathLists.Read(WithoutMark(text)) : null;
	}

	// The bytes after a leading UTF-8 byte order mark, which a JSON reader refuses: for reading them, never for
	// hashing them.
	private static ReadOnlySpan<byte> WithoutMark(byte[] bytes)
	{
		return bytes.AsSpan().StartsWith(s_mark) ? bytes.AsSpan(s_mark.Length) : bytes;
	}

	// A config's protectedPaths and humanPaths, and its gate section, the default one when the config can't be loaded
	// whole.
	private sealed record PathLists(IReadOnlyList<string> Protected, IReadOnlyList<string> Human, GateSettings Rules)
	{
		// The two lists of a config that is a JSON object with both, each a list of text, or null for any other bytes.
		// A key counts in any letter case.
		public static PathLists? Read(ReadOnlySpan<byte> config)
		{
			try
			{
				Utf8JsonReader reader = new(config);
				using JsonDocument document = JsonDocument.ParseValue(ref reader);
				// Anything after the object makes the bytes no config.
				return !reader.Read() && document.RootElement.ValueKind == JsonValueKind.Object
					&& ListOf(document.RootElement, "protectedPaths") is string[] protectedPaths
					&& ListOf(document.RootElement, "humanPaths") is string[] humanPaths
						? new PathLists(protectedPaths, humanPaths, RulesOf(config))
						: null;
			}
			catch (JsonException)
			{
				return null;
			}
		}

		private static GateSettings RulesOf(ReadOnlySpan<byte> config)
		{
			try
			{
				return JsonSerializer.Deserialize(config, WorkshopJson.Default.WorkshopConfig)?.GateRules
					?? GateSettings.Default;
			}
			catch (JsonException)
			{
				return GateSettings.Default;
			}
		}

		// The list under this key, whatever the key's letter case, as the config's loader reads it: of keys that differ
		// only in case the last one counts, as for a key written twice.
		private static string[]? ListOf(JsonElement config, string name)
		{
			JsonElement list = config.EnumerateObject()
				.LastOrDefault(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
			return list.ValueKind == JsonValueKind.Array
				&& list.EnumerateArray().All(entry => entry.ValueKind == JsonValueKind.String)
					? [.. list.EnumerateArray().Select(entry => entry.GetString()!)]
					: null;
		}
	}

	// The full id of an object in the worktree's repository, or null when git can't give it.
	private async Task<string?> ReadIdAsync(string worktree, string name, CancellationToken cancellationToken)
	{
		CommandResult read = await WorktreeGit
			.ReadAsync(git, worktree, ["rev-parse", "--verify", name], cancellationToken).ConfigureAwait(false);
		string id = read.Output.Trim();
		return read.ExitCode == 0 && Job.IsCommit(id) ? id : null;
	}

	// Whether the main checkout's checks.sh, the one a job's checks run, is a plain file with this blob's bytes. It's
	// judged before it's opened: a named pipe, which says its length is 0, would hold the read for ever.
	private async Task<bool> RunsChecksAsync(string blob, CancellationToken cancellationToken)
	{
		try
		{
			FileInfo running = new(Path.Combine(folders.RepositoryRoot, SteeringScript));
			return running is { Exists: true, LinkTarget: null, Length: > 0 }
				&& Matches(await File.ReadAllBytesAsync(running.FullName, cancellationToken).ConfigureAwait(false), blob);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	// Whether this is a whole answer of checks.sh --list, which starts with the solution, and no line's tier is slow.
	private static bool ListsNoSlowProject(string list)
	{
		string[] keys = [.. list.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t')[0])];
		return keys is ["solution", ..] && !keys.Contains("slow", StringComparer.Ordinal);
	}

	// Why the worktree is no longer at the commit the run was given, or null while it is. A head git can't name is no
	// proof it stayed, so it counts as moved.
	private async Task<string?> HeadLeftAsync(string worktree, string head, CancellationToken cancellationToken)
	{
		CommandResult read = await WorktreeGit
			.ReadAsync(git, worktree, ["rev-parse", "--verify", "HEAD^{commit}"], cancellationToken).ConfigureAwait(false);
		string now = read.Output.Trim();
		if (read.ExitCode == 0 && now == head)
		{
			return null;
		}

		return read.ExitCode == 0
			? $"The worktree left {head}, the commit to judge, while the checks ran: it's at {now}, so nothing is pushed."
			: $"The worktree's head couldn't be read after the checks, so {head} isn't pushed: {read.Error.Trim()}";
	}

	// The Gate's one stop rule, for the look after the checks and the read right before the push. A stop never
	// resumed counts for every push, whatever the job's Stage, since a person can drop a stopped job while the Gate
	// runs. One saved since the command's first read, which held that many stops, counts though it was resumed only
	// for a push that rests on a go-ahead, which the stop ended.
	private static bool StoppedSince(Job now, int stops, bool onGoAhead)
	{
		return now.HasUnresumedStop || (onGoAhead && (now.Stops?.Count ?? 0) > stops);
	}

	private static string MovedMessage(int issue)
	{
		return string.Create(
			CultureInfo.InvariantCulture,
			$"Job #{issue} was moved by another command since this one read it, so nothing is pushed: look at the job, ")
			+ "and run the command again if it still applies.";
	}

	private async Task<Outcome<GateRun>> PushIfAskedAsync(
		PushedJob job, GateRun run, bool push, CancellationToken cancellationToken)
	{
		if (!push || !run.Passed)
		{
			return Outcome<GateRun>.Ok(run);
		}

		Outcome<bool> pushed = await PushAsync(job, run.Issue, run.Head, cancellationToken).ConfigureAwait(false);
		return Outcome<GateRun>.Ok(pushed.ErrorCode is null
			? run with { Pushed = true }
			: run with { ErrorCode = pushed.ErrorCode, Message = pushed.Message });
	}

	// The checks' run behind the last report, when the checks would now run on what they ran on: it passed, held
	// nothing and listed no protected change, with checks at least as thorough, by the same intake.json. JudgeAsync
	// reuses it only at the same head and GitHub main, and judges every other rule afresh, since gate.json is in a
	// folder agents write: a forged report can skip checks.sh, never the protected paths or a push's hold.
	// A gate.log that is missing or isn't a plain file gives none, so the checks run again.
	private static ChecksRun? LastPassingChecks(JobFolder folder, bool merge)
	{
		return folder.ReadGate().Value is { Passed: true, Held: false, Main: string main, ProtectedChanged.Count: 0 } last
			&& (!merge || last.Merge)
			&& last.Intake == folder.IntakeFingerprint()
			&& folder.ReadGateLog() is string log
				? new ChecksRun(last.Head, main, last.ChecksFrom ?? last.At, log)
				: null;
	}

	// The job a push is for: its folder, how many stops its job.json held when the command first read it, whether the
	// push rests on a person's go-ahead, which a stop made since ends even when the job was resumed, and whether
	// job.json was there at that first read, readable or not: one that's gone by the push may have held a stop. The
	// job as that first read held it tells whether another command moved it since, which refuses every push, on a
	// go-ahead or on none; a first read that gave no job leaves nothing to compare.
	private sealed record PushedJob(JobFolder Folder, int Stops, bool OnGoAhead, bool WasThere, Job? First);

	// What one run of the rules found, what a record of its count needs, or null when its count may not be recorded, and
	// the exit code of the checks that failed in the fresh checkout, or null when none did.
	private sealed record JudgedRun(
		GateResult Result, RecordableRun? Recordable, string? ConfigOnGitHub, int? FreshRunExitCode);

	// A run in a fresh checkout whose files were the judged commit's tree before anything ran there: the id GitHub's
	// main has for factory/checks.sh, which the main checkout's copy was before the checks started, and that tree's id.
	private sealed record RecordableRun(string MainsChecks, string Tree);

	// A passing run of the checks at a head against a GitHub main, and its log.
	private sealed record ChecksRun(string Head, string Main, DateTimeOffset At, string Log);

	/// <summary>
	///   Pushes a held job once a person gave it the go-ahead, as it is and without judging it again: the commit the Gate
	///   passed, the person saw and the go-ahead names must be the worktree's head, with nothing uncommitted. That commit
	///   is pushed by its id to the job's own branch in the trusted repository (<see cref="GitBranchPush" />), whatever
	///   the worktree's head is by then.
	/// </summary>
	/// <param name="issue">The job's issue number.</param>
	/// <param name="cancellationToken">Stops the push.</param>
	/// <returns>
	///   The pushed run, or <c>Gate.NoWorktree</c>; <c>Gate.Stopped</c> when a person stopped the job, before the
	///   release or during it, resumed since or not, and dropped or ended since or not; <c>JobFile.Unreadable</c>
	///   when <c>job.json</c> can't be read right before the push, and <c>Job.NotFound</c> when it's gone by then;
	///   <c>Gate.NoGoAhead</c> when no go-ahead on protected changes holds;
	///   <c>Gate.NotPassed</c> when <c>gate.json</c> didn't pass that head; <c>Gate.HeadMoved</c> when the worktree
	///   isn't clean at it; <c>Gate.JobMoved</c> when another command moved the job since the release read it;
	///   <c>Gate.NotJobBranch</c> when the worktree isn't on the job's own branch
	///   (<c>feature/&lt;issue&gt;-*</c> or <c>fix/&lt;issue&gt;-*</c>); <c>Gate.OriginMismatch</c> or
	///   <c>Gate.OriginUnverified</c>, the origin check's own refusal, when the local <c>origin/main</c> isn't
	///   GitHub's or can't be checked, asked right before the push as a run of the Gate asks it first;
	///   <c>Gate.OriginUnverified</c> when no repository is trusted for the push; <c>Gate.GitFailed</c> or
	///   <c>Gate.PushFailed</c>.
	/// </returns>
	public async Task<Outcome<GateRun>> ReleaseAsync(int issue, CancellationToken cancellationToken)
	{
		JobFolder folder = folders.For(issue);
		if (!Directory.Exists(folder.Worktree))
		{
			return Outcome<GateRun>.Fail("Gate.NoWorktree", $"There's no worktree at {WorktreeGit.Shown(folder.Worktree)}.");
		}

		// The mark comes first: a stop ends the go-ahead too, and the person is told what they did, not what's missing.
		// It's the last stop itself that's asked, not IsStopped, which a drop of the stopped job turns false.
		Job? job = folder.ReadJob().Value;
		if (job?.HasUnresumedStop == true)
		{
			return Outcome<GateRun>.Fail("Gate.Stopped", StoppedMessage(job));
		}

		if (job?.Track != JobTrack.Workshop || job.GoAhead is not { GoAhead: string head, ProtectedPatch: not null })
		{
			return Outcome<GateRun>.Fail(
				"Gate.NoGoAhead",
				$"Job #{issue} has no go-ahead on protected changes; a person gives one with "
				+ $"job.cs move {issue} approve --go-ahead <head>.");
		}

		GateReport? report = folder.ReadGate().Value;
		if (report is not { Passed: true } || report.Head != head)
		{
			return Outcome<GateRun>.Fail(
				"Gate.NotPassed", $"gate.json doesn't pass {head}, the go-ahead's head; run gate.cs {issue} --push instead.");
		}

		Outcome<BranchChanges> read = await branches.ReadAsync(folder.Worktree, "origin/main", cancellationToken)
			.ConfigureAwait(false);
		if (read.Value is not BranchChanges branch)
		{
			return Outcome<GateRun>.Fail("Gate.GitFailed", read.Message ?? string.Empty);
		}

		if (!branch.Clean || branch.Head != head)
		{
			return Outcome<GateRun>.Fail(
				"Gate.HeadMoved",
				$"The worktree isn't clean at {head}, the head the person approved; it's at {branch.Head}.");
		}

		// A release pushes too, so it asks what a run of the Gate asks before it judges: whether the local origin/main
		// is GitHub's main. Asked last, so the refusals above keep their codes.
		Outcome<OriginMain> github = await origin.ReadAsync(folders.RepositoryRoot, cancellationToken)
			.ConfigureAwait(false);
		if (github.Value is null)
		{
			return Outcome<GateRun>.Fail(github.ErrorCode!, github.Message!);
		}

		GateRun run = new(issue, head, [], 0, Pushed: false, ErrorCode: null, Message: null);
		PushedJob pushing = new(folder, job.Stops?.Count ?? 0, OnGoAhead: true, WasThere: true, job);
		Outcome<bool> pushed = await PushAsync(pushing, issue, head, cancellationToken).ConfigureAwait(false);
		return pushed.ErrorCode is null
			? Outcome<GateRun>.Ok(run with { Pushed = true })
			: Outcome<GateRun>.Fail(pushed.ErrorCode, pushed.Message ?? string.Empty);
	}

	/// <summary>
	///   Judges only the lines a tree's branch adds to C# and Razor files the Workshop doesn't own against the line
	///   width, by the same rule as <see cref="GateJobAsync" />'s <c>Gate.LongLine</c>, so <c>checks.sh</c> fails what
	///   the gate would. A tree with uncommitted or untracked files is judged by its commits, since a run before a push
	///   may have either.
	/// </summary>
	/// <param name="tree">The tree whose branch to read, against <c>origin/main</c>.</param>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   The <c>Gate.LongLine</c> failure, or none; or <c>Gate.GitFailed</c> when the branch can't be read.
	/// </returns>
	public async Task<Outcome<IReadOnlyList<GateFailure>>> LongLinesAsync(
		string tree, CancellationToken cancellationToken)
	{
		Outcome<BranchChanges> read = await branches.ReadAsync(tree, "origin/main", cancellationToken)
			.ConfigureAwait(false);
		if (read.Value is not BranchChanges branch)
		{
			return Outcome<IReadOnlyList<GateFailure>>.Fail("Gate.GitFailed", read.Message ?? string.Empty);
		}

		return Outcome<IReadOnlyList<GateFailure>>.Ok(
			CheckLineLength(branch.Added, _settings.MaxLineWidth, _owned) is GateFailure longLines ? [longLines] : []);
	}

	/// <summary>
	///   Counts the tests <c>checks.sh</c> runs on <c>origin/main</c> and records the count for the test-count rule of
	///   later jobs. It counts in a worktree of <c>origin/main</c> in a new folder in the scratch folder, outside the
	///   repository, with that worktree's own <c>checks.sh</c>, so nothing in the main checkout, its branch, its
	///   untracked or ignored files, nor another count running, changes it. A refused count keeps the earlier one. When
	///   a passed <c>--merge</c> run recorded the tree GitHub names for <c>main</c> (<see cref="TestedTree" />), that
	///   run's count is recorded instead and nothing runs.
	/// </summary>
	/// <param name="cancellationToken">Stops the run.</param>
	/// <returns>
	///   The count, and whether it was reused, or <c>Gate.OriginMismatch</c> or <c>Gate.OriginUnverified</c> as for a
	///   job, <c>Gate.ChecksFailed</c>, <c>JobFile.Unwritable</c> when a folder between the repository root and the count
	///   is a link, so a count that passed or was reused isn't saved,
	///   <c>Gate.GitFailed</c> when the folder can't be made, as for a <c>Gate</c> built without a scratch folder, or
	///   the worktree can't be added, as in a checkout whose own config holds a conditional include or whose own
	///   <c>config.worktree</c> holds any include (a plain one in <c>.git/config</c> stops nothing), or
	///   <c>Gate.BuildFileAbove</c> when a folder above that one holds a <c>nuget.config</c>, or can't be read, before
	///   the checks or after them.
	/// </returns>
	public async Task<Outcome<TestBaseline>> BaselineAsync(CancellationToken cancellationToken)
	{
		Outcome<TestBaseline> counted = await CountMainAsync(cancellationToken).ConfigureAwait(false);
		if (counted.Value is TestBaseline baseline)
		{
			if (folders.Refusal<TestBaseline>(folders.Root) is Outcome<TestBaseline> linked)
			{
				return linked;
			}

			folders.WriteBaseline(baseline);
		}

		return counted;
	}

	// Judges the committed state of the worktree.
	private async Task<Outcome<JudgedRun>> JudgeAsync(
		string worktree,
		TestBaseline? baseline,
		GateJob job,
		ChecksRun? lastChecks,
		string? buildNotes,
		string? spec,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(job);
		JobKind? kind = job.Kind;
		// GitHub's main, read once and first: the branch is compared with that commit, not with whatever origin/main
		// names by then, and both looks at the build files judge by the same one.
		Outcome<OriginMain> github = await origin.ReadAsync(folders.RepositoryRoot, cancellationToken)
			.ConfigureAwait(false);
		if (github.Value is not OriginMain main)
		{
			return Outcome<JudgedRun>.Fail(github.ErrorCode!, github.Message!);
		}

		// Sandboxed commands can write the config gate.cs read the lists from, so the ones GitHub's main holds are added
		// to them: the checkout's file can name another path, and never take one away.
		string? configOnGitHub = main.RootBlobs.GetValueOrDefault(ConfigFile);
		IReadOnlyList<string> protectedByEither = protectedPaths;
		IReadOnlyList<string> humanByEither = humanPaths;
		GateSettings rulesOnGitHub = GateSettings.Default;
		if (configOnGitHub is not null)
		{
			if (await ReadGitHubsListsAsync(configOnGitHub, cancellationToken).ConfigureAwait(false) is not PathLists lists)
			{
				return Outcome<JudgedRun>.Fail(
					"Gate.OriginUnverified",
					$"The main checkout's {ConfigFile} isn't the one GitHub's main holds, and GitHub's couldn't be read "
					+ "there, so the protected and human paths can't be trusted. Pull the main checkout, then run the gate "
					+ "again.");
			}

			protectedByEither = [.. protectedPaths.Union(lists.Protected, StringComparer.Ordinal)];
			humanByEither = [.. humanPaths.Union(lists.Human, StringComparer.Ordinal)];
			rulesOnGitHub = lists.Rules;
		}

		Outcome<BranchChanges> read = await branches.ReadAsync(worktree, main.Commit, cancellationToken)
			.ConfigureAwait(false);
		if (read.Value is not BranchChanges branch)
		{
			return Outcome<JudgedRun>.Fail("Gate.GitFailed", read.Message ?? string.Empty);
		}

		if (!branch.Clean)
		{
			return Outcome<JudgedRun>.Fail(
				"Gate.DirtyWorktree", await DirtyMessageAsync(worktree, cancellationToken).ConfigureAwait(false));
		}

		// Before any check runs: a run told which commit to judge judges no other.
		if (job.Head is string given && branch.Head != given)
		{
			return Outcome<JudgedRun>.Fail(
				"Gate.HeadMoved",
				$"The worktree is at {branch.Head}, not at {given}, the commit to judge, so no check ran.");
		}

		if (await FindBuildFilesAboveAsync(worktree, branch.MergeBase, main.RootBlobs, cancellationToken)
				.ConfigureAwait(false) is { Count: > 0 } before)
		{
			return BuildFilesAbove(before);
		}

		List<GateFailure> failures = [];
		IReadOnlyList<ChangedFile> changed = branch.Changed;
		string[] paths = [.. changed.Select(file => file.Path)];
		bool comparesNames = ComparesNames(job, rulesOnGitHub);
		(IReadOnlyList<string> touched, string[] added, IReadOnlyList<string> protectedChanged, string? unread) =
			await JudgeProtectedAsync(
				job, paths, protectedByEither, comparesNames, rulesOnGitHub, configOnGitHub, main.Tree, cancellationToken)
				.ConfigureAwait(false);
		string[] refused = [.. touched.Except(protectedChanged, StringComparer.Ordinal)];
		if (refused.Length > 0)
		{
			failures.Add(new GateFailure(
				"Gate.ProtectedPath",
				"The job changed protected paths intake's protectedFiles doesn't name, or the Workshop owns: "
				+ $"{NamesOf(refused)}."
				+ (unread is null
					? string.Empty
					: $" The issue author's access couldn't be read, so the job could add none: {unread}")));
		}

		if (CheckKind(kind, changed) is GateFailure kindViolation)
		{
			failures.Add(kindViolation);
		}

		failures.AddRange(CheckSnapshots(changed, job.Ui));

		if (CheckLineLength(branch.Added, _settings.MaxLineWidth, _owned) is GateFailure longLines)
		{
			failures.Add(longLines);
		}

		// A job of unknown kind is held to the rule.
		if ((kind is not { } known || JobKinds.CommitsTestsFirst(known))
			&& CheckTestFirst(branch.Commits) is GateFailure notTestFirst)
		{
			failures.Add(notTestFirst);
		}

		// A passing run at this head against this main gives what a new one would, so only checks.sh is skipped.
		ChecksRun? reused = lastChecks?.Head == branch.Head && lastChecks.Main == main.Commit ? lastChecks : null;
		string? mainsChecks = job.Merge && reused is null && !string.IsNullOrWhiteSpace(testedTreeFolder)
			&& main.RootBlobs.TryGetValue(SteeringScript, out string? onGitHub)
			&& await RunsChecksAsync(onGitHub, cancellationToken).ConfigureAwait(false)
				? onGitHub
				: null;
		// The judged commit by its id, as its files are compared with this tree and the count is recorded for it.
		string? tree = mainsChecks is null
			? null
			: await ReadIdAsync(worktree, $"{branch.Head}^{{tree}}", cancellationToken).ConfigureAwait(false);
		// A count to record is the baseline's only when it's made as the baseline's is. Where the fresh checkout can't
		// stand in, the checks run in the job's worktree and that run alone decides, with no count to record. Of a run
		// that failed there only the exit code is kept, for the report: a pass in the worktree would hide it.
		CommandResult? freshRun = tree is null
			? null
			: await RunInFreshCheckoutAsync(worktree, branch.Head, tree, cancellationToken).ConfigureAwait(false);
		CommandResult? standIn = freshRun is { ExitCode: 0 } ? freshRun : null;
		string[] checkArgs = job.Merge ? ["--merge", "--in", worktree] : ["--in", worktree];
		CommandResult checkRun = reused is not null
			? new CommandResult(0, reused.Log, string.Empty)
			: standIn ?? await checks.RunAsync(checkArgs, cancellationToken).ConfigureAwait(false);
		// One planted while the checks ran was read by them, so the run can't be judged.
		if (await FindBuildFilesAboveAsync(worktree, branch.MergeBase, main.RootBlobs, cancellationToken)
				.ConfigureAwait(false) is { Count: > 0 } after)
		{
			return BuildFilesAbove(after);
		}
		if (checkRun.ExitCode != 0)
		{
			failures.Add(new GateFailure(
				"Gate.ChecksFailed", $"factory/checks.sh exited with {checkRun.ExitCode}; see gate.log."));
		}

		// The builder's own record, so it's judged whatever the checks did: a criterion no test proves isn't proven by a
		// later green run.
		failures.AddRange(FailsIfTable.Judge(buildNotes, spec, job.Manual));

		// Coverage and the test count are read only from a run that passed: a failed build or test run leaves no report
		// or count worth judging.
		int tests = CountTests(checkRun.Output);
		if (checkRun.ExitCode == 0 && CheckCoverage(worktree, changed) is GateFailure lowCoverage)
		{
			failures.Add(lowCoverage);
		}

		if (checkRun.ExitCode == 0 && CheckTestCount(tests, branch.MergeBase, baseline) is GateFailure fewerTests)
		{
			failures.Add(fewerTests);
		}

		// The two streams can't be interleaved after the fact, so the errors follow under their own heading.
		string log = checkRun.Error.Length == 0 ? checkRun.Output : $"{checkRun.Output}\n==> standard error\n{checkRun.Error}";
		// A change a person must decide on isn't a failure: the job still goes on to review, and is escalated at Approve
		// where a person reviews such changes.
		IReadOnlyList<string> forPerson = comparesNames
			? ProtectedPaths.StandingFor(humanByEither, paths)
			: ProtectedPaths.Touched(humanByEither, paths);
		IReadOnlyList<string> seen = ProtectedPaths.Touched(uiPaths ?? [], paths);
		// Advisory, for whoever reads the protected changes: no verdict changes a failure, the hold or the push.
		IReadOnlyList<TighteningVerdict> tightening = await JudgeTighteningAsync(
			worktree, branch, protectedChanged, cancellationToken).ConfigureAwait(false);
		return Outcome<JudgedRun>.Ok(new JudgedRun(
			new GateResult(
				branch.Head, failures, log, tests, forPerson, protectedChanged, seen, main.Commit, reused?.At, tightening,
				added.Length > 0 ? added : null),
			standIn is not null && mainsChecks is not null && tree is not null
				? new RecordableRun(mainsChecks, tree)
				: null,
			configOnGitHub,
			freshRun is { ExitCode: not 0 } ? freshRun.ExitCode : null));
	}

	// Whether a path that only stands for a protected or human one counts as it: on a Workshop job, where either config
	// lets jobs add files, whoever the issue's author is.
	private bool ComparesNames(GateJob job, GateSettings rulesOnGitHub)
	{
		return !job.Manual && (_settings.JobsMayAddFiles || rulesOnGitHub.JobsMayAddFiles);
	}

	// The protected paths among the changed ones, the ones of them the job may add, every one it may change, and why the
	// issue author's access couldn't be read, when the job could add one only by that.
	private async Task<(IReadOnlyList<string> Touched, string[] Added, IReadOnlyList<string> Allowed, string? Unread)>
		JudgeProtectedAsync(
			GateJob job,
			string[] changed,
			IReadOnlyList<string> patterns,
			bool comparesNames,
			GateSettings rulesOnGitHub,
			string? configOnGitHub,
			string? tree,
			CancellationToken cancellationToken)
	{
		IReadOnlyList<string> touched = ProtectedPaths.Touched(patterns, changed);
		// The Manual Gate: a person may change protected paths, so they're listed for the security reviewer instead.
		if (job.Manual)
		{
			return (touched, [], touched, null);
		}

		// A Workshop job may change the ones intake listed, exactly, and never a file the Workshop owns.
		string[] listed = [.. touched.Intersect(job.ProtectedFiles ?? [], StringComparer.Ordinal)
			.Where(path => !OwnedFiles.Contains(_owned, path))];
		if (!comparesNames)
		{
			return (touched, [], listed, null);
		}

		// Here a path that only stands for a protected, kept-back or owned one counts as protected too, and a file is
		// owned by GitHub's list as by the one gate.cs read. While GitHub's can't be told, any protected path may be an
		// owned one, and the job may change none.
		IReadOnlyList<string>? ownedOnGitHub = await ReadTrustedOwnedAsync(tree, cancellationToken).ConfigureAwait(false);
		string[] owned = [.. _owned.Concat(ownedOnGitHub ?? []).Select(PatternOf)];
		string[] keptBack = [.. _settings.OnlyByIssue, .. rulesOnGitHub.OnlyByIssue, .. owned];
		touched = ProtectedPaths.StandingFor([.. patterns, .. keptBack], changed);
		if (ownedOnGitHub is null)
		{
			return (touched, [], [], null);
		}

		listed = [.. touched.Intersect(job.ProtectedFiles ?? [], StringComparer.Ordinal)];
		listed = [.. listed.Except(ProtectedPaths.StandingFor(owned, listed), StringComparer.Ordinal)];
		string[] unlisted = [.. touched.Except(job.ProtectedFiles ?? [], StringComparer.Ordinal)];
		string[] open = [.. unlisted.Except(ProtectedPaths.StandingFor(keptBack, unlisted), StringComparer.Ordinal)];
		(string[] added, string? unread) = job.MayAddFiles && open.Length > 0
			? await AddedAsync(job.Issue, open, configOnGitHub, cancellationToken).ConfigureAwait(false)
			: ([], null);
		return (touched, added, [.. touched.Where(path => listed.Contains(path) || added.Contains(path))], unread);
	}

	// These protected files, which intake didn't list and nothing keeps back, when the job may add them. Sandboxed
	// commands can write the config gate.cs read, so a job adds files only while the main checkout's config is the one
	// GitHub's main holds and says so itself. They can write job.json too, so GitHub says whether the issue's author can
	// write, asked in the repository that config names and never by the mark on the job's move to Spec. Why GitHub's
	// answer couldn't be read is handed back.
	private async Task<(string[] Added, string? Unread)> AddedAsync(
		int issue, string[] files, string? configOnGitHub, CancellationToken cancellationToken)
	{
		if (await ReadTrustedConfigAsync(configOnGitHub, cancellationToken).ConfigureAwait(false)
				is not { GateRules.JobsMayAddFiles: true } config)
		{
			return ([], null);
		}

		GhIssueTracker issues = new(CleanCli.Gh(_gh, config.Repository, _trustedRepositories));
		Outcome<IssueAuthor> author = await issues.ReadAuthorAsync(issue, cancellationToken).ConfigureAwait(false);
		return author.Value is IssueAuthor known
			? (known.CanWrite ? files : [], null)
			: ([], $"{author.ErrorCode}: {author.Message}");
	}

	// The pattern of an owned.txt line, in which one ending in a slash is a folder.
	private static string PatternOf(string owned)
	{
		return owned.EndsWith('/', StringComparison.Ordinal) ? owned + "**" : owned;
	}

	// Each protected file the branch changed, from where the branch left main to its head: the base the changed-file
	// list and the go-ahead's protected patch use, so a main that moved on isn't counted against the branch.
	private async Task<IReadOnlyList<TighteningVerdict>> JudgeTighteningAsync(
		string worktree, BranchChanges branch, IReadOnlyList<string> protectedChanged, CancellationToken cancellationToken)
	{
		List<TighteningVerdict> verdicts = [];
		foreach (string path in protectedChanged)
		{
			// An added file has no side before and a deleted one none after, so git isn't asked for it.
			string? status = branch.Changed.FirstOrDefault(file => file.Path == path)?.Status;
			(string? Text, string? Unread) before = status == "A"
				? (null, null)
				: await ReadAtAsync(worktree, branch.MergeBase, path, cancellationToken).ConfigureAwait(false);
			(string? Text, string? Unread) after = status == "D" || before.Unread is not null
				? (null, null)
				: await ReadAtAsync(worktree, branch.Head, path, cancellationToken).ConfigureAwait(false);
			// A side git can't read is a file the check can't judge, never a failed gate.
			verdicts.Add((before.Unread ?? after.Unread) is string unread
				? new TighteningVerdict(path, Tightening.CantJudge, [unread])
				: Tightening.Judge(path, before.Text, after.Text));
		}

		return verdicts;
	}

	// A file's text in a commit, read from git's objects as they are, never the one a replace ref names; or why it
	// couldn't be read.
	private async Task<(string? Text, string? Unread)> ReadAtAsync(
		string worktree, string commit, string path, CancellationToken cancellationToken)
	{
		// Without a commit, ":<path>" would name the index's copy, which is no side of the branch.
		if (commit.Length == 0)
		{
			return (null, "the branch's commits couldn't be named");
		}

		// The worktree's git config is a job's commands' to write: the read runs no program it names, and a blob the
		// worktree lacks isn't fetched, so that side can't be judged.
		CommandResult blob = await WorktreeGit
			.ReadAsync(git, worktree, ["cat-file", "blob", $"{commit}:{path}"], cancellationToken).ConfigureAwait(false);
		if (blob.ExitCode == 0)
		{
			return (blob.Output, null);
		}

		// Git's error can quote the path, which the branch named: it's shown as the check's other reasons are.
		string error = blob.Error.Trim();
		return (null, error.Length > 0 ? Tightening.Shown(error) : $"git exited with {blob.ExitCode}");
	}

	private async Task<Outcome<TestBaseline>> CountMainAsync(CancellationToken cancellationToken)
	{
		// The commit GitHub's main is, which origin/main was checked to be: never the name again, which a sandboxed
		// command could move after the check.
		Outcome<OriginMain> github = await origin.ReadAsync(folders.RepositoryRoot, cancellationToken)
			.ConfigureAwait(false);
		if (github.Value is not OriginMain main)
		{
			return Outcome<TestBaseline>.Fail(github.ErrorCode!, github.Message!);
		}

		string head = main.Commit;
		// The same tree is the same files, so the count a merge gate just recorded for them is main's too.
		if (TestedTree.Read(testedTreeFolder) is TestedTree tested
			&& string.Equals(tested.Tree, main.Tree, StringComparison.OrdinalIgnoreCase))
		{
			return Outcome<TestBaseline>.Ok(new TestBaseline(head, tested.Tests, Reused: true));
		}

		return await InNewCheckoutAsync(
				"workshop-main-tests-", head, worktree => CountInAsync(worktree, main, cancellationToken), cancellationToken)
			.ConfigureAwait(false);
	}

	// Counts main's tests in its checkout.
	private async Task<Outcome<TestBaseline>> CountInAsync(
		string worktree, OriginMain main, CancellationToken cancellationToken)
	{
		// The checkout comes from the objects in the checkout's .git, which sandboxed commands can add to, so the
		// files that steer the run are held to GitHub's own blob ids before it starts.
		if (await FindNotGitHubsAsync(worktree, main.RootBlobs, cancellationToken).ConfigureAwait(false)
			is { Count: > 0 } differ)
		{
			return Outcome<TestBaseline>.Fail(
				"Gate.OriginMismatch",
				$"origin/main's checkout from the checkout's .git differs from GitHub's main in {string.Join(", ", differ)}"
					+ ", so its count can't be trusted. Something changed the checkout's .git: look before going on.");
		}

		// origin/main's own checks.sh, which checks its own tree: what main runs, whatever the main checkout's copy.
		CommandResult checkRun = await (scripts ?? new ProcessCommandRunner("bash"))
			.RunAsync([Path.Combine(worktree, "factory", "checks.sh")], cancellationToken)
			.ConfigureAwait(false);
		// Looked for again, as one planted while the checks ran could have changed what they restored.
		if (FindNuGetConfigsAbove(worktree) is { Count: > 0 } after)
		{
			return NuGetConfigsAbove<TestBaseline>(after);
		}

		if (checkRun.ExitCode == 0)
		{
			return Outcome<TestBaseline>.Ok(new TestBaseline(main.Commit, CountTests(checkRun.Output)));
		}

		// The worktree goes with its test results, so the run's output is kept for the person to read.
		string log = Path.Combine(folders.Root, "main-tests.log");
		Outcome<bool> folder = folders.CheckFolder(folders.Root);
		if (folder.ErrorCode is not null)
		{
			return Outcome<TestBaseline>.Fail(
				"Gate.ChecksFailed",
				$"factory/checks.sh exited with {checkRun.ExitCode} on main, and its output wasn't kept: {folder.Message}");
		}

		Directory.CreateDirectory(folders.Root);
		JobJson.WriteText(log, checkRun.Output + checkRun.Error);
		return Outcome<TestBaseline>.Fail(
			"Gate.ChecksFailed",
			$"factory/checks.sh exited with {checkRun.ExitCode} on main, as {WorktreeGit.Shown(log)} shows; fix main first.");
	}

	// Does this in a new checkout of a commit, given its folder, and removes the checkout however that ends. The
	// baseline's and a recording merge gate's are made here alike, so the same files give the same count.
	private async Task<Outcome<T>> InNewCheckoutAsync<T>(
		string prefix, string commit, Func<string, Task<Outcome<T>>> use, CancellationToken cancellationToken)
		where T : class
	{
		// A folder of its own outside the repository, which only this user can open: no file in the main checkout,
		// ignored ones included, sits above it for the build to pick up, and two counts never share one. The stubs
		// beside the worktree end the build's search upward there. It's made in the scratch folder and nowhere else:
		// sandboxed commands can write the system's temporary folder, so a count without one is refused.
		string root = folders.RepositoryRoot;
		Outcome<string> made = GateFolder.Create(scratchFolder ?? string.Empty, prefix);
		if (made.Value is not string folder)
		{
			return Outcome<T>.Fail(
				"Gate.GitFailed", $"The temporary folder for the baseline couldn't be made: {made.Message}");
		}

		string worktree = Path.Combine(folder, "main");
		try
		{
			await WriteStubsAsync(folder).ConfigureAwait(false);
			if (FindNuGetConfigsAbove(worktree) is { Count: > 0 } before)
			{
				return NuGetConfigsAbove<T>(before);
			}

			// The add runs outside the sandbox in the checkout, whose git config sandboxed commands can write: it runs
			// no filter and no hook that config names, and fetches no blob the checkout lacks from a promisor remote.
			CommandResult added = await WorktreeGit.AddAsync(git, root, worktree, commit, cancellationToken)
				.ConfigureAwait(false);
			return added.ExitCode == 0
				? await use(worktree).ConfigureAwait(false)
				: Outcome<T>.Fail("Gate.GitFailed", added.Error.Trim());
		}
		finally
		{
			// Removed when the checks fail or the run is stopped too; a killed process leaves its temporary folder.
			await RemoveWorktreeAsync(root, folder, worktree).ConfigureAwait(false);
		}
	}

	// Runs the merge gate's checks in a fresh checkout of the judged commit, where no file git ignores in the job's
	// worktree can steer the build or change which tests run. The passing run, with its results in the worktree; the
	// failed run, which brings none; or null when a passing run can't stand in for the run there, or none was made.
	// Only a passing run judges the job.
	private async Task<CommandResult?> RunInFreshCheckoutAsync(
		string worktree, string head, string tree, CancellationToken cancellationToken)
	{
		try
		{
			Outcome<CommandResult> run = await InNewCheckoutAsync(
					"workshop-merge-tests-", head, fresh => RunMergeChecksAsync(fresh, worktree, tree, cancellationToken),
					cancellationToken)
				.ConfigureAwait(false);
			return run.Value;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private async Task<Outcome<CommandResult>> RunMergeChecksAsync(
		string fresh, string worktree, string tree, CancellationToken cancellationToken)
	{
		// The checkout was made from the main checkout's .git, which a job's commands can write: sparse patterns,
		// attributes or a swapped object change the files it gets, and git's own answers about them. So its files
		// are compared with the tree themselves, before --list, whose restore writes into the checkout.
		if (TestedTree.IdOf(fresh, tree.Length) != tree)
		{
			return Outcome<CommandResult>.Fail("Gate.GitFailed", "The fresh checkout isn't the judged commit's tree.");
		}

		// A baseline runs no slow tier, so a tree with a slow test project has no count to give it.
		CommandResult list = await checks.RunAsync(["--list", "--in", fresh], cancellationToken).ConfigureAwait(false);
		if (list.ExitCode != 0 || !ListsNoSlowProject(list.Output))
		{
			return Outcome<CommandResult>.Fail("Gate.ChecksFailed", "The tree may have a slow test project.");
		}

		CommandResult run = await checks.RunAsync(["--merge", "--in", fresh], cancellationToken).ConfigureAwait(false);
		if (run.ExitCode != 0)
		{
			return Outcome<CommandResult>.Ok(run); // A nuget.config above changes nothing: it can't stand in anyway.
		}

		if (FindNuGetConfigsAbove(fresh) is { Count: > 0 } after)
		{
			return NuGetConfigsAbove<CommandResult>(after);
		}

		return TryPutResults(fresh, worktree)
			? Outcome<CommandResult>.Ok(run)
			: Outcome<CommandResult>.Fail("Gate.ChecksFailed", "The fresh checkout's results couldn't be brought over.");
	}

	/// <summary>The moments of bringing a fresh checkout's results over that a test can act at.</summary>
	internal enum ResultsStep
	{
		/// <summary>A folder of the copy was made, and not looked at yet.</summary>
		FolderMade,

		/// <summary>A file of the copy was written and closed.</summary>
		FileWritten,

		/// <summary>The finished copy is about to be moved, given the path it goes to.</summary>
		BeforeMove,
	}

	/// <summary>What a test does at each moment, given the path; <c>gate.cs</c> never sets it.</summary>
	internal Action<ResultsStep, string>? AtResultsStep { private get; init; }

	// The records checks.sh leaves of a pass, which vouch for the folder the checks ran in and no other.
	private static readonly string[] PassRecords = ["checks-passed", "checks-ignored", "checks-files"];

	// Puts the fresh checkout's test results in the place of the worktree's, where the coverage rule, the report and a
	// later run that reuses these checks read them. False when there are none, or when they can't be put there. A
	// process a job left running can plant a name in the worktree, or swap a folder there for a link, at any moment, and
	// this runs outside the sandbox: so the report is changed first, and the results are copied into a new folder in the
	// scratch folder, which sandboxed commands can't write. Only one move brings that folder into the worktree, whole.
	// It fails between two file systems, and then nothing is copied there instead.
	private bool TryPutResults(string fresh, string worktree)
	{
		DirectoryInfo results = new(Path.Combine(fresh, "TestResults"));
		if (!results.Exists || results.LinkTarget is not null)
		{
			return false;
		}

		string place = Path.Combine(worktree, "TestResults");
		string? copy = null;
		try
		{
			string reportPath = Path.Combine(results.FullName, "coverage", "Cobertura.xml");
			byte[]? report = ReadReportFor(worktree, reportPath, [fresh, PhysicalPath(fresh)]);
			copy = GateFolder.Create(scratchFolder ?? string.Empty, "workshop-results-").Value;
			if (copy is null)
			{
				return false;
			}

			CheckMade(copy);
			CopyFolder(results, copy, PassRecords, reportPath, report);
			// A link there goes as a link: neither delete enters what it leads to.
			if (Directory.Exists(place))
			{
				Directory.Delete(place, recursive: true);
			}
			else
			{
				File.Delete(place);
			}

			AtResultsStep?.Invoke(ResultsStep.BeforeMove, place);
			// The move looks at the name first and fails when anything stands there, an empty folder too.
			Directory.Move(copy, place);
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
		{
			return false;
		}
		finally
		{
			// Gone by now unless something failed.
			if (copy is not null)
			{
				GateFolder.Remove(copy);
			}
		}
	}

	// Copies what a folder holds into one just made, but for these files at its top, and with this in the report's
	// place. The job's own tests write there, so a link, which could bring over any file, ends the copy, and a file that
	// says it's empty isn't opened, since a named pipe says so too and would hold the copy for ever. Nothing that stands
	// at a name of the copy is opened, entered or overwritten: a name that's taken ends it too.
	private void CopyFolder(
		DirectoryInfo from, string to, IReadOnlyList<string> leftOut, string reportPath, byte[]? report)
	{
		foreach (FileSystemInfo entry in from.EnumerateFileSystemInfos().Where(entry => !leftOut.Contains(entry.Name)))
		{
			string copy = Path.Combine(to, entry.Name);
			if (entry.LinkTarget is not null)
			{
				throw new IOException($"{entry.FullName} is a link.");
			}

			if (entry is DirectoryInfo folder)
			{
				MakeFolder(copy);
				CopyFolder(folder, copy, [], reportPath, report);
				continue;
			}

			if (report is not null && entry.FullName == reportPath)
			{
				WriteNew(copy, report);
			}
			else if (entry is FileInfo { Length: > 0 } file)
			{
				file.CopyTo(copy, overwrite: false);
			}
			else
			{
				WriteNew(copy, []);
			}

			AtResultsStep?.Invoke(ResultsStep.FileWritten, copy);
		}
	}

	// Making a folder accepts one that already stands there, and a link to one, so the name is looked at before and
	// after.
	private void MakeFolder(string path)
	{
		if (AttributesAt(path) is not null)
		{
			throw new IOException($"{path} is already there.");
		}

		Directory.CreateDirectory(path);
		CheckMade(path);
	}

	// Ends the copy unless a real folder stands where one was just made.
	private void CheckMade(string path)
	{
		AtResultsStep?.Invoke(ResultsStep.FolderMade, path);
		if (AttributesAt(path) is not FileAttributes made || made.HasFlag(FileAttributes.ReparsePoint))
		{
			throw new IOException($"{path} isn't the folder just made.");
		}
	}

	// Makes the file only where nothing stands at its name, a link that leads nowhere included.
	private static void WriteNew(string path, byte[] content)
	{
		using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write);
		file.Write(content);
	}

	// What stands at a path, a link as itself, or null when nothing does. One that can't be looked at throws.
	private static FileAttributes? AttributesAt(string path)
	{
		try
		{
			return File.GetAttributes(path);
		}
		catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
		{
			return null;
		}
	}

	// The coverage report with each file it measured under one of these roots named as the same file in the worktree, or
	// null when there's no report. The report has the physical path where a folder above the checkout is a link. It's
	// read only where it's a plain file in a real folder: a link, or a file that says it's empty, as a named pipe does,
	// is refused unopened.
	private static byte[]? ReadReportFor(string worktree, string path, IReadOnlyList<string> roots)
	{
		if (AttributesAt(Path.GetDirectoryName(path)!) is not FileAttributes folder)
		{
			return null;
		}

		if (folder.HasFlag(FileAttributes.ReparsePoint))
		{
			throw new IOException($"{path} is behind a link.");
		}

		if (AttributesAt(path) is not FileAttributes report)
		{
			return null;
		}

		if (report.HasFlag(FileAttributes.ReparsePoint) || new FileInfo(path) is not { Exists: true, Length: > 0 })
		{
			throw new IOException($"{path} is no plain file with a report.");
		}

		// The report names a DTD on the web; it's never fetched.
		XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
		XDocument document;
		using (XmlReader reader = XmlReader.Create(path, settings))
		{
			document = XDocument.Load(reader);
		}

		foreach (XAttribute file in document.Descendants("class").Attributes("filename"))
		{
			string? root = roots.FirstOrDefault(
				root => file.Value.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal));
			if (root is not null)
			{
				file.Value = worktree + file.Value[root.Length..];
			}
		}

		using MemoryStream named = new();
		document.Save(named);
		return named.ToArray();
	}

	// The build files at the baseline worktree's root, its tool manifest and its checks.sh whose bytes aren't the blob
	// GitHub's main holds at that path, or that one side has and the other doesn't.
	private static async Task<List<string>> FindNotGitHubsAsync(
		string worktree, IReadOnlyDictionary<string, string> github, CancellationToken cancellationToken)
	{
		HashSet<string> paths = new(StringComparer.Ordinal);
		DirectoryInfo folder = new(worktree);
		if (folder.Exists)
		{
			paths.UnionWith(BuildFilesIn(folder)
				.Select(file => Path.GetRelativePath(worktree, file).Replace(Path.DirectorySeparatorChar, '/')));
		}

		paths.UnionWith(github.Keys.Where(path => path is ".config/dotnet-tools.json" or SteeringScript
			|| (!path.Contains('/', StringComparison.Ordinal) && BuildFileNames.Contains(path))));
		if (File.Exists(Path.Combine(worktree, "factory", "checks.sh")))
		{
			paths.Add(SteeringScript);
		}

		List<string> differ = [];
		foreach (string path in paths.Order(StringComparer.Ordinal))
		{
			string file = Path.Combine(worktree, path);
			if (!github.TryGetValue(path, out string? id) || new FileInfo(file).LinkTarget is not null || !File.Exists(file)
				|| !Matches(await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false), id))
			{
				differ.Add(path);
			}
		}

		return differ;
	}

	// The script the baseline runs from its own worktree, and a job's checks from the main checkout.
	private const string SteeringScript = "factory/checks.sh";

	// The config the main checkout's gate.cs reads, which says whether a person reviews protected changes.
	private const string ConfigFile = "factory/config.json";

	// The UTF-8 byte order mark.
	private static readonly byte[] s_mark = [0xEF, 0xBB, 0xBF];

	private static Outcome<T> NuGetConfigsAbove<T>(List<string> found)
		where T : class
	{
		return Outcome<T>.Fail(
			"Gate.BuildFileAbove",
			$"NuGet would read these above the baseline's folder, and could restore other packages: "
				+ $"{NamesOf(found)}. Remove each, then count again.");
	}

	// The files MSBuild, the SDK, dotnet tool restore and pnpm look for on the way up from a project, each stopping at
	// the first it finds: empty ones beside the worktree, which main's own files come before, end the search there.
	private static async Task WriteStubsAsync(string folder)
	{
		foreach ((string name, string content) in Stubs)
		{
			await File.WriteAllTextAsync(Path.Combine(folder, name), content, CancellationToken.None)
				.ConfigureAwait(false);
		}
	}

	private static readonly (string Name, string Content)[] Stubs =
	[
		("Directory.Build.props", "<Project />"), ("Directory.Build.targets", "<Project />"),
		("Directory.Build.rsp", string.Empty), ("Directory.Solution.props", "<Project />"),
		("Directory.Solution.targets", "<Project />"), ("Directory.Packages.props", "<Project />"),
		("global.json", "{}"), ("dotnet-tools.json", "{ \"version\": 1, \"isRoot\": true, \"tools\": {} }"),
		("pnpm-workspace.yaml", "packages: []\n"),
	];

	// The nuget.config files above the worktree, which NuGet merges rather than stopping at the first, so no stub ends
	// its search. A folder it can't read is listed as such, since it could hold one.
	private static List<string> FindNuGetConfigsAbove(string worktree)
	{
		List<string> found = [];
		for (DirectoryInfo? above = Directory.GetParent(worktree); above is not null; above = above.Parent)
		{
			try
			{
				found.AddRange(above.EnumerateFiles()
					.Where(file => file.Name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase))
					.Select(file => file.FullName)
					.Order(StringComparer.Ordinal));
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				found.Add($"{above.FullName} (couldn't be read)");
			}
		}

		return found;
	}

	// The build files above a job's worktree that a build in it would read and no diff shows. Inside the repository
	// (.worktrees and the checkout's root, where sandboxed commands can write, the checkout's .git included) one counts
	// unless its bytes are the blob both the job's merge base and GitHub's main hold at that path, since objects only
	// the local .git holds vouch for nothing; above it, unless the person trusts it.
	// Every name counts in every folder, even one the worktree has too: its own can import the one above. A folder
	// that can't be read is listed, since it could hold one. The walk follows the folders' physical paths, the ones a
	// build started in the worktree sees.
	private async Task<List<string>> FindBuildFilesAboveAsync(
		string worktree, string mergeBase, IReadOnlyDictionary<string, string> github,
		CancellationToken cancellationToken)
	{
		List<string> found = [];
		string logicalRoot = Path.GetFullPath(folders.RepositoryRoot);
		string full = Path.GetFullPath(worktree);

		// A link here would send a build to another folder's parents, which this walk wouldn't see.
		for (DirectoryInfo? link = new(full); link is not null && link.FullName.StartsWith(
			logicalRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal); link = link.Parent)
		{
			if (link.LinkTarget is not null)
			{
				found.Add($"{link.FullName} (a symbolic link)");
			}
		}

		string root;
		HashSet<string> trusted;
		try
		{
			root = PhysicalPath(logicalRoot);
			trusted = new(_trusted.Select(PhysicalPath), StringComparer.Ordinal);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			found.Add($"{logicalRoot} (its links couldn't be followed)");
			return found;
		}

		full = Path.Join(root, Path.GetRelativePath(logicalRoot, full));
		for (DirectoryInfo? above = Directory.GetParent(full); above is not null; above = above.Parent)
		{
			List<string> files;
			try
			{
				files = BuildFilesIn(above);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				found.Add($"{above.FullName} (couldn't be read)");
				continue;
			}

			// Below the root is .worktrees, which git ignores, so nothing there is the repository's own.
			bool atRoot = above.FullName == root;
			bool below = above.FullName.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
			foreach (string file in files)
			{
				bool allowed = !below && (atRoot
					? await IsAtMergeBaseAsync(root, mergeBase, file, github, cancellationToken).ConfigureAwait(false)
					: trusted.Contains(file));
				if (!allowed)
				{
					found.Add(file);
				}
			}
		}

		return found;
	}

	// The path with every symbolic link in it followed, as realpath gives it. A loop of links throws IOException.
	private static string PhysicalPath(string path)
	{
		string full = Path.GetFullPath(path);
		string current = Path.GetPathRoot(full)!;
		int links = 0;
		Queue<string> parts = new(PartsOf(full, current));
		while (parts.TryDequeue(out string? part))
		{
			string next = Path.Join(current, part);
			string? target = new FileInfo(next).LinkTarget;
			if (target is null)
			{
				current = next;
				continue;
			}

			if (++links > 40)
			{
				throw new IOException($"Too many symbolic links in {path}.");
			}

			string resolved = Path.GetFullPath(target, current);
			current = Path.GetPathRoot(resolved)!;
			parts = new(PartsOf(resolved, current).Concat(parts));
		}

		return current;
	}

	private static string[] PartsOf(string path, string pathRoot)
	{
		return path[pathRoot.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
	}

	// What MSBuild, the SDK, NuGet, dotnet tool restore, pnpm and the analyzers' .editorconfig and .globalconfig read
	// on the way up.
	private static readonly HashSet<string> BuildFileNames = new(
		Stubs.Select(stub => stub.Name).Concat(["nuget.config", ".editorconfig", ".globalconfig"]),
		StringComparer.OrdinalIgnoreCase);

	// The build files in this folder, and a tool manifest in its .config folder, which dotnet tool restore reads too.
	private static List<string> BuildFilesIn(DirectoryInfo folder)
	{
		IEnumerable<FileInfo> files = folder.EnumerateFiles().Where(file => BuildFileNames.Contains(file.Name));
		DirectoryInfo config = new(Path.Combine(folder.FullName, ".config"));
		if (config.Exists)
		{
			files = files.Concat(config.EnumerateFiles()
				.Where(file => file.Name.Equals("dotnet-tools.json", StringComparison.OrdinalIgnoreCase)));
		}

		return [.. files.Select(file => file.FullName).Order(StringComparer.Ordinal)];
	}

	// Whether the file's bytes are the blob at that path in the merge base. Only the commit's own tree is read, with
	// replace refs ignored: no index, filter or file monitor in the checkout's .git, which sandboxed commands can
	// change, has a say. A path the merge base doesn't hold, a symbolic link, or a failure, says it isn't. A file
	// checked out with CRLF line endings, as .gitattributes or core.autocrlf asks, matches a blob holding LF. The bytes
	// must also be the blob GitHub's main holds there, so a commit or object only the local .git has can't vouch.
	private async Task<bool> IsAtMergeBaseAsync(
		string root, string mergeBase, string file, IReadOnlyDictionary<string, string> github,
		CancellationToken cancellationToken)
	{
		if (mergeBase.Length == 0)
		{
			return false;
		}

		string path = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
		if (!github.TryGetValue(path, out string? onGitHub))
		{
			return false;
		}

		// Through WorktreeGit, so the read runs no program the checkout's config names, and a tree or blob the checkout
		// lacks isn't fetched: the file then isn't the merge base's own.
		CommandResult blob = await WorktreeGit
			.ReadAsync(git, root, ["rev-parse", "--verify", "--quiet", $"{mergeBase}:{path}"], cancellationToken)
			.ConfigureAwait(false);
		string expected = blob.Output.Trim();
		if (blob.ExitCode != 0 || expected.Length is not (40 or 64))
		{
			return false;
		}

		byte[] content;
		try
		{
			if (new FileInfo(file).LinkTarget is not null)
			{
				return false;
			}

			content = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}

		return Matches(content, expected) && Matches(content, onGitHub);
	}

	// Whether the bytes, as they are or with LF endings, are the blob with this id.
	internal static bool Matches(byte[] content, string id)
	{
		return string.Equals(BlobId(content, id.Length), id, StringComparison.OrdinalIgnoreCase)
			|| string.Equals(BlobId(WithLfEndings(content), id.Length), id, StringComparison.OrdinalIgnoreCase);
	}

	// The bytes with each CRLF turned into LF, as git stores a file it checks out with CRLF.
	private static byte[] WithLfEndings(byte[] content)
	{
		List<byte> lf = new(content.Length);
		for (int i = 0; i < content.Length; i++)
		{
			if (content[i] != (byte)'\r' || i + 1 >= content.Length || content[i + 1] != (byte)'\n')
			{
				lf.Add(content[i]);
			}
		}

		return [.. lf];
	}

	// git's id for a blob with these bytes: SHA-1, or SHA-256 in a repository that uses it, of "blob <size>\0" and them.
	private static string BlobId(byte[] content, int idLength)
	{
		return Convert.ToHexStringLower(TestedTree.ObjectId("blob", content, idLength));
	}

	// Why a worktree that isn't clean is refused, naming every path its status lists, in the status's order. Only
	// untracked placeholders get the message /workshop waits on: the Gate itself never ignores one. A status that
	// fails or lists nothing names none, and is never taken for placeholders.
	private async Task<string> DirtyMessageAsync(string worktree, CancellationToken cancellationToken)
	{
		const string commitsOnly = "the gate judges commits only.";
		CommandResult status = await WorktreeGit.StatusAsync(git, worktree, cancellationToken).ConfigureAwait(false);
		// Each line is two marks, a space and the path, as git prints it.
		string[] lines = status.ExitCode == 0
			? [.. status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => line.Length > 3)]
			: [];
		if (lines.Length == 0)
		{
			return $"The worktree has uncommitted or untracked files; {commitsOnly}";
		}

		string paths = string.Join(", ", lines.Select(line => WorktreeGit.Shown(line[3..])));
		return lines.All(line => IsPlaceholder(worktree, line))
			? $"The worktree has only empty untracked files, such as a sandbox's placeholders: {paths}; {commitsOnly}"
			: $"The worktree has uncommitted or untracked files: {paths}; {commitsOnly}";
	}

	// Whether a status line names what a sandbox leaves where a protected name is missing: an untracked path that is
	// an empty plain file or a link to /dev/null. A path git prints in quotes isn't asked about, and neither is a
	// folder, which git lists with a slash at its end.
	private static bool IsPlaceholder(string worktree, string line)
	{
		string path = line[3..];
		if (!line.StartsWith("?? ", StringComparison.Ordinal) || path[0] == '"' || path[^1] == '/')
		{
			return false;
		}

		try
		{
			FileInfo file = new(Path.Combine(worktree, path));
			const FileAttributes notPlain = FileAttributes.Directory | FileAttributes.Device | FileAttributes.ReparsePoint;
			return file.LinkTarget is string target
				? target == "/dev/null"
				: file is { Exists: true, Length: 0 } && (file.Attributes & notPlain) == 0;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}

	private static Outcome<JudgedRun> BuildFilesAbove(List<string> found)
	{
		return Outcome<JudgedRun>.Fail(
			"Gate.BuildFileAbove",
			$"A build in the job's worktree would read these, which no diff shows: {NamesOf(found)}. Inside "
				+ "the repository, delete each, or restore it to the job's merge base and GitHub's main: pull main when "
				+ "the checkout is behind, or merge origin/main into the job's branch when the branch is. One above the "
				+ $"repository that you keep can be named in {TrustedBuildFiles.Variable} instead. Then gate again.");
	}

	// Removes the worktree, even a locked one, then its folder with the stubs and what git left, and git's record of
	// it. It never stops partway, as it runs after a stopped count too, and what it can't delete stays in the
	// scratch folder.
	private async Task RemoveWorktreeAsync(string root, string folder, string worktree)
	{
		// The checks ran the commit's own tests in that worktree, which can write the checkout's git config: the remove and
		// the prune run no program it names and no hook, one the config names by itself included. Forced, the remove
		// starts no status, so it needs no filter turned off. When the hooks can't be turned off neither runs, and
		// git's record of the worktree waits for a later prune.
		await WorktreeGit
			.ChangeAsync(git, root, ["worktree", "remove", "--force", "--force", worktree], CancellationToken.None)
			.ConfigureAwait(false);

		// The one removal the Gate's repositories share: it enters no link and, off Windows, changes no file's mode.
		GateFolder.Remove(folder);

		// Asked after the Gate's own worktree is gone: another worktree whose .git the checks deleted keeps its record.
		await WorktreeGit.PruneAsync(git, root, CancellationToken.None).ConfigureAwait(false);
	}

	// Whether a go-ahead still holds for these protected changes: one a person gave on them, whose patch id the head's
	// protected changes still have, read against the main GitHub vouched for and never a name the branch's tests can
	// move. Anything it can't read holds the push.
	private async Task<bool> GoAheadCoversAsync(
		JobFolder folder, string main, string head, IReadOnlyList<string> protectedFiles,
		CancellationToken cancellationToken)
	{
		if (protectedPatch is null || folder.ReadJob().Value?.GoAhead?.ProtectedPatch is not string approved)
		{
			return false;
		}

		Outcome<string> current = await protectedPatch
			.ReadAsync(folder.Worktree, main, head, protectedFiles, cancellationToken).ConfigureAwait(false);
		return current.Value is string patch && patch.Length > 0 && patch == approved;
	}

	// Call it only after the gate passed at that head. The push never runs in the worktree or the checkout, whose git
	// config sandboxed commands can write: GitBranchPush fetches the judged commit into a fresh repository of its own
	// and pushes from there to the configured repository's address on GitHub, when the person trusts it, with no
	// hooks. A Gate built without one, or a repository that isn't trusted, pushes nothing (Gate.OriginUnverified), and
	// neither does a commit that can't be fetched (Gate.GitFailed). The push names the judged commit by its id, never
	// HEAD, which a process a job's commands left running, or a test during the checks, can move after it was judged.
	// It goes to the full ref of the job's own branch, so the worktree's branch only names where it goes, and a
	// worktree on any other branch, or on none, pushes nothing. A stopped job pushes nothing either: its job.json is
	// read after the fetch, the last git command before the push, which is refused with Gate.Stopped for a stop, the
	// job dropped or ended since or not, JobFile.Unreadable for a file that can't be read, Job.NotFound for one
	// gone since the first read, and Gate.JobMoved for a job another command moved since that read.
	private async Task<Outcome<bool>> PushAsync(
		PushedJob job, int issue, string head, CancellationToken cancellationToken)
	{
		string worktree = job.Folder.Worktree;
		Outcome<string> read = await ReadBranchAsync(worktree, cancellationToken).ConfigureAwait(false);
		if (read.Value is not string branch)
		{
			return Outcome<bool>.Fail("Gate.NotJobBranch", read.Message ?? string.Empty);
		}

		if (!IsJobBranch(branch, issue))
		{
			return Outcome<bool>.Fail(
				"Gate.NotJobBranch",
				string.Create(
					CultureInfo.InvariantCulture,
					$"{WorktreeGit.Shown(worktree)} is on {branch}, not a branch of job {issue} (feature/{issue}-* or "
					+ $"fix/{issue}-*)."));
		}

		if (branchPush is null)
		{
			return Outcome<bool>.Fail(
				"Gate.OriginUnverified",
				"This gate was given no push to a trusted repository, so nothing is pushed. Run factory/bin/gate.cs, which "
				+ "pushes to the repository factory/config.json names.");
		}

		return await branchPush.PushAsync(
			worktree, head, branch,
			() => ReadStop(job, issue) is (string code, string message)
				? Outcome<bool>.Fail(code, message)
				: Outcome<bool>.Ok(true),
			cancellationToken).ConfigureAwait(false);
	}

	// Why the job may not be pushed now, read from job.json as it is at this moment: a stop first, as StoppedSince
	// rules, told whether the push rests on a go-ahead, and then, for every push, a move another command saved since
	// the first read (Gate.JobMoved). A file that is there and can't be read, or was there at the command's first
	// read and is gone now, refuses the push too, since a stop can't be ruled out (JobFile.Unreadable, Job.NotFound).
	// Only a job that never had a job.json has no stop to hold.
	private static (string Code, string Message)? ReadStop(PushedJob job, int issue)
	{
		Outcome<Job> read = job.Folder.ReadJob();
		if (read.Value is not Job now)
		{
			if (read.ErrorCode != "Job.NotFound")
			{
				return (read.ErrorCode ?? "JobFile.Unreadable", read.Message ?? string.Empty);
			}

			return job.WasThere ? ("Job.NotFound", GoneMessage(issue)) : null;
		}

		if (StoppedSince(now, job.Stops, job.OnGoAhead))
		{
			return ("Gate.Stopped", StoppedMessage(now));
		}

		return job.First is Job first && now.MovedSince(first)
			? ("Gate.JobMoved", MovedMessage(issue))
			: null;
	}

	private static string GoneMessage(int issue)
	{
		return string.Create(
			CultureInfo.InvariantCulture,
			$"Job #{issue}'s job.json is gone since the command read it, so a stop can't be ruled out: nothing is pushed.");
	}

	// Only an unfinished job is told how to go on: job.cs resume refuses one that was dropped or ended.
	private static string StoppedMessage(Job job)
	{
		return string.Create(
			CultureInfo.InvariantCulture,
			$"Job #{job.Issue} was stopped by its person, so nothing is pushed")
			+ (job.IsFinished
				? string.Create(CultureInfo.InvariantCulture, $", and it has ended at {job.Stage} since.")
				: string.Create(CultureInfo.InvariantCulture, $": job.cs resume {job.Issue} lifts the stop."));
	}

	// The branch the worktree is on, read as a full ref with refs/heads/ taken off: the short name git gives is
	// heads/<branch> once a tag or refs/<branch> shares the branch's name. A ref outside refs/heads/ keeps its full
	// name, which is no job's branch.
	private async Task<Outcome<string>> ReadBranchAsync(string worktree, CancellationToken cancellationToken)
	{
		const string Heads = "refs/heads/";
		CommandResult read = await WorktreeGit.ReadAsync(git, worktree, ["symbolic-ref", "-q", "HEAD"], cancellationToken)
			.ConfigureAwait(false);
		string reference = read.Output.Trim();
		if (read.ExitCode == 0 && reference.Length > 0)
		{
			return Outcome<string>.Ok(
				reference.StartsWith(Heads, StringComparison.Ordinal) ? reference[Heads.Length..] : reference);
		}

		string error = read.Error.Trim();
		return Outcome<string>.Fail(
			"Gate.NotJobBranch", error.Length > 0 ? error : $"{WorktreeGit.Shown(worktree)} is on no branch.");
	}

	// Whether the branch is the job's own: feature/<issue>-* or fix/<issue>-*, as job.cs pr and merge take it. The "-"
	// after the number keeps job 42 from pushing to a branch of job 421.
	private static bool IsJobBranch(string branch, int issue)
	{
		string number = issue.ToString(CultureInfo.InvariantCulture);
		return branch.StartsWith($"feature/{number}-", StringComparison.Ordinal)
			|| branch.StartsWith($"fix/{number}-", StringComparison.Ordinal);
	}

	// Microsoft.Testing.Platform ends each test project's run with a summary holding "total: <n>".
	[GeneratedRegex(@"^\s*total:\s*(\d+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex TestTotal();

	private static int CountTests(string output)
	{
		return TestTotal().Matches(output).Sum(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
	}

	// The count is compared with main where the branch starts, so a main that moved on since doesn't fail the job.
	private static GateFailure? CheckTestCount(int tests, string branchBase, TestBaseline? baseline)
	{
		if (baseline is null || baseline.Head != branchBase)
		{
			return new GateFailure(
				"Gate.NoBaseline",
				$"No test count for main at {branchBase}, where the branch starts; run gate.cs --baseline on main there.");
		}

		return tests < baseline.Tests
			? new GateFailure(
				"Gate.FewerTests",
				string.Create(
					CultureInfo.InvariantCulture,
					$"{tests} tests ran, but main ran {baseline.Tests} at {baseline.Head}; a job never removes tests."))
			: null;
	}

	// The files or folders a message names, each with its hidden characters shown as spaces.
	private static string NamesOf(IEnumerable<string> paths)
	{
		return string.Join(", ", paths.Select(WorktreeGit.Shown));
	}

	private GateFailure? CheckKind(JobKind? kind, IReadOnlyList<ChangedFile> changed)
	{
		(IReadOnlyList<string> Folders, string Rule)? forbidden = kind switch
		{
			{ } known when JobKinds.ChangesNoTests(known) =>
				(_settings.Tests, $"A {JobKinds.Name(known)} job changes no tests"),
			{ } known when JobKinds.ChangesNoCode(known) =>
				(_settings.Code, $"A {JobKinds.Name(known)} job changes no app code"),
			_ => null,
		};
		if (forbidden is not ({ } folders, string rule))
		{
			return null;
		}

		string[] paths = [.. changed.Select(file => file.Path).Where(path => GateSettings.Under(folders, path))];
		return paths.Length == 0
			? null
			: new GateFailure("Gate.KindViolation", $"{rule}, but this one changed: {NamesOf(paths)}.");
	}

	// Verify writes a .received. file where a snapshot differs and never accepts it in checks.sh, so one in the diff was
	// committed by hand. A .verified. baseline may change only on a job intake flagged ui, where the UI reviewer sees it.
	private static IEnumerable<GateFailure> CheckSnapshots(IReadOnlyList<ChangedFile> changed, bool ui)
	{
		string[] received = [.. changed.Where(file => file.Status != "D" && IsSnapshot(file.Path, ".received."))
			.Select(file => file.Path)];
		if (received.Length > 0)
		{
			yield return new GateFailure(
				"Gate.ReceivedSnapshot",
				$"The job committed snapshots that were never accepted: {NamesOf(received)}.");
		}

		string[] baselines = [.. changed.Where(file => IsSnapshot(file.Path, ".verified.")).Select(file => file.Path)];
		if (!ui && baselines.Length > 0)
		{
			yield return new GateFailure(
				"Gate.SnapshotChanged",
				$"Intake didn't flag ui, but the job changed snapshot baselines: {NamesOf(baselines)}.");
		}
	}

	// .editorconfig shows a tab as 2 columns, and the repository's lines stop at 120. Only the lines a branch adds are
	// judged, so a file already over the limit doesn't hold back a job that leaves those lines alone. The Workshop's own
	// files are left out: applying or updating it adds their lines, which the repository can't change.
	private static GateFailure? CheckLineLength(
		IReadOnlyList<AddedLine> added, int maxLineWidth, IReadOnlyList<string> owned)
	{
		if (maxLineWidth == 0)
		{
			return null;
		}

		string[] tooLong = [.. added
			.Where(line => IsCSharp(line.Path) && !OwnedFiles.Contains(owned, line.Path))
			.Select(line => (Line: line, Width: line.Text.Sum(character => character == '\t' ? TabWidth : 1)))
			.Where(measured => measured.Width > maxLineWidth)
			.Select(measured => $"{WorktreeGit.Shown(measured.Line.Path)}:{measured.Line.Line} ({measured.Width})")];
		return tooLong.Length == 0
			? null
			: new GateFailure(
				"Gate.LongLine",
				$"These added lines are over {maxLineWidth} columns, counting a tab as {TabWidth}: "
					+ $"{string.Join(", ", tooLong)}.");
	}

	private static bool IsCSharp(string path)
	{
		return path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal);
	}

	private static bool IsSnapshot(string path, string marker)
	{
		return Path.GetFileName(path).Contains(marker, StringComparison.Ordinal);
	}

	private GateFailure? CheckCoverage(string worktree, IReadOnlyList<ChangedFile> changed)
	{
		string[] code = [.. changed.Where(file => file.Status != "D" && GateSettings.Under(_settings.Code, file.Path))
			.Select(file => file.Path)];
		if (code.Length == 0)
		{
			return null;
		}

		string report = Path.Combine(worktree, "TestResults", "coverage", "Cobertura.xml");
		if (!File.Exists(report))
		{
			return new GateFailure(
				"Gate.NoCoverage",
				"checks.sh passed but wrote no TestResults/coverage/Cobertura.xml."
					+ (HasReportGenerator(worktree)
						? string.Empty
						: " The tool manifest has no ReportGenerator, so checks.sh skipped the merged coverage: add "
							+ "dotnet-reportgenerator-globaltool to .config/dotnet-tools.json (applying the Workshop "
							+ "again adds it)."));
		}

		// A changed C# file missing from the report has no executable lines (an interface or a record, say), so there's
		// nothing to cover, but only while the report lists another file of its project: a project with none was never
		// measured, as when no test runs it or its assembly's name matches the coverage's -*.Tests* filter. The AppHost,
		// which checks.sh's -AppHost filter leaves out on purpose (orchestration, no logic), isn't judged: only one whose
		// AppHost.csproj main has, since the filter drops any assembly of that name, a job's own included. And a branch
		// that changes a build file moving compile items can compile a file into an assembly the coverage leaves out
		// from a measured project's folder, so then no missing file is excused.
		Dictionary<string, (int Covered, int Total)> coverage = LineCoverage.Read(report, worktree);
		HashSet<string> measured = [.. coverage.Keys.Select(path => ProjectFolder(worktree, path))];
		HashSet<string> added = [.. changed.Where(file => file.Status == "A").Select(file => file.Path)];
		string[] moving =
		[
			.. changed.Where(file => file.Status != "D" && MovesCompileItems(worktree, file.Path)).Select(file => file.Path),
			.. added.Where(path => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
				&& code.Any(file => IsCSharp(file) && TakesFromBelow(worktree, path, file))),
		];
		string[] unmeasured =
		[
			.. code.Where(path => IsCSharp(path) && !coverage.ContainsKey(path))
				.Where(path => moving.Length > 0
					|| UnderObj(path)
					|| (ProjectFolder(worktree, path) is var project
						&& !measured.Contains(project)
						&& !IsMainsAppHost(worktree, project, added))),
		];
		if (unmeasured.Length > 0)
		{
			return new GateFailure(
				"Gate.NotMeasured",
				moving.Length > 0
					? "These changed files aren't in the merged coverage, and the branch changes build files that move "
						+ $"compile items ({NamesOf(moving)}), so they may be compiled into an assembly the "
						+ $"coverage leaves out: {NamesOf(unmeasured)}."
					: "These changed files' projects have no file in the merged coverage, so no test measured them: "
						+ $"{NamesOf(unmeasured)}. Test the project, or rename it if its assembly's name "
						+ "contains .Tests, which the coverage leaves out.");
		}

		string[] low =
		[
			.. code
				.Where(path => coverage.TryGetValue(path, out (int Covered, int Total) lines)
					&& lines.Total > 0
					&& (double)lines.Covered / lines.Total < MinimumLineCoverage)
				.Select(path => string.Create(
					CultureInfo.InvariantCulture, $"{WorktreeGit.Shown(path)} ({FlooredPercent(coverage[path])}%)")),
		];
		return low.Length == 0
			? null
			: new GateFailure("Gate.LowCoverage", $"Line coverage of these changed files is under 80%: {string.Join(", ", low)}.");
	}

	// checks.sh's -**/obj/** file filter drops a file under any obj folder from the report, though a project's default
	// glob leaves out only its own top-level obj, so such a file is never excused.
	private static bool UnderObj(string path)
	{
		return path.Split('/').SkipLast(1).Contains("obj", StringComparer.OrdinalIgnoreCase);
	}

	// The repository's own AppHost: an AppHost.csproj in the project's folder that the branch didn't add.
	private static bool IsMainsAppHost(string worktree, string project, HashSet<string> added)
	{
		string file = string.IsNullOrEmpty(project) ? "AppHost.csproj" : $"{project}/AppHost.csproj";
		return File.Exists(Path.Combine(worktree, file)) && !added.Contains(file);
	}

	// A project the branch adds in a folder above a file's own project, whose default glob compiles that file too.
	private static bool TakesFromBelow(string worktree, string project, string file)
	{
		string folder = Path.GetDirectoryName(project)?.Replace(Path.DirectorySeparatorChar, '/') ?? string.Empty;
		return (folder.Length == 0 || file.StartsWith(folder + "/", StringComparison.Ordinal))
			&& ProjectFolder(worktree, file) != folder;
	}

	// A project or MSBuild file that adds, removes or turns off items, or imports another file, any of which can move a
	// file out of the project its folder belongs to. An import can bring them from a file of any name, so any <Import
	// counts, Sdk ones included: such a branch can't have a declaration-only file excused, a cost kept on purpose.
	private static bool MovesCompileItems(string worktree, string path)
	{
		// MSBuild reads a project's .user file and a Directory.Build.rsp by itself, and either can set anything.
		if (ReadUnasked.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
		{
			return true;
		}

		if (!BuildFiles.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
		{
			return false;
		}

		string file = Path.Combine(worktree, path);
		if (!File.Exists(file))
		{
			return false;
		}

		string text = File.ReadAllText(file);
		return MovedCompileItem().IsMatch(text)
			|| ItemMovers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
	}

	// What else moves items: turning default items off (EnableDefaultItems, EnableDefaultCompileItems), excluding folders
	// from them, a task that makes items, and an import, which can bring any of these from a file of any name.
	// The properties that import a file without an <Import> (CustomBefore…, CustomAfter…, DirectoryBuild…Path) count too,
	// as does DefaultExcludesInProjectFolder.
	private static readonly string[] ItemMovers =
	[
		"EnableDefault", "DefaultItemExcludes", "DefaultExcludes", "CreateItem", "<Import", "CustomBefore", "CustomAfter",
		"DirectoryBuild",
	];

	// MSBuild files whose text is read for what moves items, and ones it reads by itself, which count whatever they hold.
	private static readonly string[] BuildFiles = [".csproj", ".proj", ".projitems", ".props", ".targets"];

	private static readonly string[] ReadUnasked = [".user", ".rsp"];

	// A Compile item that adds or removes files, whatever its attributes' order and the names' case, both of which
	// MSBuild ignores; one with only Update changes the metadata of files the project already has.
	[GeneratedRegex(
		@"<Compile\b[^>]*\b(Include|Remove)\s*=", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
	private static partial Regex MovedCompileItem();

	// A project file's extension in any case, as Windows and MSBuild take it.
	private static readonly EnumerationOptions ProjectFiles = new() { MatchCasing = MatchCasing.CaseInsensitive };

	// The folder of the nearest project file above a path relative to the worktree, or the path's own folder when there's
	// none, relative to the worktree with / separators.
	private static string ProjectFolder(string worktree, string path)
	{
		string folder = Path.GetDirectoryName(path)?.Replace(Path.DirectorySeparatorChar, '/') ?? string.Empty;
		for (string? candidate = folder; !string.IsNullOrEmpty(candidate); candidate = Path.GetDirectoryName(candidate))
		{
			string full = Path.Combine(worktree, candidate);
			if (Directory.Exists(full) && Directory.EnumerateFiles(full, "*.csproj", ProjectFiles).Any())
			{
				return candidate.Replace(Path.DirectorySeparatorChar, '/');
			}
		}

		return folder;
	}

	// Rounded down, so a file at 79.6% never reads as 80% in a failure.
	private static int FlooredPercent((int Covered, int Total) lines)
	{
		return (int)Math.Floor(100.0 * lines.Covered / lines.Total);
	}

	// The first commit that changes the code folders must come after one that changes a test folder, alone or with other
	// files, but not in the same commit: the tests are committed, and seen to fail, before the code that makes them pass.
	private GateFailure? CheckTestFirst(IReadOnlyList<BranchCommit> commits)
	{
		bool testsCommitted = false;
		foreach (BranchCommit commit in commits)
		{
			if (commit.Paths.Any(path => GateSettings.Under(_settings.Code, path)))
			{
				return testsCommitted
					? null
					: new GateFailure(
						"Gate.NotTestFirst",
						$"Commit {commit.Sha} changes {string.Join(" or ", _settings.Code)} before any commit changes "
							+ $"{string.Join(" or ", _settings.Tests)}; commit the tests first.");
			}

			testsCommitted |= commit.Paths.Any(path => GateSettings.Under(_settings.Tests, path));
		}

		return null;
	}

	private Task<CommandResult> GitAsync(string worktree, IReadOnlyList<string> args, CancellationToken cancellationToken)
	{
		return git.RunAsync(["-C", worktree, .. args], cancellationToken);
	}

	// checks.sh merges the coverage only when either manifest names reportgenerator (it greps for it the same way).
	private static bool HasReportGenerator(string worktree) =>
		new[] { "dotnet-tools.json", Path.Combine(".config", "dotnet-tools.json") }
			.Select(manifest => Path.Combine(worktree, manifest))
			.Any(path => File.Exists(path) && File.ReadAllText(path).Contains("reportgenerator", StringComparison.Ordinal));
}
