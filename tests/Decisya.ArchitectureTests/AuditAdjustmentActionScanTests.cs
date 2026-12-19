namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #394, G2 R-394-7 and A18: the live scan over the real <c>src/</c> tree, and the red and green rows that prove the scan itself, with
/// in-memory files at repository-relative paths.
/// </summary>
[Trait("Category", "Architecture")]
public class AuditAdjustmentActionScanTests
{
    private const string Handler = AuditAdjustmentActionRule.HandlerPath;
    private const string Other = "src/Modules/Ledger/Decisya.Modules.Ledger/Application/CreateTransactionHandler.cs";

    [Fact]
    public void Over_the_real_source_tree_only_the_set_balance_handler_appends_the_set_balance_action_and_nothing_else()
    {
        var files = AuditActionFamilyRule.SourceFiles().ToList();

        files.Should().Contain(f => f.RelativePath == Handler, "the scan must see the handler, or it proves nothing");
        files.Single(f => f.RelativePath == Handler).Text.Should().Contain("AuditAction.LedgerBalanceAdjustmentCreate", "the scan's own premise");
        files.Single(f => f.RelativePath == Other).Text.Should().Contain("AuditAction.LedgerTransactionCreate", "the ordinary create is another file's");

        AuditAdjustmentActionRule.Scan(files).Should().BeEmpty();
    }

    [Fact]
    public void Red_the_real_handlers_text_with_a_second_action_appended_fails_and_green_the_real_text_passes()
    {
        // Red proof on the real file's own text: one more AuditAction member (the ordinary create) is exactly the regression R-394-7 forbids.
        var real = AuditActionFamilyRule.SourceFiles().Single(f => f.RelativePath == Handler).Text;

        AuditAdjustmentActionRule.Scan([(Handler, real)]).Should().BeEmpty("green: the real handler appends the one action");
        AuditAdjustmentActionRule.Scan([(Handler, real + "\nvar second = AuditAction.LedgerTransactionCreate;\n")])
            .Should().ContainSingle().Which.Should().Contain("AuditAction.LedgerTransactionCreate");
        AuditAdjustmentActionRule.Scan([(Handler, real.Replace("AuditAction.LedgerBalanceAdjustmentCreate", "AuditAction.LedgerTransactionCreate", StringComparison.Ordinal))])
            .Should().HaveCount(2, "the handler neither appends the set-balance action nor stops at one action");
    }

    [Theory]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/Application/CreateTransactionHandler.cs", "AuditAction.LedgerBalanceAdjustmentCreate")]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/Application/EditTransactionHandler.cs", "AuditAction . LedgerBalanceAdjustmentCreate")]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/Endpoints/LedgerEndpoints.cs", "AuditAction.LedgerBalanceAdjustmentCreate")]
    [InlineData("src/Decisya.Api/Program.cs", "Decisya.Modules.Audit.Contracts.AuditAction.LedgerBalanceAdjustmentCreate")]
    [InlineData("src/Modules/Entitlements/Decisya.Modules.Entitlements/Application/Rogue.cs", "AuditAction.LedgerBalanceAdjustmentCreate")]
    public void A_red_fixture_that_appends_the_action_from_another_file_fails_the_scan(string path, string reference)
    {
        var text = $"namespace X;\npublic static class Rogue {{ public static object A => {reference}; }}\n";

        var violations = AuditAdjustmentActionRule.Scan([(path, text)]);

        violations.Should().ContainSingle().Which.Should().StartWith(path);
    }

    [Theory]
    [InlineData("AuditAction.LedgerTransactionCreate")]
    [InlineData("AuditAction.LedgerAccountCreate")]
    public void A_red_fixture_where_the_handler_also_names_another_action_fails_the_scan(string other)
    {
        var text = $"var a = AuditAction.LedgerBalanceAdjustmentCreate;\nvar b = {other};\n";

        var violations = AuditAdjustmentActionRule.Scan([(Handler, text)]);

        violations.Should().ContainSingle().Which.Should().StartWith(Handler).And.Contain(other);
    }

    [Fact]
    public void A_red_fixture_where_the_handler_does_not_append_the_action_fails_the_scan()
    {
        var violations = AuditAdjustmentActionRule.Scan([(Handler, "var a = 1;\n")]);

        violations.Should().ContainSingle().Which.Should().StartWith(Handler).And.Contain("does not append");
    }

    [Fact]
    public void Green_the_handler_names_only_the_action_and_the_audit_module_may_name_everything()
    {
        var violations = AuditAdjustmentActionRule.Scan(
        [
            (Handler, "await audit.AppendAsync(new AuditEntry(t, AuditAction.LedgerBalanceAdjustmentCreate, null, id), x, ct);\n"),
            (Other, "var a = AuditAction.LedgerTransactionCreate;\n"),
            ("src/Modules/Audit/Decisya.Modules.Audit/Infrastructure/AuditActionConverter.cs", "AuditAction.LedgerBalanceAdjustmentCreate; AuditAction.LedgerTransactionCreate;"),
            ("src/Modules/Audit/Decisya.Modules.Audit.Contracts/AuditAction.cs", "LedgerBalanceAdjustmentCreate = 14,"),
        ]);

        violations.Should().BeEmpty();
    }

    [Fact]
    public void A_whole_line_comment_is_not_a_use()
    {
        var violations = AuditAdjustmentActionRule.Scan(
        [
            ("src/Decisya.Api/Program.cs", "    // AuditAction.LedgerBalanceAdjustmentCreate is the set-balance handler's.\nvar x = 1;"),
            (Handler, "    /// Appends AuditAction.LedgerTransactionCreate never.\nvar a = AuditAction.LedgerBalanceAdjustmentCreate;\n"),
        ]);

        violations.Should().BeEmpty();
    }
}
