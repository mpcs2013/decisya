using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests.TestSupport;

/// <summary>
/// Issue #460 helpers over <see cref="LedgerHarness"/>: the seven category writes and the two transaction writes with a
/// choice, each in its own DI scope as one request, and the owner-connection reads of what is stored.
/// </summary>
internal static class CategoryHarness
{
    public static CategoryName Named(string raw) =>
        CategoryName.TryCreate(raw, out var name) ? name : throw new InvalidOperationException("The test name is not a valid category name.");

    private static async Task<CategoryCommandResult> RunAsync<THandler>(
        LedgerHarness h, TenantId tenant, Func<THandler, Task<CategoryCommandResult>> call)
        where THandler : notnull
    {
        using var scope = h.Scope(tenant);
        return await call(scope.ServiceProvider.GetRequiredService<THandler>());
    }

    public static Task<CategoryCommandResult> CreateCategoryAsync(this LedgerHarness h, TenantId tenant, string name, CancellationToken ct) =>
        RunAsync<CreateCategoryHandler>(h, tenant, x => x.HandleAsync(new CreateCategory(Named(name)), ct));

    public static Task<CategoryCommandResult> RenameCategoryAsync(this LedgerHarness h, TenantId tenant, Guid id, string name, CancellationToken ct) =>
        RunAsync<RenameCategoryHandler>(h, tenant, x => x.HandleAsync(new RenameCategory(id, Named(name)), ct));

    public static Task<CategoryCommandResult> DeleteCategoryAsync(this LedgerHarness h, TenantId tenant, Guid id, CancellationToken ct) =>
        RunAsync<DeleteCategoryHandler>(h, tenant, x => x.HandleAsync(new DeleteCategory(id), ct));

    public static Task<CategoryCommandResult> CreateSubAsync(this LedgerHarness h, TenantId tenant, Guid categoryId, string name, CancellationToken ct) =>
        RunAsync<CreateSubcategoryHandler>(h, tenant, x => x.HandleAsync(new CreateSubcategory(categoryId, Named(name)), ct));

    public static Task<CategoryCommandResult> RenameSubAsync(this LedgerHarness h, TenantId tenant, Guid id, string name, CancellationToken ct) =>
        RunAsync<RenameSubcategoryHandler>(h, tenant, x => x.HandleAsync(new RenameSubcategory(id, Named(name)), ct));

    public static Task<CategoryCommandResult> MoveSubAsync(this LedgerHarness h, TenantId tenant, Guid id, Guid categoryId, CancellationToken ct) =>
        RunAsync<MoveSubcategoryHandler>(h, tenant, x => x.HandleAsync(new MoveSubcategory(id, categoryId), ct));

    public static Task<CategoryCommandResult> DeleteSubAsync(this LedgerHarness h, TenantId tenant, Guid id, CancellationToken ct) =>
        RunAsync<DeleteSubcategoryHandler>(h, tenant, x => x.HandleAsync(new DeleteSubcategory(id), ct));

    /// <summary>
    /// One mark or unmark as one request of <paramref name="person"/> (issue #463). The person is set on the scope's own
    /// caller, so parallel requests of two people never share the harness-wide <see cref="LedgerHarness.CallerPerson"/>.
    /// </summary>
    public static async Task<CategoryCommandResult> SetFavouriteAsync(
        this LedgerHarness h, TenantId tenant, PersonId person, FavouriteLevel level, Guid entryId, bool marked, CancellationToken ct)
    {
        using var scope = h.Scope(tenant);
        scope.ServiceProvider.GetRequiredService<TestCurrentCaller>().Person = person;
        return await scope.ServiceProvider.GetRequiredService<SetFavouriteHandler>()
            .HandleAsync(new SetFavourite(level, entryId, marked), ct);
    }

    /// <summary>Every stored mark, any space, as <c>tenant|person|category|subcategory</c> ("-" for none), as the owner.</summary>
    public static Task<List<string>> FavouriteRowsAsync(this LedgerHarness h, CancellationToken ct) =>
        h.QueryAsOwnerAsync(
            "SELECT tenant_id::text || '|' || person_id::text || '|' || coalesce(category_id::text, '-') || '|' || " +
            "coalesce(subcategory_id::text, '-') FROM ledger.category_favourites ORDER BY 1",
            ct);

