using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests.TestSupport;

/// <summary>The request fields of one transaction write (issue #413). <see cref="Minor"/> is the absolute amount in minor units.</summary>
internal sealed record TxInput(
    Guid AccountId,
    LocalDate Date,
    long Minor,
    TransactionDirection Direction = TransactionDirection.Spending,
    string CurrencyCode = "EUR",
    string Payee = "Shop",
    string? Note = null);

/// <summary>One row of <c>ledger.transactions</c> as the owner reads it (every column the module tests assert on).</summary>
internal sealed record StoredTx(
    Guid Id,
    Guid TenantId,
    Guid AccountId,
    Guid? PayeeId,
    string OccurredOn,
    long AmountMinor,
    string Currency,
    string? Note,
    Guid CreatedBy,
    Guid LastEditedBy,
    long Version,
    bool Deleted,
    DateTimeOffset? UndoUntil,
    int UndoExtensions,
    string Kind = "ordinary")
{
    public bool Live => !Deleted;
}

/// <summary>
/// Issue #413 helpers over <see cref="LedgerHarness"/>: the five transaction writes and the two reads, each in its own DI
/// scope as one request (optionally as another person), the owner-connection reads that pin what is stored, and the
/// balance a parallel round must end on. Account helpers stay on <see cref="LedgerHarness"/>. Every harness it starts has
/// bounded, cleared pools (<see cref="LedgerHarness.DefaultServicePoolSize"/> for the handlers' role, an explicit larger
/// <c>servicePoolSize</c> for the parallel tests): the shared container's max_connections is 300 (53300 otherwise).
/// </summary>
internal static class TransactionHarness
{
    /// <summary>The server's "now" of the transaction scenarios: 2026-12-12 12:00 UTC.</summary>
    internal static readonly Instant Today = Instant.FromUtc(2026, 12, 12, 12, 0);

    /// <summary>The opening date of the scenarios' accounts (the balance anchor).</summary>
    internal static readonly LocalDate Anchor = new(2026, 12, 1);

