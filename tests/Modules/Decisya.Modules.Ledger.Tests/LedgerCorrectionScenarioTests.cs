using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.LedgerHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 2 and the correction half of Story 7 (NFR-91, NFR-83; G3 M393-01, M393-04) at the handler level,
/// as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: the success path with exactly one audit
/// record, the pair rule, the refusals in G2's order with no audit record, the "holds a transaction" refusal through the
/// <c>IAccountActivity</c> seam (A6), and the fault matrix (a failing audit append or account write leaves nothing).
/// Test names follow the Gherkin scenario titles. The refusals that need a request are in
/// <c>Decisya.Api.Tests.Authentication.LedgerEndpointPostgresTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerCorrectionScenarioTests(PostgresFixture pg)
{
    private const string CorrectAction = "ledger.account.opening_balance_correct";
    private static readonly TenantId Space = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly LocalDate Opened = new(2026, 12, 1);

    private async Task<(LedgerHarness Harness, Guid Id)> SeedAsync(
        CancellationToken ct, Action<Microsoft.Extensions.DependencyInjection.IServiceCollection>? configure = null, bool withTransaction = false)
    {
        var h = await CreateAsync(pg, ct, configure);
        h.Clock.Reset(Instant.FromUtc(2026, 12, 7, 12, 0));
        var created = await h.CreateDatedAccountAsync(Space, Opened, 125000, ct);
        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        if (withTransaction)
        {
            // A real transaction (issue #413) replaces the EP-04 seam: the account holds one, so its anchor is locked.
            await h.AddOkAsync(Space, new TxInput(created.AccountId!.Value, Opened.PlusDays(2), 100), ct);
        }

        return (h, created.AccountId!.Value);
    }

    [Fact]
    public async Task The_owner_corrects_the_opening_balance_and_date()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var corrected = await h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2026, 11, 15), ct);

        corrected.Outcome.Should().Be(LedgerOutcome.Succeeded);
        corrected.Account!.OpeningBalance.AmountMinor.Should().Be(98000);
        corrected.Account.OpeningBalance.Currency.Should().Be("EUR");
        corrected.Account.OpeningDate.Should().Be("2026-11-15");
        corrected.Account.Balance.AmountMinor.Should().Be(98000);
        corrected.Account.Name.Should().Be("Everyday");
        corrected.Account.Currency.Should().Be("EUR");
        (await h.QueryAsOwnerAsync(
            "SELECT opening_balance_minor::text || '/' || currency || '/' || opening_date::text FROM ledger.accounts", ct))
            .Should().Equal("98000/EUR/2026-11-15");

        var audit = await h.AuditRowsOfAsync(Space, ct);
        audit.Should().HaveCount(auditBefore + 1, "exactly one audit record");
        var record = audit.Last();
        record.Action.Should().Be(CorrectAction);
        record.SubjectId.Should().Be(id);
        record.Outcome.Should().Be("succeeded");
        record.FeatureKey.Should().BeNull();
    }

    [Fact]
    public async Task The_corrected_date_follows_the_future_date_rule()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;

        var inside = await h.CorrectAsync(Space, id, "EUR", 125000, new LocalDate(2027, 1, 6), ct);
        inside.Outcome.Should().Be(LedgerOutcome.Succeeded);
        inside.Account!.OpeningDateDaysAhead.Should().Be(30);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var beyond = await h.CorrectAsync(Space, id, "EUR", 125000, new LocalDate(2027, 6, 6), ct);

        beyond.Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
        (await h.QueryAsOwnerAsync("SELECT opening_date::text FROM ledger.accounts", ct)).Should().Equal("2027-01-06");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore, "no audit record for the refusal");
    }

    [Fact]
    public async Task A_correction_that_restates_the_unchanged_stored_date_beyond_the_limit_is_accepted()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;
        await h.ExecuteAsOwnerAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'", ct);

        var corrected = await h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2028, 1, 1), ct);

        corrected.Outcome.Should().Be(LedgerOutcome.Succeeded);
        corrected.Account!.OpeningDate.Should().Be("2028-01-01");
        corrected.Account.OpeningBalance.AmountMinor.Should().Be(98000);

        // A different date beyond the limit is still refused.
        (await h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2028, 1, 2), ct)).Outcome
            .Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
    }

    [Fact]
    public async Task A_negative_opening_balance_is_allowed()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;

        var corrected = await h.CorrectAsync(Space, id, "EUR", -4550, Opened, ct);

        corrected.Outcome.Should().Be(LedgerOutcome.Succeeded);
        corrected.Account!.Balance.AmountMinor.Should().Be(-4550);
    }

    [Fact]
    public async Task Restating_neither_clears_the_opening_balance_to_zero_with_no_date_and_writes_one_audit_record()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var cleared = await h.CorrectAsync(Space, id, "EUR", null, null, ct);

        cleared.Outcome.Should().Be(LedgerOutcome.Succeeded);
        cleared.Account!.OpeningBalance.AmountMinor.Should().Be(0);
        cleared.Account.OpeningDate.Should().BeNull();
        cleared.Account.OpeningDateDaysAhead.Should().BeNull();
        (await h.QueryAsOwnerAsync("SELECT opening_balance_minor::text || '/' || coalesce(opening_date::text, 'none') FROM ledger.accounts", ct))
            .Should().Equal("0/none");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore + 1);

        // Clearing an account that already has nothing is "unchanged".
        (await h.CorrectAsync(Space, id, "EUR", null, null, ct)).Outcome.Should().Be(LedgerOutcome.OpeningBalanceUnchanged);
    }

    [Fact]
    public async Task A_correction_that_changes_nothing_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var same = await h.CorrectAsync(Space, id, "EUR", 125000, Opened, ct);

        same.Outcome.Should().Be(LedgerOutcome.OpeningBalanceUnchanged);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore, "no audit record for the refusal");
    }

    [Fact]
    public async Task A_correction_in_another_currency_than_the_accounts_is_refused_and_the_account_is_unchanged()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct);
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var mismatch = await h.CorrectAsync(Space, id, "JPY", 125000, Opened, ct);

        mismatch.Outcome.Should().Be(LedgerOutcome.CurrencyMismatch);
        (await h.QueryAsOwnerAsync("SELECT currency || '/' || opening_balance_minor::text FROM ledger.accounts", ct)).Should().Equal("EUR/125000");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task An_account_that_holds_a_transaction_cannot_be_corrected_here()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct, withTransaction: true);
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var refused = await h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2026, 11, 15), ct);

        refused.Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.QueryAsOwnerAsync(
            "SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts", ct)).Should().Equal("125000/2026-12-01");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore, "no audit record for the refusal");
        (await h.GetAccountAsync(Space, id, ct))!.CurrencyLocked.Should().BeTrue();
    }

    [Fact]
    public async Task The_refusals_follow_the_order_of_the_architecture_note()
    {
        var ct = TestContext.Current.CancellationToken;
        var (h, id) = await SeedAsync(ct, withTransaction: true);
        await using var _ = h;

        // currency mismatch comes before the date limit, which comes before "has transactions", which comes before "unchanged".
        (await h.CorrectAsync(Space, id, "JPY", 1, new LocalDate(2037, 1, 1), ct)).Outcome.Should().Be(LedgerOutcome.CurrencyMismatch);
        (await h.CorrectAsync(Space, id, "EUR", 1, new LocalDate(2037, 1, 1), ct)).Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
        (await h.CorrectAsync(Space, id, "EUR", 125000, Opened, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
    }

    [Fact]
    public async Task The_audit_record_of_a_correction_holds_no_name_amount_or_date()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        h.Clock.Reset(Instant.FromUtc(2026, 12, 7, 12, 0));
        var created = await h.CreateDatedAccountAsync(Space, Opened, 111222333, ct, "CANARY-NAME-7c1e");
        await h.CorrectAsync(Space, created.AccountId!.Value, "EUR", 918273645, new LocalDate(2027, 3, 17), ct);

        var texts = await h.AuditRowTextsAsync(ct);

        texts.Should().HaveCount(2);
        texts.Should().NotContain(t => t.Contains("CANARY-NAME-7c1e", StringComparison.Ordinal)
            || t.Contains("918273645", StringComparison.Ordinal)
            || t.Contains("111222333", StringComparison.Ordinal)
            || t.Contains("2027-03-17", StringComparison.Ordinal)
            || t.Contains("2026-12-01", StringComparison.Ordinal));
    }

    // ---- no tenant ----

    [Fact]
    public async Task No_tenant_means_no_rows_and_a_refused_correction_runs_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var commands = new CommandCountingInterceptor();
        var (h, id) = await SeedAsync(ct, LedgerFaults.Intercept(commands));
        await using var _ = h;
        var seeded = commands.Count;

        foreach (var ambient in new TenantResolution[] { TenantResolution.NoTenant, default })
        {
            (await h.CorrectAsync(ambient, id, "EUR", 1, Opened, ct)).Outcome.Should().Be(LedgerOutcome.Forbidden);
        }

        commands.Count.Should().Be(seeded, "a refused write runs no command against the database");
    }

    // ---- fault matrix (NFR-83, NFR-91, M393-04 (d)) ----

    [Fact]
    public async Task A_failed_audit_write_rolls_the_correction_back()
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        var (h, id) = await SeedAsync(ct, LedgerFaults.Decorate(inner => gate.Wrap(inner)));
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        gate.Armed = true;

        var act = () => h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2026, 11, 15), ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.QueryAsOwnerAsync("SELECT opening_balance_minor::text FROM ledger.accounts", ct)).Should().Equal("125000");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore, "the real append was rolled back with the transaction");
    }

    [Fact]
    public async Task A_failed_account_write_leaves_no_audit_record()
    {
        var ct = TestContext.Current.CancellationToken;
        var save = new ThrowOnSaveInterceptor(armed: false);
        var (h, id) = await SeedAsync(ct, LedgerFaults.Intercept(save));
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        save.Armed = true;

        var act = () => h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2026, 11, 15), ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.QueryAsOwnerAsync("SELECT opening_balance_minor::text FROM ledger.accounts", ct)).Should().Equal("125000");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task A_commit_that_fails_leaves_the_correction_undone_and_no_audit_record()
    {
        var ct = TestContext.Current.CancellationToken;
        var commit = new ThrowOnCommitInterceptor(armed: false);
        var (h, id) = await SeedAsync(ct, LedgerFaults.Intercept(commit));
        await using var _ = h;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        commit.Armed = true;

        var act = () => h.CorrectAsync(Space, id, "EUR", 98000, new LocalDate(2026, 11, 15), ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.QueryAsOwnerAsync("SELECT opening_balance_minor::text FROM ledger.accounts", ct)).Should().Equal("125000");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }
}
