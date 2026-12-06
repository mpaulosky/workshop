namespace Workshop.Tests.Unit;

/// A clock that always reads the same instant, so recorded times are predictable.
internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
	public static readonly DateTimeOffset Noon = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

	public override DateTimeOffset GetUtcNow() => now;
}
