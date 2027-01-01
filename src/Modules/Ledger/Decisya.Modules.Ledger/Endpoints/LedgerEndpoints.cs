using System.Text.Json;
using Decisya.Modules.Entitlements.Contracts;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Decisya.Modules.Ledger.Endpoints;

/// <summary>
/// The account and transaction operations of <c>/api/ledger</c> (issues #341, #393, #413 and #394, G2 "API surface"); the
/// category ones are <see cref="CategoryEndpoints"/>'s (#460), mapped into the same group. The group requires the
/// entitlement policy of <c>ledger.transactions</c>, which both plans hold; each account write also requires
/// <see cref="LedgerModule.OwnerPolicy"/>, the five transaction writes do not (owners and members write), and every
/// write carries a <see cref="LedgerOperationMetadata"/>. There is no
/// <c>NoEntitlementRequired</c> marker. Handlers are thin: they parse, validate, call the module's handler or
/// query, and map the outcome. Every response carries <c>Cache-Control: no-store</c>, and none carries a tenant,
/// actor, role or permission member (F341-04).
/// </summary>
internal static class LedgerEndpoints
{
    /// <summary>The largest request body any write reads (G3 M341-05 (b)): 4 KiB.</summary>
    internal const int MaxBodyBytes = 4096;

    /// <summary>The largest transaction request body (issue #413, G3 M413-05 (a)): 8 KiB.</summary>
    internal const int MaxTransactionBodyBytes = TransactionLimits.MaxRequestBodyBytes;

