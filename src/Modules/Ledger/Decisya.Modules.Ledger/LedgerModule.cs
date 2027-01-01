using System.Diagnostics;
using System.Diagnostics.Metrics;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Endpoints;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Decisya.Modules.Ledger;

/// <summary>Registers the Ledger module (schema <c>ledger</c>; issue #341, G2).</summary>
public static class LedgerModule
{
    /// <summary>Name of the module's <see cref="ActivitySource"/> and <see cref="Meter"/>.</summary>
    public const string TelemetryName = "Decisya.Ledger";

    /// <summary>The module's Postgres schema.</summary>
    public const string Schema = "ledger";

    /// <summary>The least-privilege database role the API connects as (G2 D1): SELECT, INSERT and UPDATE on the schema; DELETE on <see cref="AccountsTable"/>, <see cref="TransactionsTable"/>, <see cref="CategoriesTable"/>, <see cref="SubcategoriesTable"/> and <see cref="CategoryFavouritesTable"/> only.</summary>
    public const string DatabaseRole = "decisya_ledger";

    /// <summary>The accounts table: a table the role may <c>DELETE</c> from (issue #393, M393-02).</summary>
    public const string AccountsTable = "accounts";

    /// <summary>The transactions table: the other table the role may <c>DELETE</c> from, for the purge of expired deletions only (issue #413, M413-02).</summary>
    public const string TransactionsTable = "transactions";

    /// <summary>The payees table: the role may not <c>DELETE</c> from it (issue #413, Q-5 A).</summary>
    public const string PayeesTable = "payees";

    /// <summary>The categories table: the role may <c>DELETE</c> from it (issue #460, M460-02).</summary>
    public const string CategoriesTable = "categories";

    /// <summary>The sub-categories table: the role may <c>DELETE</c> from it (issue #460, M460-02).</summary>
    public const string SubcategoriesTable = "subcategories";

    /// <summary>The category books table: the role may not <c>DELETE</c> from it (issue #460).</summary>
    public const string CategoryBooksTable = "category_books";

    /// <summary>The per-person favourites table: the role may <c>DELETE</c> from it (issue #463, M463-03).</summary>
    public const string CategoryFavouritesTable = "category_favourites";

    /// <summary>The default for the undo extension limit (the Api owns the setting <c>Ledger:UndoMaxExtensions</c>).</summary>
    public const int UndoMaxExtensionsDefault = UndoExtensionLimit.DefaultExtensions;

    /// <summary>The smallest value the undo extension limit may take.</summary>
    public const int UndoMaxExtensionsMin = UndoExtensionLimit.MinExtensions;

    /// <summary>The largest value the undo extension limit may take.</summary>
    public const int UndoMaxExtensionsMax = UndoExtensionLimit.MaxExtensionsBound;

    /// <summary>The default for the opening-date limit, in days (the Api owns the setting).</summary>
    public const int OpeningDateMaxDaysAheadDefault = OpeningDateLimit.DefaultDays;

    /// <summary>The smallest value the opening-date limit may take.</summary>
    public const int OpeningDateMaxDaysAheadMin = OpeningDateLimit.MinDays;

    /// <summary>The largest value the opening-date limit may take.</summary>
    public const int OpeningDateMaxDaysAheadMax = OpeningDateLimit.MaxDays;

    /// <summary>The name of the policy every write requires: the caller is the owner of the space.</summary>
    public const string OwnerPolicy = "Ledger.Owner";

    internal static readonly ActivitySource ActivitySource = new(TelemetryName);

    internal static readonly Meter Meter = new(TelemetryName);

    /// <summary>
    /// Adds <see cref="LedgerDbContext"/> (plain <c>AddDbContext</c>, never pooled: the #22 constructor convention
    /// forbids pooling), the account and transaction write handlers, the read queries, the activity seam and the
    /// <c>Ledger.Owner</c> policy with its handler. All scoped, except the opening-date limit and the undo extension
    /// limit, singletons built at first resolution from <paramref name="openingDateMaxDaysAhead"/> and
    /// <paramref name="undoMaxExtensions"/>. The module reads no configuration itself and runs no background work.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="connectionString"/> is null or blank. The message never includes the connection string itself.</exception>
    public static IServiceCollection AddLedgerModule(
        this IServiceCollection services,
        string connectionString,
        Func<IServiceProvider, int> openingDateMaxDaysAhead,
        Func<IServiceProvider, int> undoMaxExtensions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(openingDateMaxDaysAhead);
        ArgumentNullException.ThrowIfNull(undoMaxExtensions);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Missing required configuration key: ConnectionStrings:ledger.");
        }

        services.AddDbContext<LedgerDbContext>(
            options => LedgerDbContextOptions.Configure(options, connectionString));

        services.AddScoped<CreateAccountHandler>();
        services.AddScoped<RenameAccountHandler>();
        services.AddScoped<ChangeAccountCurrencyHandler>();
        services.AddScoped<CorrectOpeningBalanceHandler>();
        services.AddScoped<DeleteAccountHandler>();
        services.AddSingleton(sp => OpeningDateLimit.Create(openingDateMaxDaysAhead(sp)));
        services.AddSingleton(sp => UndoExtensionLimit.Create(undoMaxExtensions(sp)));
        services.AddScoped<AccountQueries>();
        services.AddScoped<CreateTransactionHandler>();
        services.AddScoped<CreateBalanceAdjustmentHandler>();
        services.AddScoped<EditTransactionHandler>();
        services.AddScoped<DeleteTransactionHandler>();
        services.AddScoped<UndoTransactionDeleteHandler>();
        services.AddScoped<ExtendTransactionUndoHandler>();
        services.AddScoped<TransactionQueries>();
        services.AddScoped<TransactionSearchQueries>();
        services.AddScoped<IAccountActivity, TransactionActivity>();
        services.AddScoped<CreateCategoryHandler>();
        services.AddScoped<RenameCategoryHandler>();
        services.AddScoped<DeleteCategoryHandler>();
        services.AddScoped<CreateSubcategoryHandler>();
        services.AddScoped<RenameSubcategoryHandler>();
        services.AddScoped<MoveSubcategoryHandler>();
        services.AddScoped<DeleteSubcategoryHandler>();
        services.AddScoped<AcceptStarterSetHandler>();
        services.AddScoped<DeclineStarterSetHandler>();
        services.AddScoped<SetFavouriteHandler>();
        services.AddScoped<CategoryQueries>();

        services.AddAuthorizationBuilder()
            .AddPolicy(OwnerPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim("sub")
                .AddRequirements(new LedgerOwnerRequirement()));
        services.AddScoped<IAuthorizationHandler, LedgerOwnerAuthorizationHandler>();

        return services;
    }

    /// <summary>
    /// Maps the thirty-two <c>/api/ledger</c> operations: seven for accounts (list, read, create, rename, change
    /// currency, correct opening balance, delete), eight for transactions (add, read, edit, delete, undo, extend the
    /// undo, the account's register and the space's search), the two balance-adjustment operations (set balance, edit an adjustment),
    /// nine for categories and sub-categories, the two starter set answers (accept, decline) and the four favourite
    /// operations (mark and unmark a category or a sub-category).
    /// </summary>
    public static RouteGroupBuilder MapLedgerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return LedgerEndpoints.Map(endpoints);
    }
}
