using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Issue #401, G1 Stories 1, 2 and 5 and G2 rules R-P16 (link half), R-P17 (link half) on a real Postgres 18 database
/// migrated by the module's own migration: the first request mints one person id and one link, a later one finds it, 20
/// parallel first requests (repeated 20 times, a new identity each) give one link and one person id, only the named unique
/// violation is caught, a non-Tenant scope is refused before any query, and a link under tenant A is never resolved under B.
/// The race and the counters run in the serial collection (the counters are process-wide).
/// </summary>
[Trait("Category", "Integration")]
[Collection(SerialTestGroup.Name)]
public sealed class PersonResolverTests(PostgresFixture pg)
{
    private const int ParallelRequests = 20;
    private const int Runs = 20;

    [Fact]
    public async Task The_first_request_mints_one_person_id_and_one_link_and_a_later_request_finds_the_same_person()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var resolver = IdentityOpsHarness.Resolver(owner);
        var scope = IdentityOpsHarness.NewTenant();
        var subject = IdentityOpsHarness.NewSubject();
        using var counters = new IdentityOpsHarness.CounterListener();

        var first = await resolver.ResolveOrProvisionAsync(scope, subject, ct);
        var later = new List<PersonResolution>();
        for (var i = 0; i < 3; i++)
        {
            later.Add(await resolver.ResolveOrProvisionAsync(scope, subject, ct));
        }

