using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using Decisya.Modules.IdentityOps;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Infrastructure;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401 (G2 "Test hosts", N-3): runs the real Api host with the real <c>PersonResolver</c> against the one Postgres
/// container the Api tests already share (<see cref="TenancyDatabaseFixture"/>; a fresh database per host, no extra container).
/// <c>identity_ops</c> is migrated with the module's own migration and the host's resolver is the module's registration over that
/// database, so the connection limits (pool 20, 5 s) are the production ones. A terminal test-only branch records
/// <c>ICurrentCaller.PersonId</c> in-process (the HTTP boundary refuses a person id, so no response ever carries it).
/// </summary>
internal sealed class RealIdentityOpsHost : IAsyncDisposable
{
    internal const string PersonPath = "/__test/person";

    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly TestTokenIssuer _issuer;

    private readonly string?[] _pooledStrings;

    private RealIdentityOpsHost(WebApplicationFactory<Program> factory, TestTokenIssuer issuer, string owner, PersonSink sink, string?[] pooledStrings)
    {
        _factory = factory;
        _issuer = issuer;
        _pooledStrings = pooledStrings;
        OwnerConnectionString = owner;
        Sink = sink;
        _client = factory.CreateClient();
    }

    /// <summary>The owner connection string of the host's database. Never log or print it.</summary>
    public string OwnerConnectionString { get; }

    public PersonSink Sink { get; }

    public IServiceProvider Services => _factory.Services;

    public static async Task<RealIdentityOpsHost> StartAsync(
        TenancyDatabaseFixture database,
        TestTokenIssuer issuer,
        CancellationToken cancellationToken,
        Action<ILoggingBuilder>? configureLogging = null,
        Func<string, string>? identityOpsConnection = null,
        bool allModules = false)
    {
        // allModules (#402, R-P20): tenancy, identity_ops, entitlements, ledger and audit are all migrated in the one database and
        // the host's entitlements and ledger connections point at it (the CapabilitiesPostgresTests and LedgerEndpointPostgresTests
        // pattern), so every tenant-facing route answers from real Postgres, not from a placeholder connection.
        var owner = allModules
            ? await database.CreateFullyMigratedDatabaseAsync(cancellationToken)
            : await database.CreateFreshDatabaseAsync(cancellationToken);
        await MigrateAsync(owner, cancellationToken);

        List<KeyValuePair<string, string?>> configuration = [new("ConnectionStrings:tenancy", owner)];
        if (allModules)
        {
            var ledger = new DbContextOptionsBuilder<LedgerDbContext>();
            LedgerDbContextOptions.Configure(ledger, owner);
            await using (var db = new LedgerDbContext(ledger.Options, new TestCurrentTenant()))
            {
                await db.Database.MigrateAsync(cancellationToken);
            }

            var apiConnection = new NpgsqlConnectionStringBuilder(owner) { MaxPoolSize = 24 }.ConnectionString;
            configuration[0] = new("ConnectionStrings:tenancy", apiConnection);
            configuration.Add(new("ConnectionStrings:entitlements", apiConnection));
            configuration.Add(new("ConnectionStrings:ledger", apiConnection));
        }

        var identityOpsString = identityOpsConnection?.Invoke(owner) ?? owner;
        string?[] pooledStrings = [owner, identityOpsString, .. configuration.Select(pair => pair.Value)];

        var sink = new PersonSink();
        var factory = ApiTestFactory.Create(
            issuer,
            extraConfiguration: configuration,
            configureLogging: configureLogging,
            configureServices: services =>
            {
                services.RemoveAll<IPersonResolver>();
                services.AddIdentityOpsModule(identityOpsString);
                services.AddSingleton<IStartupFilter>(new PersonProbeStartupFilter(sink));
            });

        return new RealIdentityOpsHost(factory, issuer, owner, sink, pooledStrings);
    }

