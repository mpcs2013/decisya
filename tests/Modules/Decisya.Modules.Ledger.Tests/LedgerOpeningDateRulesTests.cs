using System.Reflection;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G2 "Architecture-test rules to add" R-393-3, R-393-4 (module half), R-393-6, R-393-7 and R-393-8, and G3
/// M393-05 (c) and (d): the server decides today through the injected clock in the application layer only, the request
/// carries no clock, zone or limit member, the public surface is the one G2 lists, the new handlers are scoped and the
/// limit is a singleton that depends on nothing scoped, and the new domain types hold no wall-clock or floating-point type.
/// The source-scan halves (<c>InUtc(</c> once, the setting key in one file) are in <c>Decisya.ArchitectureTests</c>.
/// </summary>
[Trait("Category", "Architecture")]
public sealed class LedgerOpeningDateRulesTests
{
    private static readonly Assembly ModuleAssembly = typeof(LedgerModule).Assembly;
    private static readonly Assembly ContractsAssembly = typeof(LedgerErrorCodes).Assembly;

    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // ---- R-393-3: the server decides today ----

    [Fact]
    public void IClock_is_taken_by_application_types_only_never_by_the_domain_or_an_endpoint()
    {
        var holders = ModuleAssembly.GetTypes()
            .Where(t => t.GetConstructors(AllDeclared).Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(IClock)))
                || t.GetFields(AllDeclared).Any(f => f.FieldType == typeof(IClock))
                || t.GetProperties(AllDeclared).Any(p => p.PropertyType == typeof(IClock)))
            .ToList();

        holders.Should().NotBeEmpty("the handlers and queries read the clock");
        holders.Should().OnlyContain(
            t => t.Namespace == "Decisya.Modules.Ledger.Application",
            "a clock in the domain or an endpoint would let a second 'today' appear");
        holders.Select(t => t.Name).Should().Contain(
            [nameof(CreateAccountHandler), nameof(CorrectOpeningBalanceHandler), nameof(ChangeAccountCurrencyHandler), nameof(AccountQueries)]);
    }

    [Fact]
    public void No_ledger_type_depends_on_a_time_zone_or_the_system_clock()
    {
        var result = Types.InAssembly(ModuleAssembly)
            .Should()
            .NotHaveDependencyOnAny(
                "NodaTime.DateTimeZone",
                "NodaTime.DateTimeZoneProviders",
                "NodaTime.IDateTimeZoneProvider",
                "NodaTime.SystemClock",
                "System.TimeZoneInfo")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(string.Join("; ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void The_domain_and_the_endpoints_hold_no_clock_type_at_all()
    {
        var result = Types.InAssembly(ModuleAssembly)
            .That().ResideInNamespace("Decisya.Modules.Ledger.Domain")
            .Or().ResideInNamespace("Decisya.Modules.Ledger.Endpoints")
            .ShouldNot().HaveDependencyOnAny("NodaTime.IClock", "System.DateTime", "System.DateTimeOffset", "System.TimeProvider")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(string.Join("; ", result.FailingTypeNames ?? []));
    }

    // ---- R-393-4: the setting is the Api's ----

    [Fact]
    public void No_request_type_has_a_member_named_for_today_a_clock_a_zone_or_the_limit()
    {
        var requests = ContractsAssembly.GetExportedTypes().Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal)).ToList();
        requests.Should().HaveCount(12, "create, rename, currency change and correction, plus the transaction add and edit (issue #413), the set-balance create and adjustment edit (issue #394), the category name and sub-category move (issue #460), the starter set accept (issue #462) and the transaction search (issue #477)");

        var names = requests.SelectMany(t => t.GetProperties().Select(p => p.Name)).ToList();
        names.Should().NotBeEmpty();
        // #463 (R-463-5): no request names a favourite or a person either.
        foreach (var forbidden in new[] { "today", "clock", "zone", "maxdays", "limit", "favourite", "personid" })
        {
            names.Should().NotContain(n => n.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
        }
    }

    [Fact]
    public void The_module_reads_no_configuration_options_or_environment_for_the_limit()
    {
        var result = Types.InAssembly(ModuleAssembly)
            .That().ResideInNamespace("Decisya.Modules.Ledger.Domain")
            .Or().ResideInNamespace("Decisya.Modules.Ledger.Application")
            .Or().ResideInNamespace("Decisya.Modules.Ledger.Endpoints")
            .ShouldNot().HaveDependencyOnAny("Microsoft.Extensions.Configuration", "Microsoft.Extensions.Options")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(string.Join("; ", result.FailingTypeNames ?? []));
    }

    // ---- R-393-6: the public surface ----

    [Fact]
    public void The_exported_types_of_the_module_are_still_exactly_three()
    {
        // EF generates migration classes as public, so the migrations namespace is not part of the surface; a new
        // public type anywhere else still fails this test.
        ModuleAssembly.GetExportedTypes()
            .Where(t => t.Namespace != "Decisya.Modules.Ledger.Infrastructure.Migrations")
            .Select(t => t.Name)
            .Should().BeEquivalentTo(nameof(LedgerModule), "LedgerDbContext", "LedgerDbContextOptions");
    }

    [Fact]
    public void The_public_members_of_LedgerModule_are_exactly_the_ones_G2_lists()
    {
        var members = typeof(LedgerModule).GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .ToList();

        members.Should().BeEquivalentTo(
            "TelemetryName", "Schema", "DatabaseRole", "OwnerPolicy", "AccountsTable", "TransactionsTable", "PayeesTable",
            "CategoriesTable", "SubcategoriesTable", "CategoryBooksTable", "CategoryFavouritesTable",
            "UndoMaxExtensionsDefault", "UndoMaxExtensionsMin", "UndoMaxExtensionsMax",
            "OpeningDateMaxDaysAheadDefault", "OpeningDateMaxDaysAheadMin", "OpeningDateMaxDaysAheadMax",
            "AddLedgerModule", "MapLedgerEndpoints");

        var add = typeof(LedgerModule).GetMethod(nameof(LedgerModule.AddLedgerModule))!;
        add.GetParameters().Select(p => p.ParameterType).Should().Equal(
            typeof(IServiceCollection), typeof(string), typeof(Func<IServiceProvider, int>), typeof(Func<IServiceProvider, int>));
    }

    [Fact]
    public void The_contracts_export_the_341_types_plus_the_correction_transaction_set_balance_category_starter_set_and_search_types_and_thirty_nine_codes()
    {
        ContractsAssembly.GetExportedTypes().Select(t => t.Name).Should().BeEquivalentTo(
            "AccountDto", "AccountListResponse", "AccountUsageDto", "ChangeAccountCurrencyRequest", "CorrectOpeningBalanceRequest",
            "CreateAccountRequest", "LedgerErrorCodes", "MoneyDto", "RenameAccountRequest",
            "CreateTransactionRequest", "EditTransactionRequest", "TransactionDto", "TransactionDeletionDto",
            "TransactionListItemDto", "TransactionPageDto", "TransactionDirections", "TransactionActors",
            "TransactionPageSizes", "LedgerHeaders",
            "BalanceAdjustmentDto", "CreateBalanceAdjustmentRequest", "EditBalanceAdjustmentRequest", "TransactionKinds",
            "CategoryDto", "CategoryListResponse", "CategoryNameRequest", "CategoryUsageDto", "MoveSubcategoryRequest", "SubcategoryDto",
            "AcceptStarterSetRequest", "StarterSetLanguages", "StarterSetLanguageDto", "StarterCategoryDto",
            "SearchTransactionsRequest", "TransactionSearchPageDto", "TransactionSearchItemDto");

        typeof(LedgerErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .Should().HaveCount(39).And.OnlyHaveUniqueItems();

        // R-477-4: the members, in order; a line carries no note, actor, version or balance (M477-02 (d)).
        typeof(SearchTransactionsRequest).GetConstructors().Single().GetParameters().Select(p => p.Name).Should().Equal(
            "AccountId", "Payee", "CategoryId", "SubcategoryId", "Uncategorised", "From", "To", "PageSize", "Cursor");
        typeof(TransactionSearchPageDto).GetConstructors().Single().GetParameters().Select(p => p.Name).Should().Equal(
            "Items", "Count", "PageSize", "NextCursor");
        typeof(TransactionSearchItemDto).GetConstructors().Single().GetParameters().Select(p => p.Name).Should().Equal(
            "Id", "AccountId", "Date", "Direction", "Kind", "Amount", "Payee", "CategoryId", "SubcategoryId");
        foreach (var filter in new[] { "AccountId", "Payee", "CategoryId", "SubcategoryId", "From", "To", "Cursor" })
        {
            typeof(SearchTransactionsRequest).GetProperty(filter)!
                .GetCustomAttribute<Decisya.SharedKernel.Observability.SensitiveAttribute>()
                .Should().NotBeNull($"the filter {filter} is personal data (NFR-107)");
        }

        // R-462-4: the closed language set and the list answer's members.
        typeof(StarterSetLanguages).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .Should().BeEquivalentTo("en", "de", "fr", "pt");
        typeof(CategoryListResponse).GetConstructors().Single().GetParameters().Select(p => p.Name)
            .Should().Equal("Categories", "Usage", "StarterSet");

        // R-463-5: each entry DTO ends with the caller's own flag.
        typeof(SubcategoryDto).GetConstructors().Single().GetParameters().Select(p => p.Name)
            .Should().Equal("Id", "CategoryId", "Name", "TransactionCount", "Favourite");
        typeof(CategoryDto).GetConstructors().Single().GetParameters().Select(p => p.Name)
            .Should().Equal("Id", "Name", "TransactionCount", "Subcategories", "SubcategoryUsage", "Favourite");
        typeof(CategoryDto).GetProperty(nameof(CategoryDto.Favourite))!.PropertyType.Should().Be<bool>();
        typeof(SubcategoryDto).GetProperty(nameof(SubcategoryDto.Favourite))!.PropertyType.Should().Be<bool>();
    }

    [Fact]
    public void AccountDto_ends_with_the_day_count_and_the_correction_request_restates_both_members_with_no_default()
    {
        typeof(AccountDto).GetConstructors().Single().GetParameters().Select(p => p.Name).Should().Equal(
            "Id", "Name", "Currency", "OpeningBalance", "OpeningDate", "Balance", "CurrencyLocked", "OpeningDateDaysAhead");
        typeof(AccountDto).GetProperty(nameof(AccountDto.OpeningDateDaysAhead))!.PropertyType.Should().Be<int?>();

        var correction = typeof(CorrectOpeningBalanceRequest).GetConstructors().Single().GetParameters();
        correction.Select(p => p.Name).Should().Equal("OpeningBalance", "OpeningDate");
        correction.Should().OnlyContain(p => !p.HasDefaultValue, "both members must be present (null allowed), so a correction always restates the pair");
    }

    // ---- R-393-7: dependency injection ----

    [Fact]
    public void The_two_new_handlers_are_scoped_and_the_limit_is_a_singleton_built_by_a_factory()
    {
        var services = new ServiceCollection();
        services.AddLedgerModule("Host=model-only.invalid;Database=ledger-tests;Username=x;Password=x", _ => 30, _ => LedgerModule.UndoMaxExtensionsDefault);

        services.Single(d => d.ServiceType == typeof(CorrectOpeningBalanceHandler)).Lifetime.Should().Be(ServiceLifetime.Scoped);
        services.Single(d => d.ServiceType == typeof(DeleteAccountHandler)).Lifetime.Should().Be(ServiceLifetime.Scoped);
        services.Single(d => d.ServiceType == typeof(ChangeAccountCurrencyHandler)).Lifetime.Should().Be(ServiceLifetime.Scoped);

        var limit = services.Single(d => d.ServiceType == typeof(OpeningDateLimit));
        limit.Lifetime.Should().Be(ServiceLifetime.Singleton);
        limit.ImplementationFactory.Should().NotBeNull("the value comes from the host, through the factory");
    }

    [Fact]
    public void The_limit_resolves_from_the_root_with_scope_validation_on_and_holds_the_hosts_value()
    {
        var services = new ServiceCollection();
        services.AddLedgerModule("Host=model-only.invalid;Database=ledger-tests;Username=x;Password=x", _ => 30, _ => LedgerModule.UndoMaxExtensionsDefault);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        provider.GetRequiredService<OpeningDateLimit>().MaxDaysAhead.Should().Be(30);
        provider.GetRequiredService<OpeningDateLimit>().Should().BeSameAs(provider.GetRequiredService<OpeningDateLimit>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(367)]
    public void A_host_value_outside_the_bounds_fails_at_first_resolution_rather_than_running_on_a_default(int days)
    {
        var services = new ServiceCollection();
        services.AddLedgerModule("Host=model-only.invalid;Database=ledger-tests;Username=x;Password=x", _ => days, _ => LedgerModule.UndoMaxExtensionsDefault);
        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<OpeningDateLimit>();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    // ---- R-393-8: domain types ----

    [Theory]
    [InlineData(typeof(OpeningDateLimit))]
    [InlineData(typeof(Account))]
    // R-413-14: the types the transactions issue adds.
    [InlineData(typeof(LedgerTransaction))]
    [InlineData(typeof(Payee))]
    [InlineData(typeof(PayeeName))]
    [InlineData(typeof(TransactionNote))]
    [InlineData(typeof(TransactionLimits))]
    [InlineData(typeof(UndoExtensionLimit))]
    [InlineData(typeof(TransactionCursor))]
    [InlineData(typeof(BalancePath))]
    [InlineData(typeof(BalanceImpact))]
    // Issue #394: the kind the set-balance issue adds.
    [InlineData(typeof(TransactionKind))]
    public void The_domain_types_hold_no_DateTime_DateTimeOffset_TimeZoneInfo_double_or_float(Type domainType)
    {
        Type[] banned = [typeof(DateTime), typeof(DateTimeOffset), typeof(TimeZoneInfo), typeof(double), typeof(float)];

        var used = domainType.GetFields(AllDeclared).Select(f => f.FieldType)
            .Concat(domainType.GetProperties(AllDeclared).Select(p => p.PropertyType))
            .Concat(domainType.GetMethods(AllDeclared).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)))
            .Concat(domainType.GetConstructors(AllDeclared).SelectMany(c => c.GetParameters().Select(p => p.ParameterType)))
            .Select(t => Nullable.GetUnderlyingType(t) ?? t)
            .ToList();

        used.Should().NotBeEmpty();
        used.Should().NotContain(t => banned.Contains(t), $"{domainType.Name} keeps instants and dates in NodaTime and amounts in minor units");
    }
}