    public static async Task<Guid> CategoryOkAsync(this LedgerHarness h, TenantId tenant, string name, CancellationToken ct)
    {
        var result = await h.CreateCategoryAsync(tenant, name, ct);
        result.Outcome.Should().Be(CategoryOutcome.Succeeded);
        return result.EntryId!.Value;
    }

    public static async Task<Guid> SubOkAsync(this LedgerHarness h, TenantId tenant, Guid categoryId, string name, CancellationToken ct)
    {
        var result = await h.CreateSubAsync(tenant, categoryId, name, ct);
        result.Outcome.Should().Be(CategoryOutcome.Succeeded);
        return result.EntryId!.Value;
    }

    private static readonly LocalDate Day = new(2026, 12, 10);

    public static async Task<TransactionCommandResult> AddChoiceAsync(
        this LedgerHarness h, TenantId tenant, Guid accountId, Guid? categoryId, Guid? subcategoryId, CancellationToken ct)
    {
        using var scope = h.Scope(tenant);
        var command = new CreateTransaction(
            accountId, Day, TransactionDirection.Spending, Money.FromMinorUnits(100, Currency.FromCode("EUR")), Shop(), NoNote(),
            categoryId, subcategoryId);
        return await scope.ServiceProvider.GetRequiredService<CreateTransactionHandler>().HandleAsync(command, ct);
    }

    public static async Task<(Guid Id, long Version)> AddChoiceOkAsync(
        this LedgerHarness h, TenantId tenant, Guid accountId, Guid? categoryId, Guid? subcategoryId, CancellationToken ct)
    {
        var result = await h.AddChoiceAsync(tenant, accountId, categoryId, subcategoryId, ct);
        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        return (result.Transaction!.Id, result.Transaction.VersionOf());
    }

    /// <summary>Edits the choice (and the amount, so an unchanged choice is still a change) of an ordinary transaction.</summary>
    public static async Task<TransactionCommandResult> EditChoiceAsync(
        this LedgerHarness h, TenantId tenant, (Guid Id, long Version) transaction, Guid accountId, Guid? categoryId, Guid? subcategoryId,
        CancellationToken ct)
    {
        using var scope = h.Scope(tenant);
        var command = new EditTransaction(
            transaction.Id, transaction.Version, TransactionKind.Ordinary, accountId, Day, TransactionDirection.Spending,
            Money.FromMinorUnits(200, Currency.FromCode("EUR")), Shop(), NoNote(), categoryId, subcategoryId);
        return await scope.ServiceProvider.GetRequiredService<EditTransactionHandler>().HandleAsync(command, ct);
    }

    private static PayeeName Shop() =>
        PayeeName.TryCreate("Shop", out var name) ? name : throw new InvalidOperationException("The test payee is not valid.");

    private static TransactionNote NoNote() => TransactionNote.None;

    /// <summary>Every row of the three category-side places, any space: what a refused or failed write must leave unchanged.</summary>
    public static Task<List<string>> CategoryStateAsync(this LedgerHarness h, CancellationToken ct) =>
        h.QueryAsOwnerAsync(
            "SELECT 'c|' || tenant_id::text || '|' || id::text || '|' || name FROM ledger.categories " +
            "UNION ALL SELECT 's|' || tenant_id::text || '|' || id::text || '|' || category_id::text || '|' || name FROM ledger.subcategories " +
            "UNION ALL SELECT 't|' || tenant_id::text || '|' || id::text || '|' || coalesce(category_id::text, '-') || '|' || " +
            "coalesce(subcategory_id::text, '-') || '|' || version::text || '|' || last_edited_by::text FROM ledger.transactions ORDER BY 1",
            ct);

    /// <summary>The stored choice of one transaction as <c>category|subcategory</c>, "-" for none.</summary>
    public static async Task<string> StoredChoiceAsync(this LedgerHarness h, Guid transactionId, CancellationToken ct) =>
        (await h.QueryAsOwnerAsync(
            "SELECT coalesce(category_id::text, '-') || '|' || coalesce(subcategory_id::text, '-') FROM ledger.transactions " +
            $"WHERE id = '{transactionId:D}'",
            ct)).Single();
}
