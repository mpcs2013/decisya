using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.LedgerHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 1 (NFR-90) at the handler level, as the real <c>decisya_ledger</c> role on a migrated Postgres 18
/// database and a fixed NodaTime clock: a future opening date inside the limit is accepted with a day count, a date of
/// today or earlier carries none, a date beyond the limit is refused with nothing stored and no audit record, the boundary
/// follows the server's UTC midnight, the limit is the host's value, a stored date beyond the limit is never re-checked by a
/// rename or a read, and the restated date of a currency change follows G2 D9. Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerOpeningDateScenarioTests(PostgresFixture pg)
{
    private static readonly TenantId Space = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly Instant ServerNow = Instant.FromUtc(2026, 12, 7, 12, 0);

    private static async Task<LedgerHarness> StartAsync(PostgresFixture fixture, CancellationToken ct, Action<IServiceCollection>? configure = null)
    {
        var h = await CreateAsync(fixture, ct, configure);
        h.Clock.Reset(ServerNow);
        return h;
    }

    [Theory]
    [InlineData(2026, 12, 8, 1)]
    [InlineData(2027, 1, 6, 30)]
    [InlineData(2027, 6, 5, 180)]
    public async Task A_future_opening_date_inside_the_limit_is_accepted_with_a_day_count(int year, int month, int day, int days)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);

        var created = await h.CreateDatedAccountAsync(Space, new LocalDate(year, month, day), 125000, ct);

        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        created.Account!.OpeningDateDaysAhead.Should().Be(days);
        created.Account.OpeningDate.Should().Be($"{year:D4}-{month:D2}-{day:D2}");
        (await h.GetAccountAsync(Space, created.AccountId!.Value, ct))!.OpeningDateDaysAhead.Should().Be(days, "every response states it");
        (await h.ListAsync(Space, ct)).Accounts.Single().OpeningDateDaysAhead.Should().Be(days);
        (await h.AuditRowsOfAsync(Space, ct)).Should().ContainSingle();
    }

    [Theory]
    [InlineData(2026, 12, 7)]
    [InlineData(2026, 12, 1)]
    [InlineData(2020, 1, 31)]
    public async Task A_date_of_today_or_earlier_carries_no_warning(int year, int month, int day)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);

        var created = await h.CreateDatedAccountAsync(Space, new LocalDate(year, month, day), 125000, ct);

        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        created.Account!.OpeningDateDaysAhead.Should().BeNull();
    }

    [Theory]
    [InlineData(2027, 6, 6)]
    [InlineData(2027, 12, 7)]
    [InlineData(2037, 1, 1)]
    public async Task A_date_beyond_the_limit_is_refused_and_nothing_is_stored(int year, int month, int day)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);

        var created = await h.CreateDatedAccountAsync(Space, new LocalDate(year, month, day), 125000, ct);

        created.Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
        created.Account.Should().BeNull();
        (await h.TotalLedgerRowsAsync(ct)).Should().Be(0, "the refusal comes before the transaction, so not even the book row is written");
        (await h.AuditRowsOfAsync(Space, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_boundary_follows_the_servers_date_at_midnight()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var other = TenantId.From(Guid.Parse("2f1a8d5e-3b4c-4e6f-9a7b-1c2d3e4f5a6b"));

        h.Clock.Reset(Instant.FromUtc(2026, 12, 7, 23, 59, 59));
        (await h.CreateDatedAccountAsync(Space, new LocalDate(2027, 6, 5), 100, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.CreateDatedAccountAsync(other, new LocalDate(2027, 6, 6), 100, ct)).Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);

        h.Clock.Reset(Instant.FromUtc(2026, 12, 8, 0, 0, 0));
        var accepted = await h.CreateDatedAccountAsync(other, new LocalDate(2027, 6, 6), 100, ct);
        accepted.Outcome.Should().Be(LedgerOutcome.Succeeded);
        accepted.Account!.OpeningDateDaysAhead.Should().Be(180);
    }

    [Fact]
    public async Task The_limit_is_a_setting_of_the_server_with_a_default_of_180_days()
    {
        var ct = TestContext.Current.CancellationToken;

        // The harness default is the module's default: 180 accepted, 181 refused.
        await using (var byDefault = await StartAsync(pg, ct))
        {
            (await byDefault.CreateDatedAccountAsync(Space, new LocalDate(2027, 6, 5), 100, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
            (await byDefault.CreateDatedAccountAsync(Space, new LocalDate(2027, 6, 6), 100, ct)).Outcome
                .Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
        }

        // The host sets 30: day 30 accepted, day 31 refused.
        await using var thirty = await StartAsync(pg, ct, services => services.AddSingleton(OpeningDateLimit.Create(30)));
        (await thirty.CreateDatedAccountAsync(Space, new LocalDate(2027, 1, 6), 100, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await thirty.CreateDatedAccountAsync(Space, new LocalDate(2027, 1, 7), 100, ct)).Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
    }

    [Fact]
    public async Task A_stored_date_beyond_the_limit_is_never_rechecked_by_a_rename_or_a_read()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var id = (await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 125000, ct)).AccountId!.Value;
        await h.ExecuteAsOwnerAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'", ct);

        var renamed = await h.RenameAccountAsync(Space, id, "Household", ct);

        renamed.Outcome.Should().Be(LedgerOutcome.Succeeded);
        renamed.Account!.OpeningDate.Should().Be("2028-01-01");
        renamed.Account.OpeningDateDaysAhead.Should().Be(Period.Between(new LocalDate(2026, 12, 7), new LocalDate(2028, 1, 1), PeriodUnits.Days).Days,"nothing caps the real count");
        (await h.GetAccountAsync(Space, id, ct))!.OpeningDate.Should().Be("2028-01-01");
        (await h.ListAsync(Space, ct)).Accounts.Single().OpeningDate.Should().Be("2028-01-01");
    }

    [Fact]
    public async Task A_stored_date_of_9999_12_31_gives_a_real_day_count_on_a_list_a_read_and_a_rename()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var id = (await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 125000, ct)).AccountId!.Value;
        await h.ExecuteAsOwnerAsync("UPDATE ledger.accounts SET opening_date = DATE '9999-12-31'", ct);
        var expected = Period.Between(new LocalDate(2026, 12, 7), new LocalDate(9999, 12, 31), PeriodUnits.Days).Days;

        (await h.ListAsync(Space, ct)).Accounts.Single().OpeningDateDaysAhead.Should().Be(expected);
        (await h.GetAccountAsync(Space, id, ct))!.OpeningDateDaysAhead.Should().Be(expected);
        var renamed = await h.RenameAccountAsync(Space, id, "Far", ct);
        renamed.Outcome.Should().Be(LedgerOutcome.Succeeded);
        renamed.Account!.OpeningDateDaysAhead.Should().Be(expected);
    }

    // ---- D9: the currency change restates a date ----

    [Fact]
    public async Task A_currency_change_that_restates_a_date_beyond_the_limit_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var id = (await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 125000, ct)).AccountId!.Value;
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var changed = await h.ChangeCurrencyDatedAsync(Space, id, "JPY", 5000, new LocalDate(2027, 6, 6), ct);

        changed.Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
        (await h.QueryAsOwnerAsync(
            "SELECT currency || '/' || opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts", ct))
            .Should().Equal("EUR/125000/2026-12-01");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore, "no audit record for the refusal");
    }

    [Fact]
    public async Task A_currency_change_that_restates_the_unchanged_stored_date_is_accepted_even_beyond_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var id = (await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 125000, ct)).AccountId!.Value;
        await h.ExecuteAsOwnerAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'", ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var changed = await h.ChangeCurrencyDatedAsync(Space, id, "JPY", 5000, new LocalDate(2028, 1, 1), ct);

        changed.Outcome.Should().Be(LedgerOutcome.Succeeded);
        changed.Account!.OpeningDate.Should().Be("2028-01-01");
        (await h.QueryAsOwnerAsync("SELECT currency || '/' || opening_date::text FROM ledger.accounts", ct)).Should().Equal("JPY/2028-01-01");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore + 1, "exactly one audit record");
    }

    [Fact]
    public async Task A_currency_change_that_restates_a_different_date_inside_the_limit_is_accepted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var id = (await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 125000, ct)).AccountId!.Value;

        var changed = await h.ChangeCurrencyDatedAsync(Space, id, "JPY", 5000, new LocalDate(2027, 1, 6), ct);

        changed.Outcome.Should().Be(LedgerOutcome.Succeeded);
        changed.Account!.OpeningDateDaysAhead.Should().Be(30);
    }

    [Fact]
    public async Task A_currency_change_that_restates_neither_balance_nor_date_is_never_refused_by_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var id = (await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 125000, ct)).AccountId!.Value;
        await h.ExecuteAsOwnerAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'", ct);

        var changed = await h.ChangeCurrencyDatedAsync(Space, id, "JPY", null, null, ct);

        changed.Outcome.Should().Be(LedgerOutcome.Succeeded);
        changed.Account!.OpeningDate.Should().BeNull();
        changed.Account.OpeningDateDaysAhead.Should().BeNull();
    }

    [Fact]
    public async Task A_create_always_applies_the_limit_even_for_a_date_a_stored_account_already_holds()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await h.CreateDatedAccountAsync(Space, new LocalDate(2026, 12, 1), 100, ct);
        await h.ExecuteAsOwnerAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'", ct);

        var second = await h.CreateDatedAccountAsync(Space, new LocalDate(2028, 1, 1), 100, ct, "Second");

        second.Outcome.Should().Be(LedgerOutcome.OpeningDateTooFarAhead);
    }
}
