using Decisya.ArchitectureTests.Fixtures.TenancyCompliant.BulkStatements;
using Decisya.ArchitectureTests.Fixtures.TenancyCompliant.PurgeStatements;
using Decisya.ArchitectureTests.Fixtures.TenancyViolations.BulkStatements;
using Decisya.ArchitectureTests.Fixtures.TenancyViolations.PurgeStatements;
using Decisya.Modules.Ledger;

namespace Decisya.ArchitectureTests;

/// <summary>
/// G6-341-05 (c), G3 M341-02 (c), T341-02, changed by #413 (R-413-1) and #460 (R-460-1): the Ledger module has exactly
/// the named bulk statement call sites: <c>ExecuteUpdate(Async)</c> in the three row locks and the two clears of
/// <c>CategoryRemoval</c>, <c>ExecuteDelete(Async)</c> in the purge and the five deletes of <c>CategoryRemoval</c> (two of
/// them the favourite deletes of #463). The rule's own detection is proven with
/// the fixtures in <c>Fixtures/TenancyViolations/BulkStatements</c> and <c>PurgeStatements</c> (red) and
/// <c>Fixtures/TenancyCompliant/BulkStatements</c> and <c>PurgeStatements</c> (green).
/// </summary>
[Trait("Category", "Architecture")]
public class BulkStatementCallSiteRuleTests
{
    private const string Red = "Decisya.ArchitectureTests.Fixtures.TenancyViolations.BulkStatements";
    private const string Green = "Decisya.ArchitectureTests.Fixtures.TenancyCompliant.BulkStatements";
    private const string RedPurge = "Decisya.ArchitectureTests.Fixtures.TenancyViolations.PurgeStatements";
    private const string GreenPurge = "Decisya.ArchitectureTests.Fixtures.TenancyCompliant.PurgeStatements";

    private static readonly string[] NoSites = [];

    [Fact]
    public void The_Ledger_module_has_exactly_the_listed_ExecuteUpdate_and_ExecuteDelete_sites()
    {
        var outcome = BulkStatementCallSiteRule.Evaluate(
            BulkStatementCallSiteRule.LedgerUpdateSites, BulkStatementCallSiteRule.LedgerDeleteSites, typeof(LedgerModule).Assembly);

        outcome.IsSuccessful.Should().BeTrue(string.Join("; ", outcome.Violations));
        outcome.UpdateSites.Should().BeEquivalentTo(BulkStatementCallSiteRule.LedgerUpdateSites).And.HaveCount(5);
        outcome.DeleteSites.Should().BeEquivalentTo(BulkStatementCallSiteRule.LedgerDeleteSites).And.HaveCount(6);
    }

