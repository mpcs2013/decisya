using System.Reflection;
using Decisya.Modules.Ledger.Contracts;
using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G2 R-394-2, R-394-3 and R-394-10 (G3 M394-03 (a), M394-05): the contracts of the stored kind. No request type has a
/// <c>kind</c>-like, <c>payeeId</c>-like or computed member, so no client request can set or change the kind or the amount of an adjustment;
/// the ordinary requests keep a required, non-nullable payee; the two adjustment requests have exactly the members the design lists
/// (no payee, no note); the wire kinds are exactly two; the response payee and note are nullable and <c>[Sensitive]</c>. The two
/// custom rules (the forbidden member names and the non-nullable payee) each have a red and a green fixture, proven over in-memory
/// record types, so a rule that stopped looking would fail here. No database, no host.
/// </summary>
[Trait("Category", "Architecture")]
public sealed class LedgerKindContractRuleTests
{
    private static readonly string[] KindLikeNames = ["kind", "type", "payeeid", "balance", "difference"];

    // The R-413-13 list: no identity, tenant, actor or category member, no money member but a MoneyDto (it covers the two new requests too).
    private static readonly string[] IdentityNames =
        ["id", "tenantid", "createdby", "lasteditedby", "creator", "editor", "personid", "userid", "email", "category",
         "extensions", "maxextensions", "undountil", "amountminor", "currency"];

    private static readonly Type[] AllRequests =
    [
        typeof(CreateAccountRequest), typeof(RenameAccountRequest), typeof(ChangeAccountCurrencyRequest), typeof(CorrectOpeningBalanceRequest),
        typeof(CreateTransactionRequest), typeof(EditTransactionRequest), typeof(CreateBalanceAdjustmentRequest), typeof(EditBalanceAdjustmentRequest),
        typeof(CategoryNameRequest), typeof(MoveSubcategoryRequest), typeof(AcceptStarterSetRequest),
        typeof(SearchTransactionsRequest),
    ];

    // ---- the rule: a request names none of the forbidden members ----

    private static IReadOnlyList<string> ForbiddenMembers(IEnumerable<Type> requests, IReadOnlyCollection<string> forbidden) =>
        [.. requests.SelectMany(
            t => t.GetProperties()
                .Where(p => forbidden.Contains(p.Name, StringComparer.OrdinalIgnoreCase))
                .Select(p => $"{t.Name}.{p.Name}"))];

    // ---- the rule: a request's payee is a required string ----

    private static IReadOnlyList<string> NullablePayees(IEnumerable<Type> requests)
    {
        var context = new NullabilityInfoContext();
        return
        [
            .. requests.SelectMany(
                t => t.GetProperties()
                    .Where(p => p.Name == "Payee" && context.Create(p).ReadState != NullabilityState.NotNull)
                    .Select(p => $"{t.Name}.{p.Name}")),
        ];
    }

    // ---- fixtures (never exported, never serialized) ----

    private sealed record RedKind(string Kind);

    private sealed record RedType(string Type);

    private sealed record RedPayeeId(string PayeeId);

    private sealed record RedBalance(MoneyDto Balance);

    private sealed record RedDifference(MoneyDto Difference);

    private sealed record GreenBalances(MoneyDto NewBalance, MoneyDto ExpectedBalance);

    private sealed record RedNullablePayee(string AccountId, string? Payee);

    private sealed record GreenRequiredPayee(string AccountId, string Payee);

    // ---- R-394-2: the real contracts ----

    [Fact]
    public void The_contracts_hold_exactly_the_twelve_request_types_and_no_other_type_named_request()
    {
        typeof(LedgerErrorCodes).Assembly.GetExportedTypes()
            .Where(t => t.Name.EndsWith("Request", StringComparison.Ordinal))
            .Select(t => t.Name)
            .Should().BeEquivalentTo(AllRequests.Select(t => t.Name), "a new request type must be added to this rule's list on purpose");
    }

    [Fact]
    public void No_ledger_request_has_a_kind_type_payee_id_balance_or_difference_member()
    {
        ForbiddenMembers(AllRequests, KindLikeNames).Should().BeEmpty(
            "the kind, a payee id and a computed difference are never in a request: only the server decides them (A17, M394-02 (c))");
    }

    [Fact]
    public void The_two_adjustment_requests_are_covered_by_the_identity_actor_and_category_list_of_the_transaction_requests()
    {
        Type[] transactionRequests =
        [
            typeof(CreateTransactionRequest), typeof(EditTransactionRequest),
            typeof(CreateBalanceAdjustmentRequest), typeof(EditBalanceAdjustmentRequest),
        ];

        ForbiddenMembers(transactionRequests, IdentityNames).Should().BeEmpty();
        foreach (var request in new[] { typeof(CreateBalanceAdjustmentRequest), typeof(EditBalanceAdjustmentRequest) })
        {
            request.GetProperties().Select(p => p.Name).Should().NotContain(["Payee", "Note", "PayeeId", "Kind"], $"{request.Name}: an adjustment has no payee and no note");
        }
    }

