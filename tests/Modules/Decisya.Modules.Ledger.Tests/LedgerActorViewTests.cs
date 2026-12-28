using System.Reflection;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, R-P22 (ADR-0028 decision 5 c) and G2 R-413-12, unit half: the creator and the last editor are stored as the
/// person id and shown only as <c>you</c>, <c>member</c> or <c>formerMember</c>. The creator has no setter, the editor a
/// private one; only <c>Record</c> and <c>Edit</c> set them; a delete, an undo and an extension never touch either; no
/// contract type carries a person id. The reader scan (only four types read <c>ICurrentCaller.PersonId</c>, with red
/// fixtures) is <c>LedgerActorReaderRuleTests</c> in the architecture project; the stored values and the HTTP half are in
/// the Integration classes. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerActorViewTests
{
    private static readonly PersonId Caller = PersonId.New();
    private static readonly PersonId Colleague = PersonId.New();
    private static readonly PersonId Leaver = PersonId.New();

    private static HashSet<PersonId> Members(params PersonId[] people) => [.. people];

    // ---- ActorView.Of truth table ----

    [Fact]
    public void The_caller_is_you()
    {
        ActorView.Of(Caller, Caller, Members(Caller, Colleague)).Should().Be("you");
    }

    [Fact]
    public void A_current_member_other_than_the_caller_is_member()
    {
        ActorView.Of(Colleague, Caller, Members(Caller, Colleague)).Should().Be("member");
    }

    [Fact]
    public void Somebody_who_left_the_space_is_formerMember()
    {
        ActorView.Of(Leaver, Caller, Members(Caller, Colleague)).Should().Be("formerMember");
    }

    [Fact]
    public void A_former_members_entry_reads_formerMember_whatever_it_says_about_the_caller()
    {
        ActorView.Of(Leaver, Caller, Members()).Should().Be("formerMember");
    }

    [Fact]
    public void The_caller_is_you_even_when_the_member_set_does_not_list_them()
    {
        ActorView.Of(Caller, Caller, Members(Colleague)).Should().Be("you");
        ActorView.Of(Caller, Caller, Members()).Should().Be("you");
    }

    [Fact]
    public void A_missing_member_set_is_an_argument_error()
    {
        var act = () => ActorView.Of(Colleague, Caller, null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void The_wire_values_are_exactly_the_three_strings()
    {
        typeof(TransactionActors).GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .Should().BeEquivalentTo("you", "member", "formerMember");

        TransactionActors.You.Should().Be("you");
        TransactionActors.Member.Should().Be("member");
        TransactionActors.FormerMember.Should().Be("formerMember");
    }

    [Fact]
    public void Every_answer_of_the_view_is_one_of_the_three_and_never_the_id_text()
    {
        var people = new[] { Caller, Colleague, Leaver };
        var allowed = new[] { TransactionActors.You, TransactionActors.Member, TransactionActors.FormerMember };

        foreach (var actor in people)
        {
            var shown = ActorView.Of(actor, Caller, Members(Caller, Colleague));

            allowed.Should().Contain(shown);
            shown.Should().NotContain(actor.Value.ToString("D"));
        }
    }

    // ---- the creator has no setter, the editor a private one ----

    [Fact]
    public void LedgerTransaction_CreatedBy_has_no_setter_and_LastEditedBy_a_private_one()
    {
        var created = typeof(LedgerTransaction).GetProperty(nameof(LedgerTransaction.CreatedBy));
        var edited = typeof(LedgerTransaction).GetProperty(nameof(LedgerTransaction.LastEditedBy));

        created.Should().NotBeNull();
        created!.SetMethod.Should().BeNull("the creator is set once, by the factory");
        edited.Should().NotBeNull();
        edited!.SetMethod.Should().NotBeNull();
        edited.SetMethod!.IsPrivate.Should().BeTrue("only Record and Edit assign the editor");
    }

    // ---- Record and Edit set them; nothing else does ----

    [Fact]
    public void Record_stores_the_actor_as_creator_and_as_last_editor()
    {
        var transaction = TransactionSamples.Record(Caller);

        transaction.CreatedBy.Should().Be(Caller);
        transaction.LastEditedBy.Should().Be(Caller);
        transaction.Version.Should().Be(1);
    }

    [Fact]
    public void An_edit_by_somebody_else_changes_the_editor_and_never_the_creator()
    {
        var transaction = TransactionSamples.Record(Caller);

        Edit(transaction, Colleague);

        transaction.CreatedBy.Should().Be(Caller);
        transaction.LastEditedBy.Should().Be(Colleague);
        transaction.Version.Should().Be(2);
    }

    [Fact]
    public void A_move_is_an_edit_and_names_the_mover_as_editor()
    {
        var transaction = TransactionSamples.Record(Caller);
        var destination = Guid.Parse("0197c8a0-0000-7000-8000-0000000000aa");

        transaction.Edit(destination, Currency.FromCode("CHF"), new LocalDate(2026, 12, 11), TransactionDirection.Income, 777, TransactionSamples.PayeeId, TransactionNote.None, CategoryChoice.None, Colleague);

        transaction.AccountId.Should().Be(destination);
        transaction.CreatedBy.Should().Be(Caller);
        transaction.LastEditedBy.Should().Be(Colleague);
        transaction.AmountMinor.Should().Be(777);
    }

    [Fact]
    public void Delete_undo_and_extension_never_touch_the_creator_the_editor_or_the_version()
    {
        var transaction = TransactionSamples.Record(Caller);
        Edit(transaction, Colleague);
        var limit = UndoExtensionLimit.Create(UndoExtensionLimit.DefaultExtensions);
        var now = TransactionSamples.Now;

        transaction.MarkDeleted(now);
        AssertUnchanged(transaction);

        transaction.TryExtendUndo(now, limit).Should().Be(ExtendOutcome.Extended);
        AssertUnchanged(transaction);

        transaction.TryRestore(now).Should().Be(UndoOutcome.Restored);
        AssertUnchanged(transaction);

        transaction.MarkDeleted(now);
        transaction.TryRestore(now + Duration.FromMinutes(5)).Should().Be(UndoOutcome.Expired);
        transaction.TryExtendUndo(now + Duration.FromMinutes(5), limit).Should().Be(ExtendOutcome.Expired);
        AssertUnchanged(transaction);

        static void AssertUnchanged(LedgerTransaction t)
        {
            t.CreatedBy.Should().Be(Caller);
            t.LastEditedBy.Should().Be(Colleague);
            t.Version.Should().Be(2);
        }
    }

    [Fact]
    public void An_uninitialized_actor_is_refused_by_Record_and_by_Edit_with_a_fixed_message()
    {
        var record = () => TransactionSamples.Record(default);
        var transaction = TransactionSamples.Record(Caller);
        var edit = () => Edit(transaction, default);

        record.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("The transaction actor is not initialized.");
        edit.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("The transaction actor is not initialized.");
        transaction.LastEditedBy.Should().Be(Caller, "a refused edit changes nothing");
        transaction.Version.Should().Be(1);
    }

    [Fact]
    public void A_deleted_transaction_cannot_be_edited_so_the_editor_cannot_change_after_a_delete()
    {
        var transaction = TransactionSamples.Record(Caller);
        transaction.MarkDeleted(TransactionSamples.Now);

        var act = () => Edit(transaction, Colleague);

        act.Should().Throw<InvalidOperationException>();
        transaction.LastEditedBy.Should().Be(Caller);
    }

    // ---- no contract type carries a person id ----

    [Fact]
    public void No_contract_type_has_a_person_id_member_and_the_actors_are_strings()
    {
        var contracts = typeof(LedgerErrorCodes).Assembly.GetExportedTypes();

        var carriers = contracts
            .SelectMany(t => t.GetProperties().Select(p => (Type: t.Name, p.Name, p.PropertyType)))
            .Where(m => m.PropertyType == typeof(PersonId) || m.Name.Contains("PersonId", StringComparison.OrdinalIgnoreCase))
            .Select(m => $"{m.Type}.{m.Name}");
        carriers.Should().BeEmpty();

        foreach (var dto in new[] { typeof(TransactionDto), typeof(TransactionListItemDto) })
        {
            dto.GetProperty("CreatedBy")!.PropertyType.Should().Be<string>(dto.Name);
            dto.GetProperty("LastEditedBy")!.PropertyType.Should().Be<string>(dto.Name);
        }
    }

    private static void Edit(LedgerTransaction transaction, PersonId actor) =>
        transaction.Edit(
            TransactionSamples.AccountId,
            Currency.FromCode("EUR"),
            new LocalDate(2026, 12, 9),
            TransactionDirection.Spending,
            1500,
            TransactionSamples.PayeeId,
            TransactionNote.None,
            CategoryChoice.None,
            actor);
}