    internal static readonly TenantId Space = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));

    internal static readonly TenantId OtherSpace = TenantId.From(Guid.Parse("2f1a8d5e-3b4c-4e6f-9a7b-1c2d3e4f5a6b"));

    internal static readonly PersonId PersonA = PersonId.From(Guid.Parse("11111111-aaaa-4aaa-8aaa-aaaaaaaaaaa1"));

    internal static readonly PersonId PersonB = PersonId.From(Guid.Parse("22222222-bbbb-4bbb-8bbb-bbbbbbbbbbb2"));

    internal static readonly PersonId PersonC = PersonId.From(Guid.Parse("33333333-cccc-4ccc-8ccc-ccccccccccc3"));

    /// <summary>A fresh harness whose clock stands at <see cref="Today"/>.</summary>
    public static async Task<LedgerHarness> StartAsync(
        PostgresFixture pg, CancellationToken cancellationToken, Action<IServiceCollection>? configure = null,
        int servicePoolSize = LedgerHarness.DefaultServicePoolSize)
    {
        var h = await LedgerHarness.CreateAsync(pg, cancellationToken, configure, servicePoolSize);
        h.Clock.Reset(Today);
        return h;
    }

    /// <summary>Opens an account (default: EUR, opening balance 100000 dated <see cref="Anchor"/>) and returns its id. A null balance means no anchor.</summary>
    public static async Task<Guid> OpenAccountAsync(
        this LedgerHarness h, TenantId tenant, CancellationToken cancellationToken,
        string name = "Everyday", string currency = "EUR", long? openingMinor = 100000, LocalDate? date = null)
    {
        LocalDate? effectiveDate = openingMinor is null ? null : date ?? Anchor;
        var created = await h.CreateDatedAccountAsync(tenant, effectiveDate, openingMinor, cancellationToken, name, currency);
        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        return created.AccountId!.Value;
    }

    private static PayeeName PayeeOf(string text) =>
        PayeeName.TryCreate(text, out var name) ? name : throw new InvalidOperationException("The test payee is not valid.");

    private static TransactionNote NoteOf(string? text) =>
        TransactionNote.TryCreate(text, out var note) ? note : throw new InvalidOperationException("The test note is not valid.");

    private static Money AmountOf(TxInput input) => Money.FromMinorUnits(input.Minor, Currency.FromCode(input.CurrencyCode));

    private static IServiceScope Act(LedgerHarness h, TenantResolution ambient, PersonId? by)
    {
        var scope = h.Scope(ambient);
        if (by is { } person)
        {
            scope.ServiceProvider.GetRequiredService<TestCurrentCaller>().Person = person;
        }

        return scope;
    }

    // ---- writes ----

    public static async Task<TransactionCommandResult> AddTransactionAsync(
        this LedgerHarness h, TenantResolution ambient, TxInput input, CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, ambient, by);
        var command = new CreateTransaction(
            input.AccountId, input.Date, input.Direction, AmountOf(input), PayeeOf(input.Payee), NoteOf(input.Note), null, null);
        return await scope.ServiceProvider.GetRequiredService<CreateTransactionHandler>().HandleAsync(command, cancellationToken);
    }

    public static Task<TransactionCommandResult> AddTransactionAsync(
        this LedgerHarness h, TenantId tenant, TxInput input, CancellationToken cancellationToken, PersonId? by = null) =>
        h.AddTransactionAsync(TenantResolution.For(tenant), input, cancellationToken, by);

    /// <summary>Adds a transaction that must succeed and returns it.</summary>
    public static async Task<TransactionDto> AddOkAsync(
        this LedgerHarness h, TenantId tenant, TxInput input, CancellationToken cancellationToken, PersonId? by = null)
    {
        var result = await h.AddTransactionAsync(tenant, input, cancellationToken, by);
        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        return result.Transaction!;
    }

    public static async Task<TransactionCommandResult> EditTransactionAsync(
        this LedgerHarness h, TenantResolution ambient, Guid transactionId, long version, TxInput input,
        CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, ambient, by);
        var command = new EditTransaction(
            transactionId, version, TransactionKind.Ordinary, input.AccountId, input.Date, input.Direction, AmountOf(input),
            PayeeOf(input.Payee), NoteOf(input.Note), null, null);
        return await scope.ServiceProvider.GetRequiredService<EditTransactionHandler>().HandleAsync(command, cancellationToken);
    }

    public static Task<TransactionCommandResult> EditTransactionAsync(
        this LedgerHarness h, TenantId tenant, Guid transactionId, long version, TxInput input,
        CancellationToken cancellationToken, PersonId? by = null) =>
        h.EditTransactionAsync(TenantResolution.For(tenant), transactionId, version, input, cancellationToken, by);

    public static async Task<TransactionCommandResult> DeleteTransactionAsync(
        this LedgerHarness h, TenantResolution ambient, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, ambient, by);
        return await scope.ServiceProvider.GetRequiredService<DeleteTransactionHandler>()
            .HandleAsync(new DeleteTransaction(transactionId), cancellationToken);
    }

    public static Task<TransactionCommandResult> DeleteTransactionAsync(
        this LedgerHarness h, TenantId tenant, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null) =>
        h.DeleteTransactionAsync(TenantResolution.For(tenant), transactionId, cancellationToken, by);

    public static async Task<TransactionCommandResult> UndoDeleteAsync(
        this LedgerHarness h, TenantResolution ambient, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, ambient, by);
        return await scope.ServiceProvider.GetRequiredService<UndoTransactionDeleteHandler>()
            .HandleAsync(new UndoTransactionDelete(transactionId), cancellationToken);
    }

    public static Task<TransactionCommandResult> UndoDeleteAsync(
        this LedgerHarness h, TenantId tenant, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null) =>
        h.UndoDeleteAsync(TenantResolution.For(tenant), transactionId, cancellationToken, by);

    public static async Task<TransactionCommandResult> ExtendUndoAsync(
        this LedgerHarness h, TenantResolution ambient, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, ambient, by);
        return await scope.ServiceProvider.GetRequiredService<ExtendTransactionUndoHandler>()
            .HandleAsync(new ExtendTransactionUndo(transactionId), cancellationToken);
    }

    public static Task<TransactionCommandResult> ExtendUndoAsync(
        this LedgerHarness h, TenantId tenant, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null) =>
        h.ExtendUndoAsync(TenantResolution.For(tenant), transactionId, cancellationToken, by);

    // ---- issue #394: the set-balance write and the adjustment edit ----

    /// <summary>
    /// A set-balance write (<c>CreateBalanceAdjustmentHandler</c>) as one request. <paramref name="newCurrency"/> and
    /// <paramref name="expectedCurrency"/> let a test send a currency that is not the account's.
    /// </summary>
    public static async Task<BalanceAdjustmentCommandResult> SetBalanceAsync(
        this LedgerHarness h, TenantResolution ambient, Guid accountId, long newMinor, long expectedMinor,
        CancellationToken cancellationToken, PersonId? by = null, string newCurrency = "EUR", string expectedCurrency = "EUR")
    {
        using var scope = Act(h, ambient, by);
        var command = new CreateBalanceAdjustment(
            accountId,
            Money.FromMinorUnits(newMinor, Currency.FromCode(newCurrency)),
            Money.FromMinorUnits(expectedMinor, Currency.FromCode(expectedCurrency)));
        return await scope.ServiceProvider.GetRequiredService<CreateBalanceAdjustmentHandler>().HandleAsync(command, cancellationToken);
    }

    public static Task<BalanceAdjustmentCommandResult> SetBalanceAsync(
        this LedgerHarness h, TenantId tenant, Guid accountId, long newMinor, long expectedMinor,
        CancellationToken cancellationToken, PersonId? by = null, string newCurrency = "EUR", string expectedCurrency = "EUR") =>
        h.SetBalanceAsync(TenantResolution.For(tenant), accountId, newMinor, expectedMinor, cancellationToken, by, newCurrency, expectedCurrency);

    /// <summary>A set-balance write that must succeed; returns its answer.</summary>
    public static async Task<BalanceAdjustmentDto> SetBalanceOkAsync(
        this LedgerHarness h, TenantId tenant, Guid accountId, long newMinor, long expectedMinor,
        CancellationToken cancellationToken, PersonId? by = null)
    {
        var result = await h.SetBalanceAsync(tenant, accountId, newMinor, expectedMinor, cancellationToken, by);
        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        result.Adjustment.Should().NotBeNull();
        return result.Adjustment!;
    }

    /// <summary>The edit of a balance adjustment: no payee and no note (the route <c>PUT /transactions/{id}/balance-adjustment</c>).</summary>
    public static async Task<TransactionCommandResult> EditAdjustmentAsync(
        this LedgerHarness h, TenantResolution ambient, Guid transactionId, long version, TxInput input,
        CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, ambient, by);
        var command = new EditTransaction(
            transactionId, version, TransactionKind.BalanceAdjustment, input.AccountId, input.Date, input.Direction, AmountOf(input),
            null, TransactionNote.None, null, null);
        return await scope.ServiceProvider.GetRequiredService<EditTransactionHandler>().HandleAsync(command, cancellationToken);
    }

    public static Task<TransactionCommandResult> EditAdjustmentAsync(
        this LedgerHarness h, TenantId tenant, Guid transactionId, long version, TxInput input,
        CancellationToken cancellationToken, PersonId? by = null) =>
        h.EditAdjustmentAsync(TenantResolution.For(tenant), transactionId, version, input, cancellationToken, by);

    /// <summary>The count of rows of <c>ledger.payees</c> (any space), read as the owner.</summary>
    public static Task<long> PayeeCountAsync(this LedgerHarness h, CancellationToken cancellationToken) =>
        h.CountAsOwnerAsync("SELECT count(*) FROM ledger.payees", cancellationToken);

    /// <summary>The account lock counter (<c>lock_version</c>, never on the wire): every write that locks the account and commits moves it.</summary>
    public static async Task<long> LockVersionOfAsync(this LedgerHarness h, Guid accountId, CancellationToken cancellationToken) =>
        await h.CountAsOwnerAsync($"SELECT lock_version FROM ledger.accounts WHERE id = '{accountId:D}'::uuid", cancellationToken);

    // ---- reads ----

    public static async Task<TransactionDto?> GetTransactionAsync(
        this LedgerHarness h, TenantId tenant, Guid transactionId, CancellationToken cancellationToken, PersonId? by = null)
    {
        using var scope = Act(h, TenantResolution.For(tenant), by);
        return await scope.ServiceProvider.GetRequiredService<TransactionQueries>().GetAsync(transactionId, cancellationToken);
    }

    public static async Task<TransactionPageDto?> ListTransactionsAsync(
        this LedgerHarness h, TenantId tenant, Guid accountId, CancellationToken cancellationToken,
        int pageSize = 50, string? cursor = null, PersonId? by = null)
    {
        TransactionCursor? after = null;
        if (cursor is not null)
        {
            TransactionCursor.TryParse(cursor, out var parsed).Should().BeTrue("the test passes only cursors the server issued");
            after = parsed;
        }

        using var scope = Act(h, TenantResolution.For(tenant), by);
        return await scope.ServiceProvider.GetRequiredService<TransactionQueries>()
            .ListAsync(accountId, pageSize, after, cancellationToken);
    }

    /// <summary>The whole register of one account, page by page (the page size of <paramref name="pageSize"/>), as the items in the order served.</summary>
    public static async Task<List<TransactionListItemDto>> ListAllAsync(
        this LedgerHarness h, TenantId tenant, Guid accountId, CancellationToken cancellationToken, int pageSize = 50)
    {
        var items = new List<TransactionListItemDto>();
        string? cursor = null;
        for (var pages = 0; pages < 100; pages++)
        {
            var page = await h.ListTransactionsAsync(tenant, accountId, cancellationToken, pageSize, cursor);
            page.Should().NotBeNull();
            items.AddRange(page!.Items);
            if (page.NextCursor is null)
            {
                return items;
            }

            cursor = page.NextCursor;
        }

        throw new InvalidOperationException("The register did not end within 100 pages.");
    }

    public static long VersionOf(this TransactionDto transaction) =>
        long.Parse(transaction.Version, CultureInfo.InvariantCulture);

    /// <summary>The signed amount of a wire transaction (income positive, spending negative).</summary>
    public static long SignedMinor(this TransactionDto transaction) =>
        transaction.Direction == TransactionDirections.Income ? transaction.Amount.AmountMinor : -transaction.Amount.AmountMinor;

    // ---- owner-connection reads ----

    /// <summary>Every row of <c>ledger.transactions</c> (any space, live and deleted), read as the owner, by <c>created_at, id</c>.</summary>
    public static async Task<List<StoredTx>> StoredTransactionsAsync(this LedgerHarness h, CancellationToken cancellationToken)
    {
        var rows = new List<StoredTx>();
        await using var connection = new NpgsqlConnection(h.OwnerConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT id, tenant_id, account_id, payee_id, occurred_on::text, amount_minor, currency, note, created_by, last_edited_by, " +
            "version, deleted_at IS NOT NULL, undo_until, undo_extensions, kind FROM ledger.transactions ORDER BY created_at, id",
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new StoredTx(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetGuid(2),
                reader.IsDBNull(3) ? null : reader.GetGuid(3),
                reader.GetString(4),
                reader.GetInt64(5),
                reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.GetGuid(8),
                reader.GetGuid(9),
                reader.GetInt64(10),
                reader.GetBoolean(11),
                reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12),
                reader.GetInt32(13),
                reader.GetString(14)));
        }

        return rows;
    }

    /// <summary>The stored text of every payee of the database: <c>tenant_id/name</c>.</summary>
    public static Task<List<string>> StoredPayeesAsync(this LedgerHarness h, CancellationToken cancellationToken) =>
        h.QueryAsOwnerAsync("SELECT tenant_id::text || '/' || name FROM ledger.payees ORDER BY name, tenant_id", cancellationToken);

    /// <summary>
    /// What an account's balance must be: its opening balance plus the signed sum of its live transactions dated on or after
    /// its opening date (all of them when it has none), computed by the database from the stored rows.
    /// </summary>
    public static async Task<long> ExpectedBalanceAsync(this LedgerHarness h, Guid accountId, CancellationToken cancellationToken)
    {
        var id = accountId.ToString("D");
        var sql =
            "SELECT (a.opening_balance_minor + COALESCE((SELECT sum(t.amount_minor) FROM ledger.transactions t " +
            "WHERE t.account_id = a.id AND t.deleted_at IS NULL AND (a.opening_date IS NULL OR t.occurred_on >= a.opening_date)), 0))::text " +
            "FROM ledger.accounts a WHERE a.id = '" + id + "'::uuid";
        return await h.CountAsOwnerAsync(sql, cancellationToken);
    }

    /// <summary>The balance the account read model reports.</summary>
    public static async Task<long> BalanceOfAsync(this LedgerHarness h, TenantId tenant, Guid accountId, CancellationToken cancellationToken)
    {
        var account = await h.GetAccountAsync(tenant, accountId, cancellationToken);
        account.Should().NotBeNull();
        return account!.Balance.AmountMinor;
    }

    /// <summary>The audit actions of one space, in order.</summary>
    public static async Task<List<string>> AuditActionsAsync(this LedgerHarness h, TenantId tenant, CancellationToken cancellationToken) =>
        (await h.AuditRowsOfAsync(tenant, cancellationToken)).Select(r => r.Action).ToList();
}

/// <summary>Keeps the text of every command the handlers' context sends (M413-02 (a): the SQL of the purge and of the lock).</summary>
internal sealed class SqlCapture : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _texts = new();

    public IReadOnlyList<string> Texts => [.. _texts];

    public void Clear() => _texts.Clear();

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        _texts.Enqueue(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        _texts.Enqueue(command.CommandText);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        _texts.Enqueue(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}
