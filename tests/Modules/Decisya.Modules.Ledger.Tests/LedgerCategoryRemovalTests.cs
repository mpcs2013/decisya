using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #460, G3 M460-02, M460-03 (c) and M460-05 (c), on a migrated Postgres 18 database as the real
/// <c>decisya_ledger</c> role: the bulk statements of a delete carry <c>tenant_id</c> in every <c>WHERE</c> and touch no
/// row of another space, the clears change no version or last editor, a failed delete leaves everything as it was, the
/// two-space matrix answers "not found", and the database itself refuses a cross-space or impossible choice.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerCategoryRemovalTests(PostgresFixture pg)
{
    private static bool IsBulk(string sql)
    {
        var text = sql.TrimStart();
        return (text.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) || text.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
            && (text.Contains("ledger.transactions", StringComparison.Ordinal)
                || text.Contains("ledger.categories", StringComparison.Ordinal)
                || text.Contains("ledger.subcategories", StringComparison.Ordinal)
                || text.Contains("ledger.category_books", StringComparison.Ordinal)
                || text.Contains("ledger.category_favourites", StringComparison.Ordinal));
    }

    /// <summary>Every <c>WHERE</c> of the statement, the subquery's included, names <c>tenant_id</c>.</summary>
    private static void AssertEveryWhereHoldsTheTenant(string sql)
    {
        var parts = sql.Split("WHERE", StringSplitOptions.None);
        parts.Length.Should().BeGreaterThan(1, sql);
        foreach (var part in parts.Skip(1))
        {
            part.Should().Contain("tenant_id", sql);
        }
    }

    [Fact]
    public async Task Every_bulk_statement_of_a_category_delete_holds_the_tenant_in_every_where()
    {
        var ct = TestContext.Current.CancellationToken;
        var capture = new SqlCapture();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(capture));
        var account = await h.OpenAccountAsync(Space, ct);
        var category = await h.CategoryOkAsync(Space, "Doomed", ct);
        var sub = await h.SubOkAsync(Space, category, "Sub", ct);
        var single = await h.SubOkAsync(Space, category, "Single", ct);
        await h.AddChoiceOkAsync(Space, account, category, sub, ct);
        await h.AddChoiceOkAsync(Space, account, category, single, ct);

        capture.Clear();
        (await h.DeleteSubAsync(Space, single, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        var ofSub = capture.Texts.Where(IsBulk).ToList();
        capture.Clear();
        (await h.DeleteCategoryAsync(Space, category, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);
        var ofCategory = capture.Texts.Where(IsBulk).ToList();

        // The book lock, ClearSubcategoryAsync, DeleteFavouritesOfSubcategoryAsync and DeleteSubcategoryAsync.
        ofSub.Should().HaveCount(4);
        // The book lock, the two clears, the two favourite deletes (#463), DeleteSubcategoriesOfAsync and DeleteCategoryAsync.
        ofCategory.Should().HaveCount(7);
        foreach (var sql in ofSub.Concat(ofCategory))
        {
            AssertEveryWhereHoldsTheTenant(sql);
        }

        ofSub.Should().ContainSingle(s => s.Contains("ledger.category_favourites", StringComparison.Ordinal));
        ofCategory.Where(s => s.Contains("ledger.category_favourites", StringComparison.Ordinal)).Should().HaveCount(2);

        // The clear of the transactions and the delete of the marks each select the category's sub-categories (M463-03 (a)).
        var subqueries = ofCategory.Where(s => s.Contains("SELECT", StringComparison.Ordinal)).ToList();
        subqueries.Should().HaveCount(2);
        subqueries.Should().ContainSingle(s => s.Contains("ledger.category_favourites", StringComparison.Ordinal));
        foreach (var subquery in subqueries)
        {
            subquery.Should().Contain("ledger.subcategories");
            subquery.Split("WHERE").Length.Should().BeGreaterThanOrEqualTo(3, "the outer statement and the subquery each have their own");
        }
    }

    private static LedgerDbContext ContextUnder(LedgerHarness h, TenantResolution ambient, SqlCapture capture)
    {
        var builder = new DbContextOptionsBuilder<LedgerDbContext>();
        LedgerDbContextOptions.Configure(builder, h.OwnerConnectionString);
        builder.AddInterceptors(capture);
        return new LedgerDbContext(builder.Options, new TestCurrentTenant { Resolution = ambient });
    }

    private static Func<Task>[] BulkStatements(LedgerDbContext db, Guid category, Guid sub, CancellationToken ct) =>
    [
        () => CategoryBookLock.TakeAsync(db, ct),
        () => CategoryRemoval.ClearCategoryAsync(db, category, ct),
        () => CategoryRemoval.ClearSubcategoryAsync(db, sub, category, ct),
        () => CategoryRemoval.DeleteFavouritesOfSubcategoryAsync(db, sub, ct),
        () => CategoryRemoval.DeleteFavouritesOfCategoryAsync(db, category, ct),
        () => CategoryRemoval.DeleteSubcategoryAsync(db, sub, ct),
        () => CategoryRemoval.DeleteSubcategoriesOfAsync(db, category, ct),
        () => CategoryRemoval.DeleteCategoryAsync(db, category, ct),
    ];

    [Fact]
    public async Task Under_no_tenant_the_bulk_statements_affect_nothing_and_under_an_invalid_one_they_throw_before_any_sql()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var category = await h.CategoryOkAsync(Space, "Kept", ct);
        var sub = await h.SubOkAsync(Space, category, "Sub", ct);
        await h.AddChoiceOkAsync(Space, account, category, sub, ct);
        await h.AddChoiceOkAsync(Space, account, category, null, ct);
        await h.SetFavouriteAsync(Space, PersonA, FavouriteLevel.Category, category, marked: true, ct);
        await h.SetFavouriteAsync(Space, PersonA, FavouriteLevel.Subcategory, sub, marked: true, ct);
        var marks = await h.FavouriteRowsAsync(ct);
        marks.Should().HaveCount(2);
        var before = await h.CategoryStateAsync(ct);
        var books = await h.QueryAsOwnerAsync("SELECT lock_version::text FROM ledger.category_books", ct);

        var capture = new SqlCapture();
        await using (var none = ContextUnder(h, TenantResolution.NoTenant, capture))
        {
            foreach (var statement in BulkStatements(none, category, sub, ct))
            {
                await statement();
            }
        }

        capture.Texts.Should().NotBeEmpty();
        (await h.CategoryStateAsync(ct)).Should().Equal(before);
        (await h.FavouriteRowsAsync(ct)).Should().Equal(marks);
        (await h.QueryAsOwnerAsync("SELECT lock_version::text FROM ledger.category_books", ct)).Should().Equal(books);

        var invalidCapture = new SqlCapture();
        await using (var invalid = ContextUnder(h, default, invalidCapture))
        {
            foreach (var statement in BulkStatements(invalid, category, sub, ct))
            {
                await statement.Should().ThrowAsync<Exception>();
            }
        }

        invalidCapture.Texts.Should().BeEmpty("the filter refuses before any SQL");
        (await h.CategoryStateAsync(ct)).Should().Equal(before);
        (await h.FavouriteRowsAsync(ct)).Should().Equal(marks);
    }

    [Fact]
    public async Task The_clears_cover_live_pending_and_expired_rows_and_change_no_version_or_last_editor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var first = await h.OpenAccountAsync(Space, ct);
        var second = await h.OpenAccountAsync(Space, ct, "Second");
        var category = await h.CategoryOkAsync(Space, "Doomed", ct);
        var sub = await h.SubOkAsync(Space, category, "Sub", ct);
        var live = await h.AddChoiceOkAsync(Space, first, category, sub, ct);
        var expired = await h.AddChoiceOkAsync(Space, first, category, null, ct);
        var pending = await h.AddChoiceOkAsync(Space, second, category, sub, ct);
        (await h.DeleteTransactionAsync(Space, expired.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromMinutes(5));

        // A write to the other account only: it purges nothing of the first one.
        (await h.DeleteTransactionAsync(Space, pending.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var before = await h.StoredTransactionsAsync(ct);
        before.Should().HaveCount(3, "the expired row is still stored");

        (await h.DeleteCategoryAsync(Space, category, ct)).Outcome.Should().Be(CategoryOutcome.Succeeded);

        foreach (var id in new[] { live.Id, expired.Id, pending.Id })
        {
            (await h.StoredChoiceAsync(id, ct)).Should().Be("-|-");
        }

        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before, "no amount, version, last editor or deletion state changes");
        (await h.UndoDeleteAsync(Space, pending.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.GetTransactionAsync(Space, pending.Id, ct))!.CategoryId.Should().BeNull("the undo returns it uncategorised");
    }

    [Fact]
    public async Task Each_successful_category_write_leaves_one_audit_record_with_the_entry_id_and_a_refusal_leaves_none()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var category = await h.CategoryOkAsync(Space, "One", ct);
        var other = await h.CategoryOkAsync(Space, "Two", ct);
        var sub = await h.SubOkAsync(Space, category, "Sub", ct);
        await h.RenameCategoryAsync(Space, category, "One renamed", ct);
        await h.RenameSubAsync(Space, sub, "Sub renamed", ct);
        await h.MoveSubAsync(Space, sub, other, ct);

        // Refusals.
        (await h.CreateCategoryAsync(Space, "TWO", ct)).Outcome.Should().Be(CategoryOutcome.NameInUse);
        (await h.RenameCategoryAsync(Space, category, "One renamed", ct)).Outcome.Should().Be(CategoryOutcome.Unchanged);
        (await h.MoveSubAsync(Space, sub, other, ct)).Outcome.Should().Be(CategoryOutcome.Unchanged);
        (await h.DeleteCategoryAsync(Space, Guid.CreateVersion7(), ct)).Outcome.Should().Be(CategoryOutcome.NotFound);

        await h.DeleteSubAsync(Space, sub, ct);
        await h.DeleteCategoryAsync(Space, category, ct);
        (await h.DeleteCategoryAsync(Space, category, ct)).Outcome.Should().Be(CategoryOutcome.NotFound);

        var rows = await h.AuditRowsOfAsync(Space, ct);
        // Compared as a set: the record ids are not a reliable order for writes within one millisecond.
        rows.Select(r => $"{r.Action}|{r.SubjectId:D}").Should().BeEquivalentTo(
            $"ledger.category.create|{category:D}",
            $"ledger.category.create|{other:D}",
            $"ledger.subcategory.create|{sub:D}",
            $"ledger.category.rename|{category:D}",
            $"ledger.subcategory.rename|{sub:D}",
            $"ledger.subcategory.move|{sub:D}",
            $"ledger.subcategory.delete|{sub:D}",
            $"ledger.category.delete|{category:D}");
        rows.Should().OnlyContain(r => r.FeatureKey == null);
    }

    [Theory]
    [InlineData("audit")]
    [InlineData("transaction")]
    public async Task A_failed_delete_leaves_everything_as_it_was(string failure)
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Decorate(gate.Wrap));
        var account = await h.OpenAccountAsync(Space, ct);
        var category = await h.CategoryOkAsync(Space, "Kept", ct);
        var sub = await h.SubOkAsync(Space, category, "Sub", ct);
        await h.AddChoiceOkAsync(Space, account, category, sub, ct);
        await h.AddChoiceOkAsync(Space, account, category, null, ct);
        var before = await h.CategoryStateAsync(ct);
        var audit = (await h.AuditRowsOfAsync(Space, ct)).Count;

        if (failure == "audit")
        {
            gate.Armed = true;
        }
        else
        {
            await h.ExecuteAsOwnerAsync(
                "CREATE FUNCTION ledger.refuse_clear() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'injected'; END $$", ct);
            await h.ExecuteAsOwnerAsync(
                "CREATE TRIGGER refuse_clear BEFORE UPDATE OF category_id, subcategory_id ON ledger.transactions " +
                "FOR EACH ROW EXECUTE FUNCTION ledger.refuse_clear()", ct);
        }

        var deleteSub = () => h.DeleteSubAsync(Space, sub, ct);
        var deleteCategory = () => h.DeleteCategoryAsync(Space, category, ct);

        await deleteSub.Should().ThrowAsync<Exception>("no success is reported");
        await deleteCategory.Should().ThrowAsync<Exception>();
        (await h.CategoryStateAsync(ct)).Should().Equal(before);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(audit);
    }

    // M460-03 (c): the foreign key on each choice column maps to "category unavailable". The trigger removes the entry
    // between the handler's check and the row write, which the locks otherwise make impossible.
    [Theory]
    [InlineData("add", "category")]
    [InlineData("add", "sub-category")]
    [InlineData("edit", "category")]
    [InlineData("edit", "sub-category")]
    public async Task A_foreign_key_violation_on_the_choice_reads_as_category_unavailable(string write, string level)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var category = await h.CategoryOkAsync(Space, "Vanishing", ct);
        Guid? sub = level == "sub-category" ? await h.SubOkAsync(Space, category, "Sub", ct) : null;
        var existing = await h.AddChoiceOkAsync(Space, account, null, null, ct);
        var before = await h.CategoryStateAsync(ct);
        var table = sub is null ? "categories" : "subcategories";
        var column = sub is null ? "category_id" : "subcategory_id";
        await h.ExecuteAsOwnerAsync(
            "CREATE FUNCTION ledger.vanish() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN " +
            $"DELETE FROM ledger.{table} WHERE id = NEW.{column}; RETURN NEW; END $$", ct);
        await h.ExecuteAsOwnerAsync(
            "CREATE TRIGGER vanish BEFORE INSERT OR UPDATE ON ledger.transactions FOR EACH ROW EXECUTE FUNCTION ledger.vanish()", ct);

        var result = write == "add"
            ? await h.AddChoiceAsync(Space, account, category, sub, ct)
            : await h.EditChoiceAsync(Space, existing, account, category, sub, ct);

        result.Outcome.Should().Be(TransactionOutcome.CategoryUnavailable);
        (await h.CategoryStateAsync(ct)).Should().Equal(before, "the whole write rolled back");
    }

    // ---- two spaces ----

    [Fact]
    public async Task Another_spaces_entry_answers_as_an_unknown_one_in_every_handler()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(OtherSpace, ct);
        var category = await h.CategoryOkAsync(Space, "A category", ct);
        var sub = await h.SubOkAsync(Space, category, "A sub", ct);
        var own = await h.CategoryOkAsync(OtherSpace, "B category", ct);
        var ownSub = await h.SubOkAsync(OtherSpace, own, "B sub", ct);
        var before = await h.CategoryStateAsync(ct);
        var audit = (await h.AuditRowTextsAsync(ct)).Count;

        foreach (var (categoryId, subId) in new[] { (category, sub), (Guid.CreateVersion7(), Guid.CreateVersion7()) })
        {
            var outcomes = new[]
            {
                (await h.RenameCategoryAsync(OtherSpace, categoryId, "Taken", ct)).Outcome,
                (await h.DeleteCategoryAsync(OtherSpace, categoryId, ct)).Outcome,
                (await h.CreateSubAsync(OtherSpace, categoryId, "Planted", ct)).Outcome,
                (await h.RenameSubAsync(OtherSpace, subId, "Taken", ct)).Outcome,
                (await h.MoveSubAsync(OtherSpace, subId, own, ct)).Outcome,
                (await h.MoveSubAsync(OtherSpace, ownSub, categoryId, ct)).Outcome,
                (await h.DeleteSubAsync(OtherSpace, subId, ct)).Outcome,
            };
            outcomes.Should().OnlyContain(o => o == CategoryOutcome.NotFound);
            (await h.AddChoiceAsync(OtherSpace, account, categoryId, null, ct)).Outcome.Should().Be(TransactionOutcome.CategoryUnavailable);
            (await h.AddChoiceAsync(OtherSpace, account, own, subId, ct)).Outcome.Should().Be(TransactionOutcome.CategoryUnavailable);
        }

        (await h.CategoryStateAsync(ct)).Should().Equal(before);
        (await h.AuditRowTextsAsync(ct)).Should().HaveCount(audit);
    }

    [Theory]
    [InlineData("UPDATE ledger.transactions SET category_id = '{B_CATEGORY}', subcategory_id = NULL", "23503", "fk_transactions_category")]
    [InlineData("UPDATE ledger.transactions SET category_id = NULL, subcategory_id = '{B_SUB}'", "23503", "fk_transactions_subcategory")]
    [InlineData("UPDATE ledger.transactions SET category_id = '{A_CATEGORY}', subcategory_id = '{A_SUB}'", "23514", "ck_transactions_category_choice")]
    [InlineData("UPDATE ledger.subcategories SET category_id = '{B_CATEGORY}' WHERE id = '{A_SUB}'", "23503", "fk_subcategories_category")]
    [InlineData("UPDATE ledger.transactions SET kind = 'balance_adjustment', payee_id = NULL, note = NULL, category_id = '{A_CATEGORY}'", "23514", "ck_transactions_adjustment_category")]
    public async Task The_database_refuses_a_cross_space_or_impossible_choice(string template, string state, string constraint)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var category = await h.CategoryOkAsync(Space, "A", ct);
        var sub = await h.SubOkAsync(Space, category, "A sub", ct);
        var foreign = await h.CategoryOkAsync(OtherSpace, "B", ct);
        var foreignSub = await h.SubOkAsync(OtherSpace, foreign, "B sub", ct);
        await h.AddChoiceOkAsync(Space, account, null, null, ct);
        var sql = template
            .Replace("{A_CATEGORY}", category.ToString("D"), StringComparison.Ordinal)
            .Replace("{A_SUB}", sub.ToString("D"), StringComparison.Ordinal)
            .Replace("{B_CATEGORY}", foreign.ToString("D"), StringComparison.Ordinal)
            .Replace("{B_SUB}", foreignSub.ToString("D"), StringComparison.Ordinal);

        var act = () => h.ExecuteAsOwnerAsync(sql, ct);

        var error = (await act.Should().ThrowAsync<PostgresException>()).Which;
        error.SqlState.Should().Be(state);
        error.ConstraintName.Should().Be(constraint);
    }
}
