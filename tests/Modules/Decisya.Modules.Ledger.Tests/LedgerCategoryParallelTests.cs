using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #460, G1 Stories 1, 4 and 5 and NFR-103 (G3 M460-03), as the real <c>decisya_ledger</c> role on a migrated
/// Postgres 18 database, 20 rounds each on fresh spaces, every request in its own DI scope and context, all released
/// together. No request may end in an exception (the 5xx of the host, a 40P01 included) and no limit is ever passed.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerCategoryParallelTests(PostgresFixture pg)
{
    private const int Rounds = 20;
    private const int PoolSize = 24;

    private static string FailureText(Exception ex)
    {
        var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
        return postgres is null ? ex.GetType().Name : $"{ex.GetType().Name} {postgres.SqlState}";
    }

    /// <summary>Releases every operation together; an exception becomes a failure text instead of a result.</summary>
    private static async Task<List<(string Tag, T? Result, string? Failure)>> RaceAsync<T>(
        IReadOnlyList<(string Tag, Func<Task<T>> Operation)> operations)
        where T : struct
    {
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = operations.Select(async o =>
        {
            await go.Task;
            try
            {
                var result = await Task.Run(o.Operation);
                return (o.Tag, Result: (T?)result, Failure: (string?)null);
            }
            catch (Exception ex)
            {
                return (o.Tag, Result: (T?)null, Failure: (string?)FailureText(ex));
            }
        }).ToList();
        go.SetResult();
        return [.. await Task.WhenAll(tasks)];
    }

    private readonly record struct Ended(CategoryOutcome? Category, TransactionOutcome? Transaction);

    private static async Task<Ended> Of(Task<CategoryCommandResult> task) => new((await task).Outcome, null);

    private static async Task<Ended> Of(Task<TransactionCommandResult> task) => new(null, (await task).Outcome);

    private static void AssertNoFailure(IEnumerable<(string Tag, Ended? Result, string? Failure)> attempts, string context) =>
        attempts.Where(a => a.Failure is not null).Select(a => $"{a.Tag}: {a.Failure}").Should().BeEmpty($"{context}: 0 5xx and 0 40P01");

    private static Task<long> CountAsync(LedgerHarness h, string table, TenantId tenant, CancellationToken ct) =>
        h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.{table} WHERE tenant_id = '{tenant.Value:D}'", ct);

    // ---- creates against the limits ----

    [Theory]
    [InlineData(0, 5)]
    [InlineData(4, 1)]
    [InlineData(5, 0)]
    public async Task Parallel_creates_of_categories_never_pass_the_limit(int start, int succeed)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            for (var i = 0; i < start; i++)
            {
                await h.CategoryOkAsync(tenant, $"Seed {i}", ct);
            }

            var attempts = await RaceAsync(Enumerable.Range(0, 40)
                .Select(i => ($"create-{i}", (Func<Task<Ended>>)(() => Of(h.CreateCategoryAsync(tenant, $"New {i}", ct)))))
                .ToList());

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Count(a => a.Result!.Value.Category == CategoryOutcome.Succeeded).Should().Be(succeed, context);
            attempts.Count(a => a.Result!.Value.Category == CategoryOutcome.CategoryLimitReached).Should().Be(40 - succeed, context);
            (await CountAsync(h, "categories", tenant, ct)).Should().Be(5, context);
        }
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(4, 1)]
    [InlineData(5, 0)]
    public async Task Parallel_creates_of_sub_categories_never_pass_the_limit(int start, int succeed)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            var parent = await h.CategoryOkAsync(tenant, "Parent", ct);
            for (var i = 0; i < start; i++)
            {
                await h.SubOkAsync(tenant, parent, $"Seed {i}", ct);
            }

            var attempts = await RaceAsync(Enumerable.Range(0, 40)
                .Select(i => ($"create-{i}", (Func<Task<Ended>>)(() => Of(h.CreateSubAsync(tenant, parent, $"New {i}", ct)))))
                .ToList());

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Count(a => a.Result!.Value.Category == CategoryOutcome.Succeeded).Should().Be(succeed, context);
            attempts.Count(a => a.Result!.Value.Category == CategoryOutcome.SubcategoryLimitReached).Should().Be(40 - succeed, context);
            (await CountAsync(h, "subcategories", tenant, ct)).Should().Be(5, context);
        }
    }

    [Fact]
    public async Task Parallel_creates_of_one_name_make_one_entry()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();

            var categories = await RaceAsync(Enumerable.Range(0, 16)
                .Select(i => ($"category-{i}", (Func<Task<Ended>>)(() => Of(h.CreateCategoryAsync(tenant, "Food", ct)))))
                .ToList());

            var context = $"round {round}";
            AssertNoFailure(categories, context);
            categories.Count(a => a.Result!.Value.Category == CategoryOutcome.Succeeded).Should().Be(1, context);
            categories.Count(a => a.Result!.Value.Category == CategoryOutcome.NameInUse).Should().Be(15, context);
            (await CountAsync(h, "categories", tenant, ct)).Should().Be(1, context);

            var parent = await h.CategoryOkAsync(tenant, "Parent", ct);
            var subs = await RaceAsync(Enumerable.Range(0, 16)
                .Select(i => ($"sub-{i}", (Func<Task<Ended>>)(() => Of(h.CreateSubAsync(tenant, parent, "Bread", ct)))))
                .ToList());

            AssertNoFailure(subs, context);
            subs.Count(a => a.Result!.Value.Category == CategoryOutcome.Succeeded).Should().Be(1, context);
            subs.Count(a => a.Result!.Value.Category == CategoryOutcome.NameInUse).Should().Be(15, context);
            (await CountAsync(h, "subcategories", tenant, ct)).Should().Be(1, context);
        }
    }

    // ---- Story 4: moves and creates into one category ----

    [Fact]
    public async Task Parallel_moves_and_creates_never_pass_the_limit()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            var target = await h.CategoryOkAsync(tenant, "Target", ct);
            for (var i = 0; i < 4; i++)
            {
                await h.SubOkAsync(tenant, target, $"Held {i}", ct);
            }

            var movable = new List<Guid>();
            for (var c = 0; c < 4; c++)
            {
                var source = await h.CategoryOkAsync(tenant, $"Source {c}", ct);
                for (var i = 0; i < 4; i++)
                {
                    movable.Add(await h.SubOkAsync(tenant, source, $"Move {c}-{i}", ct));
                }
            }

            var operations = movable
                .Select((id, i) => ($"move-{i}", (Func<Task<Ended>>)(() => Of(h.MoveSubAsync(tenant, id, target, ct)))))
                .Concat(Enumerable.Range(0, 16)
                    .Select(i => ($"create-{i}", (Func<Task<Ended>>)(() => Of(h.CreateSubAsync(tenant, target, $"Made {i}", ct))))))
                .ToList();

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Count(a => a.Result!.Value.Category == CategoryOutcome.Succeeded).Should().Be(1, context);
            attempts.Count(a => a.Result!.Value.Category == CategoryOutcome.SubcategoryLimitReached).Should().Be(31, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.subcategories WHERE category_id = '{target:D}'", ct)).Should().Be(5, context);
        }
    }

    // ---- assignments against rename, move and delete ----

    /// <summary>The two accounts the space's plan allows.</summary>
    private static async Task<Guid[]> TwoAccountsAsync(LedgerHarness h, TenantId tenant, CancellationToken ct) =>
        [await h.OpenAccountAsync(tenant, ct), await h.OpenAccountAsync(tenant, ct, "Second")];

    /// <summary>8 adds and 8 edits of seeded rows, spread over the two accounts, all assigning the same choice.</summary>
    private static async Task<List<(string Tag, Func<Task<Ended>> Operation)>> AssignmentsAsync(
        LedgerHarness h, TenantId tenant, Guid[] accounts, Guid category, Guid? subcategory, CancellationToken ct)
    {
        var operations = new List<(string Tag, Func<Task<Ended>> Operation)>();
        for (var i = 0; i < 8; i++)
        {
            var account = accounts[i % 2];
            var row = await h.AddChoiceOkAsync(tenant, account, null, null, ct);
            operations.Add(($"add-{i}", () => Of(h.AddChoiceAsync(tenant, account, category, subcategory, ct))));
            operations.Add(($"edit-{i}", () => Of(h.EditChoiceAsync(tenant, row, account, category, subcategory, ct))));
        }

        return operations;
    }

    [Fact]
    public async Task A_rename_and_assignments_at_the_same_time()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            var category = await h.CategoryOkAsync(tenant, "Before", ct);
            var operations = await AssignmentsAsync(h, tenant, await TwoAccountsAsync(h, tenant, ct), category, null, ct);
            operations.Add(("rename",() => Of(h.RenameCategoryAsync(tenant, category, "After", ct))));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Single(a => a.Tag == "rename").Result!.Value.Category.Should().Be(CategoryOutcome.Succeeded, context);
            attempts.Where(a => a.Tag != "rename").Should()
                .OnlyContain(a => a.Result!.Value.Transaction == TransactionOutcome.Succeeded, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE category_id = '{category:D}'", ct))
                .Should().Be(16, context);
        }
    }

    [Fact]
    public async Task A_move_and_an_assignment_at_the_same_time()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            var from = await h.CategoryOkAsync(tenant, "From", ct);
            var to = await h.CategoryOkAsync(tenant, "To", ct);
            var sub = await h.SubOkAsync(tenant, from, "Sub", ct);
            var operations = await AssignmentsAsync(h, tenant, await TwoAccountsAsync(h, tenant, ct), from, sub, ct);
            operations.Add(("move", () => Of(h.MoveSubAsync(tenant, sub, to, ct))));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Single(a => a.Tag == "move").Result!.Value.Category.Should().Be(CategoryOutcome.Succeeded, context);
            var writes = attempts.Where(a => a.Tag != "move").Select(a => a.Result!.Value.Transaction!.Value).ToList();
            writes.Should().OnlyContain(
                o => o == TransactionOutcome.Succeeded || o == TransactionOutcome.CategoryUnavailable, $"{context}: refused or succeeded");

            // Stored: a row with the sub-category holds no category of its own, so it shows the new parent.
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE subcategory_id = '{sub:D}' AND category_id IS NULL", ct))
                .Should().Be(writes.Count(o => o == TransactionOutcome.Succeeded), context);
            (await h.CountAsOwnerAsync(
                "SELECT count(*) FROM ledger.transactions t JOIN ledger.subcategories s ON s.id = t.subcategory_id " +
                $"WHERE t.tenant_id = '{tenant.Value:D}' AND s.category_id <> '{to:D}'", ct)).Should().Be(0, context);
            foreach (var account in await h.QueryAsOwnerAsync($"SELECT id::text FROM ledger.accounts WHERE tenant_id = '{tenant.Value:D}'", ct))
            {
                var lines = await h.ListAllAsync(tenant, Guid.Parse(account), ct);
                // Every assignment may have been refused, so an empty register of this choice is allowed.
                lines.Count(l => l.SubcategoryId == sub && l.CategoryId != to).Should().Be(0, context);
            }
        }
    }

    [Fact]
    public async Task Delete_at_the_same_time_as_assign_create_and_move()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            var doomed = await h.CategoryOkAsync(tenant, "Doomed", ct);
            var sub = await h.SubOkAsync(tenant, doomed, "Sub", ct);
            var other = await h.CategoryOkAsync(tenant, "Other", ct);
            var movable = new[] { await h.SubOkAsync(tenant, other, "Move 1", ct), await h.SubOkAsync(tenant, other, "Move 2", ct) };
            var accounts = await TwoAccountsAsync(h, tenant, ct);
            var operations = await AssignmentsAsync(h, tenant, accounts, doomed, sub, ct);
            var onlyCategory = await AssignmentsAsync(h, tenant, accounts, doomed, null, ct);
            operations.AddRange(onlyCategory.Select(o => ("c-" + o.Tag, o.Operation)));
            for (var i = 0; i < 3; i++)
            {
                var name = $"Made {i}";
                operations.Add(($"sub-{i}", () => Of(h.CreateSubAsync(tenant, doomed, name, ct))));
            }

            foreach (var id in movable)
            {
                operations.Add(($"move-{id}", () => Of(h.MoveSubAsync(tenant, id, doomed, ct))));
            }

            operations.Add(("delete", () => Of(h.DeleteCategoryAsync(tenant, doomed, ct))));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Single(a => a.Tag == "delete").Result!.Value.Category.Should().Be(CategoryOutcome.Succeeded, context);
            attempts.Where(a => a.Result!.Value.Transaction is not null).Should().OnlyContain(
                a => a.Result!.Value.Transaction == TransactionOutcome.Succeeded
                    || a.Result!.Value.Transaction == TransactionOutcome.CategoryUnavailable,
                context);
            attempts.Where(a => a.Result!.Value.Category is not null).Should().OnlyContain(
                a => a.Result!.Value.Category == CategoryOutcome.Succeeded
                    || a.Result!.Value.Category == CategoryOutcome.NotFound
                    || a.Result!.Value.Category == CategoryOutcome.SubcategoryLimitReached,
                context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.categories WHERE id = '{doomed:D}'", ct)).Should().Be(0, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.subcategories WHERE category_id = '{doomed:D}'", ct)).Should().Be(0, context);
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM ledger.transactions WHERE tenant_id = '{tenant.Value:D}' AND (category_id IS NOT NULL OR subcategory_id IS NOT NULL)",
                ct)).Should().Be(0, $"{context}: every assignment that succeeded is covered by the delete");
        }
    }

    [Fact]
    public async Task A_sub_category_delete_and_assignments_at_the_same_time()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        for (var round = 0; round < Rounds; round++)
        {
            var tenant = TenantId.New();
            var category = await h.CategoryOkAsync(tenant, "Kept", ct);
            var sub = await h.SubOkAsync(tenant, category, "Doomed", ct);
            var operations = await AssignmentsAsync(h, tenant, await TwoAccountsAsync(h, tenant, ct), category, sub, ct);
            operations.Add(("delete", () => Of(h.DeleteSubAsync(tenant, sub, ct))));

            var attempts = await RaceAsync(operations);

            var context = $"round {round}";
            AssertNoFailure(attempts, context);
            attempts.Single(a => a.Tag == "delete").Result!.Value.Category.Should().Be(CategoryOutcome.Succeeded, context);
            var writes = attempts.Where(a => a.Tag != "delete").Select(a => a.Result!.Value.Transaction!.Value).ToList();
            writes.Should().OnlyContain(o => o == TransactionOutcome.Succeeded || o == TransactionOutcome.CategoryUnavailable, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE subcategory_id = '{sub:D}'", ct)).Should().Be(0, context);

            // Every add that succeeded before the delete kept the category (D13).
            var added = attempts.Count(a => a.Tag.StartsWith("add-", StringComparison.Ordinal) && a.Result!.Value.Transaction == TransactionOutcome.Succeeded);
            var edited = attempts.Count(a => a.Tag.StartsWith("edit-", StringComparison.Ordinal) && a.Result!.Value.Transaction == TransactionOutcome.Succeeded);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE category_id = '{category:D}'", ct))
                .Should().Be(added + edited, context);
        }
    }
}
