using System.Reflection;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G2 R-413-6 (R-393-7 extended), Q-3 C and Q-4 A: what <c>AddLedgerModule</c> registers. The transaction
/// handlers and <c>TransactionQueries</c> are scoped; the undo extension limit is a singleton built from the host's value at
/// first resolution (a value outside 10 to 20 throws instead of running on a default); <c>IAccountActivity</c> is
/// <c>TransactionActivity</c>; no <c>NoAccountActivity</c> type exists; and nothing is a hosted service, because no background
/// job runs without a new decision (expired deletions are purged by the next write to their account). The scope and build
/// validation on the real Api host is the Integration half. No database, no host.
/// </summary>
[Trait("Category", "Architecture")]
public sealed class LedgerRegistrationTests
{
    private const string ConnectionString = "Host=model-only.invalid;Database=ledger-tests;Username=x;Password=x";

    private static ServiceCollection Registered(Func<IServiceProvider, int>? undoMaxExtensions = null)
    {
        var services = new ServiceCollection();
        services.AddLedgerModule(ConnectionString, _ => 30, undoMaxExtensions ?? (_ => LedgerModule.UndoMaxExtensionsDefault));
        return services;
    }

    // ---- the handlers and the queries ----

    [Theory]
    [InlineData(typeof(CreateTransactionHandler))]
    [InlineData(typeof(EditTransactionHandler))]
    [InlineData(typeof(DeleteTransactionHandler))]
    [InlineData(typeof(UndoTransactionDeleteHandler))]
    [InlineData(typeof(ExtendTransactionUndoHandler))]
    [InlineData(typeof(CreateBalanceAdjustmentHandler))]
    [InlineData(typeof(TransactionQueries))]
    [InlineData(typeof(AccountQueries))]
    public void The_transaction_handlers_and_the_queries_are_registered_once_and_scoped(Type type)
    {
        Registered().Where(d => d.ServiceType == type).Should().ContainSingle().Which.Lifetime.Should().Be(ServiceLifetime.Scoped);
    }

    // ---- the undo extension limit ----

    [Fact]
    public void The_undo_extension_limit_is_a_singleton_built_by_a_factory_from_the_hosts_value()
    {
        var limit = Registered().Where(d => d.ServiceType == typeof(UndoExtensionLimit)).Should().ContainSingle().Which;

        limit.Lifetime.Should().Be(ServiceLifetime.Singleton);
        limit.ImplementationFactory.Should().NotBeNull("the value comes from the host, through the factory");
    }

    [Theory]
    [InlineData(10)]
    [InlineData(14)]
    [InlineData(20)]
    public void The_limit_resolves_from_the_root_with_scope_validation_on_and_holds_the_hosts_value(int extensions)
    {
        using var provider = Registered(_ => extensions).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var limit = provider.GetRequiredService<UndoExtensionLimit>();

        limit.MaxExtensions.Should().Be(extensions);
        limit.Should().BeSameAs(provider.GetRequiredService<UndoExtensionLimit>());
    }

    [Theory]
    [InlineData(9)]
    [InlineData(21)]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(int.MaxValue)]
    public void A_host_value_outside_10_to_20_fails_at_first_resolution_rather_than_running_on_a_default(int extensions)
    {
        using var provider = Registered(_ => extensions).BuildServiceProvider();

        var act = () => provider.GetRequiredService<UndoExtensionLimit>();

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void A_missing_undo_extension_factory_is_an_argument_error()
    {
        var act = () => new ServiceCollection().AddLedgerModule(ConnectionString, _ => 30, null!);

        act.Should().Throw<ArgumentNullException>();
    }

    // ---- the activity seam ----

    [Fact]
    public void IAccountActivity_is_the_TransactionActivity_registered_once_and_scoped()
    {
        var activity = Registered().Where(d => d.ServiceType == typeof(IAccountActivity)).Should().ContainSingle().Which;

        activity.ImplementationType.Should().Be<TransactionActivity>();
        activity.Lifetime.Should().Be(ServiceLifetime.Scoped);
    }

    [Fact]
    public void No_NoAccountActivity_type_exists_any_more()
    {
        typeof(LedgerModule).Assembly.GetTypes().Select(t => t.Name).Should().NotContain("NoAccountActivity");
        typeof(LedgerModule).Assembly.GetType("Decisya.Modules.Ledger.Application.NoAccountActivity").Should().BeNull();
    }

    // ---- Q-3 C: no background job ----

    [Fact]
    public void Nothing_AddLedgerModule_registers_is_a_hosted_service_or_a_background_service()
    {
        var services = Registered();

        static bool IsHosted(Type? type) =>
            type is not null
            && (type.Name is "IHostedService" or "IHostedLifecycleService" or "BackgroundService"
                || type.GetInterfaces().Any(i => i.Name is "IHostedService" or "IHostedLifecycleService")
                || IsHosted(type.BaseType));

        services.Where(d => IsHosted(d.ServiceType) || IsHosted(d.ImplementationType) || IsHosted(d.ImplementationInstance?.GetType()))
            .Select(d => d.ServiceType.FullName)
            .Should().BeEmpty("no background job without a new decision (Q-3 C)");
    }

    [Fact]
    public void The_module_assembly_has_no_timer_a_periodic_loop_or_a_scheduler_type()
    {
        var types = typeof(LedgerModule).Assembly.GetTypes();
        var members = types.SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(f => f.FieldType));

        members.Where(t => t.Name is "Timer" or "PeriodicTimer" or "ITimer" or "TimerCallback").Should().BeEmpty();
        types.Select(t => t.Name).Where(n => n.Contains("Scheduler", StringComparison.Ordinal) || n.Contains("Cleanup", StringComparison.Ordinal))
            .Should().BeEmpty();
    }

    // ---- the opening-date limit is unchanged beside it ----

    [Fact]
    public void The_opening_date_limit_is_still_a_singleton_beside_the_new_one()
    {
        Registered().Where(d => d.ServiceType == typeof(OpeningDateLimit)).Should().ContainSingle()
            .Which.Lifetime.Should().Be(ServiceLifetime.Singleton);
    }
}
