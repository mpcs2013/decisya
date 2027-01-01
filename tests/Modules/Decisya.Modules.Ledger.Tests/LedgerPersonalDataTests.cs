using System.Reflection;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Observability;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G2 R-413-16 and NFR-99 (G3 M413-04): a payee name and a note are personal data. They carry
/// <c>[Sensitive]</c> on the entity (<c>Payee.Name</c>, <c>LedgerTransaction.Note</c>) and on every request and DTO member
/// named <c>Payee</c> or <c>Note</c>, so the log processor masks them; and the module's compiled log messages take no string
/// but the three bounded fields <c>operation</c>, <c>result</c> and <c>reason</c>, no <c>long</c> (an amount), and no exception
/// (a parser message can echo the body). The whole-repository log rule (<c>PersonalDataLogRuleTests</c>) covers the module's
/// call sites. No database, no host.
/// </summary>
[Trait("Category", "Architecture")]
public sealed class LedgerPersonalDataTests
{
    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] BoundedStrings = ["operation", "result", "reason"];

    private static readonly Type[] LoggerAndId = [typeof(ILogger), typeof(Guid)];

    private static bool IsSensitive(PropertyInfo property) => property.GetCustomAttribute<SensitiveAttribute>() is not null;

    [Fact]
    public void Payee_Name_and_LedgerTransaction_Note_are_Sensitive()
    {
        IsSensitive(typeof(Payee).GetProperty(nameof(Payee.Name))!).Should().BeTrue();
        IsSensitive(typeof(LedgerTransaction).GetProperty(nameof(LedgerTransaction.Note))!).Should().BeTrue();
    }

    [Theory]
    [InlineData(typeof(CreateTransactionRequest), "Payee")]
    [InlineData(typeof(CreateTransactionRequest), "Note")]
    [InlineData(typeof(EditTransactionRequest), "Payee")]
    [InlineData(typeof(EditTransactionRequest), "Note")]
    [InlineData(typeof(TransactionDto), "Payee")]
    [InlineData(typeof(TransactionDto), "Note")]
    [InlineData(typeof(TransactionListItemDto), "Payee")]
    [InlineData(typeof(TransactionListItemDto), "Note")]
    public void Every_request_and_DTO_payee_and_note_member_is_Sensitive(Type type, string member)
    {
        var property = type.GetProperty(member);

        property.Should().NotBeNull($"{type.Name} has a {member} member");
        IsSensitive(property!).Should().BeTrue($"{type.Name}.{member} carries personal data");
    }

    // Issue #460, R-460-13 (NFR-104): a category or sub-category name is personal data wherever it travels.
    [Theory]
    [InlineData(typeof(Category), "Name")]
    [InlineData(typeof(Category), "NameKey")]
    [InlineData(typeof(Subcategory), "Name")]
    [InlineData(typeof(Subcategory), "NameKey")]
    [InlineData(typeof(CategoryNameRequest), "Name")]
    [InlineData(typeof(CategoryDto), "Name")]
    [InlineData(typeof(SubcategoryDto), "Name")]
    // Issue #462, R-462-9: the starter names become category names once accepted.
    [InlineData(typeof(StarterCategoryDto), "Name")]
    [InlineData(typeof(StarterCategoryDto), "Subcategories")]
    public void Every_category_and_subcategory_name_member_is_Sensitive(Type type, string member)
    {
        var property = type.GetProperty(member, AllDeclared);

        property.Should().NotBeNull($"{type.Name} has a {member} member");
        IsSensitive(property!).Should().BeTrue($"{type.Name}.{member} carries personal data");
    }

    [Fact]
    public void No_contract_member_named_payee_or_note_is_left_unmarked()
    {
        var unmarked = typeof(LedgerErrorCodes).Assembly.GetExportedTypes()
            .SelectMany(t => t.GetProperties().Select(p => (Type: t, Property: p)))
            .Where(m => m.Property.Name is "Payee" or "Note" or "PayeeName")
            .Where(m => !IsSensitive(m.Property))
            .Select(m => $"{m.Type.Name}.{m.Property.Name}");

        unmarked.Should().BeEmpty();
    }

    // ---- issue #462, R-462-9: no language reaches a log or a telemetry member ----

    [Theory]
    [InlineData("Decisya.Modules.Ledger.Application.LedgerLog")]
    [InlineData("Decisya.Modules.Ledger.Application.LedgerTelemetry")]
    public void No_LedgerLog_or_LedgerTelemetry_member_takes_a_starter_set_language(string typeName)
    {
        var type = typeof(LedgerModule).Assembly.GetType(typeName, throwOnError: true)!;
        var parameters = type.GetMethods(AllDeclared).SelectMany(m => m.GetParameters()).ToList();

        parameters.Should().NotBeEmpty();
        parameters.Should().NotContain(p => (Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType) == typeof(StarterSetLanguage));
        parameters.Should().NotContain(p => p.Name!.Contains("language", StringComparison.OrdinalIgnoreCase));
    }

    // ---- issue #463, R-463-10: whose mark it is reaches no log or telemetry member ----

    [Theory]
    [InlineData("Decisya.Modules.Ledger.Application.LedgerLog")]
    [InlineData("Decisya.Modules.Ledger.Application.LedgerTelemetry")]
    public void No_LedgerLog_or_LedgerTelemetry_member_takes_a_person_id(string typeName)
    {
        var type = typeof(LedgerModule).Assembly.GetType(typeName, throwOnError: true)!;
        var parameters = type.GetMethods(AllDeclared).SelectMany(m => m.GetParameters()).ToList();

        parameters.Should().NotBeEmpty();
        parameters.Should().NotContain(p => (Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType) == typeof(PersonId));
    }

    // ---- issue #477, R-477-6 (NFR-107): the payee filter and its key are personal data, and no filter reaches a log ----

    [Theory]
    [InlineData(typeof(Payee), "SearchKey")]
    [InlineData(typeof(PayeeSearchText), "Key")]
    [InlineData(typeof(SearchTransactionsRequest), "Payee")]
    [InlineData(typeof(TransactionSearchItemDto), "Payee")]
    public void The_payee_search_members_are_Sensitive(Type type, string member)
    {
        var property = type.GetProperty(member, AllDeclared);

        property.Should().NotBeNull($"{type.Name} has a {member} member");
        IsSensitive(property!).Should().BeTrue($"{type.Name}.{member} carries personal data");
    }

    // #478, M478-02 (d): the folded key never leaves the server.
    [Fact]
    public void No_contract_type_carries_the_payee_search_key()
    {
        var members = typeof(LedgerErrorCodes).Assembly.GetExportedTypes()
            .SelectMany(t => t.GetProperties())
            .Select(p => p.Name)
            .ToList();

        members.Should().Contain("Payee").And.NotContain("SearchKey");
    }

    [Theory]
    [InlineData("Decisya.Modules.Ledger.Application.LedgerLog")]
    [InlineData("Decisya.Modules.Ledger.Application.LedgerTelemetry")]
    public void No_LedgerLog_or_LedgerTelemetry_member_takes_a_search_or_one_of_its_values(string typeName)
    {
        var type = typeof(LedgerModule).Assembly.GetType(typeName, throwOnError: true)!;
        var parameters = type.GetMethods(AllDeclared).SelectMany(m => m.GetParameters()).ToList();
        string[] forbidden = ["TransactionSearch", "SearchTransactionsRequest", "PayeeSearchText", "TransactionCursor", "LocalDate"];

        parameters.Should().NotBeEmpty();
        parameters.Should().NotContain(p => forbidden.Contains((Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType).Name));
        // "accountId" is an opaque id and stays; a result count is named "count" or ends with "Count".
        parameters.Should().NotContain(p => p.Name == "count" || p.Name!.EndsWith("Count", StringComparison.Ordinal));
    }

    // ---- the compiled log messages ----

    [Fact]
    public void LedgerLog_methods_take_no_string_but_operation_result_and_reason_and_no_amount_or_exception()
    {
        var logType = typeof(LedgerModule).Assembly.GetType("Decisya.Modules.Ledger.Application.LedgerLog", throwOnError: true)!;
        var methods = logType.GetMethods(AllDeclared)
            .Where(m => m.GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>() is null)
            .Where(m => !m.IsSpecialName)
            .ToList();

        methods.Select(m => m.Name).Should().Contain(["Succeeded", "TransactionSucceeded", "Refused", "WriteForbidden"]);

        foreach (var method in methods)
        {
            foreach (var parameter in method.GetParameters())
            {
                var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;

                if (type == typeof(string))
                {
                    BoundedStrings.Should().Contain(parameter.Name!,$"{method.Name}: a string parameter is one of the bounded fields");
                }
                else
                {
                    LoggerAndId.Should().Contain(type, $"{method.Name}.{parameter.Name}: only the logger and an opaque id");
                }
            }
        }
    }

    [Fact]
    public void LedgerLog_has_no_parameter_for_a_payee_a_note_an_amount_a_name_or_a_person()
    {
        var logType = typeof(LedgerModule).Assembly.GetType("Decisya.Modules.Ledger.Application.LedgerLog", throwOnError: true)!;
        var names = logType.GetMethods(AllDeclared).SelectMany(m => m.GetParameters().Select(p => p.Name ?? string.Empty)).ToList();

        names.Should().NotBeEmpty();
        foreach (var forbidden in new[] { "payee", "note", "amount", "balance", "name", "person", "user", "email", "exception", "message", "date" })
        {
            names.Should().NotContain(n => n.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
        }
    }
}
