using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The one place "today" is derived (issue #393, G1 decision 2): the UTC calendar date of an instant read from the
/// injected <see cref="IClock"/>. No request member, header or cookie is ever consulted.
/// </summary>
internal static class LedgerToday
{
    public static LocalDate From(Instant now) => now.InUtc().Date;
}