    [Fact]
    public void The_fixtures_of_the_two_rules_are_ordinary_records_that_can_be_built()
    {
        object[] instances =
        [
            new RedKind("k"), new RedType("t"), new RedPayeeId("p"), new RedBalance(new MoneyDto(1, "EUR")),
            new RedDifference(new MoneyDto(1, "EUR")), new GreenBalances(new MoneyDto(1, "EUR"), new MoneyDto(1, "EUR")),
            new RedNullablePayee("a", null), new GreenRequiredPayee("a", "p"),
        ];

        instances.Should().HaveCount(8);
    }

    [Fact]
    public void The_set_balance_request_has_exactly_the_new_and_the_expected_balance_both_money()
    {
        var properties = typeof(CreateBalanceAdjustmentRequest).GetProperties();

        properties.Select(p => p.Name).Should().BeEquivalentTo("NewBalance", "ExpectedBalance");
        properties.Should().OnlyContain(p => p.PropertyType == typeof(MoneyDto));
    }

    [Fact]
    public void The_adjustment_edit_request_has_exactly_version_account_date_direction_and_amount_and_no_payee_or_note()
    {
        var properties = typeof(EditBalanceAdjustmentRequest).GetProperties();

        properties.Select(p => p.Name).Should().BeEquivalentTo("Version", "AccountId", "Date", "Direction", "Amount");
        properties.Single(p => p.Name == "Amount").PropertyType.Should().Be<MoneyDto>();
        properties.Where(p => p.Name != "Amount").Should().OnlyContain(p => p.PropertyType == typeof(string));
    }

    [Fact]
    public void The_ordinary_transaction_requests_keep_a_required_non_nullable_payee()
    {
        // Marco (A16): "Keep the required-payee rule for ordinary transactions": the request schemas are not loosened.
        NullablePayees([typeof(CreateTransactionRequest), typeof(EditTransactionRequest)]).Should().BeEmpty();
        typeof(CreateTransactionRequest).GetProperty("Payee")!.PropertyType.Should().Be<string>();
        typeof(EditTransactionRequest).GetProperty("Payee")!.PropertyType.Should().Be<string>();
    }

    // ---- red and green fixtures of the two rules ----

    [Fact]
    public void Red_each_forbidden_member_name_is_reported_in_any_letter_case()
    {
        ForbiddenMembers([typeof(RedKind)], KindLikeNames).Should().Equal("RedKind.Kind");
        ForbiddenMembers([typeof(RedType)], KindLikeNames).Should().Equal("RedType.Type");
        ForbiddenMembers([typeof(RedPayeeId)], KindLikeNames).Should().Equal("RedPayeeId.PayeeId");
        ForbiddenMembers([typeof(RedBalance)], KindLikeNames).Should().Equal("RedBalance.Balance");
        ForbiddenMembers([typeof(RedDifference)], KindLikeNames).Should().Equal("RedDifference.Difference");
    }

    [Fact]
    public void Green_the_two_balances_of_the_set_balance_request_are_not_forbidden_names()
    {
        ForbiddenMembers([typeof(GreenBalances)], KindLikeNames).Should().BeEmpty(
            "NewBalance and ExpectedBalance are not the member 'balance': the rule compares whole names, not substrings");
    }

    [Fact]
    public void Red_a_nullable_payee_is_reported_and_green_a_required_payee_passes()
    {
        NullablePayees([typeof(RedNullablePayee)]).Should().Equal("RedNullablePayee.Payee");
        NullablePayees([typeof(GreenRequiredPayee)]).Should().BeEmpty();
    }

    // ---- R-394-3 and R-394-10: the responses ----

    [Fact]
    public void The_wire_kinds_are_exactly_ordinary_and_balanceAdjustment()
    {
        var constants = typeof(TransactionKinds).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.IsLiteral)
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);

        constants.Should().BeEquivalentTo(
            new Dictionary<string, string> { ["Ordinary"] = "ordinary", ["BalanceAdjustment"] = "balanceAdjustment" });
    }

    [Theory]
    [InlineData(typeof(TransactionDto))]
    [InlineData(typeof(TransactionListItemDto))]
    public void A_transaction_response_carries_kind_after_direction_as_a_string_and_a_nullable_sensitive_payee_and_note(Type response)
    {
        var parameters = response.GetConstructors().Single().GetParameters();
        parameters.Select(p => p.Name).Should().ContainInOrder("Direction", "Kind", "Amount", "Payee", "Note");
        parameters.Single(p => p.Name == "Kind").ParameterType.Should().Be<string>();

        var context = new NullabilityInfoContext();
        foreach (var name in new[] { "Payee", "Note" })
        {
            var property = response.GetProperty(name)!;
            context.Create(property).ReadState.Should().Be(NullabilityState.Nullable, $"{response.Name}.{name} is null on an adjustment");
            property.GetCustomAttribute<SensitiveAttribute>().Should().NotBeNull($"{response.Name}.{name} carries personal data");
        }
    }

    [Fact]
    public void The_set_balance_answer_is_the_adjustment_and_the_balance_after_it()
    {
        var properties = typeof(BalanceAdjustmentDto).GetProperties();

        properties.Select(p => p.Name).Should().BeEquivalentTo("Transaction", "Balance");
        properties.Single(p => p.Name == "Transaction").PropertyType.Should().Be<TransactionDto>();
        properties.Single(p => p.Name == "Balance").PropertyType.Should().Be<MoneyDto>();
    }
}
