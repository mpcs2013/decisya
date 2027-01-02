using System.Net;
using System.Text;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #478 (EP-07): the server side of the Gherkin scenarios of <c>docs/requirements/478-payee-accent-fold.md</c> and
/// the G3 MUSTs M478-01 to M478-03 and S478-02, over the real <c>Decisya.Api</c> host and a migrated Postgres database.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const string SrchAccentCanary = "C\u00E0n\u00E0ry-\u00D1ame-\u00D8\u00DF";

    /// <summary>Every form of the accented canary, as literals: raw in NFC and NFD, the #477 fold and the #478 fold.</summary>
    private static string[] SrchAccentForms =>
    [
        SrchAccentCanary.Normalize(NormalizationForm.FormC),
        SrchAccentCanary.Normalize(NormalizationForm.FormD),
        "c\u00E0n\u00E0ry-\u00F1ame-\u00F8\u00DF",
        "c\u00E0n\u00E0ry-\u00F1ame-\u00F8\u00DF".Normalize(NormalizationForm.FormD),
        "canary-name-oss",
    ];

    /// <summary>A new space with one account and one transaction per payee, in the given order.</summary>
    private static async Task<(Space Space, string Account)> SrchSpaceAsync(Stack stack, FixedClock clock, params string[] payees)
    {
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        foreach (var payee in payees)
        {
            await SrchAddAsync(stack, space, clock, account, "2026-12-05", payee);
        }

        return (space, account);
    }

    private static async Task SrchAssertPayeesAsync(Stack stack, Space space, string typed, params string[] expected)
    {
        var page = await SrchAsync(stack, space, SrchBody(("payee", typed)));

        page.Items.Select(i => i.Payee).Should().BeEquivalentTo(expected, "typed [{0}]", typed);
        page.Count.Should().Be(expected.Length, "typed [{0}]", typed);
    }

    // ---- Story 1 ----

    [Fact]
    public async Task Accents_case_and_Unicode_form_are_ignored_on_both_sides()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        const NormalizationForm nfc = NormalizationForm.FormC;
        const NormalizationForm nfd = NormalizationForm.FormD;

        foreach (var (stored, storedForm, typed, typedForm) in new[]
        {
            ("Caf\u00E9 Noord", nfc, "cafe", nfc),
            ("Caf\u00E9 Noord", nfd, "cafe", nfc),
            ("Cafe Noord", nfc, "caf\u00E9", nfc),
            ("Cafe Noord", nfc, "caf\u00E9", nfd),
            ("Caf\u00E9 Noord", nfc, "CAF\u00C9", nfd),
            ("Jo\u00E3o Silva", nfc, "joao", nfc),
            ("P\u00E3o de L\u00F3", nfc, "de lo", nfc),
            ("Caff\u00E8 L\u00EC", nfc, "fe li", nfc),
            ("Tr\u00EAs Irm\u00E3os", nfd, "TRES", nfc),
            ("M\u00FCller", nfc, "mull", nfc),
            ("\u0130kea", nfc, "ikea", nfc),
            ("\u00C2ngela", nfc, "angela", nfc), // Story 2: a payee created after the change
            ("B\u00E9", nfc, "be", nfc),
        })
        {
            var name = stored.Normalize(storedForm);
            var (space, _) = await SrchSpaceAsync(stack, clock, name);

            await SrchAssertPayeesAsync(stack, space, typed.Normalize(typedForm), name);
        }
    }

    [Fact]
    public async Task The_listed_letters_are_found_by_their_plain_spelling_and_the_reverse()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);

        foreach (var (stored, typed) in new[]
        {
            ("S\u00F8rensen", "soren"), ("S\u00D8RENSEN", "soren"), ("Sorensen", "s\u00F8ren"), ("\u0141ukasz", "lukasz"),
            ("\u0141\u00F3d\u017A", "lodz"), ("\u0110or\u0111e", "dorde"), ("Stra\u00DFe Caf\u00E9", "strasse"),
            ("Strasse", "stra\u00DFe"), ("STRA\u1E9EE", "strasse"), ("Stra\u00DFe", "stras"), ("\u00C6bler", "aebler"),
            ("Aebler", "\u00E6bler"), ("B\u0153uf", "boeuf"), ("Boeuf", "B\u0152UF"), ("\u01FErsted", "orsted"),
        })
        {
            var (space, _) = await SrchSpaceAsync(stack, clock, stored);

            await SrchAssertPayeesAsync(stack, space, typed, stored);
        }
    }

    [Fact]
    public async Task Letters_outside_the_rule_stay_distinct()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);

        foreach (var (stored, typed) in new[] { ("\u00DE\u00F3r", "thor"), ("\u304C\u3093\u3053", "\u304B\u3093\u3053") })
        {
            var (space, _) = await SrchSpaceAsync(stack, clock, stored);

            await SrchAssertPayeesAsync(stack, space, typed);
        }
    }

    [Fact]
    public async Task Both_spellings_of_a_name_are_found_together_and_stay_two_payees()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var (space, _) = await SrchSpaceAsync(stack, clock, "Cafe Noord", "Caf\u00E9 Noord");

        await SrchAssertPayeesAsync(stack, space, "cafe noord", "Cafe Noord", "Caf\u00E9 Noord");

        (await stack.CountAsync($"SELECT count(DISTINCT id) FROM ledger.payees WHERE tenant_id = '{space.Tenant}'")).Should().Be(2);
    }

    [Fact]
    public async Task Characters_are_still_taken_literally()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);

        foreach (var (match, other, typed) in new[]
        {
            ("100% Caf\u00E9", "1000 Caf\u00E9", "100%"),
            ("A_\u00E9 Shop", "AXe Shop", "a_e"),
            ("L'\u00C9t\u00E9", "LEte", "l'ete"),
            ("100% Caf\u00E9", "1000 Caf\u00E9", "%"),
            ("A_\u00E9 Shop", "AXe Shop", "_"),
            ("Caf\u00E9\\Bar", "Caf\u00E9 Bar", "\\"),
            ("Caf\u00E9\\Bar", "Caf\u00E9 Bar", "e\\b"),
        })
        {
            var (space, _) = await SrchSpaceAsync(stack, clock, match, other);

            await SrchAssertPayeesAsync(stack, space, typed, match);
        }
    }

    /// <summary>A1 and M478-03 (b): an empty folded key is a filter that matches nothing, and ids are still checked.</summary>
    [Fact]
    public async Task A_text_of_accent_marks_only_matches_nothing()
    {
        var clock = new FixedClock(ServerNow);
        var capture = new SrchSqlCapture();
        await using var stack = await StartAtAsync(
            clock, services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(capture)));
        var (space, account) = await SrchSpaceAsync(stack, clock, "Albert Heijn", "Caf\u00E9 Noord");
        var (_, foreignAccount) = await SrchSpaceAsync(stack, clock, "Albert Heijn");

        foreach (var typed in new[] { "\u0301", "\u0301\u0300" })
        {
            capture.Clear();
            var page = await SrchAsync(stack, space, SrchBody(("payee", typed)));

            page.Items.Should().BeEmpty();
            page.Count.Should().Be(0);
            page.NextCursor.Should().BeNull();
            var statement = capture.Commands.Should().ContainSingle().Which;
            statement.Text.Should().NotContain("search_key");
            statement.Values.OfType<string>().Should().BeEmpty("no payee parameter is sent");

            var own = await SrchAsync(stack, space, SrchBody(("payee", typed), ("accountId", account)));
            own.Items.Should().BeEmpty();
            own.Count.Should().Be(0);

            using var foreign = await SrchRawAsync(stack, space, SrchBody(("payee", typed), ("accountId", foreignAccount)));
            using var unknown = await SrchRawAsync(
                stack, space, SrchBody(("payee", typed), ("accountId", Guid.CreateVersion7().ToString("D"))));
            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await ShapeAsync(foreign)).Should().Be(await ShapeAsync(unknown));
        }
    }

    /// <summary>S478-02: marks around a space fold to the space, so exactly the payees that hold one are found.</summary>
    [Fact]
    public async Task A_text_of_accent_marks_and_a_space_matches_the_payees_that_hold_a_space()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-10-01"));
        await AdjSetAsync(stack, space, account, 120000, 100000);
        foreach (var payee in new[] { "Albert Heijn", "Jumbo", "Caf\u00E9 Noord" })
        {
            await SrchAddAsync(stack, space, clock, account, "2026-12-05", payee);
        }

        await SrchAssertPayeesAsync(stack, space, "\u0301 \u0301", "Albert Heijn", "Caf\u00E9 Noord");
    }

    [Fact]
    public async Task The_limit_is_still_on_the_typed_text_and_no_input_ends_in_a_500()
    {
        var clock = new FixedClock(ServerNow);
        var logs = new ScopeAwareLogCapture();
        await using var stack = await StartAtAsync(clock, logging: l => l.AddProvider(logs));
        var sharpName = new string('\u00DF', 80);
        const string astralName = "Shop \U0001F600 Corner";
        const string excludedName = "\uFB2C Shop";
        var (space, account) = await SrchSpaceAsync(stack, clock, sharpName, astralName, excludedName);
        logs.Records.Clear();

        // A long name of special letters is still found, by its plain spelling.
        await SrchAssertPayeesAsync(stack, space, new string('s', 80), sharpName);
        await SrchAssertPayeesAsync(stack, space, sharpName, sharpName);
        await SrchAssertPayeesAsync(stack, space, new string('\u00E9', 80));
        await SrchAssertPayeesAsync(stack, space, string.Concat(Enumerable.Repeat("\U0001F600", 80)));
        await SrchAssertPayeesAsync(stack, space, "\U0001F600", astralName);
        await SrchAssertPayeesAsync(stack, space, "\uFB2C", excludedName);

        // S5: the limit counts the text as typed, so 80 decomposed letters are 160 characters.
        foreach (var tooLong in new[] { new string('\u00E9', 81), new string('\u00E9', 80).Normalize(NormalizationForm.FormD) })
        {
            using var refused = await SrchRawAsync(stack, space, SrchBody(("payee", tooLong)));
            await CatAssertRefusalAsync(refused, HttpStatusCode.BadRequest, "ledger.payee_filter_invalid");
        }

        // A payee name may hold a noncharacter (the filter may not): it is stored and does not fail the insert or a search.
        var body = SrchBody(
            ("accountId", account), ("date", "2026-12-05"), ("direction", "spending"),
            ("amount", new { amountMinor = 100, currency = "EUR" }), ("payee", "\uFDD0 Market"), ("note", null),
            ("categoryId", null), ("subcategoryId", null));
        using var created = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, body);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        await SrchAssertPayeesAsync(stack, space, "market", "\uFDD0 Market");

        logs.Records.Should().NotContain(r => r.Level >= LogLevel.Error, "no input is an exception log");
    }

    [Fact]
    public async Task The_folded_payee_filter_combines_with_the_other_filters()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var everyday = await CreateAsync(stack, space, "Everyday");
        var yen = await CreateAsync(stack, space, "Yen", """{"name":"Yen","currency":"JPY"}""");
        var wanted = await SrchAddAsync(stack, space, clock, everyday, "2026-12-05", "Caf\u00E9 Noord");
        await SrchAddAsync(stack, space, clock, yen, "2026-12-05", "Caf\u00E9 Noord", currency: "JPY");
        await SrchAddAsync(stack, space, clock, everyday, "2026-12-05", "Jumbo");

        var page = await SrchAsync(stack, space, SrchBody(("payee", "cafe"), ("accountId", everyday)));

        page.Ids.Should().Equal(wanted);
        page.Count.Should().Be(1);
    }

    // ---- Story 3 and M478-01 ----

    [Fact]
    public async Task Two_tenants_with_names_that_fold_to_the_same_text_each_see_their_own_only()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var spaces = new List<(Space Space, string Name, List<string> Ids)>();
        foreach (var name in new[] { "Caf\u00E9 S\u00F8ren", "Cafe Soren" })
        {
            var space = Space.New();
            var account = await CreateAsync(stack, space, "Everyday");
            var older = await SrchAddAsync(stack, space, clock, account, "2026-12-01", name);
            var newer = await SrchAddAsync(stack, space, clock, account, "2026-12-05", name);
            spaces.Add((space, name, [newer, older]));
        }

        foreach (var (space, name, ids) in spaces)
        {
            foreach (var typed in new[] { "cafe soren", "caf\u00E9 s\u00F8ren" })
            {
                var page = await SrchAsync(stack, space, SrchBody(("payee", typed)));

                page.Ids.Should().Equal(ids, typed);
                page.Count.Should().Be(2, typed);
                page.Items.Select(i => i.Payee).Should().OnlyContain(p => p == name);
            }
        }
    }

    [Fact]
    public async Task A_match_in_the_other_space_only_answers_like_a_text_that_matches_nothing()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var (spaceA, _) = await SrchSpaceAsync(stack, clock, "Albert Heijn");
        var (spaceB, _) = await SrchSpaceAsync(stack, clock, "Jo\u00E3o");
        await SrchAssertPayeesAsync(stack, spaceB, "joao", "Jo\u00E3o");

        using var other = await SrchRawAsync(stack, spaceA, SrchBody(("payee", "joao")));
        using var none = await SrchRawAsync(stack, spaceA, SrchBody(("payee", "zzqx")));

        other.StatusCode.Should().Be(HttpStatusCode.OK);
        none.StatusCode.Should().Be(HttpStatusCode.OK);
        (await TxTextAsync(other)).Should().Be(await TxTextAsync(none));
    }

    [Fact]
    public async Task Category_names_are_unchanged()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accented = await CatCreateAsync(stack, space, "Caf\u00E9");
        await CatCreateAsync(stack, space, "Stra\u00DFe");

        var plain = await CatCreateAsync(stack, space, "Cafe");
        await CatCreateAsync(stack, space, "Strasse");
        await CatSubCreateAsync(stack, space, accented, "Caf\u00E9");
        await CatSubCreateAsync(stack, space, accented, "Cafe");

        using (var taken = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("CAF\u00C9")))
        {
            await CatAssertRefusalAsync(taken, HttpStatusCode.Conflict, "ledger.category_name_in_use");
        }

        using (var onto = await stack.SendAsync(HttpMethod.Put, $"{Cats}/{plain}/name", space.Owner, space.Tenant, CatName("caf\u00E9")))
        {
            await CatAssertRefusalAsync(onto, HttpStatusCode.Conflict, "ledger.category_name_in_use");
        }

        using (var renamed = await stack.SendAsync(HttpMethod.Put, $"{Cats}/{plain}/name", space.Owner, space.Tenant, CatName("Caf\u00E8")))
        {
            renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await stack.QueryAsync($"SELECT name FROM ledger.categories WHERE tenant_id = '{space.Tenant}'"))
            .Should().BeEquivalentTo(["Caf\u00E9", "Stra\u00DFe", "Caf\u00E8", "Strasse"]);
    }

    // ---- M478-02 (c), M478-03 (a) ----

    [Fact]
    public async Task The_folded_filter_is_a_bound_parameter_matched_literally_against_the_search_key()
    {
        var clock = new FixedClock(ServerNow);
        var capture = new SrchSqlCapture();
        await using var stack = await StartAtAsync(
            clock, services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(capture)));
        var (space, _) = await SrchSpaceAsync(stack, clock, SrchAccentCanary);

        foreach (var typed in new[] { SrchAccentCanary, SrchAccentCanary.Normalize(NormalizationForm.FormD) })
        {
            capture.Clear();
            (await SrchAsync(stack, space, SrchBody(("payee", typed)))).Count.Should().Be(1);

            var statement = capture.Commands.Should().ContainSingle().Which;
            statement.Text.Should().MatchRegex(@"strpos\(\w+\.search_key, @\w+\) > 0|\w+\.search_key LIKE @\w+");
            statement.Text.ToUpperInvariant().Should().NotContain("ILIKE").And.NotContain("LOWER(").And.NotContain("UPPER(");
            foreach (var form in SrchAccentForms)
            {
                statement.Text.Contains(form, StringComparison.OrdinalIgnoreCase).Should().BeFalse("bound, never inlined: {0}", form);
            }

            statement.Values.OfType<string>().Should().Contain(v => v.Contains("canary-name-oss", StringComparison.Ordinal));
        }
    }
}
