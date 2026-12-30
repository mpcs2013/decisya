using Decisya.Modules.Ledger;

namespace Decisya.Infrastructure.Migrator.Tests;

/// <summary>
/// Issue #393, G2 R-393-9 and G3 M393-02 (a): the per-table <c>DELETE</c> grant of the ledger role is validated before any
/// connection opens, and the grants the migrator holds are exactly <c>DELETE</c> on the ledger accounts and transactions tables (#413, R-413-9). The
/// privilege must be a member of the allow-list; the table a plain lower-case identifier that is not the migrations history
/// table. A failure throws <see cref="ArgumentException"/> naming the parameter and never the value. These never touch Docker.
/// </summary>
[Trait("Category", "Unit")]
public sealed class MigrationRunnerTableGrantTests
{
    private const string History = "__EFMigrationsHistory";

    [Fact]
    public void The_ledger_role_holds_exactly_five_per_table_DELETE_grants_on_accounts_transactions_categories_subcategories_and_favourites()
    {
        // #413 G2 R-413-9: DELETE on accounts (#393) and on transactions (the purge of expired deletions); #460 adds the
        // two category levels and #463 the favourites; never on payees (G2 Q-5 A), account_books or category_books.
        MigrationRunner.LedgerTableGrants.Should().BeEquivalentTo(
        [
            new MigrationRunner.TableGrant(LedgerModule.AccountsTable, "DELETE"),
            new MigrationRunner.TableGrant(LedgerModule.TransactionsTable, "DELETE"),
            new MigrationRunner.TableGrant(LedgerModule.CategoriesTable, "DELETE"),
            new MigrationRunner.TableGrant(LedgerModule.SubcategoriesTable, "DELETE"),
            new MigrationRunner.TableGrant(LedgerModule.CategoryFavouritesTable, "DELETE"),
        ]);
        LedgerModule.CategoryFavouritesTable.Should().Be("category_favourites");
        LedgerModule.AccountsTable.Should().Be("accounts");
        LedgerModule.TransactionsTable.Should().Be("transactions");
        LedgerModule.CategoriesTable.Should().Be("categories");
        LedgerModule.SubcategoriesTable.Should().Be("subcategories");
    }

    [Fact]
    public void The_ledger_role_holds_no_DELETE_on_the_payees_account_books_or_category_books_tables()
    {
        MigrationRunner.LedgerTableGrants.Select(g => g.Table).Should()
            .NotContain([LedgerModule.PayeesTable, "account_books", LedgerModule.CategoryBooksTable]);
        MigrationRunner.LedgerTableGrants.Should().OnlyContain(g => g.Privilege == "DELETE");
    }

    [Fact]
    public void The_real_ledger_grants_pass_validation()
    {
        var act = () => MigrationRunner.ValidateTableGrants(MigrationRunner.LedgerTableGrants, History);

        act.Should().NotThrow();
    }

    [Fact]
    public void No_grants_at_all_pass_validation_as_for_tenancy_and_entitlements()
    {
        var act = () => MigrationRunner.ValidateTableGrants([], History);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("SELECT")]
    [InlineData("INSERT")]
    [InlineData("UPDATE")]
    [InlineData("DELETE")]
    public void Each_allowed_privilege_on_a_plain_table_name_passes(string privilege)
    {
        var act = () => MigrationRunner.ValidateTableGrants([new MigrationRunner.TableGrant("accounts", privilege)], History);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("TRUNCATE")]
    [InlineData("ALL")]
    [InlineData("ALL PRIVILEGES")]
    [InlineData("REFERENCES")]
    [InlineData("TRIGGER")]
    [InlineData("MAINTAIN")]
    [InlineData("delete")]
    [InlineData("DELETE, TRUNCATE")]
    [InlineData("DELETE; DROP TABLE ledger.accounts")]
    [InlineData("")]
    [InlineData(" DELETE")]
    public void A_privilege_outside_the_allow_list_throws_before_any_connection_and_never_names_the_value(string privilege)
    {
        var act = () => MigrationRunner.ValidateTableGrants([new MigrationRunner.TableGrant("accounts", privilege)], History);

        var failure = act.Should().Throw<ArgumentException>().Which;
        failure.ParamName.Should().Be("tableGrants");
        if (privilege.Trim().Length > 0)
        {
            failure.Message.Should().NotContain(privilege);
        }
    }

    [Theory]
    [InlineData("Accounts")]
    [InlineData("ACCOUNTS")]
    [InlineData("acc\"ounts")]
    [InlineData("accounts\"; DROP TABLE ledger.accounts; --")]
    [InlineData("ledger.accounts")]
    [InlineData("accounts ")]
    [InlineData(" accounts")]
    [InlineData("accounts\n")]
    [InlineData("1accounts")]
    [InlineData("_accounts")]
    [InlineData("acc-ounts")]
    [InlineData("account's")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_table_name_with_a_quote_upper_case_a_dot_a_space_or_a_newline_throws_and_never_names_the_value(string table)
    {
        var act = () => MigrationRunner.ValidateTableGrants([new MigrationRunner.TableGrant(table, "DELETE")], History);

        var failure = act.Should().Throw<ArgumentException>().Which;
        failure.ParamName.Should().Be("tableGrants");
        if (table.Trim().Length > 0)
        {
            failure.Message.Should().NotContain(table.Trim());
        }
    }

    [Fact]
    public void A_table_name_longer_than_63_characters_throws()
    {
        var longest = new string('a', 63);
        var tooLong = new string('a', 64);

        var accepted = () => MigrationRunner.ValidateTableGrants([new MigrationRunner.TableGrant(longest, "DELETE")], History);
        var refused = () => MigrationRunner.ValidateTableGrants([new MigrationRunner.TableGrant(tooLong, "DELETE")], History);

        accepted.Should().NotThrow();
        refused.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void The_migrations_history_table_is_refused_whatever_the_privilege()
    {
        foreach (var privilege in new[] { "SELECT", "DELETE" })
        {
            var act = () => MigrationRunner.ValidateTableGrants([new MigrationRunner.TableGrant(History, privilege)], History);

            act.Should().Throw<ArgumentException>(privilege);
        }

        // The shape check alone refuses it too (upper case), and so does a lower-cased name when it is the history table.
        var lowered = () => MigrationRunner.ValidateTableGrants(
            [new MigrationRunner.TableGrant("history_table", "DELETE")], "history_table");
        lowered.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void One_bad_grant_among_good_ones_fails_the_whole_list()
    {
        var grants = new[]
        {
            new MigrationRunner.TableGrant("accounts", "DELETE"),
            new MigrationRunner.TableGrant("account_books", "TRUNCATE"),
        };

        var act = () => MigrationRunner.ValidateTableGrants(grants, History);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_null_list_or_a_null_grant_is_refused_and_never_ignored()
    {
        var nullList = () => MigrationRunner.ValidateTableGrants(null!, History);
        var nullGrant = () => MigrationRunner.ValidateTableGrants([null!], History);

        nullList.Should().Throw<ArgumentNullException>();
        nullGrant.Should().Throw<ArgumentException>();
    }
}
