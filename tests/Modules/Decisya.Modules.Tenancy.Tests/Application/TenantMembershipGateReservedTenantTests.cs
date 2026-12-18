using System.Diagnostics.Metrics;
using Decisya.Modules.Tenancy.Application;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.Modules.Tenancy.Tests.TestSupport;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Tenancy.Tests.Application;

/// <summary>
/// Issue #401, G3 S334-01 and G2 rule R-P11's red case, against a real Postgres database: the membership gate given a reserved
/// tenant id (the app hands the platform scope in at registration; the test hands in a random id, so no real scope value is
/// written here) returns <c>Refused</c>, logs the fixed event 2103 text with no value, counts a refusal, and writes no tenant and no
/// membership row. An ordinary tenant next to it is still provisioned, so the refusal is not a blanket one.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TenantMembershipGateReservedTenantTests(PostgresFixture pg)
{
    private sealed class CapturingLogger : ILogger<TenantMembershipGate>
    {
        public List<(EventId Event, string Text)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((eventId, formatter(state, exception)));
    }

    [Fact]
    public async Task The_gate_given_a_reserved_tenant_returns_Refused_logs_2103_without_a_value_and_writes_no_row()
    {
        var ct = TestContext.Current.CancellationToken;
        var reserved = TenantId.From(Guid.NewGuid());
        var database = await pg.CreateDatabaseAsync<TenancyDbContext>(ct);
        var logger = new CapturingLogger();
        var refusals = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument.Name == "decisya.tenancy.memberships.refused")
            {
                meter.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref refusals, value));
        listener.Start();

        var adminPerson = PersonId.New();
        var currentTenant = new TestCurrentTenant { Resolution = TenantResolution.For(reserved) };
        await using (var ctx = database.CreateContext(currentTenant))
        {
            var gate = new TenantMembershipGate(
                ctx, currentTenant, new StubCurrentCaller(adminPerson), SystemClock.Instance, new ReservedTenantIds([reserved]), logger);

            var result = await gate.EnsureAsync(ct);

            result.Should().Be(TenantMembershipResult.Refused);
        }

        await using var verify = database.CreateContext(reserved);
        (await verify.Tenants.CountAsync(ct)).Should().Be(0, "no tenant row for a reserved scope");
        (await verify.Memberships.CountAsync(ct)).Should().Be(0, "no membership row for a reserved scope");
        logger.Lines.Should().ContainSingle().Which.Event.Id.Should().Be(2103);
        logger.Lines.Single().Text.Should().NotContain(reserved.Value.ToString("D")).And.NotContain(adminPerson.ToCanonicalString());
        Interlocked.Read(ref refusals).Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task An_ordinary_tenant_next_to_a_reserved_one_is_still_provisioned()
    {
        var ct = TestContext.Current.CancellationToken;
        var reserved = TenantId.From(Guid.NewGuid());
        var ordinary = TenantId.From(Guid.NewGuid());
        var database = await pg.CreateDatabaseAsync<TenancyDbContext>(ct);

        var currentTenant = new TestCurrentTenant { Resolution = TenantResolution.For(ordinary) };
        await using (var ctx = database.CreateContext(currentTenant))
        {
            var gate = new TenantMembershipGate(
                ctx, currentTenant, new StubCurrentCaller(PersonId.New()), SystemClock.Instance, new ReservedTenantIds([reserved]), new CapturingLogger());

            (await gate.EnsureAsync(ct)).Should().Be(TenantMembershipResult.Provisioned);
        }

        await using var verify = database.CreateContext(ordinary);
        (await verify.Tenants.CountAsync(ct)).Should().Be(1);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void An_uninitialized_reserved_id_or_a_null_set_is_refused_at_registration()
    {
        var uninitialized = () => new ReservedTenantIds([default]);
        var none = () => new ReservedTenantIds(null!);

        uninitialized.Should().Throw<ArgumentException>();
        none.Should().Throw<ArgumentNullException>();
    }
}
