using System.Net;

namespace Decisya.Bff.Tests;

/// <summary>
/// #341 G1 Story 1 "A request without antiforgery is refused" (AC-02-1), proven where the check lives: the Api accepts
/// bearer tokens only and the BFF's generic check covers every non-safe verb on <c>/api/*</c> (G2 "Antiforgery").
/// One ledger POST and the two ledger PUTs: without the header the BFF answers 403 and the Api double receives
/// nothing (so nothing is stored); with a valid pair the request is forwarded with the bearer token attached
/// server-side, no cookie and no antiforgery header.
/// </summary>
[Trait("Category", "Integration")]
public class LedgerApiAntiforgeryTests
{
    private const string AccountId = "0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c";
    private const string TransactionId = "0194a1c2-7d3e-7b4f-8a5c-2e3f4a5b6c7d";
    private const string CategoryId = "0194a1c2-7d3e-7b4f-8a5c-3f4a5b6c7d8e";

    private readonly KeycloakBffFixture _keycloakFixture;
    private readonly RedisFixture _redisFixture;

    public LedgerApiAntiforgeryTests(KeycloakBffFixture keycloakFixture, RedisFixture redisFixture)
    {
        _keycloakFixture = keycloakFixture;
        _redisFixture = redisFixture;
    }

    public static TheoryData<string, string, string> LedgerWrites => new()
    {
        { "POST", "/api/ledger/accounts", "{\"name\":\"Everyday\",\"currency\":\"EUR\"}" },
        { "PUT", $"/api/ledger/accounts/{AccountId}/name", "{\"name\":\"Household\"}" },
        { "PUT", $"/api/ledger/accounts/{AccountId}/currency", "{\"currency\":\"JPY\",\"openingBalance\":null,\"openingDate\":null}" },

        // Issue #393 (G3 M393-01 (e)): the correction and the first DELETE verb on /api.
        { "PUT", $"/api/ledger/accounts/{AccountId}/opening-balance", "{\"openingBalance\":null,\"openingDate\":null}" },
        { "DELETE", $"/api/ledger/accounts/{AccountId}", string.Empty },

        // Issue #413 (G3 M413-01): all five transaction writes, the undo extension included.
        {
            "POST", "/api/ledger/transactions",
            $"{{\"accountId\":\"{AccountId}\",\"date\":\"2026-11-02\",\"direction\":\"spending\",\"amount\":{{\"amountMinor\":1250,\"currency\":\"EUR\"}},\"payee\":\"ACME\",\"note\":null}}"
        },
        {
            "PUT", $"/api/ledger/transactions/{TransactionId}",
            $"{{\"version\":\"1\",\"accountId\":\"{AccountId}\",\"date\":\"2026-11-02\",\"direction\":\"spending\",\"amount\":{{\"amountMinor\":1250,\"currency\":\"EUR\"}},\"payee\":\"ACME\",\"note\":null,\"categoryId\":null,\"subcategoryId\":null}}"
        },
        { "DELETE", $"/api/ledger/transactions/{TransactionId}", string.Empty },
        { "POST", $"/api/ledger/transactions/{TransactionId}/undo", string.Empty },
        { "POST", $"/api/ledger/transactions/{TransactionId}/undo-extension", string.Empty },

        // Issue #394: both balance-adjustment writes (set a balance, edit an adjustment).
        {
            "POST", $"/api/ledger/accounts/{AccountId}/balance-adjustments",
            "{\"newBalance\":{\"amountMinor\":5000,\"currency\":\"EUR\"},\"expectedBalance\":{\"amountMinor\":1250,\"currency\":\"EUR\"}}"
        },
        {
            "PUT", $"/api/ledger/transactions/{TransactionId}/balance-adjustment",
            $"{{\"version\":\"1\",\"accountId\":\"{AccountId}\",\"date\":\"2026-11-02\",\"direction\":\"spending\",\"amount\":{{\"amountMinor\":1250,\"currency\":\"EUR\"}}}}"
        },

        // Issue #460 (G3 M460-01 (e)): a create, a rename, a move and both deletes of the category routes.
        { "POST", "/api/ledger/categories", "{\"name\":\"Bills\"}" },
        { "PUT", $"/api/ledger/categories/{CategoryId}/name", "{\"name\":\"Household\"}" },
        { "PUT", $"/api/ledger/subcategories/{CategoryId}/category", $"{{\"categoryId\":\"{CategoryId}\"}}" },
        { "DELETE", $"/api/ledger/categories/{CategoryId}", string.Empty },
        { "DELETE", $"/api/ledger/subcategories/{CategoryId}", string.Empty },

        // Issue #462 (G3 M462-01 (d)): both starter set answers, the bodiless decline included.
        { "POST", "/api/ledger/category-starter-set/accept", "{\"language\":\"en\"}" },
        { "POST", "/api/ledger/category-starter-set/decline", string.Empty },

        // Issue #463 (G3 M463-01 (e)): mark and unmark at both levels, bodiless, and the unmark with no confirmation.
        { "PUT", $"/api/ledger/categories/{CategoryId}/favourite", string.Empty },
        { "DELETE", $"/api/ledger/categories/{CategoryId}/favourite", string.Empty },
        { "PUT", $"/api/ledger/subcategories/{CategoryId}/favourite", string.Empty },
        { "DELETE", $"/api/ledger/subcategories/{CategoryId}/favourite", string.Empty },

        // Issue #477 (G3 M477-04 (b)): the search reads, but it is a POST, so it needs the header like any write.
        { "POST", "/api/ledger/transactions/search", "{\"payee\":\"ACME\"}" },
    };

