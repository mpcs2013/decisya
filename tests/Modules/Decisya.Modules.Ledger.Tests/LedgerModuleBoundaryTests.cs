using System.Reflection;
using NetArchTest.Rules;

namespace Decisya.Modules.Ledger.Tests;

[Trait("Category", "Architecture")]
public class LedgerModuleBoundaryTests
{
    private static readonly Assembly ModuleAssembly = typeof(LedgerModule).Assembly;

    [Fact]
    public void The_Ledger_module_references_no_other_modules_implementation()
    {
        var otherModules = ModuleAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(n => n.StartsWith("Decisya.Modules.", StringComparison.Ordinal))
            .Where(n => !n.EndsWith(".Contracts", StringComparison.Ordinal))
            .Where(n => n != ModuleAssembly.GetName().Name);

        otherModules.Should().BeEmpty();
    }

    [Fact]
    public void The_Ledger_module_and_its_contracts_reference_no_vendor_AI_SDK()
    {
        string[] vendorPrefixes = ["Anthropic", "OpenAI", "Azure.AI", "Google.Cloud.AIPlatform", "Google.GenAI", "Mistral", "Cohere", "LLamaSharp"];
        var contractsAssembly = typeof(Decisya.Modules.Ledger.Contracts.LedgerErrorCodes).Assembly;

        var referenced = ModuleAssembly.GetReferencedAssemblies()
            .Concat(contractsAssembly.GetReferencedAssemblies())
            .Select(a => a.Name ?? string.Empty)
            .Where(n => vendorPrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)));

        referenced.Should().BeEmpty();
    }

    /// <summary>Issue #413, G2 R-413-8 (Q-3 C): no background job, no hosted service and no cross-tenant attribute anywhere in the module.</summary>
    [Fact]
    public void No_Ledger_type_is_a_hosted_service_a_background_service_or_carries_AllowCrossTenant()
    {
        var types = ModuleAssembly.GetTypes();
        types.Should().NotBeEmpty();

        types.Where(t => t.GetInterfaces().Any(i => i.Name == "IHostedService")).Select(t => t.FullName).Should().BeEmpty();

        static IEnumerable<Type> Bases(Type type)
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                yield return current;
            }
        }

        types.Where(t => Bases(t).Any(b => b.Name == "BackgroundService")).Select(t => t.FullName).Should().BeEmpty();
        types.Where(t => t.CustomAttributes.Any(a => a.AttributeType.Name.StartsWith("AllowCrossTenant", StringComparison.Ordinal)))
            .Select(t => t.FullName).Should().BeEmpty();
        types.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.CustomAttributes.Any(a => a.AttributeType.Name.StartsWith("AllowCrossTenant", StringComparison.Ordinal)))
            .Select(m => $"{m.DeclaringType?.FullName}.{m.Name}").Should().BeEmpty();
    }

    /// <summary>Issue #413, G2 R-413-13: no transaction request carries an identity, tenant, actor or category member; the amount is a <c>MoneyDto</c>.</summary>
    [Fact]
    public void The_transaction_requests_carry_no_identity_actor_or_category_member_and_their_amount_is_a_MoneyDto()
    {
        string[] forbidden =
            ["id", "tenantid", "createdby", "lasteditedby", "creator", "editor", "personid", "userid", "email", "category",
             "extensions", "maxextensions", "undountil", "amountminor", "currency"];

        foreach (var request in new[]
        {
            typeof(Decisya.Modules.Ledger.Contracts.CreateTransactionRequest),
            typeof(Decisya.Modules.Ledger.Contracts.EditTransactionRequest),
        })
        {
            var names = request.GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();
            names.Should().NotContain(forbidden, request.Name);

            var amount = request.GetProperty("Amount");
            amount.Should().NotBeNull(request.Name);
            amount!.PropertyType.Should().Be<Decisya.Modules.Ledger.Contracts.MoneyDto>();
        }
    }

    /// <summary>
    /// Issue #460, G2 R-460-14: no request names an identity, a plan or a count, and only the two transaction writes carry the
    /// choice. The sub-category move also has a <c>CategoryId</c>, its target (G2 "Contracts"). Since issue #477 the
    /// transaction search, a read that writes nothing, carries both ids as filters.
    /// </summary>
    [Fact]
    public void No_request_carries_an_identity_a_limit_or_a_count_and_only_the_transaction_writes_and_the_search_filter_carry_the_category_ids()
    {
        string[] forbidden = ["id", "tenantid", "personid", "userid", "favourite", "limit", "transactioncount", "category"];
        var requests = typeof(Decisya.Modules.Ledger.Contracts.LedgerErrorCodes).Assembly.GetExportedTypes()
            .Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal))
            .ToList();

        requests.Should().HaveCountGreaterThanOrEqualTo(10);
        foreach (var request in requests)
        {
            request.GetProperties().Select(p => p.Name.ToLowerInvariant()).Should().NotContain(forbidden, request.Name);
        }

        requests.Where(r => r.GetProperty("CategoryId") is not null).Select(r => r.Name)
            .Should().BeEquivalentTo("CreateTransactionRequest", "EditTransactionRequest", "MoveSubcategoryRequest", "SearchTransactionsRequest");
        requests.Where(r => r.GetProperty("SubcategoryId") is not null).Select(r => r.Name)
            .Should().BeEquivalentTo("CreateTransactionRequest", "EditTransactionRequest", "SearchTransactionsRequest");
    }

    /// <summary>Issue #462, R-462-6: an accept carries the language and nothing else, so no name or space can ride along.</summary>
    [Fact]
    public void The_starter_set_accept_request_has_exactly_one_member_the_language()
    {
        var properties = typeof(Decisya.Modules.Ledger.Contracts.AcceptStarterSetRequest)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        properties.Should().ContainSingle().Which.Name.Should().Be("Language");
        properties[0].PropertyType.Should().Be<string>();
    }

    [Fact]
    public void The_Ledger_module_never_reads_the_system_clock_directly()
    {
        var result = Types.InAssembly(ModuleAssembly)
            .Should()
            .NotHaveDependencyOn("NodaTime.SystemClock")
            .GetResult();

        result.IsSuccessful.Should().BeTrue();
    }
}
