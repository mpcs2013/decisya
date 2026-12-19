using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Decisya.AppHost;

namespace Decisya.Identity.Tests;

/// <summary>
/// ADR-0007's image-equality test, widened to Keycloak by issue #17 (G2, G4-17-17): the
/// AppHost, this project's Testcontainers fixture (through the linked
/// <see cref="ContainerImages"/> source) and the agent sandbox's image allow-list
/// (<c>.devcontainer/engine/images.Dockerfile</c>) must all resolve to the exact same image
/// reference.
/// </summary>
[Trait("Category", "Unit")]
public class ContainerImageParityTests
{
    private static readonly Regex FromLine = new(
        @"^FROM\s+(?<reference>\S+)\s+AS\s+(?<alias>\S+)\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static string ReadImagesDockerfile() =>
        File.ReadAllText(RepoPaths.Find(Path.Combine(".devcontainer", "engine", "images.Dockerfile")));

    private static Dictionary<string, string> ParseAliasToReference()
    {
        var content = ReadImagesDockerfile();
        return FromLine.Matches(content)
            .ToDictionary(m => m.Groups["alias"].Value, m => m.Groups["reference"].Value);
    }

    [Fact]
    public void The_sandbox_image_list_has_a_postgres_alias_matching_ContainerImages()
    {
        var aliases = ParseAliasToReference();

        aliases.Should().ContainKey("postgres");
        aliases["postgres"].Should().Be(ContainerImages.Reference(
            ContainerImages.PostgresRegistry, ContainerImages.PostgresImage,
            ContainerImages.PostgresTag, ContainerImages.PostgresSha256));
    }

    [Fact]
    public void The_sandbox_image_list_has_a_keycloak_alias_matching_ContainerImages()
    {
        var aliases = ParseAliasToReference();

        aliases.Should().ContainKey(
            "keycloak",
            "devops adds this line to .devcontainer/engine/images.Dockerfile in the same PR (#17 G4, devops step)");
        aliases["keycloak"].Should().Be(ContainerImages.Reference(
            ContainerImages.KeycloakRegistry, ContainerImages.KeycloakImage,
            ContainerImages.KeycloakTag, ContainerImages.KeycloakSha256));
    }

    [Fact]
    public void The_sandbox_image_list_has_a_redis_alias_matching_ContainerImages()
    {
        var aliases = ParseAliasToReference();

        aliases.Should().ContainKey(
            "redis",
            "devops adds this line to .devcontainer/engine/images.Dockerfile in the same PR (#18 G4, devops step)");
        aliases["redis"].Should().Be(ContainerImages.Reference(
            ContainerImages.RedisRegistry, ContainerImages.RedisImage,
            ContainerImages.RedisTag, ContainerImages.RedisSha256));
    }

    [Fact]
    public void The_sandbox_image_list_has_a_caddy_alias_matching_ContainerImages()
    {
        var aliases = ParseAliasToReference();

        aliases.Should().ContainKey(
            "caddy",
            "the orchestrator adds this line to .devcontainer/engine/images.Dockerfile in the same PR (#120, D2)");
        aliases["caddy"].Should().Be(ContainerImages.Reference(
            ContainerImages.CaddyRegistry, ContainerImages.CaddyImage,
            ContainerImages.CaddyTag, ContainerImages.CaddySha256));
    }

    [Fact]
    public void The_sandbox_image_list_has_an_otelcollector_alias_matching_ContainerImages()
    {
        var aliases = ParseAliasToReference();

        aliases.Should().ContainKey(
            "otelcollector",
            "the orchestrator adds this line to .devcontainer/engine/images.Dockerfile in the same PR (#120, D2)");
        aliases["otelcollector"].Should().Be(ContainerImages.Reference(
            ContainerImages.OtelCollectorRegistry, ContainerImages.OtelCollectorImage,
            ContainerImages.OtelCollectorTag, ContainerImages.OtelCollectorSha256));
    }

    [Fact]
    public void The_Caddy_reference_is_the_self_built_image_and_the_collector_an_exact_patch_tag_on_docker_io()
    {
        ContainerImages.CaddyRegistry.Should().Be("ghcr.io");
        ContainerImages.CaddyImage.Should().Be("mpcs2013/decisya-caddy");
        ContainerImages.CaddyTag.Should().MatchRegex(@"^\d+\.\d+\.\d+-[0-9a-f]{40}$");

        ContainerImages.OtelCollectorRegistry.Should().Be("docker.io");
        ContainerImages.OtelCollectorImage.Should().Be("otel/opentelemetry-collector");
        ContainerImages.OtelCollectorTag.Should().MatchRegex(@"^\d+\.\d+\.\d+$");
    }

    /// <summary>
    /// #428, G3 M-1: the collector is pinned to 0.167.0 (Go stdlib go1.27.5, golang.org/x/net v0.64.0,
    /// configgrpc and confighttp v1.73.0), which fixes GO-2026-7037, -7038, -7051 and -7052 and keeps the
    /// GHSA-vf52-ppm4-c35w fix (#384), so it needs and carries no exception. The sandbox list and the
    /// committed Compose file carry the same pin. Earlier pin (#384): 0.166.0.
    /// </summary>
    [Fact]
    public void The_collector_is_pinned_to_0_167_0_with_its_digest_in_ContainerImages_the_sandbox_list_and_Compose()
    {
        const string digest = "5aa3a4501ec3748a48ec7bc1558ce8803d8250f3f859cd8fbc789f3f771dac83";
        const string reference = "docker.io/otel/opentelemetry-collector:0.167.0@sha256:" + digest;

        ContainerImages.OtelCollectorTag.Should().Be("0.167.0");
        ContainerImages.OtelCollectorSha256.Should().Be(digest);
        ParseAliasToReference()["otelcollector"].Should().Be(reference);

        var compose = File.ReadAllText(
            RepoPaths.Find(Path.Combine("deploy", "compose", "docker-compose.yaml")));
        compose.Should().Contain(reference);
    }

    /// <summary>
    /// #225 (G2 section 4): the committed Compose file carries the same Caddy reference as
    /// <see cref="ContainerImages"/>. Depends on Marco regenerating the Compose file.
    /// </summary>
    [Fact]
    public void The_Caddy_reference_is_equal_in_ContainerImages_the_sandbox_list_and_Compose()
    {
        var reference = ContainerImages.Reference(
            ContainerImages.CaddyRegistry, ContainerImages.CaddyImage,
            ContainerImages.CaddyTag, ContainerImages.CaddySha256);

        ParseAliasToReference()["caddy"].Should().Be(reference);

        var compose = File.ReadAllText(
            RepoPaths.Find(Path.Combine("deploy", "compose", "docker-compose.yaml")));
        compose.Should().Contain(reference);
    }

    /// <summary>
    /// #183, G3 M-1, reduced by #225: the zlib CVE-2026-85091 exceptions stay gone (the bumped
    /// digests carry the fix).
    /// </summary>
    [Fact]
    public void The_exceptions_file_has_no_zlib_CVE_2026_85091_entry()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            RepoPaths.Find(Path.Combine(".github", "image-scan", "exceptions.json"))));
        var entries = document.RootElement.GetProperty("exceptions").EnumerateArray().ToList();

        entries.Where(e => e.GetProperty("id").GetString() == "CVE-2026-85091")
            .Should().BeEmpty();
    }

    /// <summary>
    /// #225 (replaces the #187 bridge test and the ADR-0015 item-4 text test): ADR-0015 item 4 is
    /// retired. No #142, #183 or #187 entry remains, no Alpine or fixed-Go entry is left for the
    /// self-built <c>caddy</c> image, every <c>caddy</c> entry carries exactly one Marco approval, no
    /// PENDING and spans 30 days or less, and the collector carries no Go exception.
    /// </summary>
    [Fact]
    public void The_exceptions_file_has_no_142_183_or_187_entry_no_retired_caddy_entry_and_only_approved_30_day_caddy_entries()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(
            RepoPaths.Find(Path.Combine(".github", "image-scan", "exceptions.json"))));
        var entries = document.RootElement.GetProperty("exceptions").EnumerateArray().ToList();

        static string Str(JsonElement e, string name) => e.GetProperty(name).GetString()!;
        static DateOnly Day(string value) =>
            DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        entries.Where(e => Str(e, "issue") is "#142" or "#183" or "#187").Should().BeEmpty();

        var retiredPackages = new[]
        {
            "curl", "libcurl", "brotli-libs", "stdlib", "golang.org/x/net", "github.com/go-jose/go-jose/v4",
        };
        var caddy = entries.Where(e => Str(e, "image") == "caddy").ToList();
        caddy.Where(e => retiredPackages.Contains(Str(e, "package"))).Should().BeEmpty();

        foreach (var entry in caddy)
        {
            var label = Str(entry, "id") + " " + Str(entry, "package");
            var justification = Str(entry, "justification");
            Regex.Matches(justification, @"approved by Marco \d{4}-\d{2}-\d{2}").Should().HaveCount(1, label);
            justification.Should().NotContain("PENDING", label);
            (Day(Str(entry, "expires")).DayNumber - Day(Str(entry, "added")).DayNumber)
                .Should().BeLessThanOrEqualTo(30, label);
        }

        // The collector is bumped, so it carries no Go exception.
        entries.Where(e => Str(e, "image") == "otelcollector"
                        && (Str(e, "package") == "stdlib" || Str(e, "package").Contains('/')))
            .Should().BeEmpty();
    }

    [Fact]
    public void The_Keycloak_tag_is_an_exact_26_x_y_patch_and_the_registry_is_quay_io()
    {
        ContainerImages.KeycloakRegistry.Should().Be("quay.io");
        ContainerImages.KeycloakTag.Should().MatchRegex(@"^26\.\d+\.\d+$");
    }

    [Fact]
    public void The_Redis_tag_is_an_exact_8_x_y_patch_and_the_registry_is_docker_io()
    {
        ContainerImages.RedisRegistry.Should().Be("docker.io");
        ContainerImages.RedisImage.Should().Be("library/redis");
        ContainerImages.RedisTag.Should().MatchRegex(@"^8\.\d+\.\d+-alpine$");
    }

    [Fact]
    public void Every_pinned_digest_is_64_lowercase_hex_characters()
    {
        ContainerImages.PostgresSha256.Should().MatchRegex("^[0-9a-f]{64}$");
        ContainerImages.KeycloakSha256.Should().MatchRegex("^[0-9a-f]{64}$");
        ContainerImages.RedisSha256.Should().MatchRegex("^[0-9a-f]{64}$");
        ContainerImages.CaddySha256.Should().MatchRegex("^[0-9a-f]{64}$");
        ContainerImages.OtelCollectorSha256.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    [Fact]
    public void The_Postgres_constants_use_the_library_image_and_an_18_alpine_or_18_alpine3_n_tag()
    {
        ContainerImages.PostgresRegistry.Should().Be("docker.io");
        ContainerImages.PostgresImage.Should().Be("library/postgres");
        ContainerImages.PostgresTag.Should().MatchRegex(
            @"^18-alpine(3\.\d+)?$",
            "the ADR-0007 amendment of 2026-12-12 allows the tags 18-alpine and 18-alpine3.<n>");
    }

    /// <summary>
    /// G4-17-18 (T-10), retargeted for #374 (T374-05, T374-15): every place in the repository's tests
    /// that declares or builds a Keycloak container (the three declarations over Ostium's fixture,
    /// and the one direct container in <see cref="PlaceholderSubstitutionRegressionTests"/>) must
    /// reach the pinned image only through an ordinary image pull: no bind mount, no mounted
    /// volume, no Docker socket, no reuse and no fixed container name, so it stays safe to run from
    /// the ADR-0010 sandbox sidecar (agent-sandbox-docker-sidecar.md, #41 T-41-16) and never
    /// collides with another project on a shared engine. Reads the declarations' own source, so it
    /// never needs Docker. The package's own contract (README: "the realm file is copied into the
    /// container; no bind mount and no Docker socket") covers the code that builds the container;
    /// the fixture exposes no container to inspect, so this scan plus the options check in
    /// <see cref="KeycloakFixtureDeclarationTests"/> is the available form.
    /// </summary>
    [Theory]
    [InlineData("tests/Decisya.Identity.Tests/KeycloakRealmFixture.cs")]
    [InlineData("tests/Decisya.Identity.Tests/PlaceholderSubstitutionRegressionTests.cs")]
    [InlineData("tests/Decisya.Identity.Tests/DevRealmAcrValuesTests.cs")]
    [InlineData("tests/Decisya.Api.Tests/Authentication/KeycloakApiFixture.cs")]
    [InlineData("tests/Decisya.Bff.Tests/KeycloakBffFixture.cs")]
    public void The_Keycloak_declarations_use_no_bind_mount_no_reuse_no_fixed_name_and_never_mention_the_Docker_socket(
        string repoRelativePath)
    {
        var content = File.ReadAllText(RepoPaths.Find(Path.Combine(repoRelativePath.Split('/'))));

        content.Should().NotContain("WithBindMount");
        content.Should().NotContain("WithVolumeMount");
        content.Should().NotContain("docker.sock");
        content.Should().NotContain("WithReuse");
        content.Should().NotContain("WithName(");
        content.Should().NotContain("WithContainerName(");
        Regex.IsMatch(content, @"UseDataVolume\s*=\s*true").Should().BeFalse(
            "no declaration keeps Keycloak's data directory in a volume; RealmReimportTests restarts the same container");
    }
}
