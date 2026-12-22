// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     CheckoutTurn.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Globalization;
using System.Text.Json;

namespace Workshop.Jobs;

/// <summary>
///   The job that holds the checkout turn, and since when.
/// </summary>
/// <param name="Issue">The job's issue.</param>
/// <param name="Since">When it took the turn.</param>
public sealed record TurnHolder(int Issue, DateTimeOffset Since);

/// <summary>
///   The checkout turn: while a <c>/workshop run --team</c> works several jobs from several sessions, only the job that
///   holds it may change the main checkout (pull <c>main</c>, count the baseline, merge <c>main</c> into its worktree,
///   run <c>gate.cs</c> or <c>clean.cs</c>). The turn is one file in the jobs folder, which taking it creates only where
///   none is (<see cref="FileMode.CreateNew" />, one call the system makes whole), so of any number of sessions taking
///   it at once exactly one gets it.
/// </summary>
internal static class CheckoutTurn
{
	internal const string Busy = "Turn.Busy";

	internal const string NotHeld = "Turn.NotHeld";

	internal const string Unreadable = "Turn.Unreadable";

	// The taker writes the file just after creating it, so a reader may meet it empty for a moment.
	private const int EmptyReads = 40;

	private static readonly TimeSpan s_emptyWait = TimeSpan.FromMilliseconds(25);

	internal static Outcome<TurnHolder> Take(string path, int issue, DateTimeOffset now)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!); // The turn's path is in the jobs folder.
		TurnHolder taken = new(issue, now);
		try
		{
			using (FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
			{
				JsonSerializer.Serialize(file, taken, WorkshopJson.Default.TurnHolder);
			}

			return Outcome<TurnHolder>.Ok(taken);
		}
		catch (IOException) when (File.Exists(path))
		{
			Outcome<TurnHolder?> held = Show(path);
			return held.Value switch
			{
				TurnHolder holder when holder.Issue == issue => Outcome<TurnHolder>.Ok(holder),
				TurnHolder holder => Outcome<TurnHolder>.Fail(
					Busy,
					string.Create(CultureInfo.InvariantCulture, $"Job {holder.Issue} holds the turn since {holder.Since:O}.")),
				_ when held.ErrorCode is null => Outcome<TurnHolder>.Fail(
					Busy, "The turn was released while this job was taking it: take it again."),
				_ => Outcome<TurnHolder>.Fail(held.ErrorCode, held.Message ?? $"{path} can't be read."),
			};
		}
	}

	internal static Outcome<int> Release(string path, int issue, bool force)
	{
		Outcome<TurnHolder?> held = Show(path);
		if (held.ErrorCode is not null)
		{
			if (!force)
			{
				return Outcome<int>.Fail(held.ErrorCode, held.Message ?? string.Empty);
			}

			File.Delete(path);
			return Outcome<int>.Ok(0);
		}

		if (held.Value is not TurnHolder holder)
		{
			return force
				? Outcome<int>.Ok(0)
				: Outcome<int>.Fail(NotHeld, $"Job {issue} doesn't hold the turn. No job holds it.");
		}

		if (holder.Issue != issue && !force)
		{
			return Outcome<int>.Fail(NotHeld, $"Job {issue} doesn't hold the turn. Job {holder.Issue} holds it.");
		}

		File.Delete(path);
		return Outcome<int>.Ok(holder.Issue);
	}

	internal static Outcome<TurnHolder?> Show(string path)
	{
		for (int attempt = 1; attempt < EmptyReads && IsEmpty(path); attempt++)
		{
			Thread.Sleep(s_emptyWait);
		}

		Outcome<TurnHolder> read = JobJson.Read(path, WorkshopJson.Default.TurnHolder);
		return read.ErrorCode switch
		{
			null => Outcome<TurnHolder?>.Ok(read.Value),
			JobJson.Missing => Outcome<TurnHolder?>.Ok(null),
			_ => Outcome<TurnHolder?>.Fail(
				Unreadable, $"{read.Message} Release it with `job.cs turn release <issue> --force` once no job holds it."),
		};
	}

	private static bool IsEmpty(string path)
	{
		FileInfo file = new(path);
		return file.Exists && file.Length == 0;
	}
}
