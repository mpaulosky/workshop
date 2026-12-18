// =============================================
// Copyright (c) 2026. All rights reserved.
// File Name :     GateFailure.cs
// Company :       mpaulosky
// Author :        mpaulosky
// Solution Name : Workshop
// Project Name :  Workshop
// =============================================

using System.Text.Json.Serialization;

namespace Workshop.Gates;

/// <summary>
///   One reason the gate failed a job.
/// </summary>
/// <param name="Code">A stable code, such as <c>Gate.ProtectedPath</c>.</param>
/// <param name="Message">What the builder needs to fix.</param>
/// <param name="Criteria">
///   The spec's criterion numbers the failure is about, in order, which <c>/workshop</c> reads instead of the message;
///   <see langword="null" />, and left out of <c>gate.json</c>, when it names none.
/// </param>
public sealed record GateFailure(
	string Code,
	string Message,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? Criteria = null)
{
	/// <summary>
	///   Whether the other failure has the same code, message and criteria, the criteria compared by value.
	/// </summary>
	/// <param name="other">The failure to compare with.</param>
	/// <returns><see langword="true" /> when they're the same failure.</returns>
	public bool Equals(GateFailure? other)
	{
		return other is not null
			&& Code == other.Code
			&& Message == other.Message
			&& (Criteria is null
				? other.Criteria is null
				: other.Criteria is not null && Criteria.SequenceEqual(other.Criteria));
	}

	/// <inheritdoc />
	public override int GetHashCode()
	{
		HashCode hash = new();
		hash.Add(Code);
		hash.Add(Message);
		foreach (int criterion in Criteria ?? [])
		{
			hash.Add(criterion);
		}

		return hash.ToHashCode();
	}
}
