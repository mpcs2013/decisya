using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #463, NFR-105 and NFR-103 (G3 M463-02 (b)), as the real <c>decisya_ledger</c> role on a migrated Postgres 18
/// database, 20 rounds each on fresh spaces, every request in its own DI scope and context, all released together. No
/// request may end in an exception (the host's 5xx, a 40P01 included), there is at most one mark per person and entry,
/// the audit records match the changes exactly, and no mark refers to a deleted entry.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerFavouriteParallelTests(PostgresFixture pg)
{
    private const int Rounds = 20;
    private const int PoolSize = 24;

    private static async Task<List<(string Tag, CategoryOutcome? Outcome, string? Failure)>> RaceAsync(
        IReadOnlyList<(string Tag, Func<Task<CategoryCommandResult>> Operation)> operations)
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
                var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
                return (o.Tag, Outcome: (CategoryOutcome?)null, Failure: (string?)$"{ex.GetType().Name} {postgres?.SqlState}");
            }
        }).ToList();
        go.SetResult();
        return [.. await Task.WhenAll(tasks)];
    }

    private static void AssertNoFailure(IEnumerable<(string Tag, CategoryOutcome? Outcome, string? Failure)> attempts, string context) =>
        attempts.Where(a => a.Failure is not null).Select(a => $"{a.Tag}: {a.Failure}").Should().BeEmpty($"{context}: 0 5xx and 0 40P01");

    private static (string Tag, Func<Task<CategoryCommandResult>> Operation) Set(
        LedgerHarness h, string tag, TenantId tenant, PersonId person, FavouriteLevel level, Guid entry, bool marked, CancellationToken ct) =>
        (tag, () => h.SetFavouriteAsync(tenant, person, level, entry, marked, ct));

    private static async Task<(TenantId Tenant, Guid Entry)> FreshEntryAsync(LedgerHarness h, FavouriteLevel level, CancellationToken ct)
    {
        var tenant = TenantId.New();
        var category = await h.CategoryOkAsync(tenant, "Bills", ct);
        return (tenant, level == FavouriteLevel.Category ? category : await h.SubOkAsync(tenant, category, "Water", ct));
    }

    private static string Column(FavouriteLevel level) => level == FavouriteLevel.Category ? "category_id" : "subcategory_id";

    private static Task<long> MarksAsync(LedgerHarness h, FavouriteLevel level, Guid entry, CancellationToken ct) =>
        h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.category_favourites WHERE {Column(level)} = '{entry:D}'", ct);

    private static Task<long> RecordsAsync(LedgerHarness h, string action, Guid entry, CancellationToken ct) =>
        h.CountAsOwnerAsync(
            $"SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.favourite.{action}' AND subject_id = '{entry:D}'", ct);

    [Theory]
    [InlineData(nameof(FavouriteLevel.Category))]
    [InlineData(nameof(FavouriteLevel.Subcategory))]
    public async Task Parallel_marks_make_one_mark_and_one_record_and_parallel_unmarks_remove_it_once(string levelName)
    {
        var level = Enum.Parse<FavouriteLevel>(levelName);
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, entry) = await FreshEntryAsync(h, level, ct);
            var context = $"round {round}";

            var marks = await RaceAsync(Enumerable.Range(0, 16)
                .Select(i => Set(h, $"mark-{i}", tenant, PersonA, level, entry, true, ct)).ToList());

            AssertNoFailure(marks, context);
            marks.Should().OnlyContain(a => a.Outcome == CategoryOutcome.Succeeded, context);
            (await MarksAsync(h, level, entry, ct)).Should().Be(1, context);
            (await RecordsAsync(h, "mark", entry, ct)).Should().Be(1, context);

            var unmarks = await RaceAsync(Enumerable.Range(0, 16)
                .Select(i => Set(h, $"unmark-{i}", tenant, PersonA, level, entry, false, ct)).ToList());

            AssertNoFailure(unmarks, context);
            unmarks.Should().OnlyContain(a => a.Outcome == CategoryOutcome.Succeeded, context);
            (await MarksAsync(h, level, entry, ct)).Should().Be(0, context);
            (await RecordsAsync(h, "unmark", entry, ct)).Should().Be(1, context);
        }
    }

    [Theory]
    [InlineData(nameof(FavouriteLevel.Category))]
    [InlineData(nameof(FavouriteLevel.Subcategory))]
    public async Task Mixed_parallel_marks_and_unmarks_keep_the_records_equal_to_the_state(string levelName)
    {
        var level = Enum.Parse<FavouriteLevel>(levelName);
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, entry) = await FreshEntryAsync(h, level, ct);
            var context = $"round {round}";

            var attempts = await RaceAsync(Enumerable.Range(0, 32)
                .Select(i => Set(h, $"op-{i}", tenant, PersonA, level, entry, i % 2 == 0, ct)).ToList());

            AssertNoFailure(attempts, context);
            attempts.Should().OnlyContain(a => a.Outcome == CategoryOutcome.Succeeded, context);
            var stored = await MarksAsync(h, level, entry, ct);
            stored.Should().BeInRange(0, 1, context);
            var difference = await RecordsAsync(h, "mark", entry, ct) - await RecordsAsync(h, "unmark", entry, ct);
            difference.Should().Be(stored, context);
        }
    }

    [Theory]
    [InlineData(nameof(FavouriteLevel.Category))]
    [InlineData(nameof(FavouriteLevel.Subcategory))]
    public async Task Two_people_mark_at_the_same_time(string levelName)
    {
        var level = Enum.Parse<FavouriteLevel>(levelName);
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, entry) = await FreshEntryAsync(h, level, ct);
            var context = $"round {round}";

            var attempts = await RaceAsync(Enumerable.Range(0, 32)
                .Select(i => Set(h, $"mark-{i}", tenant, i % 2 == 0 ? PersonA : PersonB, level, entry, true, ct)).ToList());

            AssertNoFailure(attempts, context);
            attempts.Should().OnlyContain(a => a.Outcome == CategoryOutcome.Succeeded, context);
            (await h.QueryAsOwnerAsync(
                $"SELECT person_id::text FROM ledger.category_favourites WHERE {Column(level)} = '{entry:D}'", ct))
                .Should().BeEquivalentTo(new[] { PersonA.Value.ToString("D"), PersonB.Value.ToString("D") }, context);
            (await RecordsAsync(h, "mark", entry, ct)).Should().Be(2, context);
        }
    }

    /// <summary>Marks of the category and both of its sub-categories by two people.</summary>
    private static List<(string Tag, Func<Task<CategoryCommandResult>> Operation)> MarksOfAll(
        LedgerHarness h, TenantId tenant, Guid category, Guid[] subs, CancellationToken ct)
    {
        var operations = new List<(string Tag, Func<Task<CategoryCommandResult>> Operation)>();
        for (var i = 0; i < 4; i++)
        {
            var person = i % 2 == 0 ? PersonA : PersonB;
            operations.Add(Set(h, $"mark-category-{i}", tenant, person, FavouriteLevel.Category, category, true, ct));
            foreach (var sub in subs)
            {
                operations.Add(Set(h, $"mark-sub-{i}-{sub}", tenant, person, FavouriteLevel.Subcategory, sub, true, ct));
            }
        }

        return operations;
    }

    private static async Task<(TenantId Tenant, Guid Category, Guid[] Subs)> FreshTreeAsync(LedgerHarness h, CancellationToken ct)
    {
        var tenant = TenantId.New();
        var category = await h.CategoryOkAsync(tenant, "Travel", ct);
        Guid[] subs = [await h.SubOkAsync(tenant, category, "Train", ct), await h.SubOkAsync(tenant, category, "Plane", ct)];
        return (tenant, category, subs);
    }

    [Fact]
    public async Task A_category_delete_at_the_same_time_as_marks_leaves_no_mark()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, category, subs) = await FreshTreeAsync(h, ct);
            var operations = MarksOfAll(h, tenant, category, subs, ct);
            operations.Insert(operations.Count / 2, ("delete", () => h.DeleteCategoryAsync(tenant, category, ct)));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Single(a => a.Tag == "delete").Outcome.Should().Be(CategoryOutcome.Succeeded, context);
            attempts.Where(a => a.Tag != "delete").Should().OnlyContain(
                a => a.Outcome == CategoryOutcome.Succeeded || a.Outcome == CategoryOutcome.NotFound, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.category_favourites WHERE tenant_id = '{tenant.Value:D}'", ct))
                .Should().Be(0, context);
        }
    }

    [Fact]
    public async Task A_sub_category_delete_at_the_same_time_as_marks_keeps_only_the_other_entries_marks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, category, subs) = await FreshTreeAsync(h, ct);
            var operations = MarksOfAll(h, tenant, category, subs, ct);
            operations.Insert(operations.Count / 2, ("delete", () => h.DeleteSubAsync(tenant, subs[0], ct)));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Single(a => a.Tag == "delete").Outcome.Should().Be(CategoryOutcome.Succeeded, context);
            attempts.Where(a => a.Tag != "delete").Should().OnlyContain(
                a => a.Outcome == CategoryOutcome.Succeeded || a.Outcome == CategoryOutcome.NotFound, context);
            (await MarksAsync(h, FavouriteLevel.Subcategory, subs[0], ct)).Should().Be(0, context);
            (await MarksAsync(h, FavouriteLevel.Subcategory, subs[1], ct)).Should().Be(2, context);
            (await MarksAsync(h, FavouriteLevel.Category, category, ct)).Should().Be(2, context);
        }
    }

    [Fact]
    public async Task A_rename_and_a_move_at_the_same_time_as_marks_keep_every_mark()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var (tenant, category, subs) = await FreshTreeAsync(h, ct);
            var target = await h.CategoryOkAsync(tenant, "Transport", ct);
            var operations = MarksOfAll(h, tenant, category, subs, ct);
            operations.Insert(2, ("rename-category", () => h.RenameCategoryAsync(tenant, category, "Trips", ct)));
            operations.Insert(5, ("rename-sub", () => h.RenameSubAsync(tenant, subs[0], "Rail", ct)));
            operations.Insert(8, ("move", () => h.MoveSubAsync(tenant, subs[1], target, ct)));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Should().OnlyContain(a => a.Outcome == CategoryOutcome.Succeeded, context);
            (await MarksAsync(h, FavouriteLevel.Category, category, ct)).Should().Be(2, context);
            (await MarksAsync(h, FavouriteLevel.Subcategory, subs[0], ct)).Should().Be(2, context);
            (await MarksAsync(h, FavouriteLevel.Subcategory, subs[1], ct)).Should().Be(2, context);
        }
    }
}
