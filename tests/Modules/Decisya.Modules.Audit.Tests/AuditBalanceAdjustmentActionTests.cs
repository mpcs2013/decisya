using System.Data;
using System.Data.Common;
using Decisya.Modules.Audit.Application;
using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Audit.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using NodaTime;
using NodaTime.Testing;
using Npgsql;

namespace Decisya.Modules.Audit.Tests;

/// <summary>
/// Issue #394, G2 "Audit": the fourteenth action, <c>AuditAction.LedgerBalanceAdjustmentCreate</c> = 14, stored as
/// <c>ledger.transaction.balance_adjustment_create</c>. The converter maps it in both directions, and the writer treats
/// it as a ledger action: a subject id is required, a feature key is refused, and the ambient tenant must be the entry's
/// tenant. Every refusal happens before any SQL (the stub transaction's host is unreachable). The database half (the
/// two check constraints, the insert) is the integration tests.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AuditBalanceAdjustmentActionTests
{
    private const string StoredCode = "ledger.transaction.balance_adjustment_create";
    private const string AmbientRefusal = "The audit record was refused: the ambient tenant does not match the entry's target tenant.";

    private static readonly TenantId TenantA = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly TenantId TenantB = TenantId.From(Guid.Parse("2f1a8d5e-3b4c-4e6f-9a7b-1c2d3e4f5a6b"));
    private static readonly PersonId Actor = PersonId.From(Guid.Parse("3f2d1c9a-8b7e-4d6c-a5f4-0e1d2c3b4a59"));
    private static readonly Guid Subject = Guid.Parse("0193a1b2-c3d4-7e5f-8a6b-7c8d9e0f1a2b");

    private const AuditAction Action = AuditAction.LedgerBalanceAdjustmentCreate;

    private static AuditWriter Writer(TenantResolution ambient) =>
        new(new TestCurrentTenant { Resolution = ambient }, new TestCurrentCaller { Person = Actor }, new FakeClock(Instant.FromUtc(2026, 12, 15, 9, 0)));

    private static AuditEntry Entry(Guid? subject, string? featureKey = null) => new(TenantA, Action, featureKey, subject);

    /// <summary>A transaction over an unopened connection to an unreachable host: it exists only so a refusal can be proved to precede any SQL.</summary>
    private sealed class StubTransaction : DbTransaction
    {
        private readonly NpgsqlConnection _connection = new("Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder;Timeout=1;Command Timeout=1");

        protected override DbConnection? DbConnection => _connection;

        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

        public override void Commit() => throw new NotSupportedException("The writer must never commit.");

        public override void Rollback() => throw new NotSupportedException("The writer must never roll back.");

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _connection.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    // ---- the value and the stored code ----

    [Fact]
    public void The_action_is_the_value_14_and_has_the_name_the_design_gives_it()
    {
        ((int)Action).Should().Be(14);
        Action.ToString().Should().Be("LedgerBalanceAdjustmentCreate");
    }

    [Fact]
    public void The_stored_code_maps_in_both_directions()
    {
        AuditActionConverter.ToCode(Action).Should().Be(StoredCode);
        AuditActionConverter.FromCode(StoredCode).Should().Be(Action);

        var converter = new AuditActionConverter();
        converter.ConvertToProvider(Action).Should().Be(StoredCode);
        converter.ConvertFromProvider(StoredCode).Should().Be(Action);
    }

    [Fact]
    public void Every_defined_action_round_trips_and_no_two_actions_share_a_code()
    {
        var codes = Enum.GetValues<AuditAction>().Select(a => AuditActionConverter.ToCode(a)).ToList();

        codes.Should().OnlyHaveUniqueItems().And.Contain(StoredCode).And.HaveCount(14);
        foreach (var action in Enum.GetValues<AuditAction>())
        {
            AuditActionConverter.FromCode(AuditActionConverter.ToCode(action)).Should().Be(action);
        }
    }

    [Theory]
    [InlineData("ledger.transaction.balance_adjustment")]
    [InlineData("ledger.transaction.balance_adjustment_edit")]
    [InlineData("LEDGER.TRANSACTION.BALANCE_ADJUSTMENT_CREATE")]
    [InlineData("ledger.transaction.balanceadjustment_create")]
    public void A_near_miss_of_the_stored_code_is_not_recognised(string code)
    {
        var act = () => AuditActionConverter.FromCode(code);

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Be("The stored audit action code is not recognised.");
    }

    [Fact]
    public void The_value_after_the_last_action_is_still_undefined_and_fails_in_the_converter()
    {
        var act = () => AuditActionConverter.ToCode((AuditAction)15);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    // ---- the writer treats it as a ledger action ----

    [Fact]
    public async Task The_writer_refuses_the_adjustment_action_without_a_subject_id_or_with_an_empty_one_before_any_SQL()
    {
        var ct = TestContext.Current.CancellationToken;
        using var transaction = new StubTransaction();

        foreach (var subject in new Guid?[] { null, Guid.Empty })
        {
            var act = () => Writer(TenantResolution.For(TenantA)).AppendAsync(Entry(subject), transaction, ct);

            var failure = await act.Should().ThrowAsync<ArgumentException>();
            failure.Which.Message.Should().Be("The audit entry's subject id does not match its action. (Parameter 'entry')");
            failure.Which.InnerException.Should().BeNull();
        }
    }

    [Fact]
    public async Task The_writer_refuses_the_adjustment_action_with_a_feature_key_before_any_SQL_and_never_echoes_the_key()
    {
        var ct = TestContext.Current.CancellationToken;
        using var transaction = new StubTransaction();

        var act = () => Writer(TenantResolution.For(TenantA)).AppendAsync(Entry(Subject, "forecasting.scenarios"), transaction, ct);

        var failure = await act.Should().ThrowAsync<ArgumentException>();
        failure.Which.Message.Should().NotContain("forecasting");
        failure.Which.InnerException.Should().BeNull();
    }

    [Fact]
    public async Task The_writer_refuses_the_adjustment_action_when_the_ambient_tenant_is_not_the_entrys_tenant_before_any_SQL()
    {
        var ct = TestContext.Current.CancellationToken;
        using var transaction = new StubTransaction();

        foreach (var ambient in new[] { TenantResolution.NoTenant, TenantResolution.Invalid })
        {
            var none = () => Writer(ambient).AppendAsync(Entry(Subject), transaction, ct);

            var failure = await none.Should().ThrowAsync<InvalidOperationException>();
            failure.Which.Message.Should().Be(AmbientRefusal, "a ledger action acts for a tenant user, so a platform admin's None is refused");
            failure.Which.InnerException.Should().BeNull();
        }

        var other = () => Writer(TenantResolution.For(TenantB)).AppendAsync(Entry(Subject), transaction, ct);

        var otherFailure = await other.Should().ThrowAsync<InvalidOperationException>();
        otherFailure.Which.Message.Should().StartWith("The audit record was refused");
        otherFailure.Which.Message.Should().NotContain(TenantA.Value.ToString()).And.NotContain(TenantB.Value.ToString()).And.NotContain(Subject.ToString());
    }

    [Fact]
    public async Task A_valid_adjustment_record_under_its_own_tenant_passes_every_guard_and_reaches_the_database_layer()
    {
        var ct = TestContext.Current.CancellationToken;
        using var transaction = new StubTransaction();

        // The stub's host is unreachable, so a record that passes every check fails later, in the database layer,
        // with something other than the writer's own fixed refusals.
        Exception? caught = null;
        try
        {
            await Writer(TenantResolution.For(TenantA)).AppendAsync(Entry(Subject), transaction, ct);
        }
        catch (Exception ex)
        {
            caught = ex;
        }

        caught.Should().NotBeOfType<ArgumentException>();
        (caught?.Message ?? string.Empty).Should().NotStartWith("The audit record was refused");
    }
}
