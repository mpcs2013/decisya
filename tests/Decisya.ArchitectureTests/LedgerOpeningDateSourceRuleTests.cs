namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #393, G2 R-393-3 and R-393-4 (source half): the live scan runs over the real <c>src/</c> tree; the red and green
/// rows prove the scan itself with in-memory files at repository-relative paths, each red row added to a green baseline.
/// </summary>
[Trait("Category", "Architecture")]
public class LedgerOpeningDateSourceRuleTests
{
    private const string Handler = "src/Modules/Ledger/Decisya.Modules.Ledger/Application/CorrectOpeningBalanceHandler.cs";
    private const string Endpoint = "src/Modules/Ledger/Decisya.Modules.Ledger/Endpoints/LedgerEndpoints.cs";
    private const string Domain = "src/Modules/Ledger/Decisya.Modules.Ledger/Domain/OpeningDateLimit.cs";

    private static List<(string, string)> Baseline() =>
    [
        (LedgerOpeningDateSourceRule.TodayFile, "public static LocalDate From(Instant now) => now.InUtc().Date;"),
        (Handler, "public sealed class H(IClock clock) { void M() { var today = LedgerToday.From(clock.GetCurrentInstant()); } }"),
        (Endpoint, "// IClock is never taken here\nclass E { }"),
        (Domain, "internal sealed class OpeningDateLimit { }"),
        (LedgerOpeningDateSourceRule.OptionsFile, $"/// <c>{LedgerOpeningDateSourceRule.SettingKey}</c>\ninternal const string MaxDaysAheadKey = \"{LedgerOpeningDateSourceRule.SettingKey}\";"),
        (LedgerOpeningDateSourceRule.UndoOptionsFile, $"/// <c>{LedgerOpeningDateSourceRule.UndoSettingKey}</c>\ninternal const string MaxExtensionsKey = \"{LedgerOpeningDateSourceRule.UndoSettingKey}\";"),
    ];

    [Fact]
    public void Over_the_real_source_tree_today_has_one_source_and_the_setting_key_one_home()
    {
        var files = AuditActionFamilyRule.SourceFiles().ToList();

        files.Should().Contain(f => f.RelativePath == LedgerOpeningDateSourceRule.TodayFile, "the scan must see LedgerToday, or it proves nothing");
        files.Single(f => f.RelativePath == LedgerOpeningDateSourceRule.TodayFile).Text.Should().Contain("InUtc(", "the scan's own premise");
        files.Single(f => f.RelativePath == LedgerOpeningDateSourceRule.OptionsFile).Text
            .Should().Contain(LedgerOpeningDateSourceRule.SettingKey, "the scan's own premise");
        files.Single(f => f.RelativePath == LedgerOpeningDateSourceRule.UndoOptionsFile).Text
            .Should().Contain(LedgerOpeningDateSourceRule.UndoSettingKey, "the scan's own premise for the second pair");

        LedgerOpeningDateSourceRule.Scan(files).Should().BeEmpty();
    }

    [Fact]
    public void A_red_fixture_that_names_the_undo_setting_key_in_a_ledger_file_fails_the_scan()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Domain);
        files.Add((Domain, $"var key = \"{LedgerOpeningDateSourceRule.UndoSettingKey}\";"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(Domain).And.Contain("setting key");
    }

    [Fact]
    public void A_red_fixture_that_names_the_undo_key_in_the_other_options_file_fails_the_scan()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == LedgerOpeningDateSourceRule.OptionsFile);
        files.Add((LedgerOpeningDateSourceRule.OptionsFile, $"internal const string K = \"{LedgerOpeningDateSourceRule.UndoSettingKey}\";"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(LedgerOpeningDateSourceRule.OptionsFile);
    }

    [Theory]
    [InlineData("src/Decisya.AppHost/Program.cs")]
    [InlineData("src/Decisya.Api/Program.cs")]
    public void A_red_fixture_that_sets_the_undo_environment_variable_in_source_fails_the_scan(string path)
    {
        var files = Baseline();
        files.Add((path, $"builder.WithEnvironment(\"{LedgerOpeningDateSourceRule.UndoEnvironmentKey}\", \"20\");"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(path);
    }

    [Fact]
    public void The_green_baseline_passes()
    {
        LedgerOpeningDateSourceRule.Scan(Baseline()).Should().BeEmpty();
    }

    [Fact]
    public void A_red_fixture_where_an_endpoint_takes_IClock_fails_the_scan()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Endpoint);
        files.Add((Endpoint, "class E(IClock clock) { }"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(Endpoint).And.Contain("IClock");
    }

    [Fact]
    public void A_red_fixture_that_reads_the_clock_in_the_domain_fails_the_scan()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Domain);
        files.Add((Domain, "var now = clock.GetCurrentInstant();"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(Domain).And.Contain("GetCurrentInstant");
    }

    [Fact]
    public void A_red_fixture_with_a_second_InUtc_fails_the_scan()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Handler);
        files.Add((Handler, "public sealed class H(IClock clock) { var d = clock.GetCurrentInstant().InUtc().Date; }"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().Contain("InUtc( must appear exactly once");
    }

    [Fact]
    public void A_red_fixture_with_no_InUtc_at_all_fails_the_scan_so_a_vacuous_scan_cannot_pass()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == LedgerOpeningDateSourceRule.TodayFile);

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().Contain("InUtc( must appear exactly once");
    }

    [Theory]
    [InlineData("var z = DateTimeZoneProviders.Tzdb.GetSystemDefault();")]
    [InlineData("DateTimeZone zone;")]
    [InlineData("ZonedDateTime when;")]
    [InlineData("var c = SystemClock.Instance;")]
    [InlineData("var z = TimeZoneInfo.Local;")]
    public void A_red_fixture_that_names_a_time_zone_or_the_system_clock_fails_the_scan(string code)
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Domain);
        files.Add((Domain, code));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(Domain);
    }

    [Fact]
    public void A_red_fixture_that_names_the_setting_key_in_the_module_fails_the_scan()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Domain);
        files.Add((Domain, $"var key = \"{LedgerOpeningDateSourceRule.SettingKey}\";"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(Domain).And.Contain("setting key");
    }

    [Theory]
    [InlineData("src/Decisya.AppHost/Program.cs")]
    [InlineData("src/Decisya.Api/Program.cs")]
    public void A_red_fixture_that_sets_the_environment_variable_in_source_fails_the_scan(string path)
    {
        var files = Baseline();
        files.Add((path, $"builder.WithEnvironment(\"{LedgerOpeningDateSourceRule.EnvironmentKey}\", \"999\");"));

        LedgerOpeningDateSourceRule.Scan(files).Should().ContainSingle().Which.Should().StartWith(path);
    }

    [Fact]
    public void A_whole_line_comment_is_not_a_use()
    {
        var files = Baseline();
        files.RemoveAll(f => f.Item1 == Domain);
        files.Add((Domain, "// IClock, GetCurrentInstant(), InUtc( and DateTimeZone are not allowed here\ninternal sealed class OpeningDateLimit { }"));

        LedgerOpeningDateSourceRule.Scan(files).Should().BeEmpty();
    }
}
