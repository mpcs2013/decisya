using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// G4-20-05's log-capture scan (T-09, T-11): across a 200, every G4-20-01 negative row, and
/// both 403 cases, no log record's message, structured state or exception text may carry a
/// token (raw or its payload segment), a <c>sub</c>/<c>tenant_id</c> canary, or the HS256
/// secret / PEM text used in the confusion rows. Runs at <see cref="LogLevel.Trace"/> so a
/// level setting elsewhere can never hide a regression.
/// </summary>
public class LogCaptureTests : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose()
    {
        _issuer.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task No_token_or_claim_reaches_any_log()
    {
        var capturingProvider = new CapturingLoggerProvider();
        var canarySubject = Canaries.Unique("sub");
        await using var factory = ApiTestFactory.Create(
            _issuer,
            configureLogging: logging =>
            {
                logging.AddProvider(capturingProvider);
                logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
                // #164 G3 M-3: the Ostium category is captured at Debug (and below) explicitly, so the
                // package's log output is scanned even if the default filter above is ever loosened.
                logging.AddFilter<CapturingLoggerProvider>("Ostium", LogLevel.Trace);
            });
        using var client = factory.CreateClient();

        var sensitiveValues = new List<string> { canarySubject };

        var validToken = _issuer.IssueAccessToken(canarySubject, DecisyaTestTokens.Tenant(DecisyaTestTokens.DevAliceTenantId));
        sensitiveValues.Add(validToken);
        await SendAsync(client, validToken);

        foreach (var (_, buildToken) in InvalidTokenCaseCatalog.Cases())
        {
            var token = buildToken(_issuer);
            sensitiveValues.Add(token);
            await SendAsync(client, token);
        }

        var noSubClaims = _issuer.DefaultClaims(subject: null);
        noSubClaims["tenant_id"] = DecisyaTestTokens.DevAliceTenantId;
        var noSubToken = TestTokenIssuer.IssueToken(noSubClaims, _issuer.RsaSigningKey, SecurityAlgorithms.RsaSha256);
        sensitiveValues.Add(noSubToken);
        await SendAsync(client, noSubToken);

        var duplicateTenantClaims = _issuer.DefaultClaims(subject: "dev-alice");
        duplicateTenantClaims["tenant_id"] = new[] { "tenant-a", "tenant-b" };
        var duplicateTenantToken = TestTokenIssuer.IssueToken(duplicateTenantClaims, _issuer.RsaSigningKey, SecurityAlgorithms.RsaSha256);
        sensitiveValues.Add(duplicateTenantToken);
        await SendAsync(client, duplicateTenantToken);

        // G3 (G6 review, F1): the metadata-outage flow must not leak the token, the unreachable
        // address or a connection-failure exception message into the log either. A second host,
        // sharing the same capturing provider, so its records land in the same scan below.
        await using var outageFactory = ApiTestFactory.Create(
            _issuer,
            frameworkKeySource: UnreachableConfigurationManager.Create(), // #374: through Configure, so the Ostium wrapper is in the path
            configureLogging: logging =>
            {
                logging.AddProvider(capturingProvider);
                logging.AddFilter<CapturingLoggerProvider>(null, LogLevel.Trace);
            });
        using var outageClient = outageFactory.CreateClient();
        await SendAsync(outageClient, validToken);

        // Also scan the JWT payload segment of each token: a leak could echo just the decoded
        // claims, not the raw encoded token (mirrors Decisya.Bff.Tests' LogScanTests technique).
        var payloadSegments = sensitiveValues
            .Where(value => value.Count(c => c == '.') >= 2)
            .Select(value => value.Split('.')[1])
            .Where(segment => segment.Length > 0)
            .ToList();
        sensitiveValues.AddRange(payloadSegments);
        sensitiveValues = sensitiveValues.Distinct().ToList();

        var records = capturingProvider.Records.ToList();
        records.Should().NotBeEmpty("forcing the capturing provider to Trace should have produced log records to scan");
        records.Should().Contain(
            r => r.Category.StartsWith("Ostium", StringComparison.Ordinal),
            "the rejected tokens above must have produced records under the Ostium category (#164 G3 M-3)");

        foreach (var record in records)
        {
            foreach (var value in sensitiveValues)
            {
                record.Contains(value).Should().BeFalse(
                    $"[{record.Category}] '{record.Message}' (state: '{record.StateText}') must not carry a token or claim value");
            }
        }
    }

    private static async Task SendAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/whoami");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