    [Fact]
    public void A_second_ExecuteUpdate_call_site_fails_the_rule()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            Red, [$"{Red}.{nameof(TwoUpdateSites)}.{nameof(TwoUpdateSites.LockAsync)}"], NoSites, typeof(TwoUpdateSites).Assembly);

        outcome.IsSuccessful.Should().BeFalse();
        outcome.UpdateSites.Should().Contain(s => s.EndsWith($"{nameof(TwoUpdateSites)}.{nameof(TwoUpdateSites.SecondBulkUpdateAsync)}", StringComparison.Ordinal));
        outcome.Violations.Should().Contain(v => v.Contains("unexpected ExecuteUpdate site", StringComparison.Ordinal));
    }

    [Fact]
    public void An_ExecuteDelete_call_site_fails_the_rule_when_none_is_expected()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            Red, [$"{Red}.{nameof(TwoUpdateSites)}.{nameof(TwoUpdateSites.LockAsync)}"], NoSites, typeof(BulkDeleteSite).Assembly);

        outcome.DeleteSites.Should().ContainSingle().Which.Should().EndWith($"{nameof(BulkDeleteSite)}.{nameof(BulkDeleteSite.PurgeAsync)}");
        outcome.Violations.Should().Contain(v => v.Contains("unexpected ExecuteDelete site", StringComparison.Ordinal));
        outcome.IsSuccessful.Should().BeFalse();
    }

    [Fact]
    public void A_second_ExecuteDelete_call_site_fails_the_rule_even_when_one_is_expected()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            RedPurge, NoSites, [$"{RedPurge}.{nameof(TwoDeleteSites)}.{nameof(TwoDeleteSites.PurgeAsync)}"], typeof(TwoDeleteSites).Assembly);

        outcome.DeleteSites.Should().HaveCount(2);
        outcome.DeleteSites.Should().Contain(s => s.EndsWith($"{nameof(TwoDeleteSites)}.{nameof(TwoDeleteSites.SecondBulkDeleteAsync)}", StringComparison.Ordinal));
        outcome.Violations.Should().Contain(v => v.Contains("unexpected ExecuteDelete site", StringComparison.Ordinal));
        outcome.IsSuccessful.Should().BeFalse();
    }

    [Fact]
    public void A_synchronous_ExecuteUpdate_inside_a_lambda_is_found_and_named_after_the_method_a_human_wrote()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(Red, ["unused"], NoSites, typeof(SynchronousLambdaUpdateSite).Assembly);

        outcome.UpdateSites.Should().Contain($"{Red}.{nameof(SynchronousLambdaUpdateSite)}.{nameof(SynchronousLambdaUpdateSite.Prepare)}");
    }

    [Fact]
    public void A_moved_site_fails_the_rule_even_when_it_is_the_only_one()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            Green, [BulkStatementCallSiteRule.LedgerLockSite], NoSites, typeof(OneUpdateSite).Assembly);

        outcome.UpdateSites.Should().Equal($"{Green}.{nameof(OneUpdateSite)}.{nameof(OneUpdateSite.LockAsync)}");
        outcome.IsSuccessful.Should().BeFalse("the one site is not the permitted one, and the permitted one is missing");
        outcome.Violations.Should().Contain(v => v.Contains("was not found", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_expected_ExecuteDelete_site_fails_the_rule()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            Green, [$"{Green}.{nameof(OneUpdateSite)}.{nameof(OneUpdateSite.LockAsync)}"], [BulkStatementCallSiteRule.LedgerPurgeSite], typeof(OneUpdateSite).Assembly);

        outcome.DeleteSites.Should().BeEmpty();
        outcome.IsSuccessful.Should().BeFalse("the purge site is expected and is not there");
    }

    [Fact]
    public void Exactly_the_one_permitted_site_and_no_delete_passes_the_rule()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            Green, [$"{Green}.{nameof(OneUpdateSite)}.{nameof(OneUpdateSite.LockAsync)}"], NoSites, typeof(OneUpdateSite).Assembly);

        outcome.IsSuccessful.Should().BeTrue(string.Join("; ", outcome.Violations));
        outcome.DeleteSites.Should().BeEmpty();
    }

    [Fact]
    public void Exactly_two_lock_sites_and_one_purge_site_pass_the_rule()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            GreenPurge,
            [
                $"{GreenPurge}.{nameof(LockAndPurgeStatementSites)}.{nameof(LockAndPurgeStatementSites.BookLockAsync)}",
                $"{GreenPurge}.{nameof(LockAndPurgeStatementSites)}.{nameof(LockAndPurgeStatementSites.AccountLockAsync)}",
            ],
            [$"{GreenPurge}.{nameof(LockAndPurgeStatementSites)}.{nameof(LockAndPurgeStatementSites.PurgeAsync)}"],
            typeof(LockAndPurgeStatementSites).Assembly);

        outcome.IsSuccessful.Should().BeTrue(string.Join("; ", outcome.Violations));
        outcome.UpdateSites.Should().HaveCount(2);
        outcome.DeleteSites.Should().ContainSingle();
    }

    [Fact]
    public void No_site_at_all_fails_the_rule_so_a_vacuous_scan_cannot_pass()
    {
        var outcome = BulkStatementCallSiteRule.EvaluateIn(
            "Decisya.ArchitectureTests.Fixtures.NoSuchNamespace", ["anything"], NoSites, typeof(OneUpdateSite).Assembly);

        outcome.UpdateSites.Should().BeEmpty();
        outcome.IsSuccessful.Should().BeFalse();
    }
}
