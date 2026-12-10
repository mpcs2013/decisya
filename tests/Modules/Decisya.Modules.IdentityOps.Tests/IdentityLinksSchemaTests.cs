using Decisya.Modules.IdentityOps.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Npgsql;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Issue #401, G1 Story 1 scenario 1 (the row holds no email, no name and no other personal value) and Story 5 scenario 5 (the
/// link is unique in both directions), G2 "(Story 5, schema)": the column set and types, the identity-id length check, both
/// unique constraints and the index names, on the table the module's own migration creates.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IdentityLinksSchemaTests(PostgresFixture pg)
{
    private static async Task InsertAsync(NpgsqlConnection connection, Guid person, Guid tenant, string identity, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO identity_ops.identity_links (person_id, tenant_id, identity_id, created_at, linked_at) VALUES (@person, @tenant, @identity, now(), now())",
            connection);
        command.Parameters.AddWithValue("person", person);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("identity", identity);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<NpgsqlConnection> OpenOwnerAsync(CancellationToken ct)
    {
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(owner) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(ct);
        return connection;
    }

    private static async Task<List<string>> RowsAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        var rows = new List<string>();
#pragma warning disable CA2100 // fixed literals at every call site.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    [Fact]
    public async Task The_table_holds_exactly_the_five_columns_with_no_email_name_or_other_personal_value()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await OpenOwnerAsync(ct);

        var columns = await RowsAsync(
            connection,
            "SELECT column_name || ':' || data_type || ':' || is_nullable FROM information_schema.columns " +
            "WHERE table_schema = 'identity_ops' AND table_name = 'identity_links' ORDER BY column_name",
            ct);

        columns.Should().Equal(
            "created_at:timestamp with time zone:NO",
            "identity_id:text:NO",
            "linked_at:timestamp with time zone:NO",
            "person_id:uuid:NO",
            "tenant_id:uuid:NO");
    }

    [Fact]
    public async Task The_key_the_unique_index_the_tenant_index_and_the_length_check_exist_under_the_pinned_names()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await OpenOwnerAsync(ct);

        var indexes = await RowsAsync(
            connection, "SELECT indexname FROM pg_indexes WHERE schemaname = 'identity_ops' AND tablename = 'identity_links' ORDER BY indexname", ct);
        var constraints = await RowsAsync(
            connection,
            "SELECT conname FROM pg_constraint WHERE conrelid = 'identity_ops.identity_links'::regclass ORDER BY conname",
            ct);

        indexes.Should().Contain(["ix_identity_links_tenant_person", "ux_identity_links_identity", "pk_identity_links"]);
        constraints.Should().Contain(["pk_identity_links", "ck_identity_links_identity_id"]);
        (await RowsAsync(
            connection,
            "SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_identity_links_tenant_person'",
            ct)).Single().Should().Contain("(tenant_id, person_id)", "an index starts with tenant_id");
    }

    [Fact]
    public async Task A_second_row_for_the_same_identity_or_the_same_person_is_refused_by_the_database()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await OpenOwnerAsync(ct);
        var person = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var identity = $"identity-{Guid.NewGuid():N}";
        await InsertAsync(connection, person, tenant, identity, ct);

        var sameIdentity = () => InsertAsync(connection, Guid.NewGuid(), Guid.NewGuid(), identity, ct);
        var samePerson = () => InsertAsync(connection, person, tenant, $"identity-{Guid.NewGuid():N}", ct);

        var byIdentity = await sameIdentity.Should().ThrowAsync<PostgresException>();
        byIdentity.Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        byIdentity.Which.ConstraintName.Should().Be("ux_identity_links_identity");
        var byPerson = await samePerson.Should().ThrowAsync<PostgresException>();
        byPerson.Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        byPerson.Which.ConstraintName.Should().Be("pk_identity_links");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(256)]
    public async Task An_identity_id_outside_one_to_255_characters_is_refused_by_the_check_constraint(int length)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await OpenOwnerAsync(ct);

        var act = () => InsertAsync(connection, Guid.NewGuid(), Guid.NewGuid(), new string('x', length), ct);

        var failure = await act.Should().ThrowAsync<PostgresException>();
        failure.Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
        failure.Which.ConstraintName.Should().Be("ck_identity_links_identity_id");
    }

    [Fact]
    public async Task An_identity_id_of_exactly_255_characters_is_accepted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await OpenOwnerAsync(ct);

        var act = () => InsertAsync(connection, Guid.NewGuid(), Guid.NewGuid(), new string('x', 255), ct);

        await act.Should().NotThrowAsync();
    }
}
