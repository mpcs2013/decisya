namespace Decisya.Modules.Ledger.Contracts;

/// <summary>Used and limit at one level (issue #460).</summary>
/// <param name="Used">The number of entries at that level.</param>
/// <param name="Limit">The most it may hold. Never null before EP-03; null means no limit is shown.</param>
public sealed record CategoryUsageDto(int Used, int? Limit);
