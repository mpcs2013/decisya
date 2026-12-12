using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Decisya.Modules.Tenancy.Domain;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #402, G1 Story 2, scenarios 1 and 2 (BC-2), over the real Api host and a real, migrated Postgres database: the members list
/// carries exactly <c>role</c> and <c>isCaller</c> per item with only the caller's row true, and the server orders it by
/// <c>created_at</c>, then by <c>person_id</c>. The order is proven through the roles, which the seeded rows are built to make
/// distinguishable: the expected sequence differs from a reversed created-at order and from a reversed person-id tie-break.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TenancyMembersListTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose()
    {
        _issuer.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task The_members_list_carries_only_role_and_isCaller_and_is_ordered_by_created_at_then_person_id()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = await database.CreateFreshDatabaseAsync(ct);
        var tenant = Guid.NewGuid().ToString();
        var alice = Canaries.Unique("alice");

        await using var factory = ApiTestFactory.Create(_issuer, extraConfiguration: [new("ConnectionStrings:tenancy", connectionString)]);
        using var client = factory.CreateClient();

        // Alice's first request provisions the space and her Owner row, created at "now".
        using (var provision = await GetAsync(client, "/api/tenancy/me", _issuer.IssueAccessToken(alice, DecisyaTestTokens.Tenant(tenant)), ct))
        {
            provision.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var now = SystemClock.Instance.GetCurrentInstant();
        var early = now.Minus(Duration.FromHours(1));
        var late = now.Plus(Duration.FromHours(1));
        var tenantId = TenantId.Parse(tenant);
        var low = PersonId.From(Guid.Parse("00000000-0000-4000-8000-00000000000a"));
        var high = PersonId.From(Guid.Parse("00000000-0000-4000-8000-00000000000b"));

        var optionsBuilder = new DbContextOptionsBuilder<TenancyDbContext>();
        TenancyDbContextOptions.Configure(optionsBuilder, connectionString);
        await using (var seed = new TenancyDbContext(optionsBuilder.Options, new TestCurrentTenant { Resolution = TenantResolution.For(tenantId) }))
        {
            // Two rows at the same late instant: the person id breaks the tie (low Member before high Owner).
            seed.Memberships.Add(new Membership(tenantId, high, TenantRole.Owner, late));
            seed.Memberships.Add(new Membership(tenantId, low, TenantRole.Member, late));
            seed.Memberships.Add(new Membership(tenantId, PersonId.New(), TenantRole.Member, early));
            await seed.SaveChangesAsync(ct);
        }

        using var response = await GetAsync(client, "/api/tenancy/members", _issuer.IssueAccessToken(alice, DecisyaTestTokens.Tenant(tenant)), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var members = body.RootElement.GetProperty("members").EnumerateArray().ToList();
        members.Should().HaveCount(4);
        foreach (var member in members)
        {
            member.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["role", "isCaller"]);
        }

        members.Select(m => m.GetProperty("role").GetString()).Should().Equal(
            ["Member", "Owner", "Member", "Owner"], "created_at ascending (early Member, Alice's Owner, then the two late rows), the tie by person_id ascending");
        members.Select(m => m.GetProperty("isCaller").GetBoolean()).Should().Equal(
            [false, true, false, false], "only Alice's own row is the caller's");
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, ct);
    }
}
