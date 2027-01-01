using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Decisya.Modules.Entitlements.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #477 (EP-07): the server side of the Gherkin scenarios of <c>docs/requirements/477-ep-07-transaction-list.md</c> and
/// the G3 MUSTs M477-01 to M477-04 over the real <c>Decisya.Api</c> host and a migrated Postgres database (the same class as
/// the other ledger tests, so it shares their host and helpers). The antiforgery refusal is in
/// <c>Decisya.Bff.Tests.LedgerApiAntiforgeryTests</c>, the role's exact grants in the Migrator tests.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const string Search = "/api/ledger/transactions/search";

    // ---- helpers ----

    private sealed record SrchLine(
        string Id,
        string AccountId,
        string Date,
        string Direction,
        string Kind,
        long Minor,
        string Currency,
        string? Payee,
        string? CategoryId,
        string? SubcategoryId);

    private sealed record SrchPage(List<SrchLine> Items, int Count, int PageSize, string? NextCursor)
    {
        public List<string> Ids => [.. Items.Select(i => i.Id)];
    }

    private static Task<HttpResponseMessage> SrchRawAsync(Stack stack, Space space, string body, string? subject = null, string path = Search) =>
        stack.SendAsync(HttpMethod.Post, path, subject ?? space.Owner, space.Tenant, body);

    /// <summary>A body with these members; a name given twice keeps its last value.</summary>
    private static string SrchBody(params (string Name, object? Value)[] members)
    {
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in members)
        {
            body[name] = value;
        }

        return JsonSerializer.Serialize(body);
    }

    private static async Task<SrchPage> SrchAsync(
        Stack stack, Space space, string body = "{}", string? subject = null, string path = Search)
    {
        using var response = await SrchRawAsync(stack, space, body, subject, path);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var document = await JsonAsync(response);
        var root = document.RootElement;
        root.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["items", "count", "pageSize", "nextCursor"]);

        var items = new List<SrchLine>();
        foreach (var item in root.GetProperty("items").EnumerateArray())
        {
            // M477-02 (d): no note, actor, version or balance.
            item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
                ["id", "accountId", "date", "direction", "kind", "amount", "payee", "categoryId", "subcategoryId"]);
            items.Add(new SrchLine(
                item.GetProperty("id").GetGuid().ToString("D"),
                item.GetProperty("accountId").GetGuid().ToString("D"),
                item.GetProperty("date").GetString()!,
                item.GetProperty("direction").GetString()!,
                item.GetProperty("kind").GetString()!,
                item.GetProperty("amount").GetProperty("amountMinor").GetInt64(),
                item.GetProperty("amount").GetProperty("currency").GetString()!,
                item.GetProperty("payee").GetString(),
                CatIdOf(item, "categoryId"),
                CatIdOf(item, "subcategoryId")));
        }

        return new SrchPage(
            items,
            root.GetProperty("count").GetInt32(),
            root.GetProperty("pageSize").GetInt32(),
            root.GetProperty("nextCursor").GetString());
    }

    /// <summary>Adds one transaction, then moves the clock on, so that each line has its own creation instant.</summary>
    private static async Task<string> SrchAddAsync(
        Stack stack,
        Space space,
        FixedClock clock,
        string accountId,
        string date,
        string payee,
        string? categoryId = null,
        string? subcategoryId = null,
        long minor = 4550,
        string currency = "EUR",
        string direction = "spending")
    {
        var body = JsonSerializer.Serialize(new
        {
            accountId,
            date,
            direction,
            amount = new { amountMinor = minor, currency },
            payee,
            note = "a note the list never shows",
            categoryId,
            subcategoryId,
        });
        using var response = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, body);
        using var document = await JsonAsync(response);
        clock.Now += Duration.FromMilliseconds(100);
        return document.RootElement.GetProperty("id").GetGuid().ToString("D");
    }

    private static string SrchCursor(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));

    private sealed record SrchSeed(
        string Everyday,
        string Travel,
        string Food,
        string Groceries,
        string Bills,
        string Adjustment,
        string Heijn,
        string HeijnCaps,
        string JumboTravel,
        string HeijnTravel,
        string JumboBills)
    {
        public List<string> Newest => [Adjustment, JumboBills, HeijnTravel, JumboTravel, HeijnCaps, Heijn];
    }

    /// <summary>One space of the two-tenant data: every space gets the same names, payees and dates, and one deleted line.</summary>
    private static async Task<SrchSeed> SrchSeedAsync(Stack stack, Space space, FixedClock clock)
    {
        var everyday = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-10-01"));
        var travel = await CreateAsync(stack, space, "Travel");
        var food = await CatCreateAsync(stack, space, "Food");
        var groceries = await CatSubCreateAsync(stack, space, food, "Groceries");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var (adjustment, _) = await AdjSetAsync(stack, space, everyday, 120000, 100000);
        clock.Now += Duration.FromMilliseconds(100);

        var heijn = await SrchAddAsync(stack, space, clock, everyday, "2026-10-10", "Albert Heijn", food, groceries);
        var heijnCaps = await SrchAddAsync(stack, space, clock, everyday, "2026-11-05", "ALBERT HEIJN 1521", food);
        var jumboTravel = await SrchAddAsync(stack, space, clock, travel, "2026-12-01", "Jumbo");
        var heijnTravel = await SrchAddAsync(stack, space, clock, travel, "2026-12-05", "Albert Heijn", food, groceries);
        var jumboBills = await SrchAddAsync(stack, space, clock, everyday, "2026-12-05", "Jumbo", bills);

        var deleted = await SrchAddAsync(stack, space, clock, everyday, "2026-12-05", "Albert Heijn", food, groceries);
        using (await TxDeleteAsync(stack, space, deleted))
        {
        }

        return new SrchSeed(
            everyday, travel, food, groceries, bills, adjustment, heijn, heijnCaps, jumboTravel, heijnTravel, jumboBills);
    }

    /// <summary>Every filter alone and combined, with the lines it must return, newest first.</summary>
    private static List<(string Label, string Body, List<string> Expected)> SrchFilters(SrchSeed s) =>
    [
        ("no filter", "{}", s.Newest),
        ("account", SrchBody(("accountId", s.Everyday)), [s.Adjustment, s.JumboBills, s.HeijnCaps, s.Heijn]),
        ("category with its sub-categories", SrchBody(("categoryId", s.Food)), [s.HeijnTravel, s.HeijnCaps, s.Heijn]),
        ("sub-category", SrchBody(("categoryId", s.Food), ("subcategoryId", s.Groceries)), [s.HeijnTravel, s.Heijn]),
        ("uncategorised", SrchBody(("uncategorised", true)), [s.JumboTravel]),
        ("payee", SrchBody(("payee", "albert")), [s.HeijnTravel, s.HeijnCaps, s.Heijn]),
        ("from", SrchBody(("from", "2026-12-01")), [s.Adjustment, s.JumboBills, s.HeijnTravel, s.JumboTravel]),
        ("to", SrchBody(("to", "2026-11-05")), [s.HeijnCaps, s.Heijn]),
        ("one day", SrchBody(("from", "2026-12-05"), ("to", "2026-12-05")), [s.JumboBills, s.HeijnTravel]),
        ("date range", SrchBody(("from", "2026-11-05"), ("to", "2026-12-01")), [s.JumboTravel, s.HeijnCaps]),
        (
            "account, category and dates",
            SrchBody(("accountId", s.Everyday), ("categoryId", s.Food), ("from", "2026-11-01"), ("to", "2026-12-31")),
            [s.HeijnCaps]),
        (
            "all combined",
            SrchBody(
                ("accountId", s.Everyday), ("categoryId", s.Food), ("subcategoryId", s.Groceries), ("payee", "heijn"),
                ("from", "2026-10-01"), ("to", "2026-12-31")),
            [s.Heijn]),
    ];

    // ---- Story 1: the list ----

    [Fact]
    public async Task The_list_spans_the_accounts_newest_first()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var everyday = await CreateAsync(stack, space, "Everyday");
        var yen = await CreateAsync(stack, space, "Yen", """{"name":"Yen","currency":"JPY"}""");
        var food = await CatCreateAsync(stack, space, "Food");
        var groceries = await CatSubCreateAsync(stack, space, food, "Groceries");
        var spent = await SrchAddAsync(stack, space, clock, everyday, "2026-12-03", "Albert Heijn", food, groceries);
        var refund = await SrchAddAsync(stack, space, clock, yen, "2026-12-05", "Refund", minor: 5000, currency: "JPY", direction: "income");

        var page = await SrchAsync(stack, space);

        page.Items.Should().Equal(
            new SrchLine(refund, yen, "2026-12-05", "income", "ordinary", 5000, "JPY", "Refund", null, null),
            new SrchLine(spent, everyday, "2026-12-03", "spending", "ordinary", 4550, "EUR", "Albert Heijn", food, groceries));
        page.Count.Should().Be(2);
        page.PageSize.Should().Be(50);
        page.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task Equal_dates_keep_one_order()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var first = await CreateAsync(stack, space, "Everyday");
        var second = await CreateAsync(stack, space, "Travel");
        var ids = new List<string>();
        foreach (var account in new[] { first, second, first })
        {
            ids.Add(await SrchAddAsync(stack, space, clock, account, "2026-12-05", "Shop"));
        }

        ids.Reverse();
        (await SrchAsync(stack, space)).Ids.Should().Equal(ids);
        (await SrchAsync(stack, space)).Ids.Should().Equal(ids);
    }

    [Fact]
    public async Task Show_more_reaches_every_transaction_once()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var first = await CreateAsync(stack, space, "Everyday");
        var second = await CreateAsync(stack, space, "Travel");
        var seeded = new List<(string Date, int Sequence, string Id)>();
        for (var i = 0; i < 120; i++)
        {
            var date = "2026-11-0" + ((i % 5) + 1).ToString(CultureInfo.InvariantCulture);
            seeded.Add((date, i, await SrchAddAsync(stack, space, clock, i % 3 == 0 ? second : first, date, "Shop")));
        }

        var expected = seeded.OrderByDescending(x => x.Date, StringComparer.Ordinal).ThenByDescending(x => x.Sequence)
            .Select(x => x.Id).ToList();

        foreach (var size in new[] { 10, 50, 100 })
        {
            var seen = new List<string>();
            string? cursor = null;
            do
            {
                var page = await SrchAsync(stack, space, SrchBody(("pageSize", size), ("cursor", cursor)));
                page.Count.Should().Be(120, "the count is of all results, on every page of size {0}", size);
                page.PageSize.Should().Be(size);
                page.Items.Should().HaveCount(Math.Min(size, 120 - seen.Count));
                seen.AddRange(page.Ids);
                cursor = page.NextCursor;
            }
            while (cursor is not null);

            seen.Should().Equal(expected, "no repeat and no gap at page size {0}", size);
        }

        // An empty page behind a cursor still counts every match: the newest day's lines all lie before this position.
        var deep = await SrchAsync(stack, space, SrchBody(("pageSize", 100)));
        var beyond = await SrchAsync(stack, space, SrchBody(("from", "2026-11-05"), ("cursor", deep.NextCursor)));
        beyond.Items.Should().BeEmpty();
        beyond.Count.Should().Be(24);

        // A delete and an add between pages repeat and drop nothing that kept its position.
        var one = await SrchAsync(stack, space);
        using (await TxDeleteAsync(stack, space, expected[60]))
        {
        }

        await SrchAddAsync(stack, space, clock, first, "2026-12-05", "Newer");
        var two = await SrchAsync(stack, space, SrchBody(("cursor", one.NextCursor)));
        var three = await SrchAsync(stack, space, SrchBody(("cursor", two.NextCursor)));

        one.Ids.Concat(two.Ids).Concat(three.Ids).Should().Equal(expected.Where(id => id != expected[60]));
        three.NextCursor.Should().BeNull();
        three.Count.Should().Be(120);
    }

    /// <summary>G2 Q4: an undo, a delete, an add and two category changes between pages repeat and drop no line that kept its position.</summary>
    [Fact]
    public async Task A_change_between_pages_repeats_and_drops_no_line_that_kept_its_position()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        var food = await CatCreateAsync(stack, space, "Food");
        var newest = new List<string>();
        for (var i = 0; i < 25; i++)
        {
            newest.Insert(0, await SrchAddAsync(stack, space, clock, account, "2026-12-05", "Albert Heijn"));
        }

        using (await TxDeleteAsync(stack, space, newest[15]))
        {
        }

        var one = await SrchAsync(stack, space, SrchBody(("pageSize", 10)));
        one.Ids.Should().Equal(newest.Take(10));

        using (var undone = await TxUndoAsync(stack, space, newest[15]))
        {
            undone.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (await TxDeleteAsync(stack, space, newest[12]))
        {
        }

        await SrchAddAsync(stack, space, clock, account, "2026-12-05", "Newer");

        // One line already shown and one not yet shown.
        foreach (var id in new[] { newest[3], newest[17] })
        {
            using var document = await TxGetAsync(stack, space, id);
            var version = document.RootElement.GetProperty("version").GetString()!;
            using var edited = await TxPutAsync(stack, space, id, CatEditBody(version, account, food, null));
            edited.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var two = await SrchAsync(stack, space, SrchBody(("pageSize", 10), ("cursor", one.NextCursor)));
        var three = await SrchAsync(stack, space, SrchBody(("pageSize", 10), ("cursor", two.NextCursor)));

        one.Ids.Concat(two.Ids).Concat(three.Ids).Should().Equal(newest.Where(id => id != newest[12]));
        three.NextCursor.Should().BeNull();
        three.Count.Should().Be(25);
    }

    // ---- Story 2 and Story 5: every filter, two tenants (M477-01 (a), (c), (d)) ----

    [Fact]
    public async Task Two_tenants_every_filter()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var spaceA = Space.New();
        var spaceB = Space.New();
        var a = await SrchSeedAsync(stack, spaceA, clock);
        var b = await SrchSeedAsync(stack, spaceB, clock);
        await stack.SeedMemberAsync(spaceA);

        foreach (var (space, seed) in new[] { (spaceA, a), (spaceB, b) })
        {
            foreach (var (label, body, expected) in SrchFilters(seed))
            {
                var page = await SrchAsync(stack, space, body);

                page.Ids.Should().Equal(expected, label);
                page.Count.Should().Be(expected.Count, label);
                page.NextCursor.Should().BeNull(label);
            }
        }

        // A balance adjustment is listed with no payee and no category.
        var adjustment = (await SrchAsync(stack, spaceA)).Items[0];
        adjustment.Should().Be(new SrchLine(a.Adjustment, a.Everyday, "2026-12-07", "income", "balanceAdjustment", 20000, "EUR", null, null, null));

        // An owner and a member see the same list.
        foreach (var (label, body, _) in SrchFilters(a))
        {
            var owner = await SrchAsync(stack, spaceA, body);
            var member = await SrchAsync(stack, spaceA, body, spaceA.Member);
            member.Items.Should().Equal(owner.Items, label);
            member.Count.Should().Be(owner.Count, label);
        }
    }

    [Fact]
    public async Task A_foreign_cursor_shows_nothing_foreign()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var spaceA = Space.New();
        var spaceB = Space.New();
        var accountA = await CreateAsync(stack, spaceA, "Everyday");
        var accountB = await CreateAsync(stack, spaceB, "Everyday");
        for (var i = 0; i < 11; i++)
        {
            await SrchAddAsync(stack, spaceA, clock, accountA, "2026-12-05", "Albert Heijn");
        }

        var mine = new List<string>
        {
            await SrchAddAsync(stack, spaceB, clock, accountB, "2026-10-01", "Albert Heijn"),
            await SrchAddAsync(stack, spaceB, clock, accountB, "2026-10-02", "Albert Heijn"),
        };
        mine.Reverse();
        var cursor = (await SrchAsync(stack, spaceA, SrchBody(("pageSize", 10)))).NextCursor;
        cursor.Should().NotBeNull();

        var page = await SrchAsync(stack, spaceB, SrchBody(("cursor", cursor)));

        page.Ids.Should().Equal(mine);
        page.Count.Should().Be(2);
    }

    [Fact]
    public async Task Another_spaces_id_is_like_a_missing_one()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var spaceA = Space.New();
        var spaceB = Space.New();

        var deletedAccount = await CreateAsync(stack, spaceA, "Spare");
        using (var removed = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{deletedAccount}", spaceA.Owner, spaceA.Tenant))
        {
            removed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var account = await CreateAsync(stack, spaceA, "Everyday");
        var emptyAccount = await CreateAsync(stack, spaceA, "Travel");
        var food = await CatCreateAsync(stack, spaceA, "Food");
        var groceries = await CatSubCreateAsync(stack, spaceA, food, "Groceries");
        var moved = await CatSubCreateAsync(stack, spaceA, food, "Moved");
        var deletedSub = await CatSubCreateAsync(stack, spaceA, food, "Gone sub");
        var empty = await CatCreateAsync(stack, spaceA, "Empty");
        var deletedCategory = await CatCreateAsync(stack, spaceA, "Gone");
        foreach (var path in new[] { $"{Cats}/{deletedCategory}", $"{Subs}/{deletedSub}" })
        {
            using var removed = await CatDeleteAsync(stack, spaceA, path);
            removed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        for (var i = 0; i < 11; i++)
        {
            await SrchAddAsync(stack, spaceA, clock, account, "2026-12-05", "Albert Heijn", food, groceries);
        }

        await SrchAddAsync(stack, spaceA, clock, account, "2026-12-05", "Albert Heijn", food, moved);
        using (var move = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{moved}/category", spaceA.Owner, spaceA.Tenant, CatTarget(empty)))
        {
            move.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var foreignAccount = await CreateAsync(stack, spaceB, "Everyday");
        var foreignCategory = await CatCreateAsync(stack, spaceB, "Food");
        var foreignSub = await CatSubCreateAsync(stack, spaceB, foreignCategory, "Groceries");
        await SrchAddAsync(stack, spaceB, clock, foreignAccount, "2026-12-05", "Albert Heijn", foreignCategory, foreignSub);
        var unknown = Guid.CreateVersion7().ToString("D");

        var cursor = (await SrchAsync(stack, spaceA, SrchBody(("pageSize", 10)))).NextCursor;
        cursor.Should().NotBeNull();

        var cases = new List<(string Label, (string Name, object? Value)[] Members)>
        {
            ("unknown account", [("accountId", unknown)]),
            ("deleted account", [("accountId", deletedAccount)]),
            ("another space's account", [("accountId", foreignAccount)]),
            ("unknown category", [("categoryId", unknown)]),
            ("deleted category", [("categoryId", deletedCategory)]),
            ("another space's category", [("categoryId", foreignCategory)]),
            ("unknown sub-category", [("categoryId", food), ("subcategoryId", unknown)]),
            ("deleted sub-category", [("categoryId", food), ("subcategoryId", deletedSub)]),
            ("another space's sub-category", [("categoryId", food), ("subcategoryId", foreignSub)]),
            ("moved sub-category", [("categoryId", food), ("subcategoryId", moved)]),
            ("own account, foreign category", [("accountId", account), ("categoryId", foreignCategory)]),
            ("foreign account, own category", [("accountId", foreignAccount), ("categoryId", food)]),
            ("foreign category, own sub-category", [("categoryId", foreignCategory), ("subcategoryId", groceries)]),
            ("foreign pair", [("categoryId", foreignCategory), ("subcategoryId", foreignSub)]),
        };

        var shapes = new List<string>();
        foreach (var (label, members) in cases)
        {
            foreach (var after in new[] { null, cursor })
            {
                using var response = await SrchRawAsync(stack, spaceA, SrchBody([.. members, ("cursor", after)]));
                response.StatusCode.Should().Be(HttpStatusCode.NotFound, "{0}, cursor {1}", label, after is not null);
                response.Headers.CacheControl!.NoStore.Should().BeTrue(label);
                shapes.Add(await ShapeAsync(response));
            }
        }

        shapes.Should().HaveCount(28);
        shapes.Distinct().Should().ContainSingle("one generic body for every id that is not the caller's")
            .Which.Should().NotContain("code=");

        // The caller's own ids that match no row are an empty page, never a 404.
        foreach (var body in new[]
        {
            SrchBody(("accountId", emptyAccount)),
            SrchBody(("categoryId", empty), ("payee", "nobody")),
            SrchBody(("accountId", emptyAccount), ("categoryId", food), ("subcategoryId", groceries), ("cursor", cursor)),
            SrchBody(("categoryId", empty), ("subcategoryId", moved), ("to", "2026-01-01")),
            SrchBody(("payee", "lidl")),
        })
        {
            var page = await SrchAsync(stack, spaceA, body);
            page.Items.Should().BeEmpty(body);
            page.Count.Should().Be(0, body);
            page.NextCursor.Should().BeNull(body);
        }
    }

    [Fact]
    public async Task No_tenant_no_rows()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow),
            services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        await stack.ProvisionAsync(space);
        commands.Clear();

        foreach (var (label, subject, tenant) in new (string, string, string?)[]
        {
            ("not a member", Canaries.Unique("stranger"), space.Tenant),
            ("no tenant claim", Canaries.Unique("nobody"), null),
            ("a malformed tenant claim", space.Owner, "not-a-tenant"),
        })
        {
            using var response = await stack.SendAsync(HttpMethod.Post, Search, subject, tenant, "{}");
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, label);
            response.Headers.CacheControl!.NoStore.Should().BeTrue(label);
        }

        commands.Texts.Should().BeEmpty("the refusal comes before any ledger query");

        // Not vacuous: the same interceptor sees the owner's search.
        await SrchAsync(stack, space);
        commands.Texts.Should().NotBeEmpty();
    }

    [Fact]
    public async Task The_entitlement_is_missing()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAsync(
            configureServices: s =>
            {
                s.RemoveAll<IEntitlementService>();
                s.AddScoped<IEntitlementService, DenyEveryFeature>();
                s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands));
            });
        var space = Space.New();

        using var response = await SrchRawAsync(stack, space, "{}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        commands.Texts.Should().BeEmpty();
    }

    // ---- Story 3: the payee filter (M477-03 (b), (c)) ----

    [Fact]
    public async Task Part_of_the_name_ignoring_case_and_Unicode_form_with_every_character_taken_literally()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        foreach (var payee in new[]
        {
            "Albert Heijn", "ALBERT HEIJN 1521", "Jumbo", "Caf\u00E9 Noord", "100% Juice", "1000 Juice",
            "a_b", "axb", "back\\slash", "backslash", "\u0130stanbul Market",
        })
        {
            await SrchAddAsync(stack, space, clock, account, "2026-12-05", payee);
        }

        string[] all =
        [
            "Albert Heijn", "ALBERT HEIJN 1521", "Jumbo", "Caf\u00E9 Noord", "100% Juice", "1000 Juice",
            "a_b", "axb", "back\\slash", "backslash", "\u0130stanbul Market",
        ];
        var cases = new (string Typed, string[] Expected)[]
        {
            ("albert", ["Albert Heijn", "ALBERT HEIJN 1521"]),
            ("Heijn 15", ["ALBERT HEIJN 1521"]),
            ("jumbo", ["Jumbo"]),
            ("lidl", []),
            ("  Jumbo  ", ["Jumbo"]),
            ("   ", all),
            (string.Empty, all),
            ("cafe\u0301", ["Caf\u00E9 Noord"]),
            ("CAF\u00C9", ["Caf\u00E9 Noord"]),
            ("100%", ["100% Juice"]),
            ("%", ["100% Juice"]),
            ("_", ["a_b"]),
            ("a_b", ["a_b"]),
            ("\\", ["back\\slash"]),
            ("k\\s", ["back\\slash"]),
            ("istanbul", ["\u0130stanbul Market"]),
            ("\u0130STANBUL", ["\u0130stanbul Market"]),
        };

        foreach (var (typed, expected) in cases)
        {
            var page = await SrchAsync(stack, space, SrchBody(("payee", typed)));

            page.Items.Select(i => i.Payee).Should().BeEquivalentTo(expected, "typed [{0}]", typed);
            page.Count.Should().Be(expected.Length, "typed [{0}]", typed);
        }

        // 80 scalar values outside the basic plane (160 UTF-16 units) are accepted.
        var astral = string.Concat(Enumerable.Repeat("\U0001F600", 80));
        (await SrchAsync(stack, space, SrchBody(("payee", astral)))).Count.Should().Be(0);
    }

    // ---- Story 4: private and strict (M477-02, M477-03, M477-04) ----

    [Fact]
    public async Task The_API_reads_no_filter_from_the_query_string()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        var food = await CatCreateAsync(stack, space, "Food");
        for (var i = 0; i < 11; i++)
        {
            await SrchAddAsync(stack, space, clock, account, "2026-12-05", "Albert Heijn");
        }

        var plain = await SrchAsync(stack, space);
        var queried = await SrchAsync(
            stack,
            space,
            path: $"{Search}?accountId={Guid.CreateVersion7():D}&payee=zzz&categoryId={food}&subcategoryId={food}" +
                "&uncategorised=false&from=2027-01-01&to=2020-01-01&pageSize=10&cursor=abc");

        queried.Items.Should().Equal(plain.Items);
        queried.Count.Should().Be(plain.Count).And.Be(11);
        queried.PageSize.Should().Be(50);
        queried.NextCursor.Should().BeNull();
    }

    public static TheoryData<string> SrchStrictGroups => new() { "body", "payee", "paging" };

    private static List<(string Label, string Body, string Code)> SrchRefusals(string group)
    {
        const string body = "ledger.body_invalid";
        const string payee = "ledger.payee_filter_invalid";
        const string size = "ledger.page_size_invalid";
        const string cursor = "ledger.cursor_invalid";
        const string range = "ledger.date_range_invalid";
        var id = "0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c";

        return group switch
        {
            "body" =>
            [
                ("not JSON", "CNRY477 not json", body),
                ("an empty body", string.Empty, body),
                ("the null literal", "null", body),
                ("an array", "[]", body),
                ("an unknown member", """{"tenantId":"CNRY477"}""", body),
                ("a duplicate member", """{"payee":"CNRY477","payee":"b"}""", body),
                ("a string page size", """{"pageSize":"50"}""", body),
                ("a null page size", """{"pageSize":null}""", body),
                ("a null uncategorised", """{"uncategorised":null}""", body),
                ("too deep", """{"payee":{"a":{"b":{"c":{"d":{"e":"CNRY477"}}}}}}""", body),
                ("a bad account id", """{"accountId":"CNRY477"}""", body),
                ("an empty id", """{"accountId":""}""", body),
                ("an id in braces", $$"""{"categoryId":"{{{id}}}"}""", body),
                ("an id with no hyphens", SrchBody(("categoryId", id.Replace("-", string.Empty, StringComparison.Ordinal))), body),
                ("the empty uuid", SrchBody(("accountId", Guid.Empty.ToString("D"))), body),
                ("a sub-category without a category", SrchBody(("subcategoryId", id)), body),
                ("uncategorised with a category", SrchBody(("uncategorised", true), ("categoryId", id)), body),
                ("uncategorised with a sub-category", SrchBody(("uncategorised", true), ("subcategoryId", id)), body),
                ("a bad date", """{"from":"CNRY477"}""", body),
                ("a date that does not exist", """{"to":"2026-02-30"}""", body),
                ("a short date", """{"from":"26-1-1"}""", body),
                ("From after To", """{"from":"2026-12-31","to":"2026-12-01"}""", range),
                ("a body over 4 KiB", SrchBody(("payee", "CNRY477" + new string('x', 5000))), body),
            ],
            "payee" =>
            [
                ("a lone high surrogate", """{"payee":"CNRY477\uD800"}""", body),
                ("a lone low surrogate", """{"payee":"CNRY477\uDC00"}""", body),
                ("U+FFFE", """{"payee":"CNRY477\uFFFE"}""", payee),
                ("U+FDD0", """{"payee":"CNRY477\uFDD0"}""", payee),
                ("a C0 control character", """{"payee":"CNRY477\u0001x"}""", payee),
                ("81 characters", SrchBody(("payee", new string('x', 81))), payee),
                ("81 astral characters", SrchBody(("payee", string.Concat(Enumerable.Repeat("\U0001F600", 81)))), payee),
            ],
            _ =>
            [
                ("page size 25", """{"pageSize":25}""", size),
                ("page size 0", """{"pageSize":0}""", size),
                ("page size 101", """{"pageSize":101}""", size),
                ("a negative page size", """{"pageSize":-10}""", size),
                ("an empty cursor", """{"cursor":""}""", cursor),
                ("97 characters", SrchBody(("cursor", new string('A', 97))), cursor),
                ("not base64url", """{"cursor":"CNRY477!!"}""", cursor),
                ("ticks out of range", SrchBody(("cursor", SrchCursor($"2026-12-05|9000000000000000000|{id}"))), cursor),
                ("ticks over Int64", SrchBody(("cursor", SrchCursor($"2026-12-05|9999999999999999999|{id}"))), cursor),
                ("year zero", SrchBody(("cursor", SrchCursor($"0000-01-01|1|{id}"))), cursor),
            ],
        };
    }

    [Theory]
    [MemberData(nameof(SrchStrictGroups))]
    public async Task A_bad_body_is_refused(string group)
    {
        var logs = new ScopeAwareLogCapture();
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow),
            services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)),
            logging: l => l.AddProvider(logs));
        var space = Space.New();
        await stack.ProvisionAsync(space);
        commands.Clear();
        logs.Records.Clear();
        var auditBefore = await TxAuditCountAsync(stack);

        foreach (var (label, body, code) in SrchRefusals(group))
        {
            using var response = await SrchRawAsync(stack, space, body);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, label);
            response.Headers.CacheControl!.NoStore.Should().BeTrue(label);
            var text = await TxTextAsync(response);
            using var problem = JsonDocument.Parse(text);
            problem.RootElement.GetProperty("code").GetString().Should().Be(code, label);
            problem.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], label);
            text.Should().NotContain("CNRY477", "{0}: no input is echoed", label);
        }

        foreach (var contentType in new[] { "text/plain", "application/json; charset=utf-16" })
        {
            using var response = await stack.SendAsync(HttpMethod.Post, Search, space.Owner, space.Tenant, "{}", contentType);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, contentType);
            using var problem = await JsonAsync(response);
            problem.RootElement.GetProperty("code").GetString().Should().Be("ledger.body_invalid", contentType);
        }

        commands.Texts.Should().BeEmpty("every input is refused before a query");
        logs.Records.Should().NotContain(r => r.Level >= LogLevel.Error, "a refusal is never an exception log");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        (await TxRowCountAsync(stack)).Should().Be(0);
    }

    [Fact]
    public async Task A_search_body_over_4_KiB_with_no_Content_Length_is_refused()
    {
        var filter = new ReadOnlyBodyLimitStartupFilter(readOnlyFeature: false, kestrelLikeFeature: true);
        await using var stack = await StartAsync(
            configureServices: services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(filter));
        var space = Space.New();
        await stack.ProvisionAsync(space);

        using var response = await stack.SendChunkedAsync(
            HttpMethod.Post, Search, space.Owner, space.Tenant, SrchBody(("payee", new string('x', 5000))));

        filter.WritableFeature.Should().NotBeNull();
        filter.WritableFeature!.MaxRequestBodySize.Should().Be(4096);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var problem = await JsonAsync(response);
        problem.RootElement.GetProperty("code").GetString().Should().Be("ledger.body_invalid");
    }

    /// <summary>M477-04 (a), (c) and (d): an expired pending deletion stays, no row or audit record changes, only SELECTs run.</summary>
    [Fact]
    public async Task The_read_changes_nothing()
    {
        var clock = new FixedClock(ServerNow);
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            clock, services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        await SrchAddAsync(stack, space, clock, account, "2026-12-05", "Albert Heijn");
        var deleted = await SrchAddAsync(stack, space, clock, account, "2026-12-05", "Jumbo");
        using (await TxDeleteAsync(stack, space, deleted))
        {
        }

        clock.Now += Duration.FromSeconds(61);

        Task<List<string>> StateAsync() => stack.QueryAsync(
            "SELECT 't|' || id::text || '|' || xmin::text || '|' || version::text || '|' || (deleted_at IS NOT NULL)::text FROM ledger.transactions " +
            "UNION ALL SELECT 'a|' || id::text || '|' || xmin::text FROM ledger.accounts " +
            "UNION ALL SELECT 'b|' || id::text || '|' || xmin::text FROM ledger.account_books " +
            "UNION ALL SELECT 'p|' || id::text || '|' || xmin::text FROM ledger.payees ORDER BY 1");

        var before = await StateAsync();
        before.Should().Contain(r => r.StartsWith($"t|{deleted}|", StringComparison.Ordinal) && r.EndsWith("|true", StringComparison.Ordinal));
        var auditBefore = await TxAuditCountAsync(stack);
        commands.Clear();

        var page = await SrchAsync(stack, space);
        page.Count.Should().Be(1, "a deleted transaction is neither listed nor counted");
        page.Items.Should().ContainSingle();
        (await SrchAsync(stack, space, SrchBody(("payee", "jumbo")))).Count.Should().Be(0);
        using (var missing = await SrchRawAsync(stack, space, SrchBody(("accountId", Guid.CreateVersion7().ToString("D")))))
        {
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        commands.Texts.Should().NotBeEmpty();
        commands.Texts.Should().OnlyContain(sql => sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase));
        (await StateAsync()).Should().Equal(before, "no purge, no write, no version change");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);

        // The payee key is the database's own: nothing, the owner included, can write it.
        var write = () => stack.QueryAsync("UPDATE ledger.payees SET search_key = 'x'");
        (await write.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("428C9");
    }

    /// <summary>NFR-107 and M477-02 (a): no filter value in a log, scope, exception, span, metric, problem body or header.</summary>
    [Fact]
    public async Task Canary_values_leave_no_trace()
    {
        const string payeeCanary = "Zzcnry477 Payee";
        const string from = "2019-03-17";
        const string to = "2031-08-29";
        var clock = new FixedClock(ServerNow);
        var logs = new ScopeAwareLogCapture();
        await using var stack = await StartAtAsync(
            clock,
            logging: l =>
            {
                l.SetMinimumLevel(LogLevel.Trace);
                l.AddFilter<ScopeAwareLogCapture>(null, LogLevel.Trace);
                l.AddProvider(logs);
            });
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        var category = await CatCreateAsync(stack, space, "Food");
        var sub = await CatSubCreateAsync(stack, space, category, "Groceries");
        for (var i = 0; i < 11; i++)
        {
            await SrchAddAsync(stack, space, clock, account, "2026-11-05", payeeCanary, category, sub);
        }

        // #478, M478-02: a canary whose folded forms differ from the typed text.
        await SrchAddAsync(stack, space, clock, account, "2026-11-05", SrchAccentCanary, category, sub);

        var cursor = (await SrchAsync(stack, space, SrchBody(("pageSize", 10)))).NextCursor!;
        var unknown = Guid.CreateVersion7().ToString("D");
        logs.Records.Clear();
        using var telemetry = new Telemetry();
        var outward = new List<string>();
        var statuses = new List<HttpStatusCode>();

        async Task SendAsync(HttpStatusCode expected, string body, string? subject = null)
        {
            using var response = await SrchRawAsync(stack, space, body, subject);
            var text = await TxTextAsync(response);
            response.StatusCode.Should().Be(expected);
            statuses.Add(response.StatusCode);
            outward.AddRange(response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            outward.AddRange(response.Content.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            if (expected != HttpStatusCode.OK)
            {
                outward.Add(text);
            }
        }

        (string Name, object? Value)[] filters =
        [
            ("accountId", account), ("categoryId", category), ("subcategoryId", sub), ("payee", payeeCanary), ("from", from), ("to", to),
        ];

        await SendAsync(HttpStatusCode.OK, SrchBody(filters));
        await SendAsync(HttpStatusCode.OK, SrchBody([.. filters, ("pageSize", 10), ("cursor", cursor)]));
        await SendAsync(HttpStatusCode.OK, SrchBody(("payee", payeeCanary + " none"), ("accountId", account)));
        await SendAsync(HttpStatusCode.BadRequest, SrchBody([.. filters, (payeeCanary, payeeCanary)]));
        await SendAsync(HttpStatusCode.BadRequest, SrchBody(("accountId", account), ("payee", payeeCanary), ("from", to), ("to", from)));
        await SendAsync(HttpStatusCode.BadRequest, SrchBody(("accountId", account), ("payee", payeeCanary + "\u0001")));
        await SendAsync(HttpStatusCode.BadRequest, SrchBody([.. filters, ("pageSize", 25)]));
        await SendAsync(HttpStatusCode.BadRequest, SrchBody([.. filters, ("cursor", cursor + "A!")]));
        await SendAsync(HttpStatusCode.NotFound, SrchBody([.. filters, ("accountId", unknown)]));
        await SendAsync(HttpStatusCode.NotFound, SrchBody(("categoryId", unknown), ("payee", payeeCanary), ("cursor", cursor)));
        await SendAsync(HttpStatusCode.Forbidden, SrchBody(filters), Canaries.Unique("stranger"));

        foreach (var typed in new[] { SrchAccentCanary, SrchAccentCanary.Normalize(NormalizationForm.FormD) })
        {
            (await SrchAsync(stack, space, SrchBody(("payee", typed)))).Count.Should().Be(1, "the accented canary is found");
            await SendAsync(HttpStatusCode.OK, SrchBody(("payee", typed), ("accountId", account)));
            await SendAsync(HttpStatusCode.BadRequest, SrchBody(("payee", typed + "\u0001")));
            await SendAsync(HttpStatusCode.NotFound, SrchBody(("payee", typed), ("accountId", unknown)));
        }

        // Not vacuous.
        statuses.Should().Contain([HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.Forbidden]);
        logs.Records.Should().Contain(r => r.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
        logs.Records.Should().Contain(r => r.Category.Contains("Ledger", StringComparison.Ordinal));
        telemetry.Values.Should().Contain("decisya.ledger.operation=transaction_search").And.Contain("Ledger.SearchTransactions");

        string[] canaries =
        [
            "zzcnry477", from, to, cursor, .. SrchAccentForms,
            .. new[] { account, category, sub, unknown }.SelectMany(v => new[] { v, v.Replace("-", string.Empty, StringComparison.Ordinal) }),
        ];
        foreach (var canary in canaries)
        {
            outward.Should().NotContain(
                s => s.Contains(canary, StringComparison.OrdinalIgnoreCase), "no problem body or header may hold {0}", canary);
            logs.Records
                .Where(r => $"{r.Message}\n{r.StateText}\n{r.ExceptionText}".Contains(canary, StringComparison.OrdinalIgnoreCase))
                .Select(r => $"{r.Category}: {r.Message}")
                .Should().BeEmpty("no log record, scope or exception may hold {0}", canary);
            telemetry.Values.Should().NotContain(
                v => v.Contains(canary, StringComparison.OrdinalIgnoreCase), "no span, event or metric tag may hold {0}", canary);
        }

        var points = telemetry.MetricPoints.Where(p => p.Meter == "Decisya.Ledger").ToList();
        points.Should().NotBeEmpty();
        foreach (var point in points)
        {
            point.Tags.Keys.Should().BeEquivalentTo(["decisya.ledger.operation", "result", "decisya.ledger.reason"], point.Instrument);
        }
    }

    /// <summary>
    /// M477-02 (b), M477-03 (c) and G2's stop points: the page and the count are one statement with an uncorrelated count,
    /// every filter value is a bound parameter, and the payee match is <c>strpos</c> or an escaped <c>LIKE</c>.
    /// </summary>
    [Fact]
    public async Task The_search_is_one_statement_with_bound_parameters_and_a_literal_payee_match()
    {
        const string payee = "Cnry477 100%";
        const string from = "2026-11-02";
        const string to = "2026-11-28";
        var clock = new FixedClock(ServerNow);
        var capture = new SrchSqlCapture();
        await using var stack = await StartAtAsync(
            clock, services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(capture)));
        var space = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        var category = await CatCreateAsync(stack, space, "Food");
        var sub = await CatSubCreateAsync(stack, space, category, "Groceries");
        await SrchAddAsync(stack, space, clock, account, "2026-11-05", payee, category, sub);
        (string Name, object? Value)[] filters =
        [
            ("accountId", account), ("categoryId", category), ("subcategoryId", sub), ("payee", payee), ("from", from), ("to", to),
        ];
        string[] canaries =
        [
            "cnry477", from, to,
            .. new[] { account, category, sub }.SelectMany(v => new[] { v, v.Replace("-", string.Empty, StringComparison.Ordinal) }),
        ];

        void AssertClean(SrchCommand command)
        {
            foreach (var canary in canaries)
            {
                command.Text.Contains(canary, StringComparison.OrdinalIgnoreCase)
                    .Should().BeFalse("a filter value is bound, never inlined: {0} in {1}", canary, command.Text);
            }
        }

        capture.Clear();
        (await SrchAsync(stack, space, SrchBody(filters))).Count.Should().Be(1);

        var statement = capture.Commands.Should().ContainSingle("the page and the count are one statement").Which;
        AssertClean(statement);
        statement.Text.Should().ContainEquivalentOf("count(");
        statement.Plan.Should().Contain("InitPlan", "the count runs once, not once per row");
        statement.Text.ToUpperInvariant().Should().NotContain("ILIKE").And.NotContain("LOWER(").And.NotContain("UPPER(");
        var strings = statement.Values.OfType<string>().ToList();
        strings.Should().Contain(v => v.Contains("cnry477 100", StringComparison.Ordinal), "the payee is a parameter, folded");
        if (!statement.Text.Contains("strpos(", StringComparison.OrdinalIgnoreCase))
        {
            statement.Text.Should().Contain("LIKE @");
            strings.Should().Contain(v => v.Contains("100\\%", StringComparison.Ordinal), "the pattern's % is escaped");
        }

        statement.Values.Should().Contain(Guid.Parse(account)).And.Contain(Guid.Parse(category)).And.Contain(Guid.Parse(sub));

        // The provider may hand the parameter a date as any of these types; the value is what counts.
        var dates = statement.Values
            .Select(v => v switch
            {
                LocalDate local => new DateOnly(local.Year, local.Month, local.Day),
                DateOnly date => date,
                DateTime time => DateOnly.FromDateTime(time),
                _ => (DateOnly?)null,
            })
            .OfType<DateOnly>()
            .ToList();
        dates.Should().Contain(new DateOnly(2026, 11, 2)).And.Contain(new DateOnly(2026, 11, 28));

        // An empty page: the statement, then one existence check per given id, all with bound values.
        capture.Clear();
        (await SrchAsync(stack, space, SrchBody([.. filters, ("payee", payee + " none")]))).Count.Should().Be(0);
        capture.Commands.Should().HaveCount(4);
        foreach (var command in capture.Commands)
        {
            AssertClean(command);
        }
    }

    // ---- NFR-108 and NFR-100: reported, not gated ----

    /// <summary>10,000 transactions over 2,000 payees on one account, by SQL; every second one in the sub-category, when given.</summary>
    private static async Task SrchBulkSeedAsync(Stack stack, string accountId, string? subcategoryId)
    {
        var choice = subcategoryId is null ? "NULL::uuid" : $"CASE WHEN g % 2 = 0 THEN '{subcategoryId}'::uuid END";
        await stack.QueryAsync(
            $"WITH a AS (SELECT tenant_id, id FROM ledger.accounts WHERE id = '{accountId}'), " +
            "p AS (INSERT INTO ledger.payees (id, tenant_id, name, created_at) " +
            "SELECT gen_random_uuid(), a.tenant_id, 'Payee ' || n, now() FROM a, generate_series(1, 2000) AS n RETURNING id, name) " +
            "INSERT INTO ledger.transactions (id, tenant_id, account_id, kind, payee_id, occurred_on, amount_minor, currency, note, " +
            "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions, category_id, subcategory_id) " +
            "SELECT gen_random_uuid(), a.tenant_id, a.id, 'ordinary', p.id, DATE '2026-01-01' + (g % 300), -100 - g, 'EUR', NULL, " +
            "gen_random_uuid(), gen_random_uuid(), TIMESTAMPTZ '2026-01-01' + g * INTERVAL '1 millisecond', 1, NULL, NULL, 0, NULL, " +
            choice + " FROM a CROSS JOIN generate_series(1, 10000) AS g JOIN p ON p.name = 'Payee ' || (g % 2000 + 1)");
    }

    private static string SrchP95(string label, List<double> milliseconds)
    {
        milliseconds.Sort();
        var p95 = milliseconds[(int)Math.Ceiling(milliseconds.Count * 0.95) - 1];
        return string.Create(CultureInfo.InvariantCulture, $"{label}: p95 = {p95:F1} ms over {milliseconds.Count} sequential requests");
    }

    /// <summary>
    /// NFR-108 (the first page, unfiltered and with every filter combined, target p95 300 ms) and NFR-100 again for the extra
    /// index (add, edit, delete on an account with 10,000 transactions). Both are informational until a CI baseline exists: the
    /// times are written to the test output and nothing is asserted on them.
    /// </summary>
    [Fact]
    public async Task Search_and_write_times_on_10000_transactions_are_reported()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var other = Space.New();
        var account = await CreateAsync(stack, space, "Everyday");
        var category = await CatCreateAsync(stack, space, "Food");
        var sub = await CatSubCreateAsync(stack, space, category, "Groceries");
        var otherAccount = await CreateAsync(stack, other, "Everyday");
        await SrchBulkSeedAsync(stack, account, sub);
        await SrchBulkSeedAsync(stack, otherAccount, null);
        var report = new List<string>();

        foreach (var (label, body) in new[]
        {
            ("NFR-108 unfiltered", "{}"),
            (
                "NFR-108 every filter",
                SrchBody(
                    ("accountId", account), ("categoryId", category), ("subcategoryId", sub), ("payee", "Payee 1"),
                    ("from", "2026-01-01"), ("to", "2026-12-31"))),
        })
        {
            // Not vacuous, and the warm-up: the measured request finds rows.
            var first = await SrchAsync(stack, space, body);
            first.Items.Should().HaveCount(50, label);
            first.Count.Should().BeGreaterThan(50, label);

            var times = new List<double>();
            for (var i = 0; i < 200; i++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                using var response = await SrchRawAsync(stack, space, body);
                await TxTextAsync(response);
                times.Add(watch.Elapsed.TotalMilliseconds);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            report.Add(SrchP95(label, times));
        }

        var writes = new List<double>();
        for (var i = 0; i < 67; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (id, version) = await TxAddAsync(stack, space, account, "2026-12-05", "spending", 100);
            writes.Add(watch.Elapsed.TotalMilliseconds);

            watch.Restart();
            await TxEditOkAsync(stack, space, id, version, account, "2026-12-05", "spending", 200, "EUR", "Albert Heijn", null);
            writes.Add(watch.Elapsed.TotalMilliseconds);

            watch.Restart();
            using (await TxDeleteAsync(stack, space, id))
            {
            }

            writes.Add(watch.Elapsed.TotalMilliseconds);
        }

        report.Add(SrchP95("NFR-100 add, edit and delete", writes));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join(Environment.NewLine, report));
    }

    private sealed record SrchCommand(string Text, IReadOnlyList<object> Values, string Plan);

    /// <summary>Keeps each query the ledger context sends, its parameter values and the server's plan for it.</summary>
    private sealed class SrchSqlCapture : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<SrchCommand> _commands = new();

        private volatile bool _armed;

        public IReadOnlyList<SrchCommand> Commands => [.. _commands];

        /// <summary>Forgets what was captured and starts capturing. Arm it for searches only: EXPLAIN of a write batch would run its later statements.</summary>
        public void Clear()
        {
            _commands.Clear();
            _armed = true;
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!_armed)
            {
                return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
            }

            var parameters = command.Parameters.Cast<NpgsqlParameter>().ToList();
            var plan = new StringBuilder();
#pragma warning disable CA2100 // the text is the one EF has just built; its values stay parameters.
            await using (var explain = new NpgsqlCommand("EXPLAIN " + command.CommandText, (NpgsqlConnection)command.Connection!))
#pragma warning restore CA2100
            {
                foreach (var parameter in parameters)
                {
                    explain.Parameters.Add(parameter.Clone());
                }

                await using var reader = await explain.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    plan.AppendLine(reader.GetString(0));
                }
            }

            _commands.Enqueue(new SrchCommand(command.CommandText, [.. parameters.Select(p => p.Value!)], plan.ToString()));
            return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