        first.Status.Should().Be(PersonResolutionStatus.Provisioned);
        first.Person.IsInitialized.Should().BeTrue();
        later.Should().OnlyContain(r => r.Status == PersonResolutionStatus.Resolved && r.Person == first.Person);
        var links = await IdentityOpsHarness.LinksAsync(owner, scope, ct);
        links.Should().ContainSingle();
        links[0].PersonId.Should().Be(first.Person);
        links[0].TenantId.Should().Be(scope.TenantId);
        links[0].IdentityId.Should().Be(subject.Value);
        counters.Total(IdentityOpsHarness.Provisioned).Should().Be(1, "only the first request provisions");
    }

    [Fact]
    public async Task Each_person_id_is_new_for_a_new_identity_and_the_scope_is_the_given_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var resolver = IdentityOpsHarness.Resolver(owner);
        var scope = IdentityOpsHarness.NewTenant();

        var one = await resolver.ResolveOrProvisionAsync(scope, IdentityOpsHarness.NewSubject(), ct);
        var two = await resolver.ResolveOrProvisionAsync(scope, IdentityOpsHarness.NewSubject(), ct);

        one.Person.Should().NotBe(two.Person);
        (await IdentityOpsHarness.LinksAsync(owner, scope, ct)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Twenty_parallel_first_requests_for_one_identity_give_one_link_one_person_id_and_no_error_over_twenty_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        using var counters = new IdentityOpsHarness.CounterListener();

        for (var run = 0; run < Runs; run++)
        {
            var resolver = IdentityOpsHarness.Resolver(owner);
            var scope = IdentityOpsHarness.NewTenant();
            var subject = IdentityOpsHarness.NewSubject();
            var before = counters.Total(IdentityOpsHarness.Provisioned);

            var results = await Task.WhenAll(Enumerable.Range(0, ParallelRequests)
                .Select(_ => Task.Run(() => resolver.ResolveOrProvisionAsync(scope, subject, ct), ct)));

            results.Select(r => r.Person).Distinct().Should().ContainSingle($"run {run}: every request sees the same person id");
            results.Should().OnlyContain(r => r.Status != PersonResolutionStatus.Refused, $"run {run}");
            results.Count(r => r.Status == PersonResolutionStatus.Provisioned).Should().Be(1, $"run {run}: exactly one request inserts");
            (await IdentityOpsHarness.RowsForIdentityAsync(owner, subject, ct)).Should().Be(1, $"run {run}: one link");
            (counters.Total(IdentityOpsHarness.Provisioned) - before).Should().Be(1, $"run {run}: persons.provisioned rises by exactly 1");
        }
    }

    [Fact]
    public async Task Only_the_named_unique_violation_is_caught_any_other_database_error_propagates_with_no_second_insert()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        await IdentityOpsHarness.ExecuteAsync(owner, "CREATE SEQUENCE identity_ops.insert_attempts", ct);
        await IdentityOpsHarness.ExecuteAsync(
            owner,
            "CREATE FUNCTION identity_ops.fail_insert() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM nextval('identity_ops.insert_attempts'); RAISE EXCEPTION 'forced failure' USING ERRCODE = 'P0001'; END $$",
            ct);
        await IdentityOpsHarness.ExecuteAsync(
            owner,
            "CREATE TRIGGER fail_insert BEFORE INSERT ON identity_ops.identity_links FOR EACH ROW EXECUTE FUNCTION identity_ops.fail_insert()",
            ct);
        var resolver = IdentityOpsHarness.Resolver(owner);
        using var counters = new IdentityOpsHarness.CounterListener();

        var act = () => resolver.ResolveOrProvisionAsync(IdentityOpsHarness.NewTenant(), IdentityOpsHarness.NewSubject(), ct);

        var failure = await act.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<PostgresException>().Which.SqlState.Should().Be("P0001");
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(owner) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT last_value FROM identity_ops.insert_attempts", connection);
        (await command.ExecuteScalarAsync(ct)).Should().Be(1L, "the insert was attempted once and never retried");
        counters.Total(IdentityOpsHarness.Failed).Should().Be(1);
        counters.Total(IdentityOpsHarness.Provisioned).Should().Be(0);
    }

    [Fact]
    public async Task An_identity_linked_under_tenant_A_is_refused_under_tenant_B_and_creates_no_second_link()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var resolver = IdentityOpsHarness.Resolver(owner);
        var tenantA = IdentityOpsHarness.NewTenant();
        var tenantB = IdentityOpsHarness.NewTenant();
        var subject = IdentityOpsHarness.NewSubject();
        var linked = await resolver.ResolveOrProvisionAsync(tenantA, subject, ct);
        using var counters = new IdentityOpsHarness.CounterListener();

        var refused = await resolver.ResolveOrProvisionAsync(tenantB, subject, ct);

        refused.Status.Should().Be(PersonResolutionStatus.Refused);
        refused.Person.IsInitialized.Should().BeFalse();
        (await IdentityOpsHarness.RowsForIdentityAsync(owner, subject, ct)).Should().Be(1, "no second link");
        var kept = await IdentityOpsHarness.LinksAsync(owner, tenantA, ct);
        kept.Should().ContainSingle().Which.PersonId.Should().Be(linked.Person);
        (await IdentityOpsHarness.LinksAsync(owner, tenantB, ct)).Should().BeEmpty();
        counters.Total(IdentityOpsHarness.Refused).Should().Be(1);
        counters.Total(IdentityOpsHarness.Provisioned).Should().Be(0);
    }

    [Fact]
    public async Task A_lookup_under_tenant_B_never_returns_tenant_A_s_person()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var resolver = IdentityOpsHarness.Resolver(owner);
        var tenantA = IdentityOpsHarness.NewTenant();
        var tenantB = IdentityOpsHarness.NewTenant();
        var first = await resolver.ResolveOrProvisionAsync(tenantA, IdentityOpsHarness.NewSubject(), ct);
        var secondSubject = IdentityOpsHarness.NewSubject();
        var second = await resolver.ResolveOrProvisionAsync(tenantB, secondSubject, ct);

        var again = await resolver.ResolveOrProvisionAsync(tenantB, secondSubject, ct);

        again.Status.Should().Be(PersonResolutionStatus.Resolved);
        again.Person.Should().Be(second.Person).And.NotBe(first.Person);
        (await IdentityOpsHarness.LinksAsync(owner, tenantB, ct)).Select(l => l.PersonId).Should().Equal(second.Person);
        (await IdentityOpsHarness.LinksAsync(owner, tenantA, ct)).Select(l => l.PersonId).Should().Equal(first.Person);
    }

    [Fact]
    public async Task A_scope_that_is_not_a_tenant_throws_InvalidOperationException_before_any_query()
    {
        var ct = TestContext.Current.CancellationToken;
        // The options point at a host that does not exist: a query would fail with another exception type, so the
        // fixed-message InvalidOperationException proves the refusal precedes every connection attempt.
        var resolver = IdentityOpsHarness.Resolver("Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder");
        var subject = IdentityOpsHarness.NewSubject();

        foreach (var scope in new[] { TenantResolution.NoTenant, default })
        {
            var act = () => resolver.ResolveOrProvisionAsync(scope, subject, ct);

            var failure = await act.Should().ThrowAsync<InvalidOperationException>();
            failure.Which.Message.Should().Be("A person resolution needs a scope of kind Tenant.");
        }
    }
}
