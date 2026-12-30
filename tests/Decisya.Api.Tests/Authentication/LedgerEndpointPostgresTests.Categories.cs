using System.Net;
using System.Text.Json;
using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Entitlements.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #460 (slice S1), G5: the server side of Stories 1 to 5 and 7 of <c>docs/requirements/460-ep-06-categories.md</c>
/// and the G3 MUSTs M460-01 and M460-05 over the real <c>Decisya.Api</c> host and a migrated Postgres database (the same
/// class as the #341 and #413 tests, so it shares their host and helpers). The parallel matrices (NFR-103) are in the
/// Ledger module's tests; the antiforgery refusal is in <c>Decisya.Bff.Tests.LedgerApiAntiforgeryTests</c>.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const string Cats = "/api/ledger/categories";
    private const string Subs = "/api/ledger/subcategories";

    // ---- helpers ----

    private static string CatName(string name) => JsonSerializer.Serialize(new { name });

    private static string CatTarget(string categoryId) => JsonSerializer.Serialize(new { categoryId });

    private static string CatTxBody(string accountId, string? categoryId, string? subcategoryId, long minor = 4550, string direction = "spending", string date = "2026-12-05") =>
        JsonSerializer.Serialize(new
        {
            accountId,
            date,
            direction,
            amount = new { amountMinor = minor, currency = "EUR" },
            payee = "Albert Heijn",
            note = (string?)null,
            categoryId,
            subcategoryId,
        });

    private static string CatEditBody(
        string version, string accountId, string? categoryId, string? subcategoryId, long minor = 4550, string currency = "EUR", string date = "2026-12-05") =>
        JsonSerializer.Serialize(new
        {
            version,
            accountId,
            date,
            direction = "spending",
            amount = new { amountMinor = minor, currency },
            payee = "Albert Heijn",
            note = (string?)null,
            categoryId,
            subcategoryId,
        });

    private static async Task<string> CatCreateAsync(Stack stack, Space space, string name, string? subject = null)
    {
        using var response = await stack.SendAsync(HttpMethod.Post, Cats, subject ?? space.Owner, space.Tenant, CatName(name));
        response.StatusCode.Should().Be(HttpStatusCode.Created, name);
        using var body = await JsonAsync(response);
        return body.RootElement.GetProperty("id").GetGuid().ToString("D");
    }

    private static async Task<string> CatSubCreateAsync(Stack stack, Space space, string categoryId, string name, string? subject = null)
    {
        using var response = await stack.SendAsync(
            HttpMethod.Post, $"{Cats}/{categoryId}/subcategories", subject ?? space.Owner, space.Tenant, CatName(name));
        response.StatusCode.Should().Be(HttpStatusCode.Created, name);
        using var body = await JsonAsync(response);
        return body.RootElement.GetProperty("id").GetGuid().ToString("D");
    }

    private static async Task<JsonDocument> CatListAsync(Stack stack, Space space, string? subject = null)
    {
        using var response = await stack.SendAsync(HttpMethod.Get, Cats, subject ?? space.Owner, space.Tenant);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await JsonAsync(response);
    }

    private static JsonElement CatOf(JsonDocument list, string name) =>
        list.RootElement.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

    private static List<string> CatNames(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetProperty("name").GetString()!)];

    private static void CatAssertUsage(JsonElement usage, int used, int limit)
    {
        usage.GetProperty("used").GetInt32().Should().Be(used);
        usage.GetProperty("limit").GetInt32().Should().Be(limit);
    }

    private static string? CatIdOf(JsonElement element, string member)
    {
        var value = element.GetProperty(member);
        return value.ValueKind == JsonValueKind.Null ? null : value.GetGuid().ToString("D");
    }

    private static void CatAssertChoice(JsonElement transaction, string? categoryId, string? subcategoryId)
    {
        CatIdOf(transaction, "categoryId").Should().Be(categoryId);
        CatIdOf(transaction, "subcategoryId").Should().Be(subcategoryId);
    }

    private static async Task<(string Id, string Version)> CatAddAsync(
        Stack stack, Space space, string accountId, string? categoryId, string? subcategoryId, string? subject = null)
    {
        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, subject ?? space.Owner, space.Tenant, CatTxBody(accountId, categoryId, subcategoryId));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        return (body.RootElement.GetProperty("id").GetGuid().ToString("D"), body.RootElement.GetProperty("version").GetString()!);
    }

    private static Task<HttpResponseMessage> CatDeleteAsync(Stack stack, Space space, string path, string? subject = null) =>
        stack.SendAsync(HttpMethod.Delete, path, subject ?? space.Owner, space.Tenant, null, headers: TxConfirmed);

    /// <summary>Every category, sub-category and transaction choice of one space, as stored.</summary>
    private static Task<List<string>> CatStateAsync(Stack stack, string tenant) =>
        stack.QueryAsync(
            $"SELECT 'c|' || id::text || '|' || name FROM ledger.categories WHERE tenant_id = '{tenant}' " +
            $"UNION ALL SELECT 's|' || id::text || '|' || category_id::text || '|' || name FROM ledger.subcategories WHERE tenant_id = '{tenant}' " +
            "UNION ALL SELECT 't|' || id::text || '|' || coalesce(category_id::text, '-') || '|' || coalesce(subcategory_id::text, '-') || '|' || version::text " +
            $"|| '|' || last_edited_by::text FROM ledger.transactions WHERE tenant_id = '{tenant}' ORDER BY 1");

    private static async Task CatAssertRefusalAsync(HttpResponseMessage response, HttpStatusCode status, string code, string label = "")
    {
        response.StatusCode.Should().Be(status, label);
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be(code, label);
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], label);
    }

    private static async Task CatAssertLimitAsync(HttpResponseMessage response, string code)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be(code);
        body.RootElement.GetProperty("limit").GetInt32().Should().Be(5);
        body.RootElement.GetProperty("detail").GetString().Should().Contain("5", "the message names the limit");
    }

    // ---- Story 1: create within the plan's limits ----

    [Theory]
    [InlineData("owner")]
    [InlineData("member")]
    public async Task An_owner_or_a_member_creates_both_levels(string role)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.SeedMemberAsync(space);
        var who = role == "owner" ? space.Owner : space.Member;
        var auditBefore = await TxAuditCountAsync(stack);

        using var created = await stack.SendAsync(HttpMethod.Post, Cats, who, space.Tenant, CatName("Bills"));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        created.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var body = await JsonAsync(created);
        var id = body.RootElement.GetProperty("id").GetGuid().ToString("D");
        created.Headers.Location!.OriginalString.Should().Be($"{Cats}/{id}");
        var sub = await CatSubCreateAsync(stack, space, id, "Electricity", who);

        using var list = await CatListAsync(stack, space, who);
        CatAssertUsage(list.RootElement.GetProperty("usage"), 1, 5);
        var bills = CatOf(list, "Bills");
        CatAssertUsage(bills.GetProperty("subcategoryUsage"), 1, 5);
        CatNames(bills.GetProperty("subcategories")).Should().Equal("Electricity");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 2);
        (await stack.QueryAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id"))
            .Should().Equal($"ledger.category.create|{id}", $"ledger.subcategory.create|{sub}");
    }

    [Fact]
    public async Task The_name_is_checked_on_the_server_at_both_levels()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var parent = await CatCreateAsync(stack, space, "Parent");
        var auditBefore = await TxAuditCountAsync(stack);
        var before = await CatStateAsync(stack, space.Tenant);

        const string invalid = "ledger.category_name_invalid";
        const string body = "ledger.body_invalid";
        var cases = new List<(string Label, string Body, string Code)>
        {
            ("an empty name", CatName(string.Empty), invalid),
            ("a name of only spaces", CatName("   "), invalid),
            ("a name of 81 characters", CatName(new string('x', 81)), invalid),
            ("a control character", CatName("a\u0001b"), invalid),
            ("a line break", CatName("a\nb"), invalid),
            ("U+2028", CatName("a\u2028b"), invalid),
            ("U+2029", CatName("a\u2029b"), invalid),
            ("a bidirectional control", CatName("a\u202Eb"), invalid),
            ("a zero-width character", CatName("a\u200Bb"), invalid),
            ("a supplementary format character", CatName("a\U000E0041b"), invalid),
            ("only combining marks", CatName("\u0301\u0302"), invalid),
            ("only variation selectors", CatName("\uFE0F\uFE0F"), invalid),
            ("only U+115F", CatName("\u115F"), invalid),
            ("only U+1160", CatName("\u1160"), invalid),
            ("only U+3164", CatName("\u3164"), invalid),
            ("only U+FFA0", CatName("\uFFA0"), invalid),
            ("only U+2800", CatName("\u2800"), invalid),
            ("Uncategorised", CatName("uNcAtEgOrIsEd"), invalid),
            ("Uncategorized", CatName("UNCATEGORIZED"), invalid),
            ("a lone surrogate", "{\"name\":\"\\ud800\"}", body),
            ("a tenant member", "{\"name\":\"Ok\",\"tenantId\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\"}", body),
            ("an id member", "{\"name\":\"Ok\",\"id\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\"}", body),
            ("a colour member", "{\"name\":\"Ok\",\"colour\":\"red\"}", body),
            ("a parent member", "{\"name\":\"Ok\",\"parentId\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\"}", body),
            ("a missing name", "{}", body),
            ("a null name", "{\"name\":null}", body),
            ("a body above 4 KiB", CatName(new string('x', 5000)), body),
        };

        foreach (var (label, request, code) in cases)
        {
            using var category = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, request);
            await CatAssertRefusalAsync(category, HttpStatusCode.BadRequest, code, $"category with {label}");
            using var subcategory = await stack.SendAsync(HttpMethod.Post, $"{Cats}/{parent}/subcategories", space.Owner, space.Tenant, request);
            await CatAssertRefusalAsync(subcategory, HttpStatusCode.BadRequest, code, $"sub-category with {label}");
        }

        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before, "nothing is stored");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "no audit record is written");
    }

    [Fact]
    public async Task The_name_is_kept_as_typed()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();

        var id = await CatCreateAsync(stack, space, "  <b>Food</b> & drink  ");

        using var read = await stack.SendAsync(HttpMethod.Get, $"{Cats}/{id}", space.Owner, space.Tenant);
        read.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        using var body = await JsonAsync(read);
        body.RootElement.GetProperty("name").GetString().Should().Be("<b>Food</b> & drink");
        (await stack.ScalarAsync("SELECT name FROM ledger.categories")).Should().Be("<b>Food</b> & drink");
    }

    [Fact]
    public async Task A_name_already_in_use_at_the_same_place_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        await CatSubCreateAsync(stack, space, bills, "\u00C9lectricit\u00E9");
        var auditBefore = await TxAuditCountAsync(stack);
        var before = await CatStateAsync(stack, space.Tenant);

        using var category = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("bills "));
        using var upper = await stack.SendAsync(
            HttpMethod.Post, $"{Cats}/{bills}/subcategories", space.Owner, space.Tenant, CatName("\u00C9LECTRICIT\u00C9"));
        using var decomposed = await stack.SendAsync(
            HttpMethod.Post, $"{Cats}/{bills}/subcategories", space.Owner, space.Tenant, CatName("E\u0301lectricite\u0301"));

        await CatAssertRefusalAsync(category, HttpStatusCode.Conflict, "ledger.category_name_in_use");
        await CatAssertRefusalAsync(upper, HttpStatusCode.Conflict, "ledger.category_name_in_use");
        await CatAssertRefusalAsync(decomposed, HttpStatusCode.Conflict, "ledger.category_name_in_use");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    [Fact]
    public async Task The_same_name_is_allowed_in_different_places()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var home = await CatCreateAsync(stack, spaceA, "Home");
        await CatSubCreateAsync(stack, spaceA, home, "Insurance");
        var car = await CatCreateAsync(stack, spaceA, "Car");

        (await CatSubCreateAsync(stack, spaceA, car, "Insurance")).Should().NotBeEmpty();
        (await CatCreateAsync(stack, spaceB, "Home")).Should().NotBeEmpty();
    }

    [Fact]
    public async Task A_sub_category_has_no_children()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        var before = await CatStateAsync(stack, space.Tenant);

        using var underSub = await stack.SendAsync(
            HttpMethod.Post, $"{Cats}/{water}/subcategories", space.Owner, space.Tenant, CatName("Third level"));
        using var subRoute = await stack.SendAsync(
            HttpMethod.Post, $"{Subs}/{water}/subcategories", space.Owner, space.Tenant, CatName("Third level"));

        underSub.StatusCode.Should().Be(HttpStatusCode.NotFound, "a sub-category id is no category");
        subRoute.StatusCode.Should().Be(HttpStatusCode.NotFound, "no such route exists");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
    }

    [Fact]
    public async Task The_sixth_category_is_refused_with_a_message_that_names_the_limit()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        for (var i = 1; i <= 5; i++)
        {
            await CatCreateAsync(stack, space, $"Category {i}");
        }

        var auditBefore = await TxAuditCountAsync(stack);

        using var sixth = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("Category 6"));

        await CatAssertLimitAsync(sixth, "ledger.category_limit_reached");
        (await stack.CountAsync("SELECT count(*) FROM ledger.categories")).Should().Be(5);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    [Fact]
    public async Task The_sixth_sub_category_of_one_category_is_refused_and_only_there()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var full = await CatCreateAsync(stack, space, "Full");
        var other = await CatCreateAsync(stack, space, "Other");
        for (var i = 1; i <= 5; i++)
        {
            await CatSubCreateAsync(stack, space, full, $"Full {i}");
        }

        for (var i = 1; i <= 4; i++)
        {
            await CatSubCreateAsync(stack, space, other, $"Other {i}");
        }

        using var sixth = await stack.SendAsync(HttpMethod.Post, $"{Cats}/{full}/subcategories", space.Owner, space.Tenant, CatName("Full 6"));

        await CatAssertLimitAsync(sixth, "ledger.subcategory_limit_reached");
        (await CatSubCreateAsync(stack, space, other, "Other 5")).Should().NotBeEmpty();
        (await stack.CountAsync($"SELECT count(*) FROM ledger.subcategories WHERE category_id = '{full}'")).Should().Be(5);
    }

    [Fact]
    public async Task Deleting_frees_a_place()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var ids = new List<string>();
        for (var i = 1; i <= 5; i++)
        {
            ids.Add(await CatCreateAsync(stack, space, $"Category {i}"));
        }

        var subs = new List<string>();
        for (var i = 1; i <= 5; i++)
        {
            subs.Add(await CatSubCreateAsync(stack, space, ids[0], $"Sub {i}"));
        }

        using (var deleted = await CatDeleteAsync(stack, space, $"{Subs}/{subs[0]}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await CatSubCreateAsync(stack, space, ids[0], "Sub 6")).Should().NotBeEmpty();

        using (var deleted = await CatDeleteAsync(stack, space, $"{Cats}/{ids[1]}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await CatCreateAsync(stack, space, "Category 6")).Should().NotBeEmpty();
    }

    [Fact]
    public async Task No_trial_override_or_setting_lifts_the_category_limits_before_the_paid_plan_ships()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var first = string.Empty;
        for (var i = 1; i <= 5; i++)
        {
            var id = await CatCreateAsync(stack, space, $"Category {i}");
            first = first.Length == 0 ? id : first;
        }

        for (var i = 1; i <= 5; i++)
        {
            await CatSubCreateAsync(stack, space, first, $"Sub {i}");
        }

        using (var trial = await stack.AdminAsync(HttpMethod.Post, $"/api/admin/tenants/{space.Tenant}/trial"))
        {
            trial.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using (var grant = await stack.AdminAsync(
            HttpMethod.Put, $"/api/admin/tenants/{space.Tenant}/overrides/forecasting.scenarios", """{"reason":"Pilot"}"""))
        {
            grant.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using var category = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("Category 6"));
        using var subcategory = await stack.SendAsync(HttpMethod.Post, $"{Cats}/{first}/subcategories", space.Owner, space.Tenant, CatName("Sub 6"));

        await CatAssertLimitAsync(category, "ledger.category_limit_reached");
        await CatAssertLimitAsync(subcategory, "ledger.subcategory_limit_reached");
    }

    [Fact]
    public async Task A_space_above_the_limits_keeps_everything()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var ids = Enumerable.Range(0, 7).Select(_ => Guid.CreateVersion7().ToString("D")).ToList();
        await stack.QueryAsync(
            "INSERT INTO ledger.category_books (id, tenant_id, lock_version, starter_offer, created_at) " +
            $"VALUES (gen_random_uuid(), '{space.Tenant}', 0, 'withdrawn', now())");
        for (var i = 0; i < ids.Count; i++)
        {
            await stack.QueryAsync(
                $"INSERT INTO ledger.categories (id, tenant_id, name, created_at) VALUES ('{ids[i]}', '{space.Tenant}', 'Seed {i}', now())");
        }

        var seededSubs = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var id = Guid.CreateVersion7().ToString("D");
            seededSubs.Add(id);
            var parent = i < 8 ? ids[0] : ids[1];
            await stack.QueryAsync(
                $"INSERT INTO ledger.subcategories (id, tenant_id, category_id, name, created_at) VALUES ('{id}', '{space.Tenant}', '{parent}', 'Sub {i}', now())");
        }

        using (var list = await CatListAsync(stack, space))
        {
            CatAssertUsage(list.RootElement.GetProperty("usage"), 7, 5);
            list.RootElement.GetProperty("categories").GetArrayLength().Should().Be(7);
            CatAssertUsage(CatOf(list, "Seed 0").GetProperty("subcategoryUsage"), 8, 5);
        }

        await CatAddAsync(stack, space, accountId, ids[6], null);
        await CatAddAsync(stack, space, accountId, ids[0], seededSubs[7]);

        using var category = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("One more"));
        using var crowded = await stack.SendAsync(HttpMethod.Post, $"{Cats}/{ids[0]}/subcategories", space.Owner, space.Tenant, CatName("One more"));
        using var movedIn = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{seededSubs[8]}/category", space.Owner, space.Tenant, CatTarget(ids[0]));
        await CatAssertLimitAsync(category, "ledger.category_limit_reached");
        await CatAssertLimitAsync(crowded, "ledger.subcategory_limit_reached");
        await CatAssertLimitAsync(movedIn, "ledger.subcategory_limit_reached");

        (await CatSubCreateAsync(stack, space, ids[1], "Room here")).Should().NotBeEmpty("it holds 2");
        (await stack.CountAsync("SELECT count(*) FROM ledger.categories")).Should().Be(7);
        (await stack.CountAsync("SELECT count(*) FROM ledger.subcategories")).Should().Be(11, "nothing is deleted");
    }

    [Fact]
    public async Task A_space_without_the_key_is_refused()
    {
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow),
            services: services =>
            {
                services.RemoveAll<IEntitlementService>();
                services.AddScoped<IEntitlementService, DenyEveryFeature>();
            });
        var space = Space.New();

        using var list = await stack.SendAsync(HttpMethod.Get, Cats, space.Owner, space.Tenant);
        using var create = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("Bills"));

        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        create.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var entry = Guid.CreateVersion7().ToString("D");
        foreach (var path in new[] { $"{Cats}/{entry}/favourite", $"{Subs}/{entry}/favourite" })
        {
            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Delete })
            {
                using var favourite = await stack.SendAsync(method, path, space.Owner, space.Tenant);
                favourite.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
            }
        }

        (await stack.CountAsync("SELECT count(*) FROM ledger.categories")).Should().Be(0);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(0);
    }

    // ---- Story 2: rename ----

    [Theory]
    [InlineData("category")]
    [InlineData("sub-category")]
    public async Task A_rename_shows_on_every_transaction_that_uses_it(string level)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        var sub = level == "sub-category" ? water : null;
        for (var i = 0; i < 3; i++)
        {
            await CatAddAsync(stack, space, accountId, bills, sub);
        }

        var before = (await CatStateAsync(stack, space.Tenant)).Where(r => r.StartsWith("t|", StringComparison.Ordinal)).ToList();
        var balance = await TxBalanceAsync(stack, space, accountId);
        var auditBefore = await TxAuditCountAsync(stack);
        var path = level == "category" ? $"{Cats}/{bills}/name" : $"{Subs}/{water}/name";

        using var renamed = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatName("Groceries"));

        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(renamed);
        body.RootElement.GetProperty("name").GetString().Should().Be("Groceries");
        body.RootElement.GetProperty("transactionCount").GetInt32().Should().Be(3);
        using var list = await CatListAsync(stack, space);
        var category = CatOf(list, level == "category" ? "Groceries" : "Bills");
        if (level == "sub-category")
        {
            CatNames(category.GetProperty("subcategories")).Should().Equal("Groceries");
        }

        using var register = await TxListAsync(stack, space, accountId);
        foreach (var item in register.RootElement.GetProperty("items").EnumerateArray())
        {
            CatAssertChoice(item, bills, sub);
        }

        (await CatStateAsync(stack, space.Tenant)).Where(r => r.StartsWith("t|", StringComparison.Ordinal)).Should().Equal(before, "no transaction is written");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(balance);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be(level == "category" ? $"ledger.category.rename|{bills}" : $"ledger.subcategory.rename|{water}");
    }

    [Fact]
    public async Task A_change_of_letter_case_only_is_a_rename()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var food = await CatCreateAsync(stack, space, "food");
        var bread = await CatSubCreateAsync(stack, space, food, "bread");

        using var category = await stack.SendAsync(HttpMethod.Put, $"{Cats}/{food}/name", space.Owner, space.Tenant, CatName("Food"));
        using var subcategory = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{bread}/name", space.Owner, space.Tenant, CatName("Bread"));

        category.StatusCode.Should().Be(HttpStatusCode.OK);
        subcategory.StatusCode.Should().Be(HttpStatusCode.OK);
        (await stack.ScalarAsync("SELECT name FROM ledger.categories")).Should().Be("Food");
        (await stack.ScalarAsync("SELECT name FROM ledger.subcategories")).Should().Be("Bread");
    }

    [Fact]
    public async Task A_refused_rename_changes_nothing()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        await CatCreateAsync(stack, space, "Food");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        await CatSubCreateAsync(stack, space, bills, "Gas");
        var before = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);

        foreach (var (path, taken, own) in new[] { ($"{Cats}/{bills}/name", "FOOD", "Bills"), ($"{Subs}/{water}/name", "gas", "Water") })
        {
            using var invalid = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatName("Uncategorised"));
            using var inUse = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatName(taken));
            using var unchanged = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatName(own));

            await CatAssertRefusalAsync(invalid, HttpStatusCode.BadRequest, "ledger.category_name_invalid", path);
            await CatAssertRefusalAsync(inUse, HttpStatusCode.Conflict, "ledger.category_name_in_use", path);
            await CatAssertRefusalAsync(unchanged, HttpStatusCode.Conflict, "ledger.category_unchanged", path);
        }

        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // Story 2 "A member cannot rename", Story 4 "A member cannot move", Story 7 "Controls by role" (server half); M460-01 (c).
    [Fact]
    public async Task A_member_cannot_rename_move_or_delete_a_category_or_a_sub_category()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var car = await CatCreateAsync(stack, space, "Car");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        await stack.SeedMemberAsync(space);
        var before = await CatStateAsync(stack, space.Tenant);
        var books = await stack.QueryAsync("SELECT lock_version::text FROM ledger.category_books");
        var auditBefore = await TxAuditCountAsync(stack);

        foreach (var (method, path, request) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Put, $"{Cats}/{bills}/name", CatName("Hijacked")),
            (HttpMethod.Put, $"{Subs}/{water}/name", CatName("Hijacked")),
            (HttpMethod.Put, $"{Subs}/{water}/category", CatTarget(car)),
            (HttpMethod.Delete, $"{Cats}/{bills}", null),
            (HttpMethod.Delete, $"{Subs}/{water}", null),
        })
        {
            using var response = await stack.SendAsync(method, path, space.Member, space.Tenant, request, headers: TxConfirmed);
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
        }

        using var list = await CatListAsync(stack, space, space.Member);
        list.RootElement.GetProperty("categories").GetArrayLength().Should().Be(2, "a member reads");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await stack.QueryAsync("SELECT lock_version::text FROM ledger.category_books")).Should().Equal(books, "no database write");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // ---- Story 3: the choice on a transaction ----

    [Fact]
    public async Task Add_a_transaction_with_each_of_the_three_choices()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");

        foreach (var (category, subcategory) in new (string?, string?)[] { (null, null), (bills, null), (bills, power) })
        {
            using var response = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, CatTxBody(accountId, category, subcategory));
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            using var body = await JsonAsync(response);
            CatAssertChoice(body.RootElement, category, subcategory);
            var id = body.RootElement.GetProperty("id").GetGuid().ToString("D");
            using var read = await TxGetAsync(stack, space, id);
            CatAssertChoice(read.RootElement, category, subcategory);
            using var register = await TxListAsync(stack, space, accountId);
            var line = register.RootElement.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid().ToString("D") == id);
            CatAssertChoice(line, category, subcategory);
        }

        // An old client that leaves both members out still creates an uncategorised transaction (G2 D9).
        using var old = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, TxRaw(accountId));
        old.StatusCode.Should().Be(HttpStatusCode.Created);
        using var oldBody = await JsonAsync(old);
        CatAssertChoice(oldBody.RootElement, null, null);
    }

    [Fact]
    public async Task An_edit_changes_only_the_category_choice()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        var food = await CatCreateAsync(stack, space, "Food");

        var rows = new (string? Before, string? BeforeSub, string? After, string? AfterSub)[]
        {
            (null, null, bills, null),
            (bills, null, bills, power),
            (bills, power, bills, null),
            (bills, power, food, null),
            (bills, null, null, null),
        };

        foreach (var row in rows)
        {
            var (id, version) = await CatAddAsync(stack, space, accountId, row.Before, row.BeforeSub);
            var balance = await TxBalanceAsync(stack, space, accountId);
            var auditBefore = await TxAuditCountAsync(stack);

            using var response = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, row.After, row.AfterSub));

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            using var body = await JsonAsync(response);
            CatAssertChoice(body.RootElement, row.After, row.AfterSub);
            body.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("you");
            body.RootElement.GetProperty("version").GetString().Should().NotBe(version, "a change of choice alone is a real edit");
            using var read = await TxGetAsync(stack, space, id);
            CatAssertChoice(read.RootElement, row.After, row.AfterSub);
            (await TxBalanceAsync(stack, space, accountId)).Should().Be(balance);
            (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        }

        // The same choice and the same values is still "unchanged".
        var (sameId, sameVersion) = await CatAddAsync(stack, space, accountId, bills, power);
        using var same = await TxPutAsync(stack, space, sameId, CatEditBody(sameVersion, accountId, bills, power));
        await CatAssertRefusalAsync(same, HttpStatusCode.Conflict, "ledger.transaction_unchanged");
    }

    [Fact]
    public async Task A_member_assigns_to_the_owners_transaction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        await stack.SeedMemberAsync(space);
        var bills = await CatCreateAsync(stack, space, "Bills");
        var (id, version) = await CatAddAsync(stack, space, accountId, null, null);

        using var response = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, bills, null), space.Member);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        CatAssertChoice(body.RootElement, bills, null);
        body.RootElement.GetProperty("createdBy").GetString().Should().Be("member");
        body.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("you");
    }

    // D17 (DP-2): the adjustment routes have no choice member; the ordinary edit route refuses an adjustment by its kind.
    [Fact]
    public async Task A_balance_adjustment_carries_no_category()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var bills = await CatCreateAsync(stack, space, "Bills");
        const string money = """{"newBalance":{"amountMinor":120000,"currency":"EUR"},"expectedBalance":{"amountMinor":100000,"currency":"EUR"}""";

        using (var add = await stack.SendAsync(
            HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", space.Owner, space.Tenant, $$"""{{money}},"categoryId":"{{bills}}"}"""))
        {
            await CatAssertRefusalAsync(add, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        (await TxRowCountAsync(stack)).Should().Be(0, "nothing is stored");

        string adjustment;
        string version;
        using (var created = await stack.SendAsync(
            HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", space.Owner, space.Tenant, money + "}"))
        {
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            using var body = await JsonAsync(created);
            var transaction = body.RootElement.GetProperty("transaction");
            adjustment = transaction.GetProperty("id").GetGuid().ToString("D");
            version = transaction.GetProperty("version").GetString()!;
            CatAssertChoice(transaction, null, null);
        }

        var before = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);
        using var edit = await stack.SendAsync(
            HttpMethod.Put, $"{Txs}/{adjustment}/balance-adjustment", space.Owner, space.Tenant,
            $$"""{"version":"{{version}}","accountId":"{{accountId}}","date":"2026-12-05","direction":"income","amount":{"amountMinor":1,"currency":"EUR"},"categoryId":"{{bills}}"}""");
        using var ordinary = await TxPutAsync(stack, space, adjustment, CatEditBody(version, accountId, bills, null));

        await CatAssertRefusalAsync(edit, HttpStatusCode.BadRequest, "ledger.body_invalid");
        await CatAssertRefusalAsync(ordinary, HttpStatusCode.Conflict, "ledger.transaction_kind_mismatch");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        using var register = await TxListAsync(stack, space, accountId);
        CatAssertChoice(register.RootElement.GetProperty("items").EnumerateArray().Single(), null, null);
    }

    [Fact]
    public async Task An_income_takes_the_same_list()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");

        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, CatTxBody(accountId, bills, null, direction: "income"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        CatAssertChoice(body.RootElement, bills, null);
    }

    [Fact]
    public async Task The_choice_survives_other_changes()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var yen = await CreateAsync(stack, space, "Yen", """{"name":"Yen","currency":"JPY"}""");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        var (id, version) = await CatAddAsync(stack, space, accountId, bills, power);

        using var amount = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, bills, power, minor: 9000));
        amount.StatusCode.Should().Be(HttpStatusCode.OK);
        using var amountBody = await JsonAsync(amount);
        CatAssertChoice(amountBody.RootElement, bills, power);
        var next = amountBody.RootElement.GetProperty("version").GetString()!;

        using var moved = await TxPutAsync(stack, space, id, CatEditBody(next, yen, bills, power, minor: 9000, currency: "JPY"));
        moved.StatusCode.Should().Be(HttpStatusCode.OK);
        using var movedBody = await JsonAsync(moved);
        CatAssertChoice(movedBody.RootElement, bills, power);
    }

    [Fact]
    public async Task Undo_of_a_transaction_delete_restores_the_choice()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        var (id, _) = await CatAddAsync(stack, space, accountId, bills, power);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        using var undo = await TxUndoAsync(stack, space, id);

        undo.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(undo);
        CatAssertChoice(body.RootElement, bills, power);
    }

    [Fact]
    public async Task A_choice_that_is_not_valid_for_the_space_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var other = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        var food = await CatCreateAsync(stack, space, "Food");
        var gone = await CatCreateAsync(stack, space, "Gone");
        var goneSub = await CatSubCreateAsync(stack, space, gone, "Gone sub");
        using (var deleted = await CatDeleteAsync(stack, space, $"{Cats}/{gone}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var foreign = await CatCreateAsync(stack, other, "Foreign");
        var foreignSub = await CatSubCreateAsync(stack, other, foreign, "Foreign sub");
        var (id, version) = await CatAddAsync(stack, space, accountId, null, null);
        var before = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);
        var unknown = Guid.CreateVersion7().ToString("D");

        var choices = new (string Label, string Category, string? Subcategory)[]
        {
            ("a category of space B", foreign, null),
            ("a sub-category of space B", bills, foreignSub),
            ("both of space B", foreign, foreignSub),
            ("a deleted category", gone, null),
            ("a deleted pair", gone, goneSub),
            ("an unknown category", unknown, null),
            ("an unknown sub-category", bills, unknown),
            ("a sub-category of another category", food, water),
        };
        var shapes = new List<string>();

        foreach (var (label, category, subcategory) in choices)
        {
            using var add = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, CatTxBody(accountId, category, subcategory));
            using var edit = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, category, subcategory));
            add.StatusCode.Should().Be(HttpStatusCode.Conflict, label);
            edit.StatusCode.Should().Be(HttpStatusCode.Conflict, label);
            shapes.Add(await TxShapeAsync(add));
            shapes.Add(await TxShapeAsync(edit));
        }

        shapes.Distinct().Should().ContainSingle("one and the same code and body in all cases").Which.Should().Contain("ledger.category_unavailable");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_malformed_choice_is_refused_as_invalid()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        var (id, version) = await CatAddAsync(stack, space, accountId, null, null);
        var before = await CatStateAsync(stack, space.Tenant);
        var bare = bills.Replace("-", string.Empty, StringComparison.Ordinal);

        var fragments = new (string Label, string Category, string Subcategory)[]
        {
            ("a sub-category and no category", "null", "\"" + water + "\""),
            ("a list of categories", "[\"" + bills + "\"]", "null"),
            ("a list of sub-categories", "\"" + bills + "\"", "[\"" + water + "\"]"),
            ("a number", "5", "null"),
            ("an empty string", "\"\"", "null"),
            ("the empty uuid", "\"00000000-0000-0000-0000-000000000000\"", "null"),
            ("an id without hyphens", "\"" + bare + "\"", "null"),
            ("a braced id", "\"{" + bills + "}\"", "null"),
            ("text", "\"Bills\"", "null"),
        };

        foreach (var (label, category, subcategory) in fragments)
        {
            var extra = $"\"categoryId\":{category},\"subcategoryId\":{subcategory}";
            using var add = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, TxRaw(accountId, extra: extra));
            await CatAssertRefusalAsync(add, HttpStatusCode.BadRequest, "ledger.body_invalid", "add with " + label);
            using var edit = await TxPutAsync(stack, space, id, TxRaw(accountId, "\"" + version + "\"", extra: extra));
            await CatAssertRefusalAsync(edit, HttpStatusCode.BadRequest, "ledger.body_invalid", "edit with " + label);
        }

        // An edit without the two members: an old client can never silently remove a choice.
        var missing = TxRaw(accountId, "\"" + version + "\"")
            .Replace(",\"categoryId\":null,\"subcategoryId\":null", string.Empty, StringComparison.Ordinal);
        missing.Should().NotContain("categoryId");
        using var old = await TxPutAsync(stack, space, id, missing);
        await CatAssertRefusalAsync(old, HttpStatusCode.BadRequest, "ledger.body_invalid");

        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
    }

    // Story 3 "A choice deleted while the form is open", and the question whether a stale edit gets the version conflict or
    // category_unavailable: a category delete bumps no version (A5), so it is category_unavailable.
    [Theory]
    [InlineData("category")]
    [InlineData("sub-category")]
    public async Task A_choice_deleted_while_the_form_is_open(string level)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        var (id, version) = await CatAddAsync(stack, space, accountId, bills, water);
        using (var deleted = await CatDeleteAsync(stack, space, level == "category" ? $"{Cats}/{bills}" : $"{Subs}/{water}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var before = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);

        // The open form still holds the version it read and the deleted choice.
        using var save = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, bills, water, minor: 5000));

        await CatAssertRefusalAsync(save, HttpStatusCode.Conflict, "ledger.category_unavailable");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before, "nothing is saved");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        using var read = await TxGetAsync(stack, space, id);
        read.RootElement.GetProperty("version").GetString().Should().Be(version, "a delete bumps no version");
    }

    [Fact]
    public async Task A_stale_version_is_reported_before_a_deleted_choice()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var (id, version) = await CatAddAsync(stack, space, accountId, bills, null);
        using (var other = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, bills, null, minor: 6000)))
        {
            other.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var deleted = await CatDeleteAsync(stack, space, $"{Cats}/{bills}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using var save = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, bills, null, minor: 5000));

        await CatAssertRefusalAsync(save, HttpStatusCode.Conflict, "ledger.transaction_changed");
    }

    // ---- Story 4: move a sub-category ----

    [Fact]
    public async Task A_move_takes_the_transactions_with_it()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var transport = await CatCreateAsync(stack, space, "Transport");
        var pass = await CatSubCreateAsync(stack, space, bills, "Travel Pass");
        for (var i = 0; i < 3; i++)
        {
            await CatAddAsync(stack, space, accountId, bills, pass);
        }

        var rows = await TxRowsOfAsync(stack, space.Tenant);
        var balance = await TxBalanceAsync(stack, space, accountId);
        var auditBefore = await TxAuditCountAsync(stack);

        using var moved = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{pass}/category", space.Owner, space.Tenant, CatTarget(transport));

        moved.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(moved);
        body.RootElement.GetProperty("categoryId").GetGuid().ToString("D").Should().Be(transport);
        body.RootElement.GetProperty("transactionCount").GetInt32().Should().Be(3);
        using var register = await TxListAsync(stack, space, accountId);
        foreach (var item in register.RootElement.GetProperty("items").EnumerateArray())
        {
            CatAssertChoice(item, transport, pass);
            item.GetProperty("date").GetString().Should().Be("2026-12-05");
        }

        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rows, "amounts, versions and last editors are unchanged");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(balance);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be($"ledger.subcategory.move|{pass}", "the record holds no category id");
    }

    [Fact]
    public async Task A_refused_move_changes_nothing()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var other = Space.New();
        var source = await CatCreateAsync(stack, space, "Source");
        var full = await CatCreateAsync(stack, space, "Full");
        var same = await CatCreateAsync(stack, space, "Same name");
        var gone = await CatCreateAsync(stack, space, "Gone");
        var pass = await CatSubCreateAsync(stack, space, source, "Pass");
        for (var i = 1; i <= 5; i++)
        {
            await CatSubCreateAsync(stack, space, full, $"Full {i}");
        }

        await CatSubCreateAsync(stack, space, same, "PASS");
        using (var deleted = await CatDeleteAsync(stack, space, $"{Cats}/{gone}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var foreign = await CatCreateAsync(stack, other, "Foreign");
        var before = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);
        var path = $"{Subs}/{pass}/category";

        using var limit = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget(full));
        using var inUse = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget(same));
        using var unchanged = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget(source));
        using var toForeign = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget(foreign));
        using var toDeleted = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget(gone));
        using var toUnknown = await stack.SendAsync(
            HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget(Guid.CreateVersion7().ToString("D")));
        using var malformed = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, CatTarget("not-an-id"));

        await CatAssertLimitAsync(limit, "ledger.subcategory_limit_reached");
        await CatAssertRefusalAsync(inUse, HttpStatusCode.Conflict, "ledger.category_name_in_use");
        await CatAssertRefusalAsync(unchanged, HttpStatusCode.Conflict, "ledger.category_unchanged");
        toUnknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        toForeign.StatusCode.Should().Be(HttpStatusCode.NotFound);
        toDeleted.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var unknownShape = await TxShapeAsync(toUnknown);
        (await TxShapeAsync(toForeign)).Should().Be(unknownShape);
        (await TxShapeAsync(toDeleted)).Should().Be(unknownShape);
        await CatAssertRefusalAsync(malformed, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // ---- Story 5: delete and keep the transactions ----

    [Fact]
    public async Task The_list_states_how_many_live_transactions_use_each_entry()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        await CatCreateAsync(stack, space, "None");
        var one = await CatCreateAsync(stack, space, "One");
        var twelve = await CatCreateAsync(stack, space, "Twelve");
        var first = await CatSubCreateAsync(stack, space, twelve, "First");
        await CatSubCreateAsync(stack, space, twelve, "Second");
        await CatAddAsync(stack, space, accountId, one, null);
        for (var i = 0; i < 12; i++)
        {
            await CatAddAsync(stack, space, accountId, twelve, i < 4 ? first : null);
        }

        var (pending, _) = await CatAddAsync(stack, space, accountId, twelve, first);
        using (await TxDeleteAsync(stack, space, pending))
        {
        }

        using var list = await CatListAsync(stack, space);

        CatOf(list, "None").GetProperty("transactionCount").GetInt32().Should().Be(0);
        CatOf(list, "One").GetProperty("transactionCount").GetInt32().Should().Be(1);
        CatOf(list, "Twelve").GetProperty("transactionCount").GetInt32().Should().Be(12, "a pending delete is not counted");
        CatOf(list, "Twelve").GetProperty("subcategories").EnumerateArray()
            .Select(s => s.GetProperty("transactionCount").GetInt32()).Should().Equal(4, 0);
    }

    [Fact]
    public async Task Deleting_a_category_uncategorises_and_deletes_no_transaction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var travel = await CatCreateAsync(stack, space, "Travel");
        var train = await CatSubCreateAsync(stack, space, travel, "Train");
        await CatSubCreateAsync(stack, space, travel, "Plane");
        var food = await CatCreateAsync(stack, space, "Food");
        for (var i = 0; i < 12; i++)
        {
            await CatAddAsync(stack, space, accountId, travel, i % 2 == 0 ? train : null);
        }

        var (kept, _) = await CatAddAsync(stack, space, accountId, food, null);
        var rows = await TxRowsOfAsync(stack, space.Tenant);
        var balance = await TxBalanceAsync(stack, space, accountId);
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await CatDeleteAsync(stack, space, $"{Cats}/{travel}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var list = await CatListAsync(stack, space);
        CatNames(list.RootElement.GetProperty("categories")).Should().Equal("Food");
        (await stack.CountAsync("SELECT count(*) FROM ledger.subcategories")).Should().Be(0);
        using var register = await TxListAsync(stack, space, accountId);
        var items = register.RootElement.GetProperty("items").EnumerateArray().ToList();
        items.Should().HaveCount(13);
        foreach (var item in items)
        {
            var isKept = item.GetProperty("id").GetGuid().ToString("D") == kept;
            CatAssertChoice(item, isKept ? food : null, null);
        }

        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rows, "amounts, versions and last editors are unchanged");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(balance);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1, "one record, none per transaction");
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be($"ledger.category.delete|{travel}");
    }

    [Fact]
    public async Task Deleting_a_sub_category_keeps_the_category_on_its_transactions()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        await CatSubCreateAsync(stack, space, bills, "Water");
        for (var i = 0; i < 4; i++)
        {
            await CatAddAsync(stack, space, accountId, bills, power);
        }

        var rows = await TxRowsOfAsync(stack, space.Tenant);

        using var response = await CatDeleteAsync(stack, space, $"{Subs}/{power}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var register = await TxListAsync(stack, space, accountId);
        foreach (var item in register.RootElement.GetProperty("items").EnumerateArray())
        {
            CatAssertChoice(item, bills, null);
        }

        using var list = await CatListAsync(stack, space);
        CatNames(CatOf(list, "Bills").GetProperty("subcategories")).Should().Equal("Water");
        CatOf(list, "Bills").GetProperty("transactionCount").GetInt32().Should().Be(4);
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rows);
    }

    [Fact]
    public async Task A_category_or_sub_category_delete_without_confirmation_of_intent_is_refused()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        var before = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);
        var variants = new (string Label, string[]? Values)[]
        {
            ("missing", null),
            ("empty", [string.Empty]),
            ("wrong", ["yes"]),
            ("upper case", ["DELETE"]),
            ("comma-joined", ["delete, delete"]),
            ("duplicated", ["delete", "delete"]),
        };

        foreach (var path in new[] { $"{Cats}/{bills}", $"{Subs}/{water}" })
        {
            foreach (var (label, values) in variants)
            {
                using var request = new HttpRequestMessage(HttpMethod.Delete, path);
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                    "Bearer", _issuer.IssueAccessToken(space.Owner, DecisyaTestTokens.Tenant(space.Tenant)));
                if (values is not null)
                {
                    request.Headers.TryAddWithoutValidation(TxConfirmHeader, values);
                }

                commands.Clear();
                using var response = await stack.Client.SendAsync(request, TestContext.Current.CancellationToken);

                await CatAssertRefusalAsync(response, HttpStatusCode.BadRequest, "ledger.confirmation_required", $"{path} {label}");
                commands.Texts.Should().BeEmpty($"{path} {label}: refused before any ledger query");
            }
        }

        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_transaction_in_its_undo_window_follows_the_category_delete()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var travel = await CatCreateAsync(stack, space, "Travel");
        var train = await CatSubCreateAsync(stack, space, travel, "Train");
        var (pending, _) = await CatAddAsync(stack, space, accountId, travel, train);
        using (await TxDeleteAsync(stack, space, pending))
        {
        }

        using (var list = await CatListAsync(stack, space))
        {
            CatOf(list, "Travel").GetProperty("transactionCount").GetInt32().Should().Be(0, "the dialog's count does not include it");
        }

        using (var deleted = await CatDeleteAsync(stack, space, $"{Cats}/{travel}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using var undo = await TxUndoAsync(stack, space, pending);
        undo.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(undo);
        CatAssertChoice(body.RootElement, null, null);
    }

    [Fact]
    public async Task A_second_delete_of_a_category_or_sub_category_is_the_generic_not_found()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");

        foreach (var (route, id) in new[] { (Subs, water), (Cats, bills) })
        {
            using (var first = await CatDeleteAsync(stack, space, $"{route}/{id}"))
            {
                first.StatusCode.Should().Be(HttpStatusCode.NoContent);
            }

            var auditBefore = await TxAuditCountAsync(stack);
            using var again = await CatDeleteAsync(stack, space, $"{route}/{id}");
            using var unknown = await CatDeleteAsync(stack, space, $"{route}/{Guid.CreateVersion7():D}");

            again.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await TxShapeAsync(again)).Should().Be(await TxShapeAsync(unknown));
            (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        }
    }

    // ---- Story 7: the list, isolation and confidentiality ----

    [Fact]
    public async Task The_list_shows_both_levels_sorted_and_the_limit_use()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await CatCreateAsync(stack, space, "Travel");
        var bills = await CatCreateAsync(stack, space, "Bills");
        await CatCreateAsync(stack, space, "apples");
        await CatSubCreateAsync(stack, space, bills, "Water");
        await CatSubCreateAsync(stack, space, bills, "gas");
        await CatSubCreateAsync(stack, space, bills, "\u00C9lectricit\u00E9");
        await CatSubCreateAsync(stack, space, bills, "Fees");

        using var list = await CatListAsync(stack, space);

        CatNames(list.RootElement.GetProperty("categories")).Should().Equal("apples", "Bills", "Travel");
        CatAssertUsage(list.RootElement.GetProperty("usage"), 3, 5);
        var listed = CatOf(list, "Bills");
        CatNames(listed.GetProperty("subcategories")).Should().Equal("\u00C9lectricit\u00E9", "Fees", "gas", "Water");
        CatAssertUsage(listed.GetProperty("subcategoryUsage"), 4, 5);
        listed.GetProperty("transactionCount").GetInt32().Should().Be(0);
        list.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("categories", "usage", "starterSet");
        list.RootElement.GetProperty("starterSet").ValueKind.Should().Be(JsonValueKind.Null, "a space with a category has no offer");
    }

    // Story 7 "Another space's entry is never reachable"; M460-01 (a), (b). The favourite rows are #463's.
    [Fact]
    public async Task Another_spaces_category_or_sub_category_is_never_reachable()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var accountA = await CreateAsync(stack, spaceA, "A account");
        var accountB = await CreateAsync(stack, spaceB, "B account");
        var catA = await CatCreateAsync(stack, spaceA, "A category");
        var subA = await CatSubCreateAsync(stack, spaceA, catA, "A sub");
        for (var i = 2; i <= 5; i++)
        {
            await CatSubCreateAsync(stack, spaceA, catA, $"A sub {i}");
        }

        await CatCreateAsync(stack, spaceA, "A second");
        await CatAddAsync(stack, spaceA, accountA, catA, subA);
        var catB = await CatCreateAsync(stack, spaceB, "B category");
        var subB = await CatSubCreateAsync(stack, spaceB, catB, "B sub");
        var (txB, versionB) = await CatAddAsync(stack, spaceB, accountB, null, null);
        var beforeA = await CatStateAsync(stack, spaceA.Tenant);
        var beforeB = await CatStateAsync(stack, spaceB.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);

        var cases = new List<(string Label, HttpMethod Method, Func<string, string> Path, string Foreign, Func<string, string?> Body)>();
        void Add(string label, HttpMethod method, string foreign, Func<string, string> path, Func<string, string?>? body = null) =>
            cases.Add((label, method, path, foreign, body ?? (_ => null)));

        Add("reads", HttpMethod.Get, catA, id => $"{Cats}/{id}");
        foreach (var name in new[] { "A category", "A second", "Fresh name", "Uncategorised" })
        {
            Add($"renames a category to {name}", HttpMethod.Put, catA, id => $"{Cats}/{id}/name", _ => CatName(name));
            Add($"creates into it named {name}", HttpMethod.Post, catA, id => $"{Cats}/{id}/subcategories", _ => CatName(name));
        }

        foreach (var name in new[] { "A sub", "A sub 2", "Fresh name", "Uncategorised" })
        {
            Add($"renames a sub-category to {name}", HttpMethod.Put, subA, id => $"{Subs}/{id}/name", _ => CatName(name));
        }

        Add("moves A's sub-category to B's category", HttpMethod.Put, subA, id => $"{Subs}/{id}/category", _ => CatTarget(catB));
        Add("moves A's sub-category to its own category", HttpMethod.Put, subA, id => $"{Subs}/{id}/category", _ => CatTarget(catA));
        Add("moves B's sub-category into A's full category", HttpMethod.Put, catA, _ => $"{Subs}/{subB}/category", id => CatTarget(id));
        Add("deletes a category", HttpMethod.Delete, catA, id => $"{Cats}/{id}");
        Add("deletes a sub-category", HttpMethod.Delete, subA, id => $"{Subs}/{id}");

        foreach (var (label, method, path, foreignId, body) in cases)
        {
            var unknownId = Guid.CreateVersion7().ToString("D");
            var headers = method == HttpMethod.Delete ? TxConfirmed : null;
            using var foreign = await stack.SendAsync(method, path(foreignId), spaceB.Owner, spaceB.Tenant, body(foreignId), headers: headers);
            using var unknown = await stack.SendAsync(method, path(unknownId), spaceB.Owner, spaceB.Tenant, body(unknownId), headers: headers);

            // An invalid name is refused before any query (M460-04 (d)), so it is the same 400 for both ids.
            var expected = label.EndsWith("Uncategorised", StringComparison.Ordinal) ? HttpStatusCode.BadRequest : HttpStatusCode.NotFound;
            unknown.StatusCode.Should().Be(expected, label);
            foreign.StatusCode.Should().Be(expected, label);
            (await TxShapeAsync(foreign)).Should().Be(await TxShapeAsync(unknown), label);
        }

        // Assigns: B's add and edit with A's ids answer as with unknown ids.
        var missing = Guid.CreateVersion7().ToString("D");
        foreach (var (category, subcategory) in new (string, string?)[] { (catA, null), (catA, subA), (catB, subA) })
        {
            using var add = await stack.SendAsync(HttpMethod.Post, Txs, spaceB.Owner, spaceB.Tenant, CatTxBody(accountB, category, subcategory));
            using var edit = await TxPutAsync(stack, spaceB, txB, CatEditBody(versionB, accountB, category, subcategory));
            using var unknown = await stack.SendAsync(HttpMethod.Post, Txs, spaceB.Owner, spaceB.Tenant, CatTxBody(accountB, missing, null));
            var shape = await TxShapeAsync(unknown);
            shape.Should().Contain("ledger.category_unavailable");
            (await TxShapeAsync(add)).Should().Be(shape);
            (await TxShapeAsync(edit)).Should().Be(shape);
        }

        (await CatStateAsync(stack, spaceA.Tenant)).Should().Equal(beforeA);
        (await CatStateAsync(stack, spaceB.Tenant)).Should().Equal(beforeB);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    [Fact]
    public async Task Category_lists_and_limits_are_per_space()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        for (var i = 1; i <= 5; i++)
        {
            await CatCreateAsync(stack, spaceA, $"A {i}");
        }

        using (var list = await CatListAsync(stack, spaceB))
        {
            list.RootElement.GetProperty("categories").GetArrayLength().Should().Be(0);
            CatAssertUsage(list.RootElement.GetProperty("usage"), 0, 5);
        }

        (await CatCreateAsync(stack, spaceB, "B 1")).Should().NotBeEmpty();
    }

    [Fact]
    public async Task No_tenant_means_no_category_rows()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills-CANARY");
        var water = await CatSubCreateAsync(stack, space, bills, "Water-CANARY");
        var before = await CatStateAsync(stack, space.Tenant);
        commands.Texts.Should().NotBeEmpty("the capture is not vacuous");

        var routes = new (HttpMethod Method, string Path, string? Body)[]
        {
            (HttpMethod.Get, Cats, null),
            (HttpMethod.Get, $"{Cats}/{bills}", null),
            (HttpMethod.Post, Cats, CatName("New")),
            (HttpMethod.Put, $"{Cats}/{bills}/name", CatName("New")),
            (HttpMethod.Delete, $"{Cats}/{bills}", null),
            (HttpMethod.Post, $"{Cats}/{bills}/subcategories", CatName("New")),
            (HttpMethod.Put, $"{Subs}/{water}/name", CatName("New")),
            (HttpMethod.Put, $"{Subs}/{water}/category", CatTarget(bills)),
            (HttpMethod.Delete, $"{Subs}/{water}", null),
            // #463, M463-01 (d): the four favourite operations are behind the same gates.
            (HttpMethod.Put, $"{Cats}/{bills}/favourite", null),
            (HttpMethod.Delete, $"{Cats}/{bills}/favourite", null),
            (HttpMethod.Put, $"{Subs}/{water}/favourite", null),
            (HttpMethod.Delete, $"{Subs}/{water}/favourite", null),
        };

        foreach (var (method, path, body) in routes)
        {
            commands.Clear();
            using var stranger = await stack.SendAsync(method, path, Canaries.Unique("stranger"), space.Tenant, body, headers: TxConfirmed);
            using var noTenant = await stack.SendAsync(method, path, Canaries.Unique("nobody"), null, body, headers: TxConfirmed);

            stranger.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
            noTenant.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
            (await TxTextAsync(stranger)).Should().NotContain("CANARY");
            (await TxTextAsync(noTenant)).Should().NotContain("CANARY");
            commands.Texts.Should().BeEmpty($"{method} {path}: refused before any ledger query");
        }

        (await CatStateAsync(stack, space.Tenant)).Should().Equal(before);
    }

    /// <summary>
    /// NFR-104 and M460-05 (b): a name and its lowercase key reach no audit row, log record, span, metric tag, problem body
    /// or header, on every write (success and refusal), the 16-way same-name race, a real 23505 on each name index (a test
    /// trigger inserts the duplicate first), a forced check violation and a failing audit append.
    /// </summary>
    [Fact]
    public async Task A_category_name_never_leaves_the_ledger_content()
    {
        const string canary = "CNRY460Q";
        const string key = "cnry460q";
        var logs = new ScopeAwareLogCapture();
        var faults = new AuditFaultSwitch();
        await using var stack = await StartAsync(
            logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddFilter<ScopeAwareLogCapture>(null, LogLevel.Trace);
                logging.AddProvider(logs);
            },
            services =>
            {
                var original = services.Single(d => d.ServiceType == typeof(IAuditWriter));
                var implementation = original.ImplementationType
                    ?? throw new InvalidOperationException("The audit writer registration has no implementation type.");
                services.Remove(original);
                services.AddScoped<IAuditWriter>(sp => new ArmableAuditWriter((IAuditWriter)ActivatorUtilities.CreateInstance(sp, implementation), faults));
            });

        // Set up before the telemetry capture, so these statements' own spans are not scanned. The markers hold no canary.
        await stack.QueryAsync("ALTER TABLE ledger.categories ADD CONSTRAINT ck_fault_c CHECK (name NOT LIKE '%save-fault%') NOT VALID");
        await stack.QueryAsync("ALTER TABLE ledger.subcategories ADD CONSTRAINT ck_fault_s CHECK (name NOT LIKE '%save-fault%') NOT VALID");
        await stack.QueryAsync(
            "CREATE FUNCTION ledger.dup_category() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            "IF pg_trigger_depth() = 1 AND NEW.name LIKE '%dup-race%' THEN " +
            "INSERT INTO ledger.categories (id, tenant_id, name, created_at) VALUES (gen_random_uuid(), NEW.tenant_id, NEW.name, NEW.created_at); " +
            "END IF; RETURN NEW; END $$");
        await stack.QueryAsync("CREATE TRIGGER dup_category BEFORE INSERT ON ledger.categories FOR EACH ROW EXECUTE FUNCTION ledger.dup_category()");
        await stack.QueryAsync(
            "CREATE FUNCTION ledger.dup_subcategory() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            "IF pg_trigger_depth() = 1 AND NEW.name LIKE '%dup-race%' THEN " +
            "INSERT INTO ledger.subcategories (id, tenant_id, category_id, name, created_at) VALUES (gen_random_uuid(), NEW.tenant_id, NEW.category_id, NEW.name, NEW.created_at); " +
            "END IF; RETURN NEW; END $$");
        await stack.QueryAsync("CREATE TRIGGER dup_subcategory BEFORE INSERT ON ledger.subcategories FOR EACH ROW EXECUTE FUNCTION ledger.dup_subcategory()");
        using var telemetry = new Telemetry();

        var space = Space.New();
        var problems = new List<string>();
        var statuses = new List<HttpStatusCode>();

        async Task<string> SendAsync(HttpMethod method, string path, string? body = null, bool confirm = false, Space? who = null)
        {
            var actor = who ?? space;
            using var response = await stack.SendAsync(method, path, actor.Owner, actor.Tenant, body, headers: confirm ? TxConfirmed : null);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
            problems.AddRange(response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            if ((int)response.StatusCode >= 400)
            {
                problems.Add(text);
            }

            return text;
        }

        static string IdOf(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("id").GetGuid().ToString("D");
        }

        var accountId = await CreateAsync(stack, space, "Everyday");
        var first = IdOf(await SendAsync(HttpMethod.Post, Cats, CatName($"{canary} cat")));
        var second = IdOf(await SendAsync(HttpMethod.Post, Cats, CatName($"{canary} second")));
        var sub = IdOf(await SendAsync(HttpMethod.Post, $"{Cats}/{first}/subcategories", CatName($"{canary} sub")));
        await SendAsync(HttpMethod.Post, $"{Cats}/{second}/subcategories", CatName($"{canary} sub"));
        await SendAsync(HttpMethod.Post, Txs, CatTxBody(accountId, first, sub));
        await SendAsync(HttpMethod.Get, Cats);
        await SendAsync(HttpMethod.Get, $"{Cats}/{first}");

        // Refusals of every write.
        await SendAsync(HttpMethod.Post, Cats, CatName($"{canary}\u0000"));
        await SendAsync(HttpMethod.Post, Cats, CatName($"{canary} CAT"));
        await SendAsync(HttpMethod.Post, Cats, $$"""{"name":"{{canary}}","{{canary}}":1}""");
        await SendAsync(HttpMethod.Post, $"{Cats}/{first}/subcategories", CatName($"{canary} SUB"));
        await SendAsync(HttpMethod.Put, $"{Cats}/{first}/name", CatName($"{canary} cat"));
        await SendAsync(HttpMethod.Put, $"{Cats}/{first}/name", CatName($"{canary} second"));
        await SendAsync(HttpMethod.Put, $"{Subs}/{sub}/name", CatName($"{canary} sub"));
        await SendAsync(HttpMethod.Put, $"{Subs}/{sub}/category", CatTarget(second));
        await SendAsync(HttpMethod.Put, $"{Cats}/{Guid.CreateVersion7():D}/name", CatName($"{canary} nobody"));
        await SendAsync(HttpMethod.Delete, $"{Cats}/{first}");
        await SendAsync(HttpMethod.Delete, $"{Cats}/{Guid.CreateVersion7():D}", confirm: true);

        // Successful rename, move and deletes.
        await SendAsync(HttpMethod.Put, $"{Cats}/{first}/name", CatName($"{canary} renamed"));
        await SendAsync(HttpMethod.Put, $"{Subs}/{sub}/name", CatName($"{canary} sub renamed"));
        await SendAsync(HttpMethod.Put, $"{Subs}/{sub}/category", CatTarget(second));
        await SendAsync(HttpMethod.Delete, $"{Subs}/{sub}", confirm: true);
        await SendAsync(HttpMethod.Delete, $"{Cats}/{first}", confirm: true);

        // The 16-way same-name race on a fresh space.
        var racing = Space.New();
        await stack.ProvisionAsync(racing);
        var race = await Task.WhenAll(Enumerable.Range(0, 16).Select(async _ =>
        {
            using var response = await stack.SendAsync(HttpMethod.Post, Cats, racing.Owner, racing.Tenant, CatName($"{canary} Food"));
            return (response.StatusCode, Text: await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }));
        race.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        race.Count(r => r.StatusCode == HttpStatusCode.Conflict && r.Text.Contains("ledger.category_name_in_use", StringComparison.Ordinal))
            .Should().Be(15);
        problems.AddRange(race.Where(r => r.StatusCode != HttpStatusCode.Created).Select(r => r.Text));

        // The 23505 path on each name index.
        var dupCategory = await SendAsync(HttpMethod.Post, Cats, CatName($"{canary} dup-race"));
        dupCategory.Should().Contain("ledger.category_name_in_use");
        var dupSub = await SendAsync(HttpMethod.Post, $"{Cats}/{second}/subcategories", CatName($"{canary} dup-race"));
        dupSub.Should().Contain("ledger.category_name_in_use");

        // A forced check violation, then a failing audit append.
        await SendAsync(HttpMethod.Post, Cats, CatName($"{canary} save-fault"));
        statuses[^1].Should().Be(HttpStatusCode.InternalServerError);
        await SendAsync(HttpMethod.Put, $"{Cats}/{second}/name", CatName($"{canary} save-fault"));
        statuses[^1].Should().Be(HttpStatusCode.InternalServerError);
        faults.Armed = true;
        await SendAsync(HttpMethod.Put, $"{Cats}/{second}/name", CatName($"{canary} audit-fault"));
        statuses[^1].Should().Be(HttpStatusCode.InternalServerError);
        faults.Armed = false;

        // Not vacuous.
        statuses.Should().Contain([HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.NoContent, HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.NotFound]);
        logs.Records.Should().Contain(r => r.ExceptionText != null && r.ExceptionText.Contains("23505", StringComparison.Ordinal), "EF logged the 23505");
        logs.Records.Should().Contain(r => r.ExceptionText != null && r.ExceptionText.Contains("23514", StringComparison.Ordinal), "the check violation was logged");
        telemetry.Values.Should().Contain("decisya.ledger.operation=category_create");

        var auditRows = await stack.QueryAsync("SELECT t::text FROM audit.audit_records t");
        auditRows.Should().NotBeEmpty();
        foreach (var marker in new[] { canary, key })
        {
            auditRows.Should().NotContain(s => s.Contains(marker, StringComparison.OrdinalIgnoreCase), "audit holds ids only");
            problems.Should().NotContain(s => s.Contains(marker, StringComparison.OrdinalIgnoreCase), "no refusal or failure body, and no header");
            logs.Records.Should().NotContain(r => r.Contains(marker), $"no log record may contain {marker}");
            telemetry.Values.Should().NotContain(v => v.Contains(marker, StringComparison.OrdinalIgnoreCase), "no span or metric tag");
        }

        var points = telemetry.MetricPoints.Where(p => p.Meter == "Decisya.Ledger").ToList();
        points.Should().NotBeEmpty();
        foreach (var point in points)
        {
            point.Tags.Keys.Should().BeEquivalentTo(["decisya.ledger.operation", "result", "decisya.ledger.reason"], point.Instrument);
        }

        telemetry.MetricPoints.SelectMany(p => p.Tags.Values).Should().NotContain(
            v => v.Contains(first, StringComparison.OrdinalIgnoreCase) || v.Contains(space.Tenant, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A plan that holds no feature key (Story 1, "A space without the key is refused").</summary>
    private sealed class DenyEveryFeature : IEntitlementService
    {
        public Task<bool> IsEnabledAsync(FeatureKey feature, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }
}
