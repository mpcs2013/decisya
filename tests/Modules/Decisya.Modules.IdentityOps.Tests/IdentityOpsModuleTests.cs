using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Testing;
using Npgsql;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Issue #401, G2 "(S334-03, S401-01)": <c>IdentityOpsConnection.Limit</c> gives pool 20, minimum 0, command 5 s, connect 5 s,
/// pooling on and error detail off whatever the input (an input setting each the other way is overridden), and
/// <c>AddIdentityOpsModule</c> with a blank string throws naming the key and never a value. The context is not registered
/// (R-P08 part (e), module side).
/// </summary>
[Trait("Category", "Unit")]
public class IdentityOpsModuleTests
{
    private const string Placeholder = "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder";

    [Fact]
    public void Limit_applies_the_pool_and_timeout_limits_and_forces_error_detail_off_over_any_input()
    {
        var generous = new NpgsqlConnectionStringBuilder(Placeholder)
        {
            MaxPoolSize = 500,
            MinPoolSize = 50,
            CommandTimeout = 300,
            Timeout = 300,
            Pooling = false,
            IncludeErrorDetail = true,
        }.ConnectionString;

        foreach (var input in new[] { Placeholder, generous })
        {
            var limited = new NpgsqlConnectionStringBuilder(IdentityOpsConnection.Limit(input));

            limited.MaxPoolSize.Should().Be(20);
            limited.MinPoolSize.Should().Be(0);
            limited.CommandTimeout.Should().Be(5);
            limited.Timeout.Should().Be(5);
            limited.Pooling.Should().BeTrue();
            limited.IncludeErrorDetail.Should().BeFalse();
            limited.Host.Should().Be("db.invalid");
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_connection_string_throws_naming_the_key_and_never_a_value(string blank)
    {
        var act = () => new ServiceCollection().AddIdentityOpsModule(blank);

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Be("Missing required configuration key: ConnectionStrings:identity_ops.");
    }

    [Fact]
    public void The_module_registers_the_resolver_and_never_the_context()
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IClock>(new FakeClock(Instant.FromUtc(2026, 12, 10, 9, 0)));
        services.AddIdentityOpsModule(Placeholder);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IPersonResolver>().Should().NotBeNull();
        scope.ServiceProvider.GetService<IdentityOpsDbContext>().Should().BeNull("only the resolver constructs the context, over a scope it was given");
        provider.GetRequiredService<ILoggerFactory>().Should().NotBeNull();
    }
}