    public static RouteGroupBuilder Map(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/ledger")
            .RequireAuthorization(EntitlementPolicies.NameFor(FeatureKeys.LedgerTransactions));

        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context).ConfigureAwait(false);
        });

        group.MapGet("/accounts", ListAccountsAsync)
            .WithName("Ledger_ListAccounts")
            .Produces<AccountListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/accounts/{accountId}", GetAccountAsync)
            .WithName("Ledger_GetAccount")
            .Produces<AccountDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/accounts", CreateAccountAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationCreate))
            .WithName("Ledger_CreateAccount")
            .Produces<AccountDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/accounts/{accountId}/name", RenameAccountAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationRename))
            .WithName("Ledger_RenameAccount")
            .Produces<AccountDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/accounts/{accountId}/currency", ChangeAccountCurrencyAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationCurrencyChange))
            .WithName("Ledger_ChangeAccountCurrency")
            .Produces<AccountDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/accounts/{accountId}/opening-balance", CorrectOpeningBalanceAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationOpeningBalanceCorrect))
            .WithName("Ledger_CorrectOpeningBalance")
            .Produces<AccountDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/accounts/{accountId}", DeleteAccountAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationDelete))
            .WithName("Ledger_DeleteAccount")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Transaction writes carry no Ledger.Owner: owners and members both write (G1 Q3 A). The group's entitlement
        // policy and the membership gate still apply (G3 M413-01 (c)).
        group.MapPost("/transactions", CreateTransactionAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationTransactionCreate))
            .WithName("Ledger_CreateTransaction")
            .Produces<TransactionDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // Issue #394: set a balance (owners and members, Q4 A; no Ledger.Owner) and edit a balance adjustment.
        group.MapPost("/accounts/{accountId}/balance-adjustments", CreateBalanceAdjustmentAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationBalanceAdjustmentCreate))
            .WithName("Ledger_CreateBalanceAdjustment")
            .Produces<BalanceAdjustmentDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/transactions/{transactionId}/balance-adjustment", EditBalanceAdjustmentAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationTransactionUpdate))
            .WithName("Ledger_EditBalanceAdjustment")
            .Produces<TransactionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/transactions/{transactionId}", GetTransactionAsync)
            .WithName("Ledger_GetTransaction")
            .Produces<TransactionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/transactions/{transactionId}", EditTransactionAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationTransactionUpdate))
            .WithName("Ledger_EditTransaction")
            .Produces<TransactionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/transactions/{transactionId}", DeleteTransactionAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationTransactionDelete))
            .WithName("Ledger_DeleteTransaction")
            .Produces<TransactionDeletionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/transactions/{transactionId}/undo", UndoTransactionDeleteAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationTransactionUndo))
            .WithName("Ledger_UndoTransactionDelete")
            .Produces<TransactionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone);

        group.MapPost("/transactions/{transactionId}/undo-extension", ExtendTransactionUndoAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationTransactionUndoExtend))
            .WithName("Ledger_ExtendTransactionUndo")
            .Produces<TransactionDeletionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone);

        group.MapGet("/accounts/{accountId}/transactions", ListAccountTransactionsAsync)
            .WithName("Ledger_ListAccountTransactions")
            .Produces<TransactionPageDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Issue #477: a read by POST, so filter values travel in the body only. No Ledger.Owner and no
        // LedgerOperationMetadata: it writes nothing, and owners and members read.
        group.MapPost("/transactions/search", SearchTransactionsAsync)
            .WithName("Ledger_SearchTransactions")
            .Produces<TransactionSearchPageDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        CategoryEndpoints.Map(group);

        return group;
    }

    private static async Task<IResult> CreateTransactionAsync(
        HttpContext http,
        CreateTransactionHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationTransactionCreate;

        var body = await ReadBodyAsync<CreateTransactionRequest>(http, cancellationToken, MaxTransactionBodyBytes).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var error = TransactionInput.Read(body.AccountId, body.Date, body.Direction, body.Amount, body.Payee, body.Note, out var fields);
        if (error is not null)
        {
            return Reject(http, logger, operation, error);
        }

        if (!TransactionInput.TryReadChoice(body.CategoryId, body.SubcategoryId, out var categoryId, out var subcategoryId))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var result = await handler
            .HandleAsync(
                new CreateTransaction(
                    fields.AccountId, fields.Date, fields.Direction, fields.Amount, fields.Payee, fields.Note, categoryId, subcategoryId),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Created($"/api/ledger/transactions/{result.Transaction!.Id:D}", result.Transaction)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> GetTransactionAsync(
        string transactionId, HttpContext http, TransactionQueries queries, CancellationToken cancellationToken)
    {
        if (!TryReadId(transactionId, out var id))
        {
            return NotFound(http);
        }

        var transaction = await queries.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return transaction is null ? NotFound(http) : TypedResults.Ok(transaction);
    }

    private static async Task<IResult> EditTransactionAsync(
        string transactionId,
        HttpContext http,
        EditTransactionHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationTransactionUpdate;

        if (!TryReadId(transactionId, out var id))
        {
            return NotFound(http);
        }

        var body = await ReadBodyAsync<EditTransactionRequest>(http, cancellationToken, MaxTransactionBodyBytes).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var error = TransactionInput.Read(body.AccountId, body.Date, body.Direction, body.Amount, body.Payee, body.Note, out var fields);
        if (error is not null)
        {
            return Reject(http, logger, operation, error);
        }

        if (!TransactionInput.TryReadVersion(body.Version, out var version))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        if (!TransactionInput.TryReadChoice(body.CategoryId, body.SubcategoryId, out var categoryId, out var subcategoryId))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var result = await handler
            .HandleAsync(
                new EditTransaction(
                    id,
                    version,
                    TransactionKind.Ordinary,
                    fields.AccountId,
                    fields.Date,
                    fields.Direction,
                    fields.Amount,
                    fields.Payee,
                    fields.Note,
                    categoryId,
                    subcategoryId),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Ok(result.Transaction!)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> CreateBalanceAdjustmentAsync(
        string accountId,
        HttpContext http,
        CreateBalanceAdjustmentHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationBalanceAdjustmentCreate;

        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        var body = await ReadBodyAsync<CreateBalanceAdjustmentRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var error = BalanceAdjustmentInput.Read(body.NewBalance, body.ExpectedBalance, out var newBalance, out var expectedBalance);
        if (error is not null)
        {
            return Reject(http, logger, operation, error);
        }

        var result = await handler
            .HandleAsync(new CreateBalanceAdjustment(id, newBalance, expectedBalance), cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Created($"/api/ledger/transactions/{result.Adjustment!.Transaction.Id:D}", result.Adjustment)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> EditBalanceAdjustmentAsync(
        string transactionId,
        HttpContext http,
        EditTransactionHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationTransactionUpdate;

        if (!TryReadId(transactionId, out var id))
        {
            return NotFound(http);
        }

        var body = await ReadBodyAsync<EditBalanceAdjustmentRequest>(http, cancellationToken, MaxTransactionBodyBytes).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var error = TransactionInput.ReadAdjustment(body.AccountId, body.Date, body.Direction, body.Amount, out var fields);
        if (error is not null)
        {
            return Reject(http, logger, operation, error);
        }

        if (!TransactionInput.TryReadVersion(body.Version, out var version))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var result = await handler
            .HandleAsync(
                new EditTransaction(
                    id,
                    version,
                    TransactionKind.BalanceAdjustment,
                    fields.AccountId,
                    fields.Date,
                    fields.Direction,
                    fields.Amount,
                    null,
                    TransactionNote.None,
                    null,
                    null),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Ok(result.Transaction!)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> DeleteTransactionAsync(
        string transactionId,
        HttpContext http,
        DeleteTransactionHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        // No body is read. The id first, then the confirmation, before any query: exactly one header value, equal
        // (ordinal) to "delete". A missing, empty, repeated or comma-joined value is not a confirmation.
        if (!TryReadId(transactionId, out var id))
        {
            return NotFound(http);
        }

        var confirm = http.Request.Headers[LedgerHeaders.Confirm];
        if (confirm.Count != 1 || !string.Equals(confirm[0], LedgerHeaders.ConfirmDelete, StringComparison.Ordinal))
        {
            return Reject(
                http, logger, LedgerTelemetry.OperationTransactionDelete, LedgerErrorCodes.ConfirmationRequired,
                LedgerTelemetry.ReasonConfirmationRequired);
        }

        var result = await handler.HandleAsync(new DeleteTransaction(id), cancellationToken).ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Ok(result.Deletion!)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> UndoTransactionDeleteAsync(
        string transactionId, HttpContext http, UndoTransactionDeleteHandler handler, CancellationToken cancellationToken)
    {
        if (!TryReadId(transactionId, out var id))
        {
            return NotFound(http);
        }

        var result = await handler.HandleAsync(new UndoTransactionDelete(id), cancellationToken).ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Ok(result.Transaction!)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> ExtendTransactionUndoAsync(
        string transactionId, HttpContext http, ExtendTransactionUndoHandler handler, CancellationToken cancellationToken)
    {
        if (!TryReadId(transactionId, out var id))
        {
            return NotFound(http);
        }

        var result = await handler.HandleAsync(new ExtendTransactionUndo(id), cancellationToken).ConfigureAwait(false);

        return result.Outcome == TransactionOutcome.Succeeded
            ? TypedResults.Ok(result.Deletion!)
            : TransactionRefusal(http, result.Outcome);
    }

    private static async Task<IResult> ListAccountTransactionsAsync(
        string accountId,
        HttpContext http,
        TransactionQueries queries,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationTransactionList;

        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        // Both parameters are checked before any query. A parameter given twice is refused with its code; any other
        // query parameter is not read.
        var query = http.Request.Query;

        var pageSize = TransactionPageSizes.Default;
        if (query.TryGetValue("pageSize", out var sizeValues)
            && (sizeValues.Count != 1 || !TransactionInput.TryReadPageSize(sizeValues[0], out pageSize)))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.PageSizeInvalid);
        }

        TransactionCursor? after = null;
        if (query.TryGetValue("cursor", out var cursorValues))
        {
            if (cursorValues.Count != 1)
            {
                return Reject(http, logger, operation, LedgerErrorCodes.CursorInvalid);
            }

            if (!string.IsNullOrEmpty(cursorValues[0]))
            {
                if (!TransactionCursor.TryParse(cursorValues[0], out var parsed))
                {
                    return Reject(http, logger, operation, LedgerErrorCodes.CursorInvalid);
                }

                after = parsed;
            }
        }

        var page = await queries.ListAsync(id, pageSize, after, cancellationToken).ConfigureAwait(false);
        return page is null ? NotFound(http) : TypedResults.Ok(page);
    }

    private static async Task<IResult> SearchTransactionsAsync(
        HttpContext http,
        TransactionSearchQueries queries,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationTransactionSearch;

        // Everything comes from the body: no query, route or header value is read here (NFR-107).
        var body = await ReadBodyAsync<SearchTransactionsRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var error = TransactionSearchInput.Read(body, out var search);
        if (error is not null)
        {
            return Reject(http, logger, operation, error);
        }

        var result = await queries.SearchAsync(search, cancellationToken).ConfigureAwait(false);

        return result.Outcome switch
        {
            TransactionSearchOutcome.Succeeded => TypedResults.Ok(result.Page!),
            TransactionSearchOutcome.NotFound => NotFound(http),
            TransactionSearchOutcome.Forbidden => Problem(http, StatusCodes.Status403Forbidden),
            _ => throw new InvalidOperationException("The ledger query returned an undefined outcome."),
        };
    }

    private static async Task<IResult> ListAccountsAsync(AccountQueries queries, CancellationToken cancellationToken)
    {
        var response = await queries.ListAsync(cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(response);
    }

    private static async Task<IResult> GetAccountAsync(
        string accountId, HttpContext http, AccountQueries queries, CancellationToken cancellationToken)
    {
        // A malformed id is the same 404 as a missing one and as another space's (NFR-80, M341-01 (a)).
        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        var account = await queries.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return account is null ? NotFound(http) : TypedResults.Ok(account);
    }

    private static async Task<IResult> CreateAccountAsync(
        HttpContext http,
        CreateAccountHandler handler,
        OpeningDateLimit limit,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationCreate;

        var body = await ReadBodyAsync<CreateAccountRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        if (!AccountName.TryCreate(body.Name, out var name))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.NameInvalid);
        }

        if (!AccountInput.TryReadCurrency(body.Currency, out var currency))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.CurrencyInvalid);
        }

        var openingError = AccountInput.ReadOpening(currency, body.OpeningBalance, body.OpeningDate, out var balance, out var date);
        if (openingError is not null)
        {
            return Reject(http, logger, operation, openingError);
        }

        var result = await handler
            .HandleAsync(new CreateAccount(name, currency, balance, date), cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == LedgerOutcome.Succeeded
            ? TypedResults.Created($"/api/ledger/accounts/{result.Account!.Id:D}", result.Account)
            : Refusal(http, result.Outcome, limit);
    }

    private static async Task<IResult> RenameAccountAsync(
        string accountId,
        HttpContext http,
        RenameAccountHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationRename;

        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        var body = await ReadBodyAsync<RenameAccountRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        if (!AccountName.TryCreate(body.Name, out var name))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.NameInvalid);
        }

        var result = await handler.HandleAsync(new RenameAccount(id, name), cancellationToken).ConfigureAwait(false);

        return result.Outcome == LedgerOutcome.Succeeded
            ? TypedResults.Ok(result.Account!)
            : Refusal(http, result.Outcome, null);
    }

    private static async Task<IResult> ChangeAccountCurrencyAsync(
        string accountId,
        HttpContext http,
        ChangeAccountCurrencyHandler handler,
        OpeningDateLimit limit,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationCurrencyChange;

        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        var body = await ReadBodyAsync<ChangeAccountCurrencyRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        if (!AccountInput.TryReadCurrency(body.Currency, out var currency))
        {
            return Reject(http, logger, operation, LedgerErrorCodes.CurrencyInvalid);
        }

        var openingError = AccountInput.ReadOpening(currency, body.OpeningBalance, body.OpeningDate, out var balance, out var date);
        if (openingError is not null)
        {
            return Reject(http, logger, operation, openingError);
        }

        var result = await handler
            .HandleAsync(new ChangeAccountCurrency(id, currency, balance, date), cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == LedgerOutcome.Succeeded
            ? TypedResults.Ok(result.Account!)
            : Refusal(http, result.Outcome, limit);
    }

    private static async Task<IResult> CorrectOpeningBalanceAsync(
        string accountId,
        HttpContext http,
        CorrectOpeningBalanceHandler handler,
        OpeningDateLimit limit,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationOpeningBalanceCorrect;

        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        var body = await ReadBodyAsync<CorrectOpeningBalanceRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var openingError = AccountInput.ReadCorrection(body.OpeningBalance, body.OpeningDate, out var balance, out var date);
        if (openingError is not null)
        {
            return Reject(http, logger, operation, openingError);
        }

        var result = await handler
            .HandleAsync(new CorrectOpeningBalance(id, balance, date), cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome == LedgerOutcome.Succeeded
            ? TypedResults.Ok(result.Account!)
            : Refusal(http, result.Outcome, limit);
    }

    private static async Task<IResult> DeleteAccountAsync(
        string accountId,
        HttpContext http,
        DeleteAccountHandler handler,
        CancellationToken cancellationToken)
    {
        // No body is read. A malformed id is the same 404 as a missing one (M393-01).
        if (!TryReadId(accountId, out var id))
        {
            return NotFound(http);
        }

        var result = await handler.HandleAsync(new DeleteAccount(id), cancellationToken).ConfigureAwait(false);

        return result.Outcome == LedgerOutcome.Succeeded
            ? TypedResults.NoContent()
            : Refusal(http, result.Outcome, null);
    }

    /// <summary>
    /// Only the canonical hyphenated form (<c>D</c>) is an id; anything else, including braces, no hyphens and an
    /// empty guid's look-alikes, is "not found" (G3 M341-01 (a)).
    /// </summary>
    internal static bool TryReadId(string value, out Guid id) =>
        Guid.TryParseExact(value, "D", out id) && id != Guid.Empty;

    /// <summary>
    /// Reads the body in the G2 order, each failure a <see langword="null"/> (a 400 that writes nothing): a JSON
    /// content type with an absent or <c>utf-8</c> charset, the 4 KiB limit, then the strict parse. A parser
    /// exception is never logged and its message never used: it can echo a member name or a value.
    /// </summary>
    internal static async Task<T?> ReadBodyAsync<T>(HttpContext http, CancellationToken cancellationToken, int maxBytes = MaxBodyBytes)
        where T : class
    {
        var request = http.Request;

        if (!request.HasJsonContentType() || !HasAcceptableCharset(request))
        {
            return null;
        }

        if (!LimitBody(request, maxBytes))
        {
            return null;
        }

        try
        {
            return await request.ReadFromJsonAsync<T>(LedgerJson.Options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Only an absent or <c>utf-8</c> charset is accepted; any other would make <c>ReadFromJsonAsync</c> throw a logged 500 (G6-25-01).</summary>
    private static bool HasAcceptableCharset(HttpRequest request)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType))
        {
            return false;
        }

        var charset = mediaType.Charset.Value;
        return string.IsNullOrEmpty(charset) || string.Equals(charset, "utf-8", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Enforces the body limit (4 KiB for accounts, 8 KiB for transactions). When the server lets the endpoint set it,
    /// set it. When the feature is read-only or absent, the limit would silently vanish, so refuse unless
    /// <c>Content-Length</c> is present and within it. A declared length above the limit is refused either way.
    /// </summary>
    private static bool LimitBody(HttpRequest request, int maxBytes)
    {
        var declared = request.ContentLength;
        if (declared > maxBytes)
        {
            return false;
        }

        var feature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = maxBytes;
            return true;
        }

        return declared is >= 0 && declared <= maxBytes;
    }

    /// <summary>A 400 at the endpoint: a count and a Warning with a bounded reason (default <c>invalid</c>), and a body with only the code.</summary>
    internal static ProblemHttpResult Reject(
        HttpContext http, ILogger logger, string operation, string code, string reason = LedgerTelemetry.ReasonInvalid)
    {
        LedgerWriteReport.Refused(logger, null, operation, reason);
        return Problem(http, StatusCodes.Status400BadRequest, code);
    }

    /// <summary>
    /// A transaction write's refusal. The 404 is the one generic body (a missing, pending, purged, malformed or another
    /// space's id, account or destination look the same); a 400, 409 and 410 carry only a <c>code</c>.
    /// </summary>
    private static ProblemHttpResult TransactionRefusal(HttpContext http, TransactionOutcome outcome) => outcome switch
    {
        TransactionOutcome.Forbidden => Problem(http, StatusCodes.Status403Forbidden),
        TransactionOutcome.NotFound => NotFound(http),
        TransactionOutcome.CurrencyMismatch => Problem(http, StatusCodes.Status400BadRequest, LedgerErrorCodes.CurrencyMismatch),
        TransactionOutcome.DateInvalid => Problem(http, StatusCodes.Status400BadRequest, LedgerErrorCodes.TransactionDateInvalid),
        TransactionOutcome.TransactionChanged => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.TransactionChanged),
        TransactionOutcome.TransactionUnchanged => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.TransactionUnchanged),
        TransactionOutcome.BalanceOutOfRange => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.BalanceOutOfRange),
        TransactionOutcome.UndoExpired => Problem(http, StatusCodes.Status410Gone, LedgerErrorCodes.UndoExpired),
        TransactionOutcome.UndoExtensionLimit => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.UndoExtensionLimit),
        TransactionOutcome.BalanceChanged => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.BalanceChanged),
        TransactionOutcome.BalanceUnchanged => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.BalanceUnchanged),
        TransactionOutcome.AdjustmentOutOfRange => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.AdjustmentOutOfRange),
        TransactionOutcome.TransactionKindMismatch => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.TransactionKindMismatch),
        TransactionOutcome.CategoryUnavailable => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.CategoryUnavailable),
        _ => throw new InvalidOperationException("The ledger handler returned an undefined outcome."),
    };

    private static ProblemHttpResult Refusal(HttpContext http, LedgerOutcome outcome, OpeningDateLimit? limit) => outcome switch
    {
        LedgerOutcome.OpeningDateTooFarAhead when limit is not null => Problem(
            http,
            StatusCodes.Status400BadRequest,
            LedgerErrorCodes.OpeningDateTooFarAhead,
            detail: $"The opening date can be at most {limit.MaxDaysAhead} days in the future.",
            maxDaysAhead: limit.MaxDaysAhead),
        LedgerOutcome.OpeningBalanceUnchanged => Problem(http, StatusCodes.Status400BadRequest, LedgerErrorCodes.OpeningBalanceUnchanged),
        LedgerOutcome.CurrencyMismatch => Problem(http, StatusCodes.Status400BadRequest, LedgerErrorCodes.CurrencyMismatch),
        LedgerOutcome.AccountHasTransactions => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.AccountHasTransactions),
        LedgerOutcome.Forbidden => Problem(http, StatusCodes.Status403Forbidden),
        LedgerOutcome.NotFound => NotFound(http),
        LedgerOutcome.LimitReached => Problem(
            http,
            StatusCodes.Status409Conflict,
            LedgerErrorCodes.AccountLimitReached,
            detail: $"A space can hold at most {AccountLimits.PerSpace} accounts.",
            limit: AccountLimits.PerSpace),
        LedgerOutcome.CurrencyLocked => Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.CurrencyLocked),
        LedgerOutcome.CurrencyUnchanged => Problem(http, StatusCodes.Status400BadRequest, LedgerErrorCodes.CurrencyUnchanged),
        _ => throw new InvalidOperationException("The ledger handler returned an undefined outcome."),
    };

    /// <summary>The one 404: the same body for a missing id, another space's id and a malformed id. No code.</summary>
    internal static ProblemHttpResult NotFound(HttpContext http) => Problem(http, StatusCodes.Status404NotFound);

    /// <summary>
    /// Every problem body carries <c>status</c>, <c>title</c> and <c>traceId</c>, plus a <c>code</c> for a 400 and the
    /// two 409s (and <c>limit</c> and <c>detail</c> for the limit). A 403 and a 404 carry no code. No body
    /// contains an entity, column, value or name.
    /// </summary>
    internal static ProblemHttpResult Problem(
        HttpContext http, int statusCode, string? code = null, string? detail = null, int? limit = null, int? maxDaysAhead = null)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["traceId"] = http.TraceIdentifier,
        };

        if (code is not null)
        {
            extensions["code"] = code;
        }

        if (limit is { } value)
        {
            extensions["limit"] = value;
        }

        if (maxDaysAhead is { } days)
        {
            extensions["maxDaysAhead"] = days;
        }

        return TypedResults.Problem(statusCode: statusCode, detail: detail, extensions: extensions);
    }
}

/// <summary>The logger category of <see cref="LedgerEndpoints"/> (a static class cannot be a type argument).</summary>
internal sealed class LedgerRequests;
