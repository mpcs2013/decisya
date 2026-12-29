using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #462, G1 Stories 1, 2 and 4 and NFR-103, with G3 M462-03 (all or nothing), M462-04 (serialization on class 0)
/// and M462-05 (b) (one record of ids only per answer, none for a refusal), as the real <c>decisya_ledger</c> role on a
/// migrated Postgres 18 database. Every request runs in its own DI scope and context. The parallel matrices run 20 rounds
/// on fresh spaces, every other one with a stored pending book row and the rest with none, and no request may end in an
/// exception (the 5xx of the host, a 40P01 included). The HTTP side (who may answer, the body, problem bodies) is in
/// <c>Decisya.Api.Tests</c>.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerStarterSetTests(PostgresFixture pg)
{
    private const int Rounds = 20;
    private const int PoolSize = 24;
    private const string AcceptAction = "ledger.starter_set.accept";
    private const string DeclineAction = "ledger.starter_set.decline";

    private static readonly string[] Codes = ["en", "de", "fr", "pt"];

    // ---- helpers ----

    private static StarterSetLanguage Language(string code) =>
        StarterSet.TryParse(code, out var language) ? language : throw new InvalidOperationException("Not a starter set code.");

    private static async Task<CategoryCommandResult> AcceptAsync(LedgerHarness h, TenantResolution ambient, string code, CancellationToken ct)
    {
        using var scope = h.Scope(ambient);
        return await scope.ServiceProvider.GetRequiredService<AcceptStarterSetHandler>()
            .HandleAsync(new AcceptStarterSet(Language(code)), ct);
    }

    private static Task<CategoryCommandResult> AcceptAsync(LedgerHarness h, TenantId tenant, string code, CancellationToken ct) =>
        AcceptAsync(h, TenantResolution.For(tenant), code, ct);

    private static async Task<CategoryCommandResult> DeclineAsync(LedgerHarness h, TenantResolution ambient, CancellationToken ct)
    {
        using var scope = h.Scope(ambient);
        return await scope.ServiceProvider.GetRequiredService<DeclineStarterSetHandler>().HandleAsync(ct);
    }

    private static Task<CategoryCommandResult> DeclineAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        DeclineAsync(h, TenantResolution.For(tenant), ct);

    private static async Task<CategoryCommandResult> CreateAsAsync(
        LedgerHarness h, TenantId tenant, PersonId person, string name, CancellationToken ct)
    {
        using var scope = h.Scope(tenant);
        scope.ServiceProvider.GetRequiredService<TestCurrentCaller>().Person = person;
        return await scope.ServiceProvider.GetRequiredService<CreateCategoryHandler>()
            .HandleAsync(new CreateCategory(CategoryHarness.Named(name)), ct);
    }

    private static async Task<CategoryListResponse> ListAsync(LedgerHarness h, TenantId tenant, CancellationToken ct)
    {
        using var scope = h.Scope(tenant);
        return await scope.ServiceProvider.GetRequiredService<CategoryQueries>().ListAsync(ct);
    }

    private static Task<int> SeedPendingBookAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.category_books (id, tenant_id, lock_version, starter_offer, created_at) " +
            $"VALUES (gen_random_uuid(), '{tenant.Value:D}', 0, 'pending', now())", ct);

    /// <summary>The stored offer state: empty when the space has no book row.</summary>
    private static Task<List<string>> BookStateAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        h.QueryAsOwnerAsync($"SELECT starter_offer FROM ledger.category_books WHERE tenant_id = '{tenant.Value:D}'", ct);

    private static Task<long> CountAsync(LedgerHarness h, string table, TenantId tenant, CancellationToken ct) =>
        h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.{table} WHERE tenant_id = '{tenant.Value:D}'", ct);

    /// <summary>Every stored sub-category as <c>category|sub-category</c>.</summary>
    private static Task<List<string>> StoredPairsAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        h.QueryAsOwnerAsync(
            "SELECT c.name || '|' || s.name FROM ledger.subcategories s JOIN ledger.categories c ON c.id = s.category_id " +
            $"WHERE s.tenant_id = '{tenant.Value:D}'", ct);

    private static IEnumerable<string> PairsOf(string code) =>
        StarterSet.For(Language(code)).SelectMany(c => c.Subcategories.Select(s => $"{c.Name}|{s}"));

    private static async Task<List<string>> StarterActionsAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        (await h.AuditRowsOfAsync(tenant, ct)).Select(r => r.Action)
            .Where(a => a.StartsWith("ledger.starter_set.", StringComparison.Ordinal))
            .ToList();

    private static async Task AssertOneRecordAsync(LedgerHarness h, TenantId tenant, string action, CancellationToken ct)
    {
        var bookId = Guid.Parse((await h.QueryAsOwnerAsync(
            $"SELECT id::text FROM ledger.category_books WHERE tenant_id = '{tenant.Value:D}'", ct)).Single());
        var row = (await h.AuditRowsOfAsync(tenant, ct)).Should().ContainSingle().Which;

        row.Action.Should().Be(action);
        row.SubjectId.Should().Be(bookId, "the subject is the category book");
        row.TenantId.Should().Be(tenant.Value);
        row.ActorPersonId.Should().Be(TestCurrentCaller.DefaultPerson);
        row.Outcome.Should().Be("succeeded");
        row.FeatureKey.Should().BeNull();
    }

    // ---- one answer (Story 1, Story 2, M462-05 (b)) ----

    [Theory]
    [InlineData("en", false)]
    [InlineData("de", true)]
    [InlineData("fr", false)]
    [InlineData("pt", true)]
    public async Task An_accept_adds_the_set_of_its_language_with_one_record_of_ids_and_closes_the_offer(string code, bool pendingRow)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        if (pendingRow)
        {
            await SeedPendingBookAsync(h, Space, ct);
        }

        var offered = await ListAsync(h, Space, ct);
        offered.Categories.Should().BeEmpty();
        offered.StarterSet.Should().NotBeNull();
        offered.StarterSet!.Select(s => s.Language).Should().Equal(Codes);
        var previewed = offered.StarterSet!.Single(s => s.Language == code).Categories
            .SelectMany(c => c.Subcategories.Select(s => $"{c.Name}|{s}"))
            .ToList();

        (await AcceptAsync(h, Space, code, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);

        var stored = await StoredPairsAsync(h, Space, ct);
        stored.Should().BeEquivalentTo(PairsOf(code));
        stored.Should().BeEquivalentTo(previewed, "the accept adds exactly what the offer showed");
        (await CountAsync(h, "categories", Space, ct)).Should().Be(4);
        (await CountAsync(h, "subcategories", Space, ct)).Should().Be(12);
        (await CountAsync(h, "transactions", Space, ct)).Should().Be(0);
        (await BookStateAsync(h, Space, ct)).Should().Equal("accepted");
        await AssertOneRecordAsync(h, Space, AcceptAction, ct);
        var audit = string.Join("\n", await h.AuditRowTextsAsync(ct));
        foreach (var name in StarterSet.For(Language(code)).SelectMany(c => c.Subcategories.Prepend(c.Name)))
        {
            audit.Should().NotContain(name, "the record holds ids only");
        }

        (await ListAsync(h, Space, ct)).StarterSet.Should().BeNull();
        (await ListAsync(h, OtherSpace, ct)).StarterSet.Should().NotBeNull("another space's offer is untouched");
        (await CountAsync(h, "categories", OtherSpace, ct)).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_decline_is_stored_with_one_record_of_ids_and_adds_nothing(bool pendingRow)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        if (pendingRow)
        {
            await SeedPendingBookAsync(h, Space, ct);
        }

        (await DeclineAsync(h, Space, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);

        (await BookStateAsync(h, Space, ct)).Should().Equal("declined");
        (await CountAsync(h, "categories", Space, ct)).Should().Be(0);
        await AssertOneRecordAsync(h, Space, DeclineAction, ct);
        (await ListAsync(h, Space, ct)).StarterSet.Should().BeNull();

        // Declined survives a later first category.
        await h.CategoryOkAsync(Space, "Later", ct);
        (await BookStateAsync(h, Space, ct)).Should().Equal("declined");
    }

    [Theory]
    [InlineData("declined")]
    [InlineData("accepted then all deleted")]
    [InlineData("a member's category created and deleted")]
    [InlineData("pending but holds a category")]
    public async Task A_closed_offer_is_not_shown_and_both_answers_are_refused_without_a_record(string history)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        switch (history)
        {
            case "declined":
                (await DeclineAsync(h, Space, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
                break;
            case "accepted then all deleted":
                (await AcceptAsync(h, Space, "en", ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
                foreach (var category in (await ListAsync(h, Space, ct)).Categories)
                {
                    (await h.DeleteCategoryAsync(Space, category.Id, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
                }

                break;
            case "a member's category created and deleted":
                var created = await CreateAsAsync(h, Space, PersonB, "Mine", ct);
                created.Outcome.Should().Be(CategoryOutcome.Succeeded);
                (await h.DeleteCategoryAsync(Space, created.EntryId!.Value, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
                break;
            default:
                await h.CategoryOkAsync(Space, "Held", ct);
                await h.ExecuteAsOwnerAsync("UPDATE ledger.category_books SET starter_offer = 'pending'", ct);
                break;
        }

        var categories = await CountAsync(h, "categories", Space, ct);
        var state = await BookStateAsync(h, Space, ct);
        var records = (await h.AuditRowsOfAsync(Space, ct)).Count;

        (await ListAsync(h, Space, ct)).StarterSet.Should().BeNull(history);
        (await AcceptAsync(h, Space, "en", ct)).Outcome.Should().Be(CategoryOutcome.StarterSetUnavailable, history);
        (await DeclineAsync(h, Space, ct)).Outcome.Should().Be(CategoryOutcome.StarterSetUnavailable, history);

        (await CountAsync(h, "categories", Space, ct)).Should().Be(categories);
        (await BookStateAsync(h, Space, ct)).Should().Equal(state);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(records, "a refusal writes no record");
    }

    [Fact]
    public async Task An_answer_without_a_tenant_is_forbidden_and_writes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);

        foreach (var ambient in new[] { TenantResolution.NoTenant, TenantResolution.Invalid })
        {
            (await AcceptAsync(h, ambient, "en", ct)).Outcome.Should().Be(CategoryOutcome.Forbidden);
            (await DeclineAsync(h, ambient, ct)).Outcome.Should().Be(CategoryOutcome.Forbidden);
        }

        (await h.TotalLedgerRowsAsync(ct)).Should().Be(0);
        (await h.AuditRowTextsAsync(ct)).Should().BeEmpty();
    }

    // ---- Story 1: after the set was added ----

    [Fact]
    public async Task After_an_accept_one_place_stays_free_and_a_sixth_category_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        (await AcceptAsync(h, Space, "en", ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);

        var fifth = await h.CreateCategoryAsync(Space, "Fifth", ct);
        var sixth = await h.CreateCategoryAsync(Space, "Sixth", ct);

        fifth.Outcome.Should().Be(CategoryOutcome.Succeeded);
        sixth.Outcome.Should().Be(CategoryOutcome.CategoryLimitReached);
        CategoryLimitCheck.ShownCategoryLimit.Should().Be(5, "the refusal names this limit");
        (await CountAsync(h, "categories", Space, ct)).Should().Be(5);
    }

    [Fact]
    public async Task Starter_entries_can_be_renamed_moved_and_deleted_like_any_other_entry()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        (await AcceptAsync(h, Space, "en", ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        var added = (await ListAsync(h, Space, ct)).Categories;
        var home = added.Single(c => c.Name == "Home");
        var food = added.Single(c => c.Name == "Food");
        var transport = added.Single(c => c.Name == "Transport");

        (await h.RenameCategoryAsync(Space, home.Id, "House", ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.RenameSubAsync(Space, home.Subcategories.Single(s => s.Name == "Rent or mortgage").Id, "Rent", ct))
            .Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.MoveSubAsync(Space, home.Subcategories.Single(s => s.Name == "Furnishings").Id, transport.Id, ct))
            .Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.DeleteSubAsync(Space, home.Subcategories.Single(s => s.Name == "Maintenance").Id, ct))
            .Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.DeleteCategoryAsync(Space, food.Id, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);

        (await h.QueryAsOwnerAsync($"SELECT name FROM ledger.categories WHERE tenant_id = '{Space.Value:D}'", ct))
            .Should().BeEquivalentTo("House", "Bills & Utilities", "Transport");
        (await StoredPairsAsync(h, Space, ct)).Should().BeEquivalentTo(
            "House|Rent",
            "Bills & Utilities|Electricity", "Bills & Utilities|Water & Sewer", "Bills & Utilities|Internet & Mobile",
            "Transport|Public transport", "Transport|Fuel", "Transport|Car costs", "Transport|Furnishings");
    }

    // ---- M462-03: all or nothing ----

    private const string FailSeventhSubcategory =
        "CREATE FUNCTION ledger.test_fail_seventh_subcategory() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
        "IF (SELECT count(*) FROM ledger.subcategories WHERE tenant_id = NEW.tenant_id) >= 6 THEN " +
        "RAISE EXCEPTION 'injected fault'; END IF; RETURN NEW; END $$; " +
        "CREATE TRIGGER test_fail_seventh_subcategory BEFORE INSERT ON ledger.subcategories " +
        "FOR EACH ROW EXECUTE FUNCTION ledger.test_fail_seventh_subcategory();";

    [Theory]
    [InlineData("a sub-category insert", false)]
    [InlineData("a sub-category insert", true)]
    [InlineData("the audit write", false)]
    [InlineData("the audit write", true)]
    [InlineData("the commit", false)]
    [InlineData("the commit", true)]
    public async Task A_failed_accept_leaves_nothing_the_offer_stays_open_and_a_second_accept_succeeds_once(string fault, bool pendingRow)
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        var commit = new ThrowOnCommitInterceptor(armed: false);
        await using var h = await StartAsync(
            pg, ct, LedgerFaults.All(LedgerFaults.Decorate(gate.Wrap), LedgerFaults.Intercept(commit)));
        if (pendingRow)
        {
            await SeedPendingBookAsync(h, Space, ct);
        }

        switch (fault)
        {
            case "a sub-category insert":
                // Fails on the seventh sub-category, so the categories and six sub-categories have already been written.
                await h.ExecuteAsOwnerAsync(FailSeventhSubcategory, ct);
                break;
            case "the audit write":
                gate.Armed = true;
                break;
            default:
                commit.Armed = true;
                break;
        }

        var act = () => AcceptAsync(h, Space, "en", ct);

        if (fault == "a sub-category insert")
        {
            var failure = await act.Should().ThrowAsync<DbUpdateException>();
            failure.Which.InnerException.Should().BeOfType<PostgresException>().Which.SqlState.Should().Be("P0001");
        }
        else
        {
            await act.Should().ThrowAsync<InjectedFaultException>();
        }

        (await CountAsync(h, "categories", Space, ct)).Should().Be(0);
        (await CountAsync(h, "subcategories", Space, ct)).Should().Be(0);
        (await h.AuditRowsOfAsync(Space, ct)).Should().BeEmpty();
        (await BookStateAsync(h, Space, ct)).Should().Equal(pendingRow ? ["pending"] : Array.Empty<string>());
        (await ListAsync(h, Space, ct)).StarterSet.Should().NotBeNull("the offer is still open");

        gate.Armed = false;
        commit.Armed = false;
        if (fault == "a sub-category insert")
        {
            await h.ExecuteAsOwnerAsync("DROP TRIGGER test_fail_seventh_subcategory ON ledger.subcategories", ct);
        }

        (await AcceptAsync(h, Space, "en", ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await AcceptAsync(h, Space, "en", ct)).Outcome.Should().Be(CategoryOutcome.StarterSetUnavailable);
        (await CountAsync(h, "categories", Space, ct)).Should().Be(4);
        (await CountAsync(h, "subcategories", Space, ct)).Should().Be(12);
        (await StarterActionsAsync(h, Space, ct)).Should().Equal(AcceptAction);
    }

    // ---- M462-04: the parallel matrices (NFR-103) ----

    private static string FailureText(Exception ex)
    {
        var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
        return postgres is null ? ex.GetType().Name : $"{ex.GetType().Name} {postgres.SqlState}";
    }

    /// <summary>Releases every operation together; an exception becomes a failure text. Asserts there is none.</summary>
    private static async Task<List<(string Tag, CategoryOutcome Outcome)>> RaceAsync(
        IReadOnlyList<(string Tag, Func<Task<CategoryCommandResult>> Operation)> operations, string context)
    {
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = operations.Select(async o =>
        {
            await go.Task;
            try
            {
                var result = await Task.Run(o.Operation);
                return (o.Tag, Outcome: (CategoryOutcome?)result.Outcome, Failure: (string?)null);
            }
            catch (Exception ex)
            {
                return (o.Tag, Outcome: (CategoryOutcome?)null, Failure: (string?)FailureText(ex));
            }
        }).ToList();
        go.SetResult();
        var ended = await Task.WhenAll(tasks);

        ended.Where(a => a.Failure is not null).Select(a => $"{a.Tag}: {a.Failure}").Should().BeEmpty($"{context}: 0 5xx and 0 40P01");
        return [.. ended.Select(a => (a.Tag, a.Outcome!.Value))];
    }

    /// <summary>A fresh space per round; the odd rounds start with a stored pending book row, the even ones with none.</summary>
    private static async Task<(TenantId Tenant, string Context)> RoundAsync(LedgerHarness h, int round, CancellationToken ct)
    {
        var tenant = TenantId.New();
        if (round % 2 == 1)
        {
            await SeedPendingBookAsync(h, tenant, ct);
        }

        return (tenant, $"round {round}");
    }

    [Fact]
    public async Task Parallel_accepts_in_mixed_languages_add_the_set_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, context) = await RoundAsync(h, round, ct);

            var attempts = await RaceAsync(
                Enumerable.Range(0, 8)
                    .Select(i => (Codes[i % 4], (Func<Task<CategoryCommandResult>>)(() => AcceptAsync(h, tenant, Codes[i % 4], ct))))
                    .ToList(),
                context);

            attempts.Count(a => a.Outcome == CategoryOutcome.Succeeded).Should().Be(1, context);
            attempts.Count(a => a.Outcome == CategoryOutcome.StarterSetUnavailable).Should().Be(7, context);
            var winner = attempts.Single(a => a.Outcome == CategoryOutcome.Succeeded).Tag;
            (await StoredPairsAsync(h, tenant, ct)).Should().BeEquivalentTo(PairsOf(winner), $"{context}: one language only");
            (await CountAsync(h, "categories", tenant, ct)).Should().Be(4, context);
            (await StarterActionsAsync(h, tenant, ct)).Should().BeEquivalentTo([AcceptAction], context);
        }
    }

    [Fact]
    public async Task Parallel_accepts_and_creates_by_an_owner_and_a_member_never_pass_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, context) = await RoundAsync(h, round, ct);
            var operations = Enumerable.Range(0, 40)
                .Select(i => ($"create-{i}", (Func<Task<CategoryCommandResult>>)(
                    () => CreateAsAsync(h, tenant, i % 2 == 0 ? PersonA : PersonB, $"New {i}", ct))))
                .ToList();
            for (var i = 0; i < 4; i++)
            {
                var code = Codes[i];
                operations.Insert(i * 10, ($"accept-{code}", () => AcceptAsync(h, tenant, code, ct)));
            }

            var attempts = await RaceAsync(operations, context);

            var accepts = attempts.Where(a => a.Tag.StartsWith("accept-", StringComparison.Ordinal)).ToList();
            var creates = attempts.Where(a => a.Tag.StartsWith("create-", StringComparison.Ordinal)).ToList();
            var accepted = accepts.Count(a => a.Outcome == CategoryOutcome.Succeeded);
            var createdCount = creates.Count(a => a.Outcome == CategoryOutcome.Succeeded);
            accepted.Should().BeInRange(0, 1, context);
            createdCount.Should().Be(accepted == 1 ? 1 : 5, context);
            accepts.Count(a => a.Outcome == CategoryOutcome.StarterSetUnavailable).Should().Be(4 - accepted, context);
            creates.Count(a => a.Outcome == CategoryOutcome.CategoryLimitReached).Should().Be(40 - createdCount, context);
            (await CountAsync(h, "categories", tenant, ct)).Should().Be(5, context);
            (await CountAsync(h, "subcategories", tenant, ct)).Should().Be(accepted * 12, context);
            var records = (await h.AuditRowsOfAsync(tenant, ct)).Select(r => r.Action).ToList();
            records.Count(a => a == AcceptAction).Should().Be(accepted, context);
            records.Count(a => a == "ledger.category.create").Should().Be(createdCount, context);
            records.Should().HaveCount(accepted + createdCount, context);
        }
    }

    [Fact]
    public async Task An_accept_in_English_and_a_create_of_Food_at_the_same_time_give_one_Food()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, context) = await RoundAsync(h, round, ct);

            var attempts = await RaceAsync(
                [
                    ("accept", () => AcceptAsync(h, tenant, "en", ct)),
                    ("create", () => h.CreateCategoryAsync(tenant, "Food", ct)),
                ],
                context);

            var accept = attempts.Single(a => a.Tag == "accept").Outcome;
            var create = attempts.Single(a => a.Tag == "create").Outcome;
            if (accept == CategoryOutcome.Succeeded)
            {
                create.Should().Be(CategoryOutcome.NameInUse, context);
                (await CountAsync(h, "categories", tenant, ct)).Should().Be(4, context);
                (await CountAsync(h, "subcategories", tenant, ct)).Should().Be(12, context);
            }
            else
            {
                accept.Should().Be(CategoryOutcome.StarterSetUnavailable, context);
                create.Should().Be(CategoryOutcome.Succeeded, context);
                (await CountAsync(h, "categories", tenant, ct)).Should().Be(1, context);
                (await CountAsync(h, "subcategories", tenant, ct)).Should().Be(0, context);
            }

            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.categories WHERE tenant_id = '{tenant.Value:D}' AND name = 'Food'", ct))
                .Should().Be(1, context);
            (await h.AuditRowsOfAsync(tenant, ct)).Should().ContainSingle(context);
        }
    }

    [Fact]
    public async Task An_accept_and_a_decline_at_the_same_time_give_exactly_one_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, context) = await RoundAsync(h, round, ct);

            var attempts = await RaceAsync(
                [
                    ("accept", () => AcceptAsync(h, tenant, "pt", ct)),
                    ("decline", () => DeclineAsync(h, tenant, ct)),
                ],
                context);

            attempts.Count(a => a.Outcome == CategoryOutcome.Succeeded).Should().Be(1, context);
            attempts.Count(a => a.Outcome == CategoryOutcome.StarterSetUnavailable).Should().Be(1, context);
            var accepted = attempts.Single(a => a.Outcome == CategoryOutcome.Succeeded).Tag == "accept";
            (await CountAsync(h, "categories", tenant, ct)).Should().Be(accepted ? 4 : 0, context);
            (await CountAsync(h, "subcategories", tenant, ct)).Should().Be(accepted ? 12 : 0, context);
            (await BookStateAsync(h, tenant, ct)).Should().BeEquivalentTo([accepted ? "accepted" : "declined"], context);
            (await StarterActionsAsync(h, tenant, ct)).Should().BeEquivalentTo([accepted ? AcceptAction : DeclineAction], context);
        }
    }
}
