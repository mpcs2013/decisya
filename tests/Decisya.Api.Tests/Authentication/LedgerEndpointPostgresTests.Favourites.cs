using System.Data.Common;
using System.Net;
using System.Text.Json;
using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #463 (EP-06 slice S4), G5: the server side of the Gherkin scenarios of
/// <c>docs/requirements/463-ep-06-favourites.md</c> and the G3 MUSTs M463-01 and M463-05 over the real <c>Decisya.Api</c>
/// host and a migrated Postgres database. The parallel matrices, the forced 23505 per level and the fault matrix are in
/// the Ledger module's tests; the antiforgery refusal is in <c>Decisya.Bff.Tests.LedgerApiAntiforgeryTests</c>.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const string CategoryLevel = "category";
    private const string SubcategoryLevel = "sub-category";

    private static string FavPath(string level, string id) =>
        level == CategoryLevel ? $"{Cats}/{id}/favourite" : $"{Subs}/{id}/favourite";

    private static async Task FavSetAsync(Stack stack, Space space, string level, string id, bool marked, string? subject = null)
    {
        using var response = await stack.SendAsync(
            marked ? HttpMethod.Put : HttpMethod.Delete, FavPath(level, id), subject ?? space.Owner, space.Tenant);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent, $"{(marked ? "mark" : "unmark")} {level}");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    /// <summary>Every entry of the caller's list as <c>name=flag</c>, a sub-category as <c>category/name=flag</c>.</summary>
    private static async Task<List<string>> FavFlagsAsync(Stack stack, Space space, string? subject = null)
    {
        using var list = await CatListAsync(stack, space, subject);
        var flags = new List<string>();
        foreach (var category in list.RootElement.GetProperty("categories").EnumerateArray())
        {
            var name = category.GetProperty("name").GetString();
            flags.Add($"{name}={category.GetProperty("favourite").GetBoolean()}");
            flags.AddRange(category.GetProperty("subcategories").EnumerateArray()
                .Select(s => $"{name}/{s.GetProperty("name").GetString()}={s.GetProperty("favourite").GetBoolean()}"));
        }

        return flags;
    }

    /// <summary>Every stored mark of one space as <c>person|entry</c>.</summary>
    private static Task<List<string>> FavRowsAsync(Stack stack, string tenant) =>
        stack.QueryAsync(
            "SELECT person_id::text || '|' || coalesce(category_id, subcategory_id)::text FROM ledger.category_favourites " +
            $"WHERE tenant_id = '{tenant}' ORDER BY 1");

    private static Task<List<string>> FavRecordsAsync(Stack stack) =>
        stack.QueryAsync(
            "SELECT action || '|' || subject_id::text || '|' || actor_person_id::text FROM audit.audit_records " +
            "WHERE action LIKE 'ledger.favourite.%' ORDER BY id");

    /// <summary>The person behind a subject, read from the mark it makes and takes back.</summary>
    private static async Task<string> FavPersonOfAsync(Stack stack, Space space, string categoryId, string subject)
    {
        var before = await FavRowsAsync(stack, space.Tenant);
        await FavSetAsync(stack, space, CategoryLevel, categoryId, true, subject);
        var added = (await FavRowsAsync(stack, space.Tenant)).Except(before).Single();
        await FavSetAsync(stack, space, CategoryLevel, categoryId, false, subject);
        return added.Split('|')[0];
    }

    // ---- Story 1: mark and unmark ----

    [Theory]
    [InlineData("owner", CategoryLevel)]
    [InlineData("owner", SubcategoryLevel)]
    [InlineData("member", CategoryLevel)]
    [InlineData("member", SubcategoryLevel)]
    public async Task Mark_and_unmark_on_the_categories_page(string role, string level)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        await stack.SeedMemberAsync(space);
        var who = role == "owner" ? space.Owner : space.Member;
        var entry = level == CategoryLevel ? bills : power;
        var expected = level == CategoryLevel
            ? new[] { "Bills=True", "Bills/Electricity=False" }
            : ["Bills=False", "Bills/Electricity=True"];

        await FavSetAsync(stack, space, level, entry, true, who);

        // Every request carries a new token: the mark is still there "after a reload and a new sign-in".
        (await FavFlagsAsync(stack, space, who)).Should().Equal(expected);
        using (var byId = await stack.SendAsync(HttpMethod.Get, $"{Cats}/{bills}", who, space.Tenant))
        {
            using var body = await JsonAsync(byId);
            body.RootElement.GetProperty("favourite").GetBoolean().Should().Be(level == CategoryLevel);
            body.RootElement.GetProperty("subcategories")[0].GetProperty("favourite").GetBoolean().Should().Be(level == SubcategoryLevel);
        }

        var person = (await FavRowsAsync(stack, space.Tenant)).Should().ContainSingle().Which.Split('|')[0];
        (await FavRecordsAsync(stack)).Should().Equal($"ledger.favourite.mark|{entry}|{person}");

        // Repeating a request changes nothing.
        await FavSetAsync(stack, space, level, entry, true, who);
        (await FavRecordsAsync(stack)).Should().HaveCount(1);

        await FavSetAsync(stack, space, level, entry, false, who);
        (await FavFlagsAsync(stack, space, who)).Should().Equal("Bills=False", "Bills/Electricity=False");
        (await FavRecordsAsync(stack)).Should().BeEquivalentTo(
            $"ledger.favourite.mark|{entry}|{person}", $"ledger.favourite.unmark|{entry}|{person}");

        await FavSetAsync(stack, space, level, entry, false, who);
        (await FavRecordsAsync(stack)).Should().HaveCount(2);
        (await FavRowsAsync(stack, space.Tenant)).Should().BeEmpty();
    }

    [Fact]
    public async Task Both_levels_are_marked_separately_and_the_page_order_does_not_change()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var travel = await CatCreateAsync(stack, space, "Travel");
        var bills = await CatCreateAsync(stack, space, "Bills");
        await CatCreateAsync(stack, space, "Food");
        await CatSubCreateAsync(stack, space, bills, "Gas");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");

        await FavSetAsync(stack, space, CategoryLevel, travel, true);
        await FavSetAsync(stack, space, SubcategoryLevel, water, true);

        (await FavFlagsAsync(stack, space)).Should().Equal(
            "Bills=False", "Bills/Gas=False", "Bills/Water=True", "Food=False", "Travel=True");

        await FavSetAsync(stack, space, CategoryLevel, bills, true);
        await FavSetAsync(stack, space, SubcategoryLevel, water, false);

        (await FavFlagsAsync(stack, space)).Should().Equal(
            "Bills=True", "Bills/Gas=False", "Bills/Water=False", "Food=False", "Travel=True");
    }

    [Fact]
    public async Task Favourites_are_per_person()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var food = await CatCreateAsync(stack, space, "Food");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var bread = await CatSubCreateAsync(stack, space, food, "Bread");
        await stack.SeedMemberAsync(space);

        await FavSetAsync(stack, space, CategoryLevel, food, true);
        await FavSetAsync(stack, space, SubcategoryLevel, bread, true);
        (await FavFlagsAsync(stack, space, space.Member)).Should().Equal("Bills=False", "Food=False", "Food/Bread=False");

        // The member's unmark leaves the owner's mark, and the reverse.
        await FavSetAsync(stack, space, CategoryLevel, food, false, space.Member);
        await FavSetAsync(stack, space, CategoryLevel, food, true, space.Member);
        await FavSetAsync(stack, space, CategoryLevel, food, false, space.Member);
        (await FavFlagsAsync(stack, space)).Should().Equal("Bills=False", "Food=True", "Food/Bread=True");

        await FavSetAsync(stack, space, SubcategoryLevel, bread, true, space.Member);
        await FavSetAsync(stack, space, SubcategoryLevel, bread, false);
        (await FavFlagsAsync(stack, space, space.Member)).Should().Equal("Bills=False", "Food=False", "Food/Bread=True");
        (await FavFlagsAsync(stack, space)).Should().Equal("Bills=False", "Food=True", "Food/Bread=False");

        // The rename and move answers carry the caller's own flag, not the member's.
        using (var renamed = await stack.SendAsync(HttpMethod.Put, $"{Cats}/{food}/name", space.Owner, space.Tenant, CatName("Meals")))
        {
            using var body = await JsonAsync(renamed);
            body.RootElement.GetProperty("favourite").GetBoolean().Should().BeTrue();
            body.RootElement.GetProperty("subcategories")[0].GetProperty("favourite").GetBoolean().Should().BeFalse();
        }

        using (var renamed = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{bread}/name", space.Owner, space.Tenant, CatName("Loaf")))
        {
            using var body = await JsonAsync(renamed);
            body.RootElement.GetProperty("favourite").GetBoolean().Should().BeFalse("only the member marked it");
        }

        await FavSetAsync(stack, space, SubcategoryLevel, bread, true);
        using var moved = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{bread}/category", space.Owner, space.Tenant, CatTarget(bills));
        using var movedBody = await JsonAsync(moved);
        movedBody.RootElement.GetProperty("favourite").GetBoolean().Should().BeTrue("the owner marked it");
    }

    [Theory]
    [InlineData(CategoryLevel, true)]
    [InlineData(CategoryLevel, false)]
    [InlineData(SubcategoryLevel, true)]
    [InlineData(SubcategoryLevel, false)]
    public async Task The_person_comes_from_the_session_only(string level, bool marked)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        await stack.SeedMemberAsync(space);
        var entry = level == CategoryLevel ? bills : power;
        var member = await FavPersonOfAsync(stack, space, bills, space.Member);
        var owner = await FavPersonOfAsync(stack, space, bills, space.Owner);
        await FavSetAsync(stack, space, level, entry, true, space.Member);
        var method = marked ? HttpMethod.Put : HttpMethod.Delete;
        var path = FavPath(level, entry);

        var requests = new (string Label, string Path, string? Body, Dictionary<string, string>? Headers)[]
        {
            ("body", path, JsonSerializer.Serialize(new { personId = member }), null),
            ("query", $"{path}?personId={member}", null, null),
            ("header", path, null, new Dictionary<string, string> { ["X-Person-Id"] = member }),
            ("malformed body", path, "{not json", null),
        };

        foreach (var (label, url, body, headers) in requests)
        {
            if (!marked)
            {
                await FavSetAsync(stack, space, level, entry, true);
            }

            using var response = await stack.SendAsync(method, url, space.Owner, space.Tenant, body, headers: headers);

            response.StatusCode.Should().Be(HttpStatusCode.NoContent, label);
            (await FavRowsAsync(stack, space.Tenant)).Should().BeEquivalentTo(
                marked ? new[] { $"{owner}|{entry}", $"{member}|{entry}" } : [$"{member}|{entry}"], label);
        }

        // A body above the group's limit is not read either: no server error, and the member's mark is untouched.
        using var large = await stack.SendAsync(
            method, path, space.Owner, space.Tenant, JsonSerializer.Serialize(new { personId = member, pad = new string('x', 5000) }));
        ((int)large.StatusCode).Should().BeLessThan(500);
        (await FavRowsAsync(stack, space.Tenant)).Should().Contain($"{member}|{entry}");
    }

    [Fact]
    public async Task A_new_entry_is_no_favourite_and_a_read_by_id_shows_only_the_callers_own_mark()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.SeedMemberAsync(space);
        using var created = await stack.SendAsync(HttpMethod.Post, Cats, space.Owner, space.Tenant, CatName("Food"));
        using var createdBody = await JsonAsync(created);
        createdBody.RootElement.GetProperty("favourite").GetBoolean().Should().BeFalse();
        var food = createdBody.RootElement.GetProperty("id").GetGuid().ToString("D");
        using var createdSub = await stack.SendAsync(
            HttpMethod.Post, $"{Cats}/{food}/subcategories", space.Owner, space.Tenant, CatName("Bread"));
        using var createdSubBody = await JsonAsync(createdSub);
        createdSubBody.RootElement.GetProperty("favourite").GetBoolean().Should().BeFalse();
        var bread = createdSubBody.RootElement.GetProperty("id").GetGuid().ToString("D");

        await FavSetAsync(stack, space, CategoryLevel, food, true, space.Member);
        await FavSetAsync(stack, space, SubcategoryLevel, bread, true, space.Member);

        foreach (var (subject, expected) in new[] { (space.Owner, false), (space.Member, true) })
        {
            using var response = await stack.SendAsync(HttpMethod.Get, $"{Cats}/{food}", subject, space.Tenant);
            using var body = await JsonAsync(response);
            body.RootElement.GetProperty("favourite").GetBoolean().Should().Be(expected);
            body.RootElement.GetProperty("subcategories")[0].GetProperty("favourite").GetBoolean().Should().Be(expected);
        }
    }

    /// <summary>"Mark from a transaction form" (server half) and "A mark does not make the edit stale".</summary>
    [Fact]
    public async Task A_mark_changes_no_transaction_and_does_not_make_an_edit_stale()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        var (id, version) = await CatAddAsync(stack, space, accountId, bills, power);
        var state = await CatStateAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);

        await FavSetAsync(stack, space, CategoryLevel, bills, true);
        await FavSetAsync(stack, space, SubcategoryLevel, power, true);

        // The stored transaction, its version and its last editor included, is as it was.
        (await CatStateAsync(stack, space.Tenant)).Should().Equal(state);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 2);
        (await FavRecordsAsync(stack)).Should().HaveCount(2, "the only new records are the two marks");

        using var edited = await TxPutAsync(stack, space, id, CatEditBody(version, accountId, bills, power, minor: 5000));
        edited.StatusCode.Should().Be(HttpStatusCode.OK, "the version read before the marks is still current");
    }

    // ---- "Another space stays apart" (M463-01 (a)) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_space_stays_apart(bool otherSpaceHoldsACategory)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var food = await CatCreateAsync(stack, spaceA, "Food");
        var groceries = await CatSubCreateAsync(stack, spaceA, food, "Groceries");
        await FavSetAsync(stack, spaceA, CategoryLevel, food, true);
        await FavSetAsync(stack, spaceA, SubcategoryLevel, groceries, true);
        var deleted = await CatCreateAsync(stack, spaceA, "Gone");
        var deletedSub = await CatSubCreateAsync(stack, spaceA, deleted, "Gone sub");
        using (await CatDeleteAsync(stack, spaceA, $"{Cats}/{deleted}"))
        {
        }

        await stack.ProvisionAsync(spaceB);
        if (otherSpaceHoldsACategory)
        {
            await CatCreateAsync(stack, spaceB, "B category");
        }

        var rows = await FavRowsAsync(stack, spaceA.Tenant);
        rows.Should().HaveCount(2);
        var records = await FavRecordsAsync(stack);
        var shapes = new List<string>();

        foreach (var (level, foreign, gone) in new[] { (CategoryLevel, food, deleted), (SubcategoryLevel, groceries, deletedSub) })
        {
            var ids = new[]
            {
                foreign,
                Guid.CreateVersion7().ToString("D"),
                gone,
                foreign.Replace("-", string.Empty, StringComparison.Ordinal),
                "not-an-id",
            };
            foreach (var id in ids)
            {
                foreach (var method in new[] { HttpMethod.Put, HttpMethod.Delete })
                {
                    using var response = await stack.SendAsync(method, FavPath(level, id), spaceB.Owner, spaceB.Tenant);
                    response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"{method} {level} {id}");
                    shapes.Add(await ShapeAsync(response));
                }
            }
        }

        shapes.Should().HaveCount(20);
        shapes.Distinct().Should().ContainSingle("one generic body for another space's, unknown, deleted and malformed ids");
        (await FavRowsAsync(stack, spaceA.Tenant)).Should().Equal(rows);
        (await FavRowsAsync(stack, spaceB.Tenant)).Should().BeEmpty();
        (await FavRecordsAsync(stack)).Should().Equal(records);
        (await FavFlagsAsync(stack, spaceB)).Should().Equal(otherSpaceHoldsACategory ? ["B category=False"] : Array.Empty<string>());
    }

    // ---- limits (count towards no limit, D7) ----

    [Fact]
    public async Task Favourites_count_towards_no_limit()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var entries = new List<(string Level, string Id)>();
        for (var c = 1; c <= 5; c++)
        {
            var category = await CatCreateAsync(stack, space, $"Category {c}");
            entries.Add((CategoryLevel, category));
            for (var s = 1; s <= 5; s++)
            {
                entries.Add((SubcategoryLevel, await CatSubCreateAsync(stack, space, category, $"Sub {s}")));
            }
        }

        foreach (var (level, id) in entries)
        {
            await FavSetAsync(stack, space, level, id, true);
        }

        (await FavRowsAsync(stack, space.Tenant)).Should().HaveCount(30);
        (await FavFlagsAsync(stack, space)).Should().HaveCount(30).And.OnlyContain(f => f.EndsWith("=True", StringComparison.Ordinal));
        using var list = await CatListAsync(stack, space);
        CatAssertUsage(list.RootElement.GetProperty("usage"), 5, 5);
        foreach (var category in list.RootElement.GetProperty("categories").EnumerateArray())
        {
            CatAssertUsage(category.GetProperty("subcategoryUsage"), 5, 5);
        }
    }

    [Fact]
    public async Task A_space_above_the_limits_can_still_mark()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.ProvisionAsync(space);
        await stack.QueryAsync(
            "INSERT INTO ledger.category_books (id, tenant_id, lock_version, starter_offer, created_at) " +
            $"VALUES (gen_random_uuid(), '{space.Tenant}', 0, 'withdrawn', now())");
        var ids = Enumerable.Range(0, 7).Select(_ => Guid.CreateVersion7().ToString("D")).ToList();
        for (var i = 0; i < ids.Count; i++)
        {
            await stack.QueryAsync(
                $"INSERT INTO ledger.categories (id, tenant_id, name, created_at) VALUES ('{ids[i]}', '{space.Tenant}', 'Seed {i}', now())");
        }

        await FavSetAsync(stack, space, CategoryLevel, ids[6], true);

        (await FavFlagsAsync(stack, space)).Should().Contain("Seed 6=True");
    }

    // ---- survive a rename or move, go with a delete ----

    [Fact]
    public async Task A_rename_or_move_keeps_every_persons_mark()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var transport = await CatCreateAsync(stack, space, "Transport");
        var pass = await CatSubCreateAsync(stack, space, bills, "Travel Pass");
        await stack.SeedMemberAsync(space);
        foreach (var subject in new[] { space.Owner, space.Member })
        {
            await FavSetAsync(stack, space, SubcategoryLevel, pass, true, subject);
        }

        var rows = await FavRowsAsync(stack, space.Tenant);
        rows.Should().HaveCount(2);

        foreach (var (path, body) in new[]
        {
            ($"{Subs}/{pass}/name", CatName("Season ticket")),
            ($"{Subs}/{pass}/category", CatTarget(transport)),
            ($"{Cats}/{bills}/name", CatName("Household")),
        })
        {
            using var response = await stack.SendAsync(HttpMethod.Put, path, space.Owner, space.Tenant, body);
            response.StatusCode.Should().Be(HttpStatusCode.OK, path);
            (await FavRowsAsync(stack, space.Tenant)).Should().Equal(rows, path);
            foreach (var subject in new[] { space.Owner, space.Member })
            {
                (await FavFlagsAsync(stack, space, subject)).Should().ContainSingle(f => f.EndsWith("/Season ticket=True", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public async Task A_category_delete_drops_the_marks_of_both_levels_a_sub_category_moved_in_earlier_included()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var other = Space.New();
        var travel = await CatCreateAsync(stack, space, "Travel");
        var bills = await CatCreateAsync(stack, space, "Bills");
        var train = await CatSubCreateAsync(stack, space, travel, "Train");
        var pass = await CatSubCreateAsync(stack, space, bills, "Pass");
        await stack.SeedMemberAsync(space);
        foreach (var subject in new[] { space.Owner, space.Member })
        {
            await FavSetAsync(stack, space, CategoryLevel, travel, true, subject);
            await FavSetAsync(stack, space, SubcategoryLevel, train, true, subject);
            await FavSetAsync(stack, space, SubcategoryLevel, pass, true, subject);
        }

        var theirs = await CatCreateAsync(stack, other, "Travel");
        var theirSub = await CatSubCreateAsync(stack, other, theirs, "Train");
        await FavSetAsync(stack, other, CategoryLevel, theirs, true);
        await FavSetAsync(stack, other, SubcategoryLevel, theirSub, true);
        var theirRows = await FavRowsAsync(stack, other.Tenant);

        using (var moved = await stack.SendAsync(HttpMethod.Put, $"{Subs}/{pass}/category", space.Owner, space.Tenant, CatTarget(travel)))
        {
            moved.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var auditBefore = await TxAuditCountAsync(stack);

        using (var deleted = await CatDeleteAsync(stack, space, $"{Cats}/{travel}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await FavRowsAsync(stack, space.Tenant)).Should().BeEmpty();
        (await FavRowsAsync(stack, other.Tenant)).Should().Equal(theirRows);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1, "one record, for the delete, none per mark");

        await CatCreateAsync(stack, space, "Travel");
        foreach (var subject in new[] { space.Owner, space.Member })
        {
            (await FavFlagsAsync(stack, space, subject)).Should().Equal("Bills=False", "Travel=False");
        }
    }

    [Fact]
    public async Task A_sub_category_delete_drops_only_its_own_marks()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var bills = await CatCreateAsync(stack, space, "Bills");
        var power = await CatSubCreateAsync(stack, space, bills, "Electricity");
        var water = await CatSubCreateAsync(stack, space, bills, "Water");
        await FavSetAsync(stack, space, CategoryLevel, bills, true);
        await FavSetAsync(stack, space, SubcategoryLevel, power, true);
        await FavSetAsync(stack, space, SubcategoryLevel, water, true);
        var auditBefore = await TxAuditCountAsync(stack);

        using (var deleted = await CatDeleteAsync(stack, space, $"{Subs}/{power}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await FavFlagsAsync(stack, space)).Should().Equal("Bills=True", "Bills/Water=True");
        (await FavRowsAsync(stack, space.Tenant)).Should().HaveCount(2).And.NotContain(r => r.EndsWith(power, StringComparison.Ordinal));
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
    }

    // ---- NFR-106 and M463-05: the canaries ----

    /// <summary>Armed, fails the ledger transaction's commit, after the real audit append ran.</summary>
    private sealed class FavCommitFault : DbTransactionInterceptor
    {
        private volatile bool _armed;

        public bool Armed
        {
            get => _armed;
            set => _armed = value;
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            _armed
                ? throw new InvalidOperationException("Injected fault on commit.")
                : base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }

    /// <summary>
    /// Two people and a category and sub-category with canary names, marked and unmarked: a success, a no-op, a 403, a
    /// 404, a real 23505 on each level's index (a test trigger inserts the same mark first), a failing audit append and a
    /// failing commit. No person id and no name reaches a log record, span, metric tag, header or response of a write,
    /// and no entry id is a metric attribute.
    /// </summary>
    [Fact]
    public async Task Nothing_private_leaves_the_ledger_when_favourites_are_marked()
    {
        const string canary = "CNRY463F";
        var logs = new ScopeAwareLogCapture();
        var faults = new AuditFaultSwitch();
        var commit = new FavCommitFault();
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
                services.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commit));
            });

        var space = Space.New();
        await stack.SeedMemberAsync(space);

        // The trigger makes the duplicate for entries whose name says so; its own statement holds no canary.
        await stack.QueryAsync(
            "CREATE FUNCTION ledger.dup_favourite() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            "IF pg_trigger_depth() = 1 AND (EXISTS (SELECT 1 FROM ledger.categories c WHERE c.id = NEW.category_id AND c.name LIKE '%dup-race%') " +
            "OR EXISTS (SELECT 1 FROM ledger.subcategories s WHERE s.id = NEW.subcategory_id AND s.name LIKE '%dup-race%')) THEN " +
            "INSERT INTO ledger.category_favourites (id, tenant_id, person_id, category_id, subcategory_id, created_at) " +
            "VALUES (gen_random_uuid(), NEW.tenant_id, NEW.person_id, NEW.category_id, NEW.subcategory_id, NEW.created_at); " +
            "END IF; RETURN NEW; END $$");
        await stack.QueryAsync("CREATE TRIGGER dup_favourite BEFORE INSERT ON ledger.category_favourites FOR EACH ROW EXECUTE FUNCTION ledger.dup_favourite()");
        using var telemetry = new Telemetry();

        var bills = await CatCreateAsync(stack, space, $"{canary} cat");
        var power = await CatSubCreateAsync(stack, space, bills, $"{canary} sub");
        var racing = await CatCreateAsync(stack, space, $"{canary} dup-race");
        var racingSub = await CatSubCreateAsync(stack, space, bills, $"{canary} dup-race sub");

        var outward = new List<string>();
        var answers = new List<string>();
        var statuses = new List<HttpStatusCode>();

        async Task SendAsync(HttpMethod method, string path, string subject, HttpStatusCode expected)
        {
            using var response = await stack.SendAsync(method, path, subject, space.Tenant);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            response.StatusCode.Should().Be(expected, $"{method} {path}");
            statuses.Add(response.StatusCode);
            var headers = string.Join('\n', response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            outward.Add(headers);
            answers.Add(headers + text);
            if ((int)response.StatusCode >= 400)
            {
                outward.Add(text);
            }
        }

        foreach (var subject in new[] { space.Owner, space.Member })
        {
            foreach (var path in new[] { FavPath(CategoryLevel, bills), FavPath(SubcategoryLevel, power) })
            {
                await SendAsync(HttpMethod.Put, path, subject, HttpStatusCode.NoContent);
                await SendAsync(HttpMethod.Put, path, subject, HttpStatusCode.NoContent);
                await SendAsync(HttpMethod.Get, Cats, subject, HttpStatusCode.OK);
                await SendAsync(HttpMethod.Get, $"{Cats}/{bills}", subject, HttpStatusCode.OK);
            }
        }

        var persons = (await stack.QueryAsync("SELECT DISTINCT person_id::text FROM ledger.category_favourites")).ToList();
        persons.Should().HaveCount(2);

        foreach (var (level, entry, raced) in new[] { (CategoryLevel, bills, racing), (SubcategoryLevel, power, racingSub) })
        {
            var path = FavPath(level, entry);
            await SendAsync(HttpMethod.Delete, path, space.Owner, HttpStatusCode.NoContent);
            await SendAsync(HttpMethod.Delete, path, space.Owner, HttpStatusCode.NoContent);
            foreach (var method in new[] { HttpMethod.Put, HttpMethod.Delete })
            {
                await SendAsync(method, path, Canaries.Unique("stranger"), HttpStatusCode.Forbidden);
                await SendAsync(method, FavPath(level, Guid.CreateVersion7().ToString("D")), space.Owner, HttpStatusCode.NotFound);
            }

            // The real 23505: the statement and its duplicate are both rolled back, the answer is "already marked".
            await SendAsync(HttpMethod.Put, FavPath(level, raced), space.Owner, HttpStatusCode.NoContent);

            // The two faults, for a mark (the owner's was just removed) and an unmark (the member's mark stands).
            faults.Armed = true;
            await SendAsync(HttpMethod.Put, path, space.Owner, HttpStatusCode.InternalServerError);
            await SendAsync(HttpMethod.Delete, path, space.Member, HttpStatusCode.InternalServerError);
            faults.Armed = false;
            commit.Armed = true;
            await SendAsync(HttpMethod.Put, path, space.Owner, HttpStatusCode.InternalServerError);
            await SendAsync(HttpMethod.Delete, path, space.Member, HttpStatusCode.InternalServerError);
            commit.Armed = false;
        }

        // Not vacuous.
        logs.Records.Should().Contain(r => r.ExceptionText != null && r.ExceptionText.Contains("23505", StringComparison.Ordinal), "EF logged the 23505");
        telemetry.Values.Should().Contain("decisya.ledger.operation=favourite_mark").And.Contain("decisya.ledger.operation=favourite_unmark");
        telemetry.Values.Should().Contain("Ledger.MarkFavourite").And.Contain("Ledger.UnmarkFavourite");

        var auditRows = await stack.QueryAsync("SELECT t::text FROM audit.audit_records t");
        auditRows.Should().NotContain(s => s.Contains(canary, StringComparison.OrdinalIgnoreCase), "audit holds ids only");
        outward.Should().NotContain(s => s.Contains(canary, StringComparison.OrdinalIgnoreCase), "no refusal or failure body, and no header");
        logs.Records.Should().NotContain(r => r.Contains(canary), "no log record may hold a name");
        telemetry.Values.Should().NotContain(v => v.Contains(canary, StringComparison.OrdinalIgnoreCase), "no span or metric tag may hold a name");

        foreach (var person in persons.SelectMany(p => new[] { p, p.Replace("-", string.Empty, StringComparison.Ordinal) }))
        {
            foreach (var spelling in new[] { person, person.ToUpperInvariant() })
            {
                answers.Should().NotContain(s => s.Contains(spelling, StringComparison.Ordinal), "no tenant-facing response holds a person id");
                logs.Records.Should().NotContain(r => r.Contains(spelling), "no log record may hold a raw person id");
                telemetry.Values.Should().NotContain(v => v.Contains(spelling, StringComparison.Ordinal), "no span or metric tag may hold a person id");
            }
        }

        var points = telemetry.MetricPoints.Where(p => p.Meter == "Decisya.Ledger").ToList();
        points.Should().NotBeEmpty();
        foreach (var point in points)
        {
            point.Tags.Keys.Should().BeEquivalentTo(["decisya.ledger.operation", "result", "decisya.ledger.reason"], point.Instrument);
        }

        telemetry.MetricPoints.SelectMany(p => p.Tags.Values).Should().NotContain(
            v => v.Contains(bills, StringComparison.OrdinalIgnoreCase) || v.Contains(power, StringComparison.OrdinalIgnoreCase),
            "no entry id is a metric attribute");
    }
}