    private static HttpRequestMessage Write(string method, string path, string body) =>
        new(new HttpMethod(method), path)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };

    [Theory]
    [MemberData(nameof(LedgerWrites))]
    public async Task A_ledger_write_without_the_antiforgery_header_is_refused_and_the_api_receives_nothing(
        string method, string path, string body)
    {
        var ct = TestContext.Current.CancellationToken;
        await _keycloakFixture.EnsureStartedAsync(ct);
        await _redisFixture.EnsureStartedAsync(ct);
        await using var apiDouble = await ApiDouble.StartAsync(ct);
        using var factory = BffFactoryFactory.Create(_keycloakFixture, _redisFixture, apiAddress: apiDouble.Address);
        var result = await LoginFlowHarness.LogInAsync(
            factory, _keycloakFixture, "dev-alice", _keycloakFixture.DevUserPassword, "/dashboard", ct);

        using var request = Write(method, path, body);
        using var response = await result.BffClient.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        apiDouble.Requests.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(LedgerWrites))]
    public async Task A_ledger_write_with_a_valid_antiforgery_pair_is_forwarded_with_the_bearer_token_only(
        string method, string path, string body)
    {
        var ct = TestContext.Current.CancellationToken;
        await _keycloakFixture.EnsureStartedAsync(ct);
        await _redisFixture.EnsureStartedAsync(ct);
        await using var apiDouble = await ApiDouble.StartAsync(ct);
        using var factory = BffFactoryFactory.Create(_keycloakFixture, _redisFixture, apiAddress: apiDouble.Address);
        var result = await LoginFlowHarness.LogInAsync(
            factory, _keycloakFixture, "dev-alice", _keycloakFixture.DevUserPassword, "/dashboard", ct);
        using (var me = await result.BffClient.GetAsync("/bff/me", ct))
        {
            me.EnsureSuccessStatusCode();
        }

        result.BffJar.Cookies.TryGetValue("__Host-decisya-xsrf", out var xsrf).Should().BeTrue();
        using var request = Write(method, path, body);
        request.Headers.Add("X-XSRF-TOKEN", xsrf);
        using var response = await result.BffClient.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the API double answers 200 to everything");
        var forwarded = apiDouble.Requests.Should().ContainSingle().Which;
        forwarded.Method.Should().Be(method);
        forwarded.Path.Should().Be(path);
        forwarded.Headers["Authorization"].Single().Should().StartWith("Bearer ");
        forwarded.Headers.Should().NotContainKey("Cookie");
        forwarded.Headers.Should().NotContainKey("X-XSRF-TOKEN");
    }

    /// <summary>Issue #413 (G3 M413-01): the delete's confirmation header passes through the BFF to the Api unchanged.</summary>
    [Fact]
    public async Task The_Decisya_Confirm_header_of_a_transaction_delete_reaches_the_api_through_the_BFF()
    {
        var ct = TestContext.Current.CancellationToken;
        await _keycloakFixture.EnsureStartedAsync(ct);
        await _redisFixture.EnsureStartedAsync(ct);
        await using var apiDouble = await ApiDouble.StartAsync(ct);
        using var factory = BffFactoryFactory.Create(_keycloakFixture, _redisFixture, apiAddress: apiDouble.Address);
        var result = await LoginFlowHarness.LogInAsync(
            factory, _keycloakFixture, "dev-alice", _keycloakFixture.DevUserPassword, "/dashboard", ct);
        using (var me = await result.BffClient.GetAsync("/bff/me", ct))
        {
            me.EnsureSuccessStatusCode();
        }

        result.BffJar.Cookies.TryGetValue("__Host-decisya-xsrf", out var xsrf).Should().BeTrue();
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/ledger/transactions/{TransactionId}");
        request.Headers.Add("X-XSRF-TOKEN", xsrf);
        request.Headers.Add("Decisya-Confirm", "delete");
        using var response = await result.BffClient.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the API double answers 200 to everything");
        var forwarded = apiDouble.Requests.Should().ContainSingle().Which;
        forwarded.Method.Should().Be("DELETE");
        forwarded.Path.Should().Be($"/api/ledger/transactions/{TransactionId}");
        forwarded.Headers["Decisya-Confirm"].Should().Equal("delete");
        forwarded.Headers["Authorization"].Single().Should().StartWith("Bearer ");
        forwarded.Headers.Should().NotContainKey("X-XSRF-TOKEN");
    }

    /// <summary>Issue #413 (G3 M413-01): a transaction delete with the confirmation but no antiforgery header is still refused.</summary>
    [Fact]
    public async Task A_transaction_delete_with_the_confirmation_header_but_no_antiforgery_header_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await _keycloakFixture.EnsureStartedAsync(ct);
        await _redisFixture.EnsureStartedAsync(ct);
        await using var apiDouble = await ApiDouble.StartAsync(ct);
        using var factory = BffFactoryFactory.Create(_keycloakFixture, _redisFixture, apiAddress: apiDouble.Address);
        var result = await LoginFlowHarness.LogInAsync(
            factory, _keycloakFixture, "dev-alice", _keycloakFixture.DevUserPassword, "/dashboard", ct);

        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/ledger/transactions/{TransactionId}");
        request.Headers.Add("Decisya-Confirm", "delete");
        using var response = await result.BffClient.SendAsync(request, ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        apiDouble.Requests.Should().BeEmpty();
    }
}
