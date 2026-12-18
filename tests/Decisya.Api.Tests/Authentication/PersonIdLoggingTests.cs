using System.Net;
using System.Security.Cryptography;
using System.Text;
using Decisya.ServiceDefaults.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #402, G2 rule R-P14 (runtime part), BC-6, NFR-95 log half: on the real Api host with the real resolver and real Postgres,
/// the <c>user_id</c> field of the request's log lines equals the keyed hash of the person id under the label
/// <c>decisya.person_id.v1</c> (computed here independently from the configured key), differs from the hash the identity id or the
/// person text would get under the old label, and no captured line holds the identity id or the person id in any spelling.
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class PersonIdLoggingTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    private static string Mac(byte[] key, string text) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));

    [Fact]
    public async Task The_user_id_of_a_request_is_the_person_hash_and_no_line_holds_the_identity_id_or_the_person_id()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(
            database, _issuer, ct,
            builder => builder.Services.AddSingleton<ILoggerProvider>(
                sp => new EnrichmentCapturingLoggerProvider(sp.GetRequiredService<ILogEnrichmentContext>())));
        var capture = host.Services.GetServices<ILoggerProvider>().OfType<EnrichmentCapturingLoggerProvider>().Single();
        var key = Convert.FromBase64String(host.Services.GetRequiredService<IOptions<DecisyaObservabilityOptions>>().Value.UserIdHashKey!);
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var tenant = Guid.NewGuid();

        using (var response = await host.GetAsync("/api/tenancy/me", host.TokenFor(sub, tenant.ToString()), ct))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var person = (await host.LinksOfAsync(sub, ct)).Single().Person.ToString("D");
        var expected = Mac(key, "decisya.person_id.v1\0" + person);
        var records = capture.Records.Where(r => r.TenantId == tenant.ToString() && r.UserIdHash is not null).ToList();

        records.Should().NotBeEmpty("the request produced enriched lines");
        records.Should().OnlyContain(r => r.UserIdHash == expected, "user_id is the person-id hash");
        expected.Should().NotBe(Mac(key, "decisya.user_id.v1\0" + person), "the person label differs from the identity label");
        expected.Should().NotBe(Mac(key, "decisya.user_id.v1\0" + sub));
        foreach (var canary in new[] { sub, person, person.Replace("-", string.Empty, StringComparison.Ordinal), person.ToUpperInvariant() })
        {
            capture.Records.Should().NotContain(r => r.StateText.Contains(canary, StringComparison.OrdinalIgnoreCase), "no line holds the canary");
        }
    }
}
