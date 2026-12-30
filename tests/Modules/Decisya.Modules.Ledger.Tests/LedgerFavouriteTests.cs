using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #463, G3 M463-02 (c), M463-04 (b) and (c) and M463-01 (d), as the real <c>decisya_ledger</c> role on a migrated
/// Postgres 18 database: the second guard behind the category book (a forced 23505 on the level's index) answers success
/// with no audit record, every other database violation propagates, a failed audit write or commit leaves the mark as it
/// was, and a request with no tenant runs no command.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerFavouriteTests(PostgresFixture pg)
{
    private enum Injection
    {
        SameMark,
        SamePrimaryKey,
        EntryGone,
    }

    /// <summary>
    /// Runs once, between the handler's lookup and its INSERT: a second connection commits a row (or removes the entry),
    /// which the category book makes impossible for any real request.
    /// </summary>
    private sealed class RaceInterceptor : SaveChangesInterceptor
    {
        public string OwnerConnectionString { get; set; } = string.Empty;

        public Injection? Armed { get; set; }

        public Guid InjectedId { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed is { } injection)
            {
                Armed = null;
                var added = eventData.Context!.ChangeTracker.Entries<CategoryFavourite>().Single(e => e.State == EntityState.Added).Entity;
                await InjectAsync(injection, added, cancellationToken);
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private async Task InjectAsync(Injection injection, CategoryFavourite added, CancellationToken ct)
        {
            await using var connection = new NpgsqlConnection(OwnerConnectionString);
            await connection.OpenAsync(ct);

            if (injection == Injection.EntryGone)
            {
                await using var delete = new NpgsqlCommand("DELETE FROM ledger.categories WHERE id = @id", connection);
                delete.Parameters.AddWithValue("id", added.CategoryId!.Value);
                (await delete.ExecuteNonQueryAsync(ct)).Should().Be(1);
                return;
            }

            InjectedId = injection == Injection.SamePrimaryKey ? added.Id : Guid.CreateVersion7();
            await using var insert = new NpgsqlCommand(
                "INSERT INTO ledger.category_favourites (id, tenant_id, person_id, category_id, subcategory_id, created_at) " +
                "VALUES (@id, @tenant, @person, @category, @subcategory, now())",
                connection);
            insert.Parameters.AddWithValue("id", InjectedId);
            insert.Parameters.AddWithValue("tenant", added.TenantId.Value);
            insert.Parameters.AddWithValue("person", injection == Injection.SamePrimaryKey ? PersonB.Value : added.PersonId.Value);
            insert.Parameters.Add(new NpgsqlParameter("category", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)added.CategoryId ?? DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter("subcategory", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)added.SubcategoryId ?? DBNull.Value });
            (await insert.ExecuteNonQueryAsync(ct)).Should().Be(1);
        }
    }

    private static async Task<(Guid Category, Guid Sub)> SeedAsync(LedgerHarness h, TenantId tenant, CancellationToken ct)
    {
        var category = await h.CategoryOkAsync(tenant, "Bills", ct);
        var sub = await h.SubOkAsync(tenant, category, "Electricity", ct);
        return (category, sub);
    }

    private static async Task<List<string>> FavouriteRecordsAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        [.. (await h.AuditRowsOfAsync(tenant, ct))
            .Where(r => r.Action.StartsWith("ledger.favourite.", StringComparison.Ordinal))
            .Select(r => $"{r.Action}|{r.SubjectId:D}")
            .Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(nameof(FavouriteLevel.Category))]
    [InlineData(nameof(FavouriteLevel.Subcategory))]
    public async Task A_race_on_the_levels_unique_index_reads_as_already_marked_and_writes_no_audit_record(string levelName)
    {
        var level = Enum.Parse<FavouriteLevel>(levelName);
        var ct = TestContext.Current.CancellationToken;
        var race = new RaceInterceptor();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(race));
        race.OwnerConnectionString = h.OwnerConnectionString;
        var (category, sub) = await SeedAsync(h, Space, ct);
        var entry = level == FavouriteLevel.Category ? category : sub;

        race.Armed = Injection.SameMark;
        var result = await h.SetFavouriteAsync(Space, PersonA, level, entry, marked: true, ct);

        race.Armed.Should().BeNull("the interceptor ran");
        result.Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.QueryAsOwnerAsync("SELECT id::text FROM ledger.category_favourites", ct))
            .Should().Equal(new[] { race.InjectedId.ToString("D") }, "exactly one row, the other writer's: the handler's transaction is not committed");
        (await FavouriteRecordsAsync(h, Space, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_violation_of_any_other_unique_constraint_propagates()
    {
        var ct = TestContext.Current.CancellationToken;
        var race = new RaceInterceptor();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(race));
        race.OwnerConnectionString = h.OwnerConnectionString;
        var (category, _) = await SeedAsync(h, Space, ct);

        race.Armed = Injection.SamePrimaryKey;
        var act = () => h.SetFavouriteAsync(Space, PersonA, FavouriteLevel.Category, category, marked: true, ct);

        var failure = await act.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        (await FavouriteRecordsAsync(h, Space, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_foreign_key_violation_is_not_mapped_and_propagates()
    {
        var ct = TestContext.Current.CancellationToken;
        var race = new RaceInterceptor();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(race));
        race.OwnerConnectionString = h.OwnerConnectionString;
        var category = await h.CategoryOkAsync(Space, "Vanishing", ct);

        race.Armed = Injection.EntryGone;
        var act = () => h.SetFavouriteAsync(Space, PersonA, FavouriteLevel.Category, category, marked: true, ct);

        var failure = await act.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
        (await h.FavouriteRowsAsync(ct)).Should().BeEmpty();
        (await FavouriteRecordsAsync(h, Space, ct)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(nameof(FavouriteLevel.Category), true, "audit")]
    [InlineData(nameof(FavouriteLevel.Category), true, "commit")]
    [InlineData(nameof(FavouriteLevel.Category), false, "audit")]
    [InlineData(nameof(FavouriteLevel.Category), false, "commit")]
    [InlineData(nameof(FavouriteLevel.Subcategory), true, "audit")]
    [InlineData(nameof(FavouriteLevel.Subcategory), true, "commit")]
    [InlineData(nameof(FavouriteLevel.Subcategory), false, "audit")]
    [InlineData(nameof(FavouriteLevel.Subcategory), false, "commit")]
    public async Task A_failure_leaves_the_mark_as_it_was(string levelName, bool marked, string fault)
    {
        var level = Enum.Parse<FavouriteLevel>(levelName);
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        var commit = new ThrowOnCommitInterceptor(armed: false);
        await using var h = await StartAsync(pg, ct, LedgerFaults.All(LedgerFaults.Decorate(gate.Wrap), LedgerFaults.Intercept(commit)));
        var (category, sub) = await SeedAsync(h, Space, ct);
        var entry = level == FavouriteLevel.Category ? category : sub;
        if (!marked)
        {
            (await h.SetFavouriteAsync(Space, PersonA, level, entry, marked: true, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        }

        var rows = await h.FavouriteRowsAsync(ct);
        var records = await FavouriteRecordsAsync(h, Space, ct);
        gate.Armed = fault == "audit";
        commit.Armed = fault == "commit";

        var act = () => h.SetFavouriteAsync(Space, PersonA, level, entry, marked, ct);

        await act.Should().ThrowAsync<InjectedFaultException>("no success is reported");
        (await h.FavouriteRowsAsync(ct)).Should().Equal(rows);
        (await FavouriteRecordsAsync(h, Space, ct)).Should().Equal(records);
    }

    [Theory]
    [InlineData(nameof(FavouriteLevel.Category))]
    [InlineData(nameof(FavouriteLevel.Subcategory))]
    public async Task Each_effective_change_writes_one_record_of_ids_and_the_actor_and_a_repeat_writes_nothing(string levelName)
    {
        var level = Enum.Parse<FavouriteLevel>(levelName);
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (category, sub) = await SeedAsync(h, Space, ct);
        var entry = level == FavouriteLevel.Category ? category : sub;

        foreach (var marked in new[] { false, true, true, false, false })
        {
            (await h.SetFavouriteAsync(Space, PersonA, level, entry, marked, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        }

        var records = (await h.AuditRowsOfAsync(Space, ct))
            .Where(r => r.Action.StartsWith("ledger.favourite.", StringComparison.Ordinal)).ToList();
        records.Select(r => r.Action).Should().BeEquivalentTo("ledger.favourite.mark", "ledger.favourite.unmark");
        records.Should().OnlyContain(r => r.SubjectId == entry && r.ActorPersonId == PersonA && r.FeatureKey == null && r.Outcome == "succeeded");
        (await h.FavouriteRowsAsync(ct)).Should().BeEmpty();

        // An unmark of a deleted entry is "not found", not a no-op success (G2's interpretation).
        (await h.DeleteSubAsync(Space, sub, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.DeleteCategoryAsync(Space, category, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        (await h.SetFavouriteAsync(Space, PersonA, level, entry, marked: false, ct)).Outcome.Should().Be(CategoryOutcome.NotFound);
    }

    [Fact]
    public async Task No_tenant_or_an_invalid_one_is_forbidden_before_any_command()
    {
        var ct = TestContext.Current.CancellationToken;
        var commands = new CommandCountingInterceptor();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(commands));
        var (category, _) = await SeedAsync(h, Space, ct);
        var seeded = commands.Count;

        foreach (var ambient in new[] { TenantResolution.NoTenant, default(TenantResolution) })
        {
            foreach (var marked in new[] { true, false })
            {
                using var scope = h.Scope(ambient);
                var handler = scope.ServiceProvider.GetRequiredService<SetFavouriteHandler>();
                var result = await handler.HandleAsync(new SetFavourite(FavouriteLevel.Category, category, marked), ct);
                result.Outcome.Should().Be(CategoryOutcome.Forbidden);
            }
        }

        commands.Count.Should().Be(seeded);
        (await h.FavouriteRowsAsync(ct)).Should().BeEmpty();
    }
}
