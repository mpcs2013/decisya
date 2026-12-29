using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Endpoints;

/// <summary>
/// The nine category and sub-category operations (issue #460, G2 "API"), the two starter set answers (issue #462) and
/// the four favourite operations (issue #463: owners and members, no body read, no confirmation, 204),
/// mapped into the <c>/api/ledger</c> group, so they carry its entitlement policy and <c>no-store</c>. Owners and
/// members list, read and create; rename, move, delete, accept and decline also require
/// <see cref="LedgerModule.OwnerPolicy"/> (A9; G3 M460-01 (c), M462-01). The shared parsing and problem
/// helpers are <see cref="LedgerEndpoints"/>'s: one generic 404, a <c>code</c> only, no name or id in any body.
/// </summary>
internal static class CategoryEndpoints
{
    private const string Tag = nameof(LedgerEndpoints);

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/categories", ListCategoriesAsync)
            .WithName("Ledger_ListCategories")
            .WithTags(Tag)
            .Produces<CategoryListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/categories/{categoryId}", GetCategoryAsync)
            .WithName("Ledger_GetCategory")
            .WithTags(Tag)
            .Produces<CategoryDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/categories", CreateCategoryAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationCategoryCreate))
            .WithName("Ledger_CreateCategory")
            .WithTags(Tag)
            .Produces<CategoryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/categories/{categoryId}/name", RenameCategoryAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationCategoryRename))
            .WithName("Ledger_RenameCategory")
            .WithTags(Tag)
            .Produces<CategoryDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/categories/{categoryId}", DeleteCategoryAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationCategoryDelete))
            .WithName("Ledger_DeleteCategory")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/categories/{categoryId}/subcategories", CreateSubcategoryAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationSubcategoryCreate))
            .WithName("Ledger_CreateSubcategory")
            .WithTags(Tag)
            .Produces<SubcategoryDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/subcategories/{subcategoryId}/name", RenameSubcategoryAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationSubcategoryRename))
            .WithName("Ledger_RenameSubcategory")
            .WithTags(Tag)
            .Produces<SubcategoryDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/subcategories/{subcategoryId}/category", MoveSubcategoryAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationSubcategoryMove))
            .WithName("Ledger_MoveSubcategory")
            .WithTags(Tag)
            .Produces<SubcategoryDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/subcategories/{subcategoryId}", DeleteSubcategoryAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationSubcategoryDelete))
            .WithName("Ledger_DeleteSubcategory")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/category-starter-set/accept", AcceptStarterSetAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationStarterSetAccept))
            .WithName("Ledger_AcceptStarterSet")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/category-starter-set/decline", DeclineStarterSetAsync)
            .RequireAuthorization(LedgerModule.OwnerPolicy)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationStarterSetDecline))
            .WithName("Ledger_DeclineStarterSet")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/categories/{categoryId}/favourite", MarkCategoryFavouriteAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationFavouriteMark))
            .WithName("Ledger_MarkCategoryFavourite")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/categories/{categoryId}/favourite", UnmarkCategoryFavouriteAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationFavouriteUnmark))
            .WithName("Ledger_UnmarkCategoryFavourite")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/subcategories/{subcategoryId}/favourite", MarkSubcategoryFavouriteAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationFavouriteMark))
            .WithName("Ledger_MarkSubcategoryFavourite")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/subcategories/{subcategoryId}/favourite", UnmarkSubcategoryFavouriteAsync)
            .WithMetadata(new LedgerOperationMetadata(LedgerTelemetry.OperationFavouriteUnmark))
            .WithName("Ledger_UnmarkSubcategoryFavourite")
            .WithTags(Tag)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static Task<IResult> MarkCategoryFavouriteAsync(
        string categoryId, HttpContext http, SetFavouriteHandler handler, CancellationToken cancellationToken) =>
        SetFavouriteAsync(FavouriteLevel.Category, categoryId, marked: true, http, handler, cancellationToken);

    private static Task<IResult> UnmarkCategoryFavouriteAsync(
        string categoryId, HttpContext http, SetFavouriteHandler handler, CancellationToken cancellationToken) =>
        SetFavouriteAsync(FavouriteLevel.Category, categoryId, marked: false, http, handler, cancellationToken);

    private static Task<IResult> MarkSubcategoryFavouriteAsync(
        string subcategoryId, HttpContext http, SetFavouriteHandler handler, CancellationToken cancellationToken) =>
        SetFavouriteAsync(FavouriteLevel.Subcategory, subcategoryId, marked: true, http, handler, cancellationToken);

    private static Task<IResult> UnmarkSubcategoryFavouriteAsync(
        string subcategoryId, HttpContext http, SetFavouriteHandler handler, CancellationToken cancellationToken) =>
        SetFavouriteAsync(FavouriteLevel.Subcategory, subcategoryId, marked: false, http, handler, cancellationToken);

    // No body, query or header is read: the person is the session's (G3 M463-01 (c)).
    private static async Task<IResult> SetFavouriteAsync(
        FavouriteLevel level,
        string entryId,
        bool marked,
        HttpContext http,
        SetFavouriteHandler handler,
        CancellationToken cancellationToken)
    {
        if (!LedgerEndpoints.TryReadId(entryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        var result = await handler.HandleAsync(new SetFavourite(level, id, marked), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.NoContent()
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> AcceptStarterSetAsync(
        HttpContext http,
        AcceptStarterSetHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationStarterSetAccept;

        // The owner policy has already run. The body, then the language, both before any query (G3 M462-02).
        var body = await LedgerEndpoints.ReadBodyAsync<AcceptStarterSetRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return LedgerEndpoints.Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        if (!StarterSet.TryParse(body.Language, out var language))
        {
            return LedgerEndpoints.Reject(http, logger, operation, LedgerErrorCodes.LanguageInvalid);
        }

        var result = await handler.HandleAsync(new AcceptStarterSet(language), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.NoContent()
            : Refusal(http, result.Outcome);
    }

    // No body is read.
    private static async Task<IResult> DeclineStarterSetAsync(
        HttpContext http, DeclineStarterSetHandler handler, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.NoContent()
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> ListCategoriesAsync(CategoryQueries queries, CancellationToken cancellationToken)
    {
        var response = await queries.ListAsync(cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(response);
    }

    private static async Task<IResult> GetCategoryAsync(
        string categoryId, HttpContext http, CategoryQueries queries, CancellationToken cancellationToken)
    {
        if (!LedgerEndpoints.TryReadId(categoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        var category = await queries.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return category is null ? LedgerEndpoints.NotFound(http) : TypedResults.Ok(category);
    }

    private static async Task<IResult> CreateCategoryAsync(
        HttpContext http,
        CreateCategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationCategoryCreate;

        var (name, error) = await ReadNameAsync(http, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return LedgerEndpoints.Reject(http, logger, operation, error);
        }

        var result = await handler.HandleAsync(new CreateCategory(name), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.Created($"/api/ledger/categories/{result.Category!.Id:D}", result.Category)
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> RenameCategoryAsync(
        string categoryId,
        HttpContext http,
        RenameCategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationCategoryRename;

        if (!LedgerEndpoints.TryReadId(categoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        var (name, error) = await ReadNameAsync(http, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return LedgerEndpoints.Reject(http, logger, operation, error);
        }

        var result = await handler.HandleAsync(new RenameCategory(id, name), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.Ok(result.Category!)
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> DeleteCategoryAsync(
        string categoryId,
        HttpContext http,
        DeleteCategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        // The id first, then the confirmation, before any query (the transaction delete's rule).
        if (!LedgerEndpoints.TryReadId(categoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        if (!IsConfirmed(http))
        {
            return LedgerEndpoints.Reject(
                http, logger, LedgerTelemetry.OperationCategoryDelete, LedgerErrorCodes.ConfirmationRequired,
                LedgerTelemetry.ReasonConfirmationRequired);
        }

        var result = await handler.HandleAsync(new DeleteCategory(id), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.NoContent()
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> CreateSubcategoryAsync(
        string categoryId,
        HttpContext http,
        CreateSubcategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationSubcategoryCreate;

        if (!LedgerEndpoints.TryReadId(categoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        var (name, error) = await ReadNameAsync(http, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return LedgerEndpoints.Reject(http, logger, operation, error);
        }

        var result = await handler.HandleAsync(new CreateSubcategory(id, name), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.Created($"/api/ledger/categories/{id:D}", result.Subcategory)
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> RenameSubcategoryAsync(
        string subcategoryId,
        HttpContext http,
        RenameSubcategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationSubcategoryRename;

        if (!LedgerEndpoints.TryReadId(subcategoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        var (name, error) = await ReadNameAsync(http, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return LedgerEndpoints.Reject(http, logger, operation, error);
        }

        var result = await handler.HandleAsync(new RenameSubcategory(id, name), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.Ok(result.Subcategory!)
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> MoveSubcategoryAsync(
        string subcategoryId,
        HttpContext http,
        MoveSubcategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationSubcategoryMove;

        if (!LedgerEndpoints.TryReadId(subcategoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        var body = await LedgerEndpoints.ReadBodyAsync<MoveSubcategoryRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null || !LedgerEndpoints.TryReadId(body.CategoryId, out var targetId))
        {
            return LedgerEndpoints.Reject(http, logger, operation, LedgerErrorCodes.BodyInvalid);
        }

        var result = await handler.HandleAsync(new MoveSubcategory(id, targetId), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.Ok(result.Subcategory!)
            : Refusal(http, result.Outcome);
    }

    private static async Task<IResult> DeleteSubcategoryAsync(
        string subcategoryId,
        HttpContext http,
        DeleteSubcategoryHandler handler,
        ILogger<LedgerRequests> logger,
        CancellationToken cancellationToken)
    {
        if (!LedgerEndpoints.TryReadId(subcategoryId, out var id))
        {
            return LedgerEndpoints.NotFound(http);
        }

        if (!IsConfirmed(http))
        {
            return LedgerEndpoints.Reject(
                http, logger, LedgerTelemetry.OperationSubcategoryDelete, LedgerErrorCodes.ConfirmationRequired,
                LedgerTelemetry.ReasonConfirmationRequired);
        }

        var result = await handler.HandleAsync(new DeleteSubcategory(id), cancellationToken).ConfigureAwait(false);

        return result.Outcome == CategoryOutcome.Succeeded
            ? TypedResults.NoContent()
            : Refusal(http, result.Outcome);
    }

    /// <summary>Exactly one header value, equal (ordinal) to "delete" (G3 M460-01 (e)).</summary>
    private static bool IsConfirmed(HttpContext http)
    {
        var confirm = http.Request.Headers[LedgerHeaders.Confirm];
        return confirm.Count == 1 && string.Equals(confirm[0], LedgerHeaders.ConfirmDelete, StringComparison.Ordinal);
    }

    /// <summary>The body's name, or the 400 code; checked before any query.</summary>
    private static async Task<(CategoryName Name, string? Error)> ReadNameAsync(HttpContext http, CancellationToken cancellationToken)
    {
        var body = await LedgerEndpoints.ReadBodyAsync<CategoryNameRequest>(http, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return (default, LedgerErrorCodes.BodyInvalid);
        }

        return CategoryName.TryCreate(body.Name, out var name)
            ? (name, null)
            : (default, LedgerErrorCodes.CategoryNameInvalid);
    }

    /// <summary>The two limit refusals also carry <c>limit</c> (NFR-89's exception).</summary>
    private static ProblemHttpResult Refusal(HttpContext http, CategoryOutcome outcome) => outcome switch
    {
        CategoryOutcome.Forbidden => LedgerEndpoints.Problem(http, StatusCodes.Status403Forbidden),
        CategoryOutcome.NotFound => LedgerEndpoints.NotFound(http),
        CategoryOutcome.NameInUse => LedgerEndpoints.Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.CategoryNameInUse),
        CategoryOutcome.Unchanged => LedgerEndpoints.Problem(http, StatusCodes.Status409Conflict, LedgerErrorCodes.CategoryUnchanged),
        CategoryOutcome.StarterSetUnavailable => LedgerEndpoints.Problem(
            http, StatusCodes.Status409Conflict, LedgerErrorCodes.StarterSetUnavailable),
        CategoryOutcome.CategoryLimitReached => LedgerEndpoints.Problem(
            http,
            StatusCodes.Status409Conflict,
            LedgerErrorCodes.CategoryLimitReached,
            detail: $"A space can hold at most {CategoryLimitCheck.ShownCategoryLimit} categories.",
            limit: CategoryLimitCheck.ShownCategoryLimit),
        CategoryOutcome.SubcategoryLimitReached => LedgerEndpoints.Problem(
            http,
            StatusCodes.Status409Conflict,
            LedgerErrorCodes.SubcategoryLimitReached,
            detail: $"A category can hold at most {CategoryLimitCheck.ShownSubcategoryLimit} sub-categories.",
            limit: CategoryLimitCheck.ShownSubcategoryLimit),
        _ => throw new InvalidOperationException("The category handler returned an undefined outcome."),
    };
}
