using System.Net;
using System.Text.Json;
using Decisya.Modules.Audit.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #462: the host half of the G3 MUSTs for the two starter set answers over the real <c>Decisya.Api</c> host and a
/// migrated Postgres database: M462-01 (b) and (c) (who may answer, and only for their own space), M462-02 (b) and (c)
/// (the closed language and strict body, refused before any ledger query) and the NFR-104 canaries of M462-05 (c). The
/// parallel and fault matrices are in the Ledger module's tests; the antiforgery refusal is in
/// <c>Decisya.Bff.Tests</c>.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const string StarterAccept = "/api/ledger/category-starter-set/accept";
    private const string StarterDecline = "/api/ledger/category-starter-set/decline";

    private static readonly string[] StarterLanguageCodes = ["en", "de", "fr", "pt"];
    private static readonly string[] StarterStateSeparators = ["; ", " || scopes: ", " | "];

    /// <summary>Names (and ASCII fragments of them) that nothing but the starter set can produce.</summary>
    private static readonly string[] StarterNameCanaries =
    [
        "Bills & Utilities", "Bills \\u0026 Utilities", "Rent or mortgage",
        "Nebenkosten", "Verkehrsmittel", "Unterhalt",
        "Factures et charges", "immobilier", "Ameublement",
        "Faturas e servi", "Despesas com o carro", "Supermercado",
    ];

    private static string StarterBody(string language) => JsonSerializer.Serialize(new { language });

    /// <summary>The status and the body without the per-request trace id; an empty body stays empty.</summary>
    private static async Task<string> StarterRefusalShapeAsync(HttpResponseMessage response)
    {
        var text = await TxTextAsync(response);
        if (text.Length == 0)
        {
            return $"{(int)response.StatusCode}|";
        }

        using var body = JsonDocument.Parse(text);
        var members = body.RootElement.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .Select(p => $"{p.Name}={p.Value.GetRawText()}");
        return $"{(int)response.StatusCode}|{string.Join(",", members)}";
    }

    private static async Task StarterAssertOpenAsync(Stack stack, Space space)
    {
        using var list = await CatListAsync(stack, space);
        var offer = list.RootElement.GetProperty("starterSet");
        offer.ValueKind.Should().Be(JsonValueKind.Array, "the offer is still open");
        offer.EnumerateArray().Select(e => e.GetProperty("language").GetString()!).Should().Equal(StarterLanguageCodes);
    }

    private static Task<List<string>> StarterStateAsync(Stack stack, string tenant) =>
        stack.QueryAsync(
            $"SELECT 'b|' || starter_offer || '|' || lock_version::text FROM ledger.category_books WHERE tenant_id = '{tenant}' " +
            $"UNION ALL SELECT 'c|' || name FROM ledger.categories WHERE tenant_id = '{tenant}' " +
            $"UNION ALL SELECT 's|' || name FROM ledger.subcategories WHERE tenant_id = '{tenant}' " +
            $"UNION ALL SELECT 'a|' || action FROM audit.audit_records WHERE tenant_id = '{tenant}' ORDER BY 1");

    // ---- M462-01 (b): nobody but the owner learns or changes the offer state ----

    [Fact]
    public async Task A_member_gets_one_and_the_same_403_on_both_answers_whatever_the_body_and_the_offer_stays_open()
    {
        await using var stack = await StartAsync();
        var space = Space.New();
        await stack.SeedMemberAsync(space);
        var auditBefore = await TxAuditCountAsync(stack);
        var bodies = new (string Label, string Body)[]
        {
            ("a valid body", StarterBody("en")),
            ("an invalid language", StarterBody("it")),
            ("an unknown member", """{"language":"en","names":[]}"""),
            ("a malformed body", "not json"),
        };
        var shapes = new List<string>();

        foreach (var path in new[] { StarterAccept, StarterDecline })
        {
            foreach (var (label, body) in bodies)
            {
                using var response = await stack.SendAsync(HttpMethod.Post, path, space.Member, space.Tenant, body);
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{path} with {label}");
                shapes.Add(await StarterRefusalShapeAsync(response));
            }
        }

        shapes.Distinct().Should().ContainSingle("the answer does not depend on the route's body");
        (await StarterStateAsync(stack, space.Tenant)).Should().BeEmpty("no book, category or audit record is written");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        await StarterAssertOpenAsync(stack, space);
    }

    [Fact]
    public async Task A_non_member_and_a_caller_with_no_or_an_invalid_tenant_are_refused_before_any_ledger_query()
    {
        // The ledger database cannot be reached, so any ledger query would end in a 5xx.
        await using var stack = await StartAsync(
            additionalConfiguration: [new("ConnectionStrings:ledger", ApiTestFactory.PlaceholderLedgerConnectionString)]);
        var space = Space.New();
        using (var provision = await stack.SendAsync(HttpMethod.Post, StarterAccept, space.Owner, space.Tenant, "not json"))
        {
            provision.StatusCode.Should().Be(HttpStatusCode.BadRequest, "the owner's first request creates the space");
        }

        foreach (var path in new[] { StarterAccept, StarterDecline })
        {
            using var stranger = await stack.SendAsync(
                HttpMethod.Post, path, Canaries.Unique("stranger"), space.Tenant, StarterBody("en"));
            using var noTenant = await stack.SendAsync(HttpMethod.Post, path, Canaries.Unique("nobody"), null, StarterBody("en"));
            using var invalidTenant = await stack.SendAsync(
                HttpMethod.Post, path, Canaries.Unique("nobody"), "not-a-tenant", StarterBody("en"));

            stranger.StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
            noTenant.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
            invalidTenant.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
        }
    }

    // ---- M462-01 (c): an answer changes its own space only (needs the Audit migration of codes 22 and 23) ----

    [Fact]
    public async Task An_accept_and_a_decline_in_one_space_leave_another_spaces_offer_untouched()
    {
        await using var stack = await StartAsync();
        var accepting = Space.New();
        var declining = Space.New();
        var other = Space.New();
        await stack.ProvisionAsync(other);
        await stack.QueryAsync(
            "INSERT INTO ledger.category_books (id, tenant_id, lock_version, starter_offer, created_at) " +
            $"VALUES (gen_random_uuid(), '{other.Tenant}', 0, 'pending', now())");
        var before = await StarterStateAsync(stack, other.Tenant);
        before.Should().Equal("b|pending|0");

        using var accepted = await stack.SendAsync(HttpMethod.Post, StarterAccept, accepting.Owner, accepting.Tenant, StarterBody("de"));
        using var declined = await stack.SendAsync(HttpMethod.Post, StarterDecline, declining.Owner, declining.Tenant);

        accepted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        declined.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await stack.CountAsync($"SELECT count(*) FROM ledger.categories WHERE tenant_id = '{accepting.Tenant}'")).Should().Be(4);
        (await stack.CountAsync($"SELECT count(*) FROM ledger.subcategories WHERE tenant_id = '{accepting.Tenant}'")).Should().Be(12);
        (await stack.ScalarAsync($"SELECT starter_offer FROM ledger.category_books WHERE tenant_id = '{accepting.Tenant}'"))
            .Should().Be("accepted");
        (await stack.ScalarAsync($"SELECT starter_offer FROM ledger.category_books WHERE tenant_id = '{declining.Tenant}'"))
            .Should().Be("declined");
        (await StarterStateAsync(stack, other.Tenant)).Should().Equal(before);
        await StarterAssertOpenAsync(stack, other);
    }

    // ---- M462-04 (c): one 409 body for every closed state ----

    [Fact]
    public async Task Every_closed_state_refuses_both_answers_with_one_and_the_same_409_and_shows_no_offer()
    {
        await using var stack = await StartAsync();
        var declined = Space.New();
        var emptied = Space.New();
        var withdrawn = Space.New();
        var holding = Space.New();

        using (var answer = await stack.SendAsync(HttpMethod.Post, StarterDecline, declined.Owner, declined.Tenant))
        {
            answer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using (var answer = await stack.SendAsync(HttpMethod.Post, StarterAccept, emptied.Owner, emptied.Tenant, StarterBody("en")))
        {
            answer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        List<string> ids;
        using (var list = await CatListAsync(stack, emptied))
        {
            ids = [.. list.RootElement.GetProperty("categories").EnumerateArray().Select(c => c.GetProperty("id").GetString()!)];
        }

        ids.Should().HaveCount(4);
        foreach (var id in ids)
        {
            using var deleted = await CatDeleteAsync(stack, emptied, $"{Cats}/{id}");
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        await stack.SeedMemberAsync(withdrawn);
        var members = await CatCreateAsync(stack, withdrawn, "Mine", withdrawn.Member);
        using (var deleted = await CatDeleteAsync(stack, withdrawn, $"{Cats}/{members}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        // A defect state: the book says pending while the space holds a category.
        await CatCreateAsync(stack, holding, "Held");
        await stack.QueryAsync($"UPDATE ledger.category_books SET starter_offer = 'pending' WHERE tenant_id = '{holding.Tenant}'");

        var shapes = new List<string>();
        foreach (var (label, space) in new[] { ("declined", declined), ("accepted", emptied), ("withdrawn", withdrawn), ("holds a category", holding) })
        {
            var before = await StarterStateAsync(stack, space.Tenant);
            using (var list = await CatListAsync(stack, space))
            {
                list.RootElement.GetProperty("starterSet").ValueKind.Should().Be(JsonValueKind.Null, label);
            }

            using var accept = await stack.SendAsync(HttpMethod.Post, StarterAccept, space.Owner, space.Tenant, StarterBody("en"));
            using var decline = await stack.SendAsync(HttpMethod.Post, StarterDecline, space.Owner, space.Tenant);

            accept.StatusCode.Should().Be(HttpStatusCode.Conflict, label);
            decline.StatusCode.Should().Be(HttpStatusCode.Conflict, label);
            shapes.Add(await StarterRefusalShapeAsync(accept));
            shapes.Add(await StarterRefusalShapeAsync(decline));
            var after = await StarterStateAsync(stack, space.Tenant);

            // The lock version may move; the state, the entries and the records do not.
            after.Where(r => !r.StartsWith("b|", StringComparison.Ordinal)).Should()
                .Equal(before.Where(r => !r.StartsWith("b|", StringComparison.Ordinal)), label);
        }

        shapes.Should().HaveCount(8);
        shapes.Distinct().Should().ContainSingle().Which.Should().Contain("ledger.starter_set_unavailable");
    }

    // ---- M462-02 (b), (c): a closed, exact language and a strict body, refused before any query ----

    [Fact]
    public async Task A_bad_language_or_body_is_refused_with_a_code_only_while_the_ledger_database_cannot_be_reached()
    {
        await using var stack = await StartAsync(
            additionalConfiguration: [new("ConnectionStrings:ledger", ApiTestFactory.PlaceholderLedgerConnectionString)]);
        var space = Space.New();
        const string invalidBody = "ledger.body_invalid";
        const string invalidLanguage = "ledger.language_invalid";
        const string canary = "CNRY462Q";
        var cases = new List<(string Label, string Body, string ContentType, string Code)>
        {
            ("a number", """{"language":1}""", "application/json", invalidBody),
            ("null", """{"language":null}""", "application/json", invalidBody),
            ("no language", "{}", "application/json", invalidBody),
            ("a names member", $$"""{"language":"en","names":["{{canary}}"]}""", "application/json", invalidBody),
            ("a tenant member", """{"language":"en","tenantId":"7c9e6679-7425-40de-944b-e07fc1f90ae7"}""", "application/json", invalidBody),
            ("a duplicated language", """{"language":"en","language":"de"}""", "application/json", invalidBody),
            ("a content type that is not JSON", StarterBody("en"), "text/plain", invalidBody),
            ("a body over 4 KiB", "{\"language\":\"en\"" + new string(' ', 5000) + "}", "application/json", invalidBody),
            ("text that is not JSON", canary, "application/json", invalidBody),
        };
        foreach (var language in new[] { "it", "EN", "de-CH", "pt-BR", "pt-PT", "pt_PT", " en", "en ", "1", "English", "", canary })
        {
            cases.Add(($"the language '{language}'", StarterBody(language), "application/json", invalidLanguage));
        }

        foreach (var (label, body, contentType, code) in cases)
        {
            using var response = await stack.SendAsync(HttpMethod.Post, StarterAccept, space.Owner, space.Tenant, body, contentType);

            await CatAssertRefusalAsync(response, HttpStatusCode.BadRequest, code, label);
            (await TxTextAsync(response)).Should().NotContain(canary, $"{label}: a refused value is never echoed");
        }

        // Not vacuous: an accepted value does reach the database, which is not there.
        using var valid = await stack.SendAsync(HttpMethod.Post, StarterAccept, space.Owner, space.Tenant, StarterBody("en"));
        ((int)valid.StatusCode).Should().BeGreaterThanOrEqualTo(500);
    }

    // ---- M462-05 (c), NFR-104 (needs the Audit migration of codes 22 and 23) ----

    [Fact]
    public async Task Neither_the_language_nor_a_starter_name_leaves_the_ledger_tables()
    {
        const string canary = "CNRY462L";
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
        using var telemetry = new Telemetry();
        var problems = new List<string>();
        var statuses = new List<HttpStatusCode>();

        async Task SendAsync(string path, string subject, string tenant, string? body = null)
        {
            using var response = await stack.SendAsync(HttpMethod.Post, path, subject, tenant, body);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
            problems.AddRange(response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            if ((int)response.StatusCode >= 400)
            {
                problems.Add(text);
            }
        }

        // An accept in each language, with every refusal around it.
        foreach (var language in StarterLanguageCodes)
        {
            var space = Space.New();
            await stack.SeedMemberAsync(space);
            await SendAsync(StarterAccept, space.Owner, space.Tenant, StarterBody(canary));
            await SendAsync(StarterAccept, space.Owner, space.Tenant, $$"""{"language":"{{language}}","{{canary}}":1}""");
            await SendAsync(StarterAccept, space.Member, space.Tenant, StarterBody(language));
            await SendAsync(StarterAccept, space.Owner, space.Tenant, StarterBody(language));
            await SendAsync(StarterAccept, space.Owner, space.Tenant, StarterBody(language));
            await SendAsync(StarterDecline, space.Owner, space.Tenant);
        }

        var declining = Space.New();
        await SendAsync(StarterDecline, declining.Owner, declining.Tenant);

        // A failed accept, so an exception is logged after the whole set was saved.
        var failing = Space.New();
        await stack.ProvisionAsync(failing);
        faults.Armed = true;
        await SendAsync(StarterAccept, failing.Owner, failing.Tenant, StarterBody("de"));
        statuses[^1].Should().Be(HttpStatusCode.InternalServerError);
        faults.Armed = false;

        // Not vacuous.
        statuses.Should().Contain(
            [HttpStatusCode.NoContent, HttpStatusCode.BadRequest, HttpStatusCode.Forbidden, HttpStatusCode.Conflict]);
        (await stack.CountAsync("SELECT count(*) FROM ledger.categories")).Should().Be(16, "four accepts, and nothing from the failed one");
        logs.Records.Should().Contain(r => r.ExceptionText != null && r.ExceptionText.Contains("Injected fault", StringComparison.Ordinal));
        telemetry.Values.Should().Contain("decisya.ledger.operation=starter_set_accept");
        telemetry.Values.Should().Contain("decisya.ledger.operation=starter_set_decline");
        telemetry.Values.Should().Contain("Ledger.AcceptStarterSet");
        (await stack.QueryAsync("SELECT action FROM audit.audit_records ORDER BY 1")).Should().Equal(
            "ledger.starter_set.accept", "ledger.starter_set.accept", "ledger.starter_set.accept", "ledger.starter_set.accept",
            "ledger.starter_set.decline");

        var auditValues = await stack.QueryAsync(
            "SELECT coalesce(c.value, '') FROM audit.audit_records t, jsonb_each_text(to_jsonb(t)) AS c");
        auditValues.Should().NotBeEmpty();
        foreach (var marker in StarterNameCanaries.Append(canary))
        {
            auditValues.Should().NotContain(v => v.Contains(marker, StringComparison.OrdinalIgnoreCase), "audit holds ids only");
            problems.Should().NotContain(v => v.Contains(marker, StringComparison.OrdinalIgnoreCase), "no problem body or header");
            logs.Records.Should().NotContain(r => r.Contains(marker), $"no log record or exception text may contain {marker}");
            telemetry.Values.Should().NotContain(v => v.Contains(marker, StringComparison.OrdinalIgnoreCase), "no span, event or metric tag");
        }

        // A two-letter code cannot be searched as a substring: no column, tag or structured value may equal one.
        // Enumerable.Contains by name: an array's Contains would bind to the span overload, which an expression tree cannot hold.
        auditValues.Should().NotContain(v => Enumerable.Contains(StarterLanguageCodes, v), "no audit column holds the language");
        telemetry.Values.Should().NotContain(
            v => StarterLanguageCodes.Any(code => v.EndsWith("=" + code, StringComparison.Ordinal)), "no tag holds the language");
        var ownRecords = logs.Records.Where(r => r.Category.StartsWith("Decisya", StringComparison.Ordinal)).ToList();
        ownRecords.Should().NotBeEmpty();
        ownRecords.SelectMany(r => r.StateText.Split(StarterStateSeparators, StringSplitOptions.RemoveEmptyEntries)).Should().NotContain(
            v => StarterLanguageCodes.Any(code => v.EndsWith("=" + code, StringComparison.Ordinal)), "no log value holds the language");

        var points = telemetry.MetricPoints.Where(p => p.Meter == "Decisya.Ledger").ToList();
        points.Should().NotBeEmpty();

        // R-462-9: a refused answer is counted with the bounded reason of the offer.
        var requests = points.Where(p => p.Instrument == "decisya.ledger.requests").ToList();
        foreach (var operation in new[] { "starter_set_accept", "starter_set_decline" })
        {
            requests.Should().Contain(
                p => p.Tags["decisya.ledger.operation"] == operation
                    && p.Tags["result"] == "refused"
                    && p.Tags["decisya.ledger.reason"] == "starter_set_unavailable",
                operation);
        }

        foreach (var point in points)
        {
            point.Tags.Keys.Should().BeEquivalentTo(["decisya.ledger.operation", "result", "decisya.ledger.reason"], point.Instrument);
        }
    }
}
