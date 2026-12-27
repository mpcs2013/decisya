using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests.TestSupport;

/// <summary>Small builders for the pure-domain tests of issue #413 (no database, no host, no clock).</summary>
internal static class TransactionSamples
{
    public static readonly TenantId Tenant = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    public static readonly Guid AccountId = Guid.Parse("0197c8a0-0000-7000-8000-000000000001");

    public static readonly Guid PayeeId = Guid.Parse("0197c8a0-0000-7000-8000-000000000002");

    public static readonly Instant Now = Instant.FromUtc(2026, 12, 12, 10, 0, 0);

    public static LedgerTransaction Record(
        PersonId actor,
        long amountMinor = 1000,
        TransactionDirection direction = TransactionDirection.Spending,
        Instant? now = null) =>
        LedgerTransaction.Record(
            Tenant,
            AccountId,
            Currency.FromCode("EUR"),
            new LocalDate(2026, 12, 10),
            direction,
            amountMinor,
            PayeeId,
            TransactionNote.None,
            CategoryChoice.None,
            actor,
            now ?? Now);

    public static TransactionNote Note(string? text) =>
        TransactionNote.TryCreate(text, out var note) ? note : throw new InvalidOperationException("Test note is invalid.");
}
