using System.Globalization;
using System.Text.Json.Nodes;
using Decisya.Modules.Entitlements.Contracts;
using Decisya.Modules.Ledger.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;

namespace Decisya.Api.OpenApi;

/// <summary>
/// The generated <c>ledger</c> OpenAPI document (issue #341, G2 "OpenAPI contract"; G3 M341-06). It exists only
/// in process: <c>MapOpenApi</c> is never called and no route serves it (R-L15), so production serves no
/// document. The contract test obtains it through the keyed document provider and compares it with
/// <c>openapi/ledger.json</c> in <c>Decisya.Modules.Ledger.Contracts</c>.
/// </summary>
public static class LedgerOpenApi
{
    /// <summary>The document name and the module's route prefix.</summary>
    public const string DocumentName = "ledger";

    /// <summary>The extension every operation carries: the entitlement key its group policy requires.</summary>
    public const string FeatureExtension = "x-decisya-feature";

    /// <summary>The security scheme name: the BFF session cookie.</summary>
    public const string SessionScheme = "bffSession";

    private const string RoutePrefix = "api/ledger/";
    private const string SessionCookieName = "__Host-decisya-session";
    private const string AntiforgeryHeaderName = "X-XSRF-TOKEN";

    /// <summary>
    /// Adds the <c>ledger</c> document: only <c>/api/ledger</c> endpoints, with <c>x-decisya-feature</c> read from
    /// the endpoint's <c>Entitlement:</c> policy, the session-cookie security requirement and, on every non-GET
    /// operation, the required <c>X-XSRF-TOKEN</c> header. It maps no route.
    /// </summary>
    public static IServiceCollection AddLedgerOpenApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOpenApi(DocumentName, options =>
        {
            options.ShouldInclude = description =>
                description.RelativePath is { } path && path.StartsWith(RoutePrefix, StringComparison.Ordinal);

            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
                document.Components.SecuritySchemes[SessionScheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Cookie,
                    Name = SessionCookieName,
                    Description = "The BFF session cookie. The SPA never holds a token.",
                };

                return Task.CompletedTask;
            });

