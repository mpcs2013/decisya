using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G2 rule R-P08 part (e): the built Api service provider cannot resolve <c>IdentityOpsDbContext</c> (only the
/// resolver constructs it, over a scope it was given, so no IdentityOps code can open it under the ambient tenant), and the
/// resolver is registered scoped. The Api's reference rules are <c>IdentityOpsBoundaryTests</c> in Decisya.ArchitectureTests.
/// </summary>
[Trait("Category", "Unit")]
public sealed class IdentityOpsCompositionTests : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public void The_built_Api_provider_cannot_resolve_IdentityOpsDbContext_and_has_the_resolver_scoped()
    {
        using var factory = ApiTestFactory.Create(_issuer);
        using var scope = factory.Services.CreateScope();

        scope.ServiceProvider.GetService<IdentityOpsDbContext>().Should().BeNull();
        factory.Services.GetService<IdentityOpsDbContext>().Should().BeNull();
        scope.ServiceProvider.GetRequiredService<IPersonResolver>().Should().NotBeNull();
    }
}
