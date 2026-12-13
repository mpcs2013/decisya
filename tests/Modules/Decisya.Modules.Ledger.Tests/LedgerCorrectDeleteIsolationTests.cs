using Decisya.Infrastructure.Persistence;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.LedgerHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 7 and NFR-91, platform invariant 1, G3 M393-01 (b) and (c) (the isolation-test skill), as the real
/// <c>decisya_ledger</c> role on a migrated Postgres 18 database: tenant A can neither correct nor delete tenant B's account
/// by its id; another space's id gives the same not-found outcome as a missing one whatever the request would otherwise
/// answer (a currency mismatch, a date too far ahead, an unchanged pair, "has transactions"); both spaces can correct and
/// delete their own; and at the model level a stub row with tenant B's id under tenant A affects no row, while a stub
/// carrying tenant B throws the tenant guard. Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerCorrectDeleteIsolationTests(PostgresFixture pg)
{
    private static readonly TenantId TenantA = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly TenantId TenantB = TenantId.From(Guid.Parse("2f1a8d5e-3b4c-4e6f-9a7b-1c2d3e4f5a6b"));

    private static async Task<Guid> SeedAsync(LedgerHarness h, TenantId tenant, string name, CancellationToken ct)
    {
        var created = await h.CreateAccountAsync(tenant, ct, name, "EUR", openingMinor: 125000);
        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        return created.AccountId!.Value;
    }

    [Fact]
    public async Task Another_spaces_account_cannot_be_corrected_or_deleted_and_the_answer_is_the_one_for_a_missing_id()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        var accountOfA = await SeedAsync(h, TenantA, "A's account", ct);
        await SeedAsync(h, TenantB, "B's account", ct);
        var missing = Guid.CreateVersion7();
        var accountsBefore = await h.AccountsOfAsync(TenantA, ct);
        var booksBefore = await h.BooksOfAsync(TenantA, ct);
        var auditBefore = await h.AuditRowsOfAsync(TenantA, ct);
        var auditOfB = (await h.AuditRowsOfAsync(TenantB, ct)).Count;

        var foreignCorrection = await h.CorrectAsync(TenantB, accountOfA, "EUR", 98000, new LocalDate(2026, 11, 15), ct);
        var missingCorrection = await h.CorrectAsync(TenantB, missing, "EUR", 98000, new LocalDate(2026, 11, 15), ct);
        var foreignDelete = await h.DeleteAsync(TenantB, accountOfA, ct);
        var missingDelete = await h.DeleteAsync(TenantB, missing, ct);

        foreignCorrection.Outcome.Should().Be(LedgerOutcome.NotFound);
        foreignCorrection.Should().Be(missingCorrection);
        foreignDelete.Outcome.Should().Be(LedgerOutcome.NotFound);
        foreignDelete.Should().Be(missingDelete);

        (await h.AccountsOfAsync(TenantA, ct)).Should().BeEquivalentTo(accountsBefore, "space A's account is unchanged and still exists");
        (await h.BooksOfAsync(TenantA, ct)).Should().BeEquivalentTo(booksBefore, "space A's lock row is untouched");
        (await h.AuditRowsOfAsync(TenantA, ct)).Should().BeEquivalentTo(auditBefore, "no audit record for space A");
        (await h.AuditRowsOfAsync(TenantB, ct)).Should().HaveCount(auditOfB, "none for space B either");
    }

    [Fact]
    public async Task A_foreign_id_learns_nothing_whatever_the_request_would_otherwise_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        h.Clock.Reset(Instant.FromUtc(2026, 12, 7, 12, 0));
        var accountOfA = await SeedAsync(h, TenantA, "A's account", ct);
        await SeedAsync(h, TenantB, "B's account", ct);

        // A's account holds one real transaction (issue #413 replaced the EP-04 seam).
        await h.AddOkAsync(TenantA, new TxInput(accountOfA, new LocalDate(2026, 11, 15), 100), ct);

        // Each request would be a different refusal on A's own account: a mismatch, a date too far ahead, "has transactions" (A's
        // account holds one here) and an unchanged pair. For B, all of them are the same outcome as for a missing id.
        var requests = new (string Currency, long? Minor, LocalDate? Date)[]
        {
            ("JPY", 125000, new LocalDate(2026, 11, 1)),
            ("EUR", 125000, new LocalDate(2037, 1, 1)),
            ("EUR", 125000, new LocalDate(2026, 11, 1)),
            ("EUR", 1, new LocalDate(2026, 10, 1)),
        };
        foreach (var (currency, minor, date) in requests)
        {
            var foreign = await h.CorrectAsync(TenantB, accountOfA, currency, minor, date, ct);
            var absent = await h.CorrectAsync(TenantB, Guid.CreateVersion7(), currency, minor, date, ct);
            foreign.Outcome.Should().Be(LedgerOutcome.NotFound, $"{currency} {minor} {date}");
            foreign.Should().Be(absent);
        }

        // The same request is "has transactions" for the account's own space, which proves the set-up is not vacuous.
        (await h.CorrectAsync(TenantA, accountOfA, "EUR", 1, new LocalDate(2026, 10, 1), ct)).Outcome
            .Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.DeleteAsync(TenantA, accountOfA, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.DeleteAsync(TenantB, accountOfA, ct)).Outcome.Should().Be(LedgerOutcome.NotFound);
    }

    [Fact]
    public async Task Both_spaces_correct_and_delete_their_own_accounts_and_never_each_others()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        var a = await SeedAsync(h, TenantA, "A one", ct);
        var b = await SeedAsync(h, TenantB, "B one", ct);

        (await h.CorrectAsync(TenantA, a, "EUR", 111, new LocalDate(2026, 11, 2), ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.CorrectAsync(TenantB, b, "EUR", 222, new LocalDate(2026, 11, 3), ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.GetAccountAsync(TenantA, a, ct))!.OpeningBalance.AmountMinor.Should().Be(111);
        (await h.GetAccountAsync(TenantB, b, ct))!.OpeningBalance.AmountMinor.Should().Be(222);

        (await h.DeleteAsync(TenantA, a, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);

        (await h.GetAccountAsync(TenantA, a, ct)).Should().BeNull();
        (await h.GetAccountAsync(TenantB, b, ct)).Should().NotBeNull("space B's account is untouched");
        (await h.DeleteAsync(TenantB, b, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.accounts", ct)).Should().Be(0);
        (await h.AuditRowsOfAsync(TenantA, ct)).Select(r => r.Action).Should().Equal(
            "ledger.account.create", "ledger.account.opening_balance_correct", "ledger.account.delete");
        (await h.AuditRowsOfAsync(TenantB, ct)).Select(r => r.Action).Should().Equal(
            "ledger.account.create", "ledger.account.opening_balance_correct", "ledger.account.delete");
    }

    [Fact]
    public async Task A_deletion_cannot_reach_another_tenants_row_through_the_global_filter()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        await SeedAsync(h, TenantA, "A one", ct);
        var b = await SeedAsync(h, TenantB, "B one", ct);
        var before = await h.AccountsOfAsync(TenantB, ct);

        // A stub with tenant B's id but tenant A's own tenant: the DELETE is keyed on the id and the tenant, so no row is affected.
        await using (var contextA = h.Context(TenantA))
        {
            var stub = Account.Open(TenantA, NewName("Stub"), Currency.FromCode("EUR"), null, null, Start, b);
            contextA.Accounts.Attach(stub);
            contextA.Accounts.Remove(stub);

            var act = () => contextA.SaveChangesAsync(ct);

            await act.Should().ThrowAsync<DbUpdateConcurrencyException>("no row matched the id and tenant A");
        }

        (await h.AccountsOfAsync(TenantB, ct)).Should().BeEquivalentTo(before, "tenant B's account still exists, unchanged");
    }

    [Fact]
    public async Task A_stub_row_that_carries_tenant_B_deleted_under_tenant_A_throws_the_tenant_guard_before_any_SQL()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        var b = await SeedAsync(h, TenantB, "B one", ct);
        var before = await h.AccountsOfAsync(TenantB, ct);

        await using (var contextA = h.Context(TenantA))
        {
            var stub = Account.Open(TenantB, NewName("Stub"), Currency.FromCode("EUR"), null, null, Start, b);
            contextA.Accounts.Attach(stub);
            contextA.Accounts.Remove(stub);

            var act = () => contextA.SaveChangesAsync(ct);

            await act.Should().ThrowAsync<TenantIsolationException>();
        }

        (await h.AccountsOfAsync(TenantB, ct)).Should().BeEquivalentTo(before);
    }
}