    public static async Task MigrateAsync(string ownerConnectionString, CancellationToken cancellationToken)
    {
        var migration = new NpgsqlConnectionStringBuilder(ownerConnectionString) { Pooling = false }.ConnectionString;
        var options = new DbContextOptionsBuilder<IdentityOpsDbContext>();
        IdentityOpsDbContextOptions.Configure(options, migration);
        await using var db = new IdentityOpsDbContext(options.Options, new TestCurrentTenant());
        await db.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>A token for a tenant user (a null tenant gives no <c>tenant_id</c> claim).</summary>
    public string TokenFor(string sub, string? tenant) => _issuer.IssueAccessToken(sub, DecisyaTestTokens.Tenant(tenant));

    /// <summary>A token with the platform-admin role and no tenant (the shape the admin tests use).</summary>
    public string AdminTokenFor(string sub)
    {
        var claims = _issuer.DefaultClaims(subject: sub);
        claims["roles"] = new[] { "platform-admin" };
        return TestTokenIssuer.IssueToken(claims, _issuer.RsaSigningKey, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256);
    }

    /// <summary>A token with the platform-admin role and a <c>tenant_id</c> claim (the role never changes a platform-scope claim's outcome).</summary>
    public string AdminTokenForTenant(string sub, string tenant)
    {
        var claims = _issuer.DefaultClaims(subject: sub);
        claims["roles"] = new[] { "platform-admin" };
        claims["tenant_id"] = tenant;
        return TestTokenIssuer.IssueToken(claims, _issuer.RsaSigningKey, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256);
    }

    public async Task<HttpResponseMessage> GetAsync(string path, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request, cancellationToken);
    }

    /// <summary>Any method with an optional JSON body, bearer token attached (#402 route sweep).</summary>
    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string token,
        string? jsonBody,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        foreach (var header in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
        }

        return await _client.SendAsync(request, cancellationToken);
    }

    /// <summary>The (tenant, person) rows for one identity, read as the owner with no tenant filter.</summary>
    public async Task<List<(Guid Tenant, Guid Person)>> LinksOfAsync(string identity, CancellationToken cancellationToken)
    {
        var rows = new List<(Guid, Guid)>();
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(OwnerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT tenant_id, person_id FROM identity_ops.identity_links WHERE identity_id = @identity", connection);
        command.Parameters.AddWithValue("identity", identity);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetGuid(0), reader.GetGuid(1)));
        }

        return rows;
    }

    /// <summary>The person ids of every membership of one tenant, read as the owner with no tenant filter (#402).</summary>
    public async Task<List<Guid>> MembershipPeopleAsync(Guid tenant, CancellationToken cancellationToken)
    {
        var people = new List<Guid>();
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(OwnerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT person_id FROM tenancy.memberships WHERE tenant_id = @tenant ORDER BY created_at, person_id", connection);
        command.Parameters.AddWithValue("tenant", tenant);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            people.Add(reader.GetGuid(0));
        }

        return people;
    }

    /// <summary>How many memberships name one person, in any tenant (#402).</summary>
    public async Task<long> MembershipsOfPersonAsync(Guid person, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(OwnerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM tenancy.memberships WHERE person_id = @person", connection);
        command.Parameters.AddWithValue("person", person);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task<long> TotalLinksAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(OwnerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM identity_ops.identity_links", connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>The generic 403 or 500 body: title, status and traceId (and type), and nothing that names a value.</summary>
    public static async Task AssertGenericProblemAsync(HttpResponseMessage response, int status, CancellationToken cancellationToken)
    {
        ((int)response.StatusCode).Should().Be(status);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = System.Text.Json.JsonDocument.Parse(text);
        var names = document.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        names.Should().Contain(["title", "status", "traceId"]);
        names.Should().BeSubsetOf(["type", "title", "status", "traceId"], "no detail, exception text or value is in the body");
        document.RootElement.GetProperty("status").GetInt32().Should().Be(status);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();

        // Npgsql pools outlive the host and are keyed by the exact string: close them under every form the modules rewrote it to.
        NpgsqlPools.ClearAllForms(_pooledStrings);
    }

    /// <summary>What the probe saw: the caller's identity id (from the principal) and the person id it carried, in-process only.</summary>
    internal sealed class PersonSink
    {
        public ConcurrentQueue<(string Sub, PersonId? Person)> Seen { get; } = new();

        public List<PersonId?> PeopleOf(string sub) => [.. Seen.Where(entry => entry.Sub == sub).Select(entry => entry.Person)];
    }

    private sealed class PersonProbeStartupFilter(PersonSink sink) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);

            app.Map(PersonPath, branch => branch.Run(async context =>
            {
                var caller = context.RequestServices.GetRequiredService<ICurrentCaller>();
                PersonId? person = null;
                try
                {
                    person = caller.PersonId;
                }
                catch (InvalidOperationException)
                {
                    // No person for this caller (a tenant-less non-admin): recorded as null.
                }

                // The identity id is read from the validated principal: ICurrentCaller no longer carries it (#402).
                var sub = context.User.FindFirst("sub")?.Value
                    ?? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                    ?? string.Empty;
                sink.Seen.Enqueue((sub, person));
                await context.Response.WriteAsync("ok", context.RequestAborted);
            }));
        };
    }
}
