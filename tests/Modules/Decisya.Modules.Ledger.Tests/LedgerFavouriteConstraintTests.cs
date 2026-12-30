using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #463, G2 Q1 and G3 T463-01 and T463-05, on a migrated Postgres 18 database: the database itself refuses a mark of
/// another space's entry, of both levels or of neither, of no person, and a second mark of one person for one entry, even
/// through raw SQL.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerFavouriteConstraintTests(PostgresFixture pg)
{
    private const string NoPerson = "00000000-0000-0000-0000-000000000000";

    private static string Insert(string person, string category, string subcategory) =>
        "INSERT INTO ledger.category_favourites (id, tenant_id, person_id, category_id, subcategory_id, created_at) " +
        $"VALUES (gen_random_uuid(), '{Space.Value:D}', '{person}', {category}, {subcategory}, now())";

    private static string Quoted(Guid id) => $"'{id:D}'";

    [Theory]
    [InlineData("foreign category", "23503", "fk_category_favourites_category")]
    [InlineData("foreign sub-category", "23503", "fk_category_favourites_subcategory")]
    [InlineData("both levels", "23514", "ck_category_favourites_target")]
    [InlineData("neither level", "23514", "ck_category_favourites_target")]
    [InlineData("no person", "23514", "ck_category_favourites_person")]
    public async Task The_database_refuses_a_cross_space_or_impossible_mark(string shape, string state, string constraint)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var category = await h.CategoryOkAsync(Space, "A", ct);
        var sub = await h.SubOkAsync(Space, category, "A sub", ct);
        var foreign = await h.CategoryOkAsync(OtherSpace, "B", ct);
        var foreignSub = await h.SubOkAsync(OtherSpace, foreign, "B sub", ct);
        var person = PersonA.Value.ToString("D");
        var sql = shape switch
        {
            "foreign category" => Insert(person, Quoted(foreign), "NULL"),
            "foreign sub-category" => Insert(person, "NULL", Quoted(foreignSub)),
            "both levels" => Insert(person, Quoted(category), Quoted(sub)),
            "neither level" => Insert(person, "NULL", "NULL"),
            _ => Insert(NoPerson, Quoted(category), "NULL"),
        };

        var act = () => h.ExecuteAsOwnerAsync(sql, ct);

        var error = (await act.Should().ThrowAsync<PostgresException>()).Which;
        error.SqlState.Should().Be(state);
        error.ConstraintName.Should().Be(constraint);
        (await h.FavouriteRowsAsync(ct)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, "ux_category_favourites_category")]
    [InlineData(false, "ux_category_favourites_subcategory")]
    public async Task The_database_holds_one_mark_per_person_and_entry(bool categoryLevel, string index)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var category = await h.CategoryOkAsync(Space, "A", ct);
        var sub = await h.SubOkAsync(Space, category, "A sub", ct);
        var sql = categoryLevel
            ? Insert(PersonA.Value.ToString("D"), Quoted(category), "NULL")
            : Insert(PersonA.Value.ToString("D"), "NULL", Quoted(sub));
        await h.ExecuteAsOwnerAsync(sql, ct);

        var act = () => h.ExecuteAsOwnerAsync(sql, ct);

        var error = (await act.Should().ThrowAsync<PostgresException>()).Which;
        error.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        error.ConstraintName.Should().Be(index);
        (await h.FavouriteRowsAsync(ct)).Should().ContainSingle();
    }
}
