// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     StateOpener.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

namespace Workshop.Shots;

/// <summary>
///   Opens the state an open-state shot shows, such as a menu, by clicking its control until the control says it's
///   open. Only a control that says so is clicked: one that doesn't can't be told from one whose click did nothing yet,
///   and a second click on an open toggle would close it.
/// </summary>
/// <param name="delay">
///   Waits between checks; <see cref="Task.Delay(TimeSpan, CancellationToken)" /> outside tests.
/// </param>
public sealed class StateOpener(Func<TimeSpan, CancellationToken, Task> delay)
{
	private const int Clicks = 5;
	private const int ChecksPerClick = 10;
	private static readonly TimeSpan s_check = TimeSpan.FromMilliseconds(300);

	/// <summary>Opens with real waits between checks.</summary>
	public StateOpener()
		: this(Task.Delay)
	{
	}

	/// <summary>
	///   Opens <paramref name="shot" />'s state on <paramref name="page" /> with <paramref name="control" />.
	/// </summary>
	/// <param name="control">The control that opens it.</param>
	/// <param name="page">The page's address, for a failure's message.</param>
	/// <param name="shot">The open-state shot.</param>
	/// <param name="cancellationToken">Stops the opening.</param>
	/// <returns>
	///   <c>true</c> once it's open; <c>Shoot.NoControl</c> when the page has no such control, or <c>Shoot.Failed</c>
	///   when the control says nothing about being open, or never says it's open.
	/// </returns>
	public async Task<Outcome<bool>> OpenAsync(
		IOpenControl control, Uri page, Shot shot, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(control);
		ArgumentNullException.ThrowIfNull(shot);
		if (!await control.FindAsync(cancellationToken).ConfigureAwait(false))
		{
			return shot.ControlMissing(page);
		}

		for (int click = 0; click < Clicks; click++)
		{
			switch (await control.IsOpenAsync(cancellationToken).ConfigureAwait(false))
			{
				case null:
					return Outcome<bool>.Fail(
						"Shoot.Failed",
						$"{page}'s control named {shot.Click} doesn't say whether {shot.State} is open: give it "
							+ "aria-expanded, or make it a <details>'s <summary> (browser.preview.openStates).");
				case true:
					return Outcome<bool>.Ok(true);
			}

			await control.ClickAsync(cancellationToken).ConfigureAwait(false);
			for (int check = 0; check < ChecksPerClick; check++)
			{
				await delay(s_check, cancellationToken).ConfigureAwait(false);
				if (await control.IsOpenAsync(cancellationToken).ConfigureAwait(false) == true)
				{
					return Outcome<bool>.Ok(true);
				}
			}
		}

		return Outcome<bool>.Fail(
			"Shoot.Failed",
			$"{page} didn't open {shot.State} after {Clicks} clicks on the control named {shot.Click} "
				+ "(browser.preview.openStates).");
	}
}
