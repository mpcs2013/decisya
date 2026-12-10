using System.Text.Json;
using Decisya.SharedKernel.Identity;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Story 4 scenarios 1 and 2 and G2 rule R-P12 part 1 (the source scans, parts 2 and 3, are
/// <c>PersonIdHttpSourceRuleTests</c> in Decisya.ArchitectureTests): the three serializer options instances that exist at merge
/// (the Api's configured HTTP options, <c>AdminJson.Options</c> and <c>LedgerJson.Options</c>) refuse a <c>PersonId</c> in both
/// directions, and the thrown message holds no person id.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PersonIdHttpBoundaryTests : IDisposable
{
    private const string Refusal = "A PersonId is never read from or written to an HTTP body.";

    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    private sealed class HoldsPerson
    {
        public PersonId Person { get; set; }
    }

    private static JsonSerializerOptions OptionsOf(string typeName, string assemblyName) =>
        (JsonSerializerOptions)Type.GetType($"{typeName}, {assemblyName}", throwOnError: true)!
            .GetProperty("Options")!.GetValue(null)!;

    private static void AssertRefuses(JsonSerializerOptions options)
    {
        var person = PersonId.New();
        var canonical = person.ToCanonicalString();

        var write = () => JsonSerializer.Serialize(new HoldsPerson { Person = person }, options);
        var read = () => JsonSerializer.Deserialize<HoldsPerson>("{\"person\":\"" + canonical + "\"}", options);

        write.Should().Throw<InvalidOperationException>().Which.Message.Should().Be(Refusal).And.NotContain(canonical);
        read.Should().Throw<InvalidOperationException>().Which.Message.Should().Be(Refusal).And.NotContain(canonical);
    }

    [Fact]
    public void The_Api_s_configured_HTTP_options_refuse_a_person_id_in_both_directions()
    {
        using var factory = ApiTestFactory.Create(_issuer);

        var options = factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;

        AssertRefuses(options);
    }

    [Fact]
    public void AdminJson_Options_refuse_a_person_id_in_both_directions()
    {
        AssertRefuses(OptionsOf("Decisya.Modules.Admin.Endpoints.AdminJson", "Decisya.Modules.Admin"));
    }

    [Fact]
    public void LedgerJson_Options_refuse_a_person_id_in_both_directions()
    {
        AssertRefuses(OptionsOf("Decisya.Modules.Ledger.Endpoints.LedgerJson", "Decisya.Modules.Ledger"));
    }
}