            // G2 / ADR-0027: the generator reads the host's default JSON options, not LedgerJson's, so it shows the
            // number members as "integer or string" and knows neither the safe range, the closed request shapes nor
            // the problem codes. State what the code does (Strict numbers, Disallow unknown members, bounded codes).
            options.AddDocumentTransformer(async (document, context, cancellationToken) =>
            {
                document.Components ??= new OpenApiComponents();
                document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);
                var schemas = document.Components.Schemas;

                // The writes declare no IAcceptsMetadata, so the generator never sees the request types: register
                // each as a component (the operations reference it), then the fix-ups below apply to it as before.
                foreach (var requestType in RequestBodies.Values)
                {
                    if (!schemas.ContainsKey(requestType.Name))
                    {
                        schemas[requestType.Name] = await context
                            .GetOrCreateSchemaAsync(requestType, null, cancellationToken).ConfigureAwait(false);
                    }
                }

                // The generator inlines MoneyDto here and drops the nullability: state the committed shape, a null or
                // a reference to the MoneyDto component (the component itself is left as generated).
                foreach (var requestName in RequestsWithOpeningBalance)
                {
                    if (Schema(schemas, requestName) is { Properties: { } requestProperties }
                        && requestProperties.ContainsKey("openingBalance"))
                    {
                        requestProperties["openingBalance"] = new OpenApiSchema
                        {
                            OneOf =
                            [
                                new OpenApiSchema { Type = JsonSchemaType.Null },
                                new OpenApiSchemaReference("MoneyDto", document),
                            ],
                        };
                    }
                }

                // Issue #462: the starter set of the category list is a required member, a null or an array of the
                // component. Stated here so the contract does not depend on how the generator renders a nullable array.
                if (Schema(schemas, "CategoryListResponse") is { Properties: { } listProperties }
                    && listProperties.ContainsKey("starterSet"))
                {
                    listProperties["starterSet"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Null | JsonSchemaType.Array,
                        Items = new OpenApiSchemaReference("StarterSetLanguageDto", document),
                    };
                }

                if (Schema(schemas, "MoneyDto") is { } money)
                {
                    money.AdditionalPropertiesAllowed = false;
                    if (Property(money, "amountMinor") is { } amount)
                    {
                        amount.Type = JsonSchemaType.Integer;
                        amount.Pattern = null;
                        amount.Minimum = MoneyDto.MinAmountMinor.ToString(CultureInfo.InvariantCulture);
                        amount.Maximum = MoneyDto.MaxAmountMinor.ToString(CultureInfo.InvariantCulture);
                    }

                    if (Property(money, "currency") is { } currency)
                    {
                        currency.Pattern = "^[A-Z]{3}$";
                    }
                }

                if (Schema(schemas, "AccountUsageDto") is { } usage)
                {
                    if (Property(usage, "used") is { } used)
                    {
                        used.Type = JsonSchemaType.Integer;
                        used.Pattern = null;
                    }

                    if (Property(usage, "limit") is { } limit)
                    {
                        limit.Type = JsonSchemaType.Null | JsonSchemaType.Integer;
                        limit.Pattern = null;
                    }
                }

                // The days-ahead member is a nullable int32 that is always on the wire (issue #393): the generator's
                // "integer or string" with a pattern is replaced, the AccountUsageDto.limit precedent.
                if (Schema(schemas, "AccountDto") is { } account
                    && Property(account, "openingDateDaysAhead") is { } daysAhead)
                {
                    daysAhead.Type = JsonSchemaType.Null | JsonSchemaType.Integer;
                    daysAhead.Pattern = null;
                }

                // Issue #394: the set-balance request's two balances are references to the MoneyDto component (the
                // generator inlines a request's non-nullable Money member), so the contract states one shape for Money.
                if (Schema(schemas, "CreateBalanceAdjustmentRequest") is { Properties: { } balanceProperties })
                {
                    foreach (var balanceMember in BalanceAdjustmentMoneyMembers)
                    {
                        if (balanceProperties.ContainsKey(balanceMember))
                        {
                            balanceProperties[balanceMember] = new OpenApiSchemaReference("MoneyDto", document);
                        }
                    }
                }

                foreach (var request in RequestSchemas)
                {
                    if (Schema(schemas, request) is { } requestSchema)
                    {
                        requestSchema.AdditionalPropertiesAllowed = false;
                    }
                }

                // Issue #477: the search's page size and cursor carry the register's query parameter rules, and the
                // members with a default are stated here rather than as the generator renders them.
                if (Schema(schemas, "SearchTransactionsRequest") is { Properties: { } searchProperties })
                {
                    searchProperties["uncategorised"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Boolean,
                        Default = JsonValue.Create(false),
                    };
                    searchProperties["pageSize"] = PageSizeSchema();
                    searchProperties["cursor"] = CursorSchema(JsonSchemaType.Null | JsonSchemaType.String);
                }

                foreach (var (schemaName, member) in DateMembers)
                {
                    if (Schema(schemas, schemaName) is { } owner && Property(owner, member) is { } date)
                    {
                        date.Format = "date";
                    }
                }

                // Issue #413: the closed string sets (direction, the two actor members) and the numbers the generator
                // shows as "integer or string".
                foreach (var (schemaName, member, values) in StringEnumMembers)
                {
                    if (Schema(schemas, schemaName) is { } owner && Property(owner, member) is { } enumerated)
                    {
                        enumerated.Enum = [.. values.Select(value => (JsonNode)JsonValue.Create(value)!)];
                    }
                }

                // Issue #460: the category choice of a transaction request is a uuid, as on the responses.
                foreach (var (schemaName, member) in UuidRequestMembers)
                {
                    if (Schema(schemas, schemaName) is { } owner && Property(owner, member) is { } uuid)
                    {
                        uuid.Format = "uuid";
                    }
                }

                // Issue #460: the limit of a category level is a nullable int32 (the AccountUsageDto.limit precedent).
                if (Schema(schemas, "CategoryUsageDto") is { } categoryUsage
                    && Property(categoryUsage, "limit") is { } categoryLimit)
                {
                    categoryLimit.Type = JsonSchemaType.Null | JsonSchemaType.Integer;
                    categoryLimit.Pattern = null;
                }

                foreach (var (schemaName, member, format) in IntegerMembers)
                {
                    if (Schema(schemas, schemaName) is { } owner && Property(owner, member) is { } number)
                    {
                        number.Type = JsonSchemaType.Integer;
                        number.Format = format;
                        number.Pattern = null;
                    }
                }

                // Issue #394, D3: the response conditional. payee and note are null exactly when kind is
                // balanceAdjustment; payee is a string otherwise. Response schemas only: a request is never loosened.
                // The search item (issue #477) has no note.
                foreach (var responseName in ResponseSchemasWithKind)
                {
                    if (Schema(schemas, responseName) is { } response)
                    {
                        var absentWhenAdjustment = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                        {
                            ["payee"] = new OpenApiSchema { Type = JsonSchemaType.Null },
                        };
                        if (response.Properties?.ContainsKey("note") == true)
                        {
                            absentWhenAdjustment["note"] = new OpenApiSchema { Type = JsonSchemaType.Null };
                        }

                        response.If = new OpenApiSchema
                        {
                            Required = new HashSet<string>(StringComparer.Ordinal) { "kind" },
                            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                            {
                                ["kind"] = new OpenApiSchema { Const = TransactionKinds.BalanceAdjustment },
                            },
                        };
                        response.Then = new OpenApiSchema { Properties = absentWhenAdjustment };
                        response.Else = new OpenApiSchema
                        {
                            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                            {
                                ["payee"] = new OpenApiSchema { Type = JsonSchemaType.String },
                            },
                        };
                    }
                }

                schemas["ProblemDetails"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Required = new HashSet<string>(StringComparer.Ordinal) { "status", "title", "traceId" },
                    Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                    {
                        ["type"] = new OpenApiSchema { Type = JsonSchemaType.Null | JsonSchemaType.String },
                        ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                        ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                        ["detail"] = new OpenApiSchema { Type = JsonSchemaType.Null | JsonSchemaType.String },
                        ["instance"] = new OpenApiSchema { Type = JsonSchemaType.Null | JsonSchemaType.String },
                        ["traceId"] = new OpenApiSchema { Type = JsonSchemaType.String },
                        ["code"] = new OpenApiSchema
                        {
                            Type = JsonSchemaType.String,
                            Enum = [.. ErrorCodes.Select(code => (JsonNode)JsonValue.Create(code)!)],
                        },
                        ["limit"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                        ["maxDaysAhead"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                    },
                };

                // The XML-doc descriptions carry the source file's line endings and indentation, so they would make
                // the committed contract depend on the checkout. The contract states shapes, not prose.
                foreach (var schema in schemas.Values)
                {
                    StripDescriptions(schema);
                }
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                // The three writes declare no routing-level content-type rule (no IAcceptsMetadata): a wrong content
                // type must reach the endpoint so authentication runs first and the module answers 400 (G2/G3).
                // The request body of the contract is therefore stated here, with its schema registered as a component.
                if (operation.OperationId is { } operationId
                    && RequestBodies.TryGetValue(operationId, out var requestType))
                {
                    // A reference only; the document transformer below registers the component.
                    var requestSchema = new OpenApiSchemaReference(requestType.Name, context.Document);
                    operation.RequestBody = new OpenApiRequestBody
                    {
                        Required = true,
                        Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
                        {
                            ["application/json"] = new OpenApiMediaType { Schema = requestSchema },
                        },
                    };
                }

                // G2: a created account answers 201 with Location: /api/ledger/accounts/{id}, a created transaction
                // with Location: /api/ledger/transactions/{id}.
                if (operation.OperationId is { } createdOperation
                    && CreatedLocations.TryGetValue(createdOperation, out var location)
                    && operation.Responses is { } responses
                    && responses.TryGetValue("201", out var created)
                    && created is OpenApiResponse createdResponse)
                {
                    createdResponse.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
                    {
                        ["Location"] = new OpenApiHeader
                        {
                            Description = location,
                            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                        },
                    };
                }

                var feature = FeatureOf(context.Description.ActionDescriptor.EndpointMetadata);
                if (feature is not null)
                {
                    operation.Extensions ??= new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal);
                    operation.Extensions[FeatureExtension] = new JsonNodeExtension(JsonValue.Create(feature));
                }

                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(SessionScheme, context.Document)] = [],
                    },
                ];

                // Issue #463: the favourite operations state their id as a uuid. A new schema object, so no other
                // string parameter is touched.
                if (operation.OperationId is { } favouriteOperation && FavouriteOperations.Contains(favouriteOperation))
                {
                    foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
                    {
                        if (parameter.In == ParameterLocation.Path)
                        {
                            parameter.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
                        }
                    }
                }

                if (!string.Equals(context.Description.HttpMethod, HttpMethods.Get, StringComparison.OrdinalIgnoreCase))
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = AntiforgeryHeaderName,
                        In = ParameterLocation.Header,
                        Required = true,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    });
                }

                // Issue #413: the delete's required confirmation header, and the register's two query parameters. The
                // endpoints read them from the request, so the generator cannot see them.
                if (operation.OperationId is { } deleteOperation && ConfirmedDeletes.Contains(deleteOperation))
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = LedgerHeaders.Confirm,
                        In = ParameterLocation.Header,
                        Required = true,
                        Schema = new OpenApiSchema
                        {
                            Type = JsonSchemaType.String,
                            Enum = [JsonValue.Create(LedgerHeaders.ConfirmDelete)!],
                        },
                    });
                }

                if (string.Equals(operation.OperationId, "Ledger_ListAccountTransactions", StringComparison.Ordinal))
                {
                    operation.Parameters ??= [];
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = "pageSize",
                        In = ParameterLocation.Query,
                        Schema = PageSizeSchema(),
                    });
                    operation.Parameters.Add(new OpenApiParameter
                    {
                        Name = "cursor",
                        In = ParameterLocation.Query,
                        Schema = CursorSchema(JsonSchemaType.String),
                    });
                }

                return Task.CompletedTask;
            });
        });

        return services;
    }

    /// <summary>Every code a problem body may carry (G2 "Problem bodies"), in <c>LedgerErrorCodes</c> order.</summary>
    private static readonly string[] ErrorCodes =
    [
        LedgerErrorCodes.BodyInvalid,
        LedgerErrorCodes.NameInvalid,
        LedgerErrorCodes.CurrencyInvalid,
        LedgerErrorCodes.AmountInvalid,
        LedgerErrorCodes.CurrencyMismatch,
        LedgerErrorCodes.OpeningDateInvalid,
        LedgerErrorCodes.OpeningPairInvalid,
        LedgerErrorCodes.CurrencyUnchanged,
        LedgerErrorCodes.AccountLimitReached,
        LedgerErrorCodes.CurrencyLocked,
        LedgerErrorCodes.OpeningDateTooFarAhead,
        LedgerErrorCodes.OpeningBalanceUnchanged,
        LedgerErrorCodes.AccountHasTransactions,
        LedgerErrorCodes.DirectionInvalid,
        LedgerErrorCodes.TransactionDateInvalid,
        LedgerErrorCodes.PayeeInvalid,
        LedgerErrorCodes.NoteInvalid,
        LedgerErrorCodes.ConfirmationRequired,
        LedgerErrorCodes.TransactionChanged,
        LedgerErrorCodes.TransactionUnchanged,
        LedgerErrorCodes.BalanceOutOfRange,
        LedgerErrorCodes.UndoExpired,
        LedgerErrorCodes.UndoExtensionLimit,
        LedgerErrorCodes.CursorInvalid,
        LedgerErrorCodes.PageSizeInvalid,
        LedgerErrorCodes.BalanceChanged,
        LedgerErrorCodes.BalanceUnchanged,
        LedgerErrorCodes.AdjustmentOutOfRange,
        LedgerErrorCodes.TransactionKindMismatch,
        LedgerErrorCodes.CategoryNameInvalid,
        LedgerErrorCodes.CategoryNameInUse,
        LedgerErrorCodes.CategoryLimitReached,
        LedgerErrorCodes.SubcategoryLimitReached,
        LedgerErrorCodes.CategoryUnchanged,
        LedgerErrorCodes.CategoryUnavailable,
        LedgerErrorCodes.StarterSetUnavailable,
        LedgerErrorCodes.LanguageInvalid,
        LedgerErrorCodes.DateRangeInvalid,
        LedgerErrorCodes.PayeeFilterInvalid,
    ];

    private static readonly HashSet<string> ConfirmedDeletes = new(StringComparer.Ordinal)
    {
        "Ledger_DeleteTransaction",
        "Ledger_DeleteCategory",
        "Ledger_DeleteSubcategory",
    };

    private static readonly HashSet<string> FavouriteOperations = new(StringComparer.Ordinal)
    {
        "Ledger_MarkCategoryFavourite",
        "Ledger_UnmarkCategoryFavourite",
        "Ledger_MarkSubcategoryFavourite",
        "Ledger_UnmarkSubcategoryFavourite",
    };

    private static readonly (string Schema, string Member)[] UuidRequestMembers =
    [
        ("CreateTransactionRequest", "categoryId"),
        ("CreateTransactionRequest", "subcategoryId"),
        ("EditTransactionRequest", "categoryId"),
        ("EditTransactionRequest", "subcategoryId"),
        ("SearchTransactionsRequest", "accountId"),
        ("SearchTransactionsRequest", "categoryId"),
        ("SearchTransactionsRequest", "subcategoryId"),
    ];

    /// <summary>The longest cursor (the register's <c>cursor</c> query parameter and the search body's member).</summary>
    private const int CursorMaxLength = 96;

    private static OpenApiSchema PageSizeSchema() => new()
    {
        Type = JsonSchemaType.Integer,
        Enum =
        [
            JsonValue.Create(TransactionPageSizes.Small)!,
            JsonValue.Create(TransactionPageSizes.Default)!,
            JsonValue.Create(TransactionPageSizes.Large)!,
        ],
        Default = JsonValue.Create(TransactionPageSizes.Default),
    };

    private static OpenApiSchema CursorSchema(JsonSchemaType type) => new()
    {
        Type = type,
        MaxLength = CursorMaxLength,
        Pattern = "^[A-Za-z0-9_-]+$",
    };

    private static readonly Dictionary<string, string> CreatedLocations = new(StringComparer.Ordinal)
    {
        ["Ledger_CreateAccount"] = "/api/ledger/accounts/{id}",
        ["Ledger_CreateTransaction"] = "/api/ledger/transactions/{id}",
        ["Ledger_CreateBalanceAdjustment"] = "/api/ledger/transactions/{id}",
        ["Ledger_CreateCategory"] = "/api/ledger/categories/{id}",

        // A sub-category has no by-id read: its Location is the parent category.
        ["Ledger_CreateSubcategory"] = "/api/ledger/categories/{id}",
    };

    private static readonly Dictionary<string, Type> RequestBodies = new(StringComparer.Ordinal)
    {
        ["Ledger_CreateAccount"] = typeof(CreateAccountRequest),
        ["Ledger_RenameAccount"] = typeof(RenameAccountRequest),
        ["Ledger_ChangeAccountCurrency"] = typeof(ChangeAccountCurrencyRequest),
        ["Ledger_CorrectOpeningBalance"] = typeof(CorrectOpeningBalanceRequest),
        ["Ledger_CreateTransaction"] = typeof(CreateTransactionRequest),
        ["Ledger_EditTransaction"] = typeof(EditTransactionRequest),
        ["Ledger_CreateBalanceAdjustment"] = typeof(CreateBalanceAdjustmentRequest),
        ["Ledger_EditBalanceAdjustment"] = typeof(EditBalanceAdjustmentRequest),
        ["Ledger_CreateCategory"] = typeof(CategoryNameRequest),
        ["Ledger_RenameCategory"] = typeof(CategoryNameRequest),
        ["Ledger_CreateSubcategory"] = typeof(CategoryNameRequest),
        ["Ledger_RenameSubcategory"] = typeof(CategoryNameRequest),
        ["Ledger_MoveSubcategory"] = typeof(MoveSubcategoryRequest),
        ["Ledger_AcceptStarterSet"] = typeof(AcceptStarterSetRequest),
        ["Ledger_SearchTransactions"] = typeof(SearchTransactionsRequest),
    };

    private static readonly string[] RequestsWithOpeningBalance =
        ["CreateAccountRequest", "ChangeAccountCurrencyRequest", "CorrectOpeningBalanceRequest"];

    private static readonly string[] RequestSchemas =
    [
        "CreateAccountRequest",
        "RenameAccountRequest",
        "ChangeAccountCurrencyRequest",
        "CorrectOpeningBalanceRequest",
        "CreateTransactionRequest",
        "EditTransactionRequest",
        "CreateBalanceAdjustmentRequest",
        "EditBalanceAdjustmentRequest",
        "CategoryNameRequest",
        "MoveSubcategoryRequest",
        "AcceptStarterSetRequest",
        "SearchTransactionsRequest",
    ];

    // Money members of CreateBalanceAdjustmentRequest that are rewritten to the MoneyDto reference.
    private static readonly string[] BalanceAdjustmentMoneyMembers = ["newBalance", "expectedBalance"];

    private static readonly string[] ResponseSchemasWithKind =["TransactionDto", "TransactionListItemDto", "TransactionSearchItemDto"];

    private static readonly (string Schema, string Member)[] DateMembers =
    [
        ("AccountDto", "openingDate"),
        ("CreateAccountRequest", "openingDate"),
        ("ChangeAccountCurrencyRequest", "openingDate"),
        ("CorrectOpeningBalanceRequest", "openingDate"),
        ("CreateTransactionRequest", "date"),
        ("EditTransactionRequest", "date"),
        ("EditBalanceAdjustmentRequest", "date"),
        ("TransactionDto", "date"),
        ("TransactionListItemDto", "date"),
        ("SearchTransactionsRequest", "from"),
        ("SearchTransactionsRequest", "to"),
        ("TransactionSearchItemDto", "date"),
    ];

    private static readonly string[] DirectionValues = [TransactionDirections.Income, TransactionDirections.Spending];

    private static readonly string[] ActorValues = [TransactionActors.You, TransactionActors.Member, TransactionActors.FormerMember];

    private static readonly string[] KindValues = [TransactionKinds.Ordinary, TransactionKinds.BalanceAdjustment];

    private static readonly string[] StarterLanguageValues =
        [StarterSetLanguages.English, StarterSetLanguages.German, StarterSetLanguages.French, StarterSetLanguages.Portuguese];

    private static readonly (string Schema, string Member, string[] Values)[] StringEnumMembers =
    [
        ("AcceptStarterSetRequest", "language", StarterLanguageValues),
        ("StarterSetLanguageDto", "language", StarterLanguageValues),
        ("CreateTransactionRequest", "direction", DirectionValues),
        ("EditTransactionRequest", "direction", DirectionValues),
        ("EditBalanceAdjustmentRequest", "direction", DirectionValues),
        ("TransactionDto", "kind", KindValues),
        ("TransactionListItemDto", "kind", KindValues),
        ("TransactionDto", "direction", DirectionValues),
        ("TransactionListItemDto", "direction", DirectionValues),
        ("TransactionDto", "createdBy", ActorValues),
        ("TransactionDto", "lastEditedBy", ActorValues),
        ("TransactionListItemDto", "createdBy", ActorValues),
        ("TransactionListItemDto", "lastEditedBy", ActorValues),
        ("TransactionSearchItemDto", "kind", KindValues),
        ("TransactionSearchItemDto", "direction", DirectionValues),
    ];

    private static readonly (string Schema, string Member, string Format)[] IntegerMembers =
    [
        ("TransactionDeletionDto", "undoRemainingMilliseconds", "int64"),
        ("TransactionDeletionDto", "extensionsLeft", "int32"),
        ("TransactionPageDto", "pageSize", "int32"),
        ("CategoryUsageDto", "used", "int32"),
        ("SubcategoryDto", "transactionCount", "int32"),
        ("CategoryDto", "transactionCount", "int32"),
        ("TransactionSearchPageDto", "total", "int32"),
        ("TransactionSearchPageDto", "pageSize", "int32"),
    ];

    private static void StripDescriptions(IOpenApiSchema schema)
    {
        switch (schema)
        {
            case OpenApiSchemaReference reference:
                reference.Description = null;
                break;
            case OpenApiSchema concrete:
                concrete.Description = null;
                if (concrete.Properties is { } properties)
                {
                    foreach (var property in properties.Values)
                    {
                        StripDescriptions(property);
                    }
                }

                if (concrete.OneOf is { } oneOf)
                {
                    foreach (var member in oneOf)
                    {
                        StripDescriptions(member);
                    }
                }

                if (concrete.Items is { } items)
                {
                    StripDescriptions(items);
                }

                break;
        }
    }

    private static OpenApiSchema? Schema(IDictionary<string, IOpenApiSchema> schemas, string name) =>
        schemas.TryGetValue(name, out var schema) ? schema as OpenApiSchema : null;

    private static OpenApiSchema? Property(OpenApiSchema owner, string name) =>
        owner.Properties is { } properties && properties.TryGetValue(name, out var property) ? property as OpenApiSchema : null;

    /// <summary>The feature key of the endpoint's first <c>Entitlement:</c> policy, or null when it has none.</summary>
    private static string? FeatureOf(IEnumerable<object> metadata)
    {
        foreach (var item in metadata)
        {
            if (item is IAuthorizeData { Policy: { } policy }
                && policy.StartsWith(EntitlementPolicies.Prefix, StringComparison.Ordinal))
            {
                return policy[EntitlementPolicies.Prefix.Length..];
            }
        }

        return null;
    }
}
