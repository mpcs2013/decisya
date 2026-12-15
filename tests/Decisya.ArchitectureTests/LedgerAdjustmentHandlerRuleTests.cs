using System.Reflection;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #394, G2 R-394-5 (the part the existing lock, transaction and caller-reader rules do not pin) and G3 M394-02 (a), M394-03 (a): the
/// set-balance handler never touches a payee, because an adjustment has none (A16), so <c>PayeeBook</c> (the only code that creates a payee row)
/// is referenced by exactly <c>CreateTransactionHandler</c>, <c>EditTransactionHandler</c> and itself; and the handler computes the current balance
/// with the register's counting rule (<c>IAccountActivity.SummarizeAsync</c>) and guards the range with <c>BalanceGuard.AllowsAsync</c>, so a
/// refactor that dropped either would fail here. The scan is the repository's reader model (<see cref="MemberReaderRule"/>); the red fixtures
/// are in-memory assemblies naming the real members (<see cref="SyntheticAssembly"/>). The lock, purge, explicit-transaction and caller-reader
/// lists that gained the handler are pinned in <see cref="LedgerLockRuleTests"/>, <c>ExplicitTransactionRule</c> and
/// <see cref="LedgerActorReaderRuleTests"/>.
/// </summary>
[Trait("Category", "Architecture")]
public class LedgerAdjustmentHandlerRuleTests
{
    private const string LedgerAssembly = "Decisya.Modules.Ledger";
    private const string Application = "Decisya.Modules.Ledger.Application.";
    private const string PayeeBookType = Application + "PayeeBook";
    private const string GuardType = Application + "BalanceGuard";
    private const string ActivityType = Application + "IAccountActivity";
    private const string AdjustmentHandler = "CreateBalanceAdjustmentHandler";

    private static readonly string LedgerPath = typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.Location;

    private static string Key(string type) => MemberReaderRule.Key(LedgerAssembly, Application + type);

    private static IReadOnlySet<string> Readers(string declaringType, params string[] members) =>
        MemberReaderRule.OverPaths(
            [LedgerPath],
            assemblies => MemberReaderRule.ReadersOf(assemblies, [.. members.Select(m => new MemberTarget(declaringType, m))]));

    private static MethodInfo Method(string typeName, string method) =>
        typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.GetType(typeName, throwOnError: true)!.GetMethod(method)!;

    /// <summary>Every method of <c>PayeeBook</c>: "references PayeeBook" means any of them, not only <c>ResolveAsync</c>.</summary>
    private static MemberTarget[] PayeeBookTargets() =>
    [
        .. typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.GetType(PayeeBookType, throwOnError: true)!
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => new MemberTarget(PayeeBookType, m.Name)),
    ];

    /// <summary>The allowed readers of <c>PayeeBook</c>: the two handlers that take a payee from a request, and the type itself.</summary>
    private static readonly HashSet<string> PayeeReaders =
    [
        Key("CreateTransactionHandler"), Key("EditTransactionHandler"), MemberReaderRule.Key(LedgerAssembly, PayeeBookType),
    ];

    private static IReadOnlyList<string> PayeeBookViolations(AssemblyDefinition assembly) =>
        MemberReaderRule.Evaluate([assembly], PayeeBookTargets(), PayeeReaders);

    // ---- the real Ledger ----

    [Fact]
    public void PayeeBook_is_referenced_only_by_the_ordinary_add_the_ordinary_edit_and_itself()
    {
        var violations = MemberReaderRule.OverPaths([LedgerPath], assemblies => PayeeBookViolations(assemblies[0]));

        violations.Should().BeEmpty(string.Join("; ", violations));
    }

    [Fact]
    public void The_set_balance_handler_never_references_PayeeBook_so_an_adjustment_creates_no_payee_row()
    {
        var readers = MemberReaderRule.OverPaths(
            [LedgerPath], assemblies => MemberReaderRule.ReadersOf(assemblies, PayeeBookTargets()));

        readers.Should().Contain(
            new[] { Key("CreateTransactionHandler"), Key("EditTransactionHandler") }, "the scan sees the ordinary writers, or it proves nothing");
        readers.Should().NotContain(Key(AdjustmentHandler));
    }

    [Fact]
    public void The_set_balance_handler_computes_the_balance_with_the_registers_counting_rule_and_guards_the_range()
    {
        Readers(ActivityType, "SummarizeAsync").Should().Contain(Key(AdjustmentHandler), "the current balance is the register's, from one summary statement under the lock");
        Readers(GuardType, "AllowsAsync").Should().Contain(Key(AdjustmentHandler), "the new balance can push a later-dated line out of range");
    }

    // ---- red and green fixtures ----

    [Theory]
    [InlineData(AdjustmentHandler)]
    [InlineData("DeleteTransactionHandler")]
    [InlineData("TransactionQueries")]
    public void Red_a_type_other_than_the_two_ordinary_writers_that_resolves_a_payee_is_reported(string type)
    {
        using var rogue = SyntheticAssembly.Referencing(LedgerAssembly, Application + type, Method(PayeeBookType, "ResolveAsync"));

        PayeeBookViolations(rogue).Should().ContainSingle().Which.Should().Contain(type);
    }

    [Theory]
    [InlineData("CreateTransactionHandler")]
    [InlineData("EditTransactionHandler")]
    public void Green_the_same_reference_from_an_ordinary_writer_passes(string type)
    {
        using var writer = SyntheticAssembly.Referencing(LedgerAssembly, Application + type, Method(PayeeBookType, "ResolveAsync"));

        PayeeBookViolations(writer).Should().BeEmpty();
    }

    [Fact]
    public void Red_a_same_named_handler_in_another_assembly_is_never_exempt()
    {
        using var other = SyntheticAssembly.Referencing(
            "Decisya.Modules.Other", Application + "CreateTransactionHandler", Method(PayeeBookType, "ResolveAsync"));

        PayeeBookViolations(other).Should().ContainSingle();
    }

    [Fact]
    public void Red_a_handler_without_the_counting_rule_is_not_a_reader_of_it_and_green_one_with_it_is()
    {
        using var without = SyntheticAssembly.Referencing(LedgerAssembly, Application + AdjustmentHandler, Method(GuardType, "AllowsAsync"));
        using var with = SyntheticAssembly.Referencing(
            LedgerAssembly, Application + AdjustmentHandler, Method(GuardType, "AllowsAsync"), Method(ActivityType, "SummarizeAsync"));
        var summarize = new[] { new MemberTarget(ActivityType, "SummarizeAsync") };

        MemberReaderRule.ReadersOf([without], summarize).Should().NotContain(Key(AdjustmentHandler));
        MemberReaderRule.ReadersOf([with], summarize).Should().Contain(Key(AdjustmentHandler));
    }
}
