using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Observability;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>How an undo ended.</summary>
internal enum UndoOutcome
{
    Restored = 1,
    Expired = 2,
}

/// <summary>How an undo extension ended.</summary>
internal enum ExtendOutcome
{
    Extended = 1,
    Expired = 2,
    LimitReached = 3,
}

/// <summary>
/// One transaction of an account (issue #413, G2 "LedgerTransaction"). Named so it is never confused with a database
/// transaction. <see cref="AmountMinor"/> is signed (income positive, spending negative) in the account's
/// <see cref="Currency"/>. The creator and the last editor are person ids (ADR-0028, R-P22); the creator has no setter
/// and the editor changes only through <see cref="Edit"/>. A deleted row stays with <see cref="DeletedAt"/> and a
/// stored <see cref="UndoUntil"/> deadline until a write to its account purges it once the deadline has passed.
/// </summary>
internal sealed class LedgerTransaction : ITenantScoped
{
    private LedgerTransaction()
    {
        // EF Core materialization constructor.
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; }

    public Guid AccountId { get; private set; }

    /// <summary>
    /// The kind, fixed for life (issue #394, A17, R-394-1): no setter at all, assigned only in the private constructor
    /// that <see cref="Record"/> and <see cref="RecordAdjustment"/> use. EF Core materializes it through the backing field.
    /// </summary>
    public TransactionKind Kind { get; }

    /// <summary>The payee; null exactly when <see cref="Kind"/> is <see cref="TransactionKind.BalanceAdjustment"/> (A16).</summary>
    public Guid? PayeeId { get; private set; }

    /// <summary>Set only for a category-only choice (issue #460, D2); never together with <see cref="SubcategoryId"/>.</summary>
    public Guid? CategoryId { get; private set; }

    /// <summary>Set for a choice with a sub-category; the category is then the sub-category's current parent.</summary>
    public Guid? SubcategoryId { get; private set; }

    public LocalDate OccurredOn { get; private set; }

    public long AmountMinor { get; private set; }

    public Currency Currency { get; private set; }

    [Sensitive]
    public string? Note { get; private set; }

    public PersonId CreatedBy { get; }

    public PersonId LastEditedBy { get; private set; }

    public Instant CreatedAt { get; private set; }

    public long Version { get; private set; }

    public Instant? DeletedAt { get; private set; }

    public Instant? UndoUntil { get; private set; }

    public int UndoExtensions { get; private set; }

    /// <summary>True when the transaction has not been deleted.</summary>
    public bool IsLive => DeletedAt is null;

    /// <summary>True when the transaction is deleted and its undo deadline lies after <paramref name="now"/>.</summary>
    public bool IsPendingAt(Instant now) => DeletedAt is not null && UndoUntil is { } until && now < until;

    /// <summary>Records a new transaction. <paramref name="amountMinor"/> is the absolute amount.</summary>
    /// <exception cref="ArgumentException">The amount is outside 1 to the maximum, or the actor is not initialized (fixed messages).</exception>
    public static LedgerTransaction Record(
        TenantId tenantId,
        Guid accountId,
        Currency currency,
        LocalDate occurredOn,
        TransactionDirection direction,
        long amountMinor,
        Guid payeeId,
        TransactionNote note,
        CategoryChoice choice,
        PersonId actor,
        Instant now,
        Guid? id = null)
    {
        if (amountMinor is < 1 or > TransactionLimits.MaxAmountMinor)
        {
            throw new ArgumentException("The transaction amount is outside its bounds.", nameof(amountMinor));
        }

        if (!actor.IsInitialized)
        {
            throw new ArgumentException("The transaction actor is not initialized.", nameof(actor));
        }

        if (!currency.IsInitialized)
        {
            throw new ArgumentException("The transaction currency is not initialized.", nameof(currency));
        }

        return new LedgerTransaction(tenantId, actor, TransactionKind.Ordinary)
        {
            Id = id ?? Guid.CreateVersion7(),
            AccountId = accountId,
            PayeeId = payeeId,
            CategoryId = choice.StoredCategoryId,
            SubcategoryId = choice.StoredSubcategoryId,
            OccurredOn = occurredOn,
            AmountMinor = TransactionDirectionText.Signed(direction, amountMinor),
            Currency = currency,
            Note = note.Value,
            LastEditedBy = actor,

            CreatedAt = StoredInstant(now),
            Version = 1,
        };
    }

    /// <summary>
    /// Records a balance adjustment (issue #394, D7): no payee and no note, both stored as null (A16).
    /// <paramref name="amountMinor"/> is the absolute amount.
    /// </summary>
    /// <exception cref="ArgumentException">The amount is outside 1 to the maximum, or the actor or currency is not initialized (fixed messages).</exception>
    public static LedgerTransaction RecordAdjustment(
        TenantId tenantId,
        Guid accountId,
        Currency currency,
        LocalDate occurredOn,
        TransactionDirection direction,
        long amountMinor,
        PersonId actor,
        Instant now,
        Guid? id = null)
    {
        if (amountMinor is < 1 or > TransactionLimits.MaxAmountMinor)
        {
            throw new ArgumentException("The transaction amount is outside its bounds.", nameof(amountMinor));
        }

        if (!actor.IsInitialized)
        {
            throw new ArgumentException("The transaction actor is not initialized.", nameof(actor));
        }

        if (!currency.IsInitialized)
        {
            throw new ArgumentException("The transaction currency is not initialized.", nameof(currency));
        }

        return new LedgerTransaction(tenantId, actor, TransactionKind.BalanceAdjustment)
        {
            Id = id ?? Guid.CreateVersion7(),
            AccountId = accountId,
            PayeeId = null,
            OccurredOn = occurredOn,
            AmountMinor = TransactionDirectionText.Signed(direction, amountMinor),
            Currency = currency,
            Note = null,
            LastEditedBy = actor,

            CreatedAt = StoredInstant(now),
            Version = 1,
        };
    }

    /// <summary>
    /// Postgres keeps microseconds: the creation instant is stored as what a read returns, so the stable order and a
    /// register cursor agree with the database.
    /// </summary>
    public static Instant StoredInstant(Instant now) => Instant.FromUnixTimeTicks(now.ToUnixTimeTicks() / 10 * 10);

    /// <summary>
    /// True when an edit would change nothing: the same account, date, signed amount, payee text, note and stored
    /// category choice. The payee is compared by exact ordinal text, before any payee is created.
    /// </summary>
    public bool SameAs(
        Guid accountId,
        LocalDate occurredOn,
        long signedAmountMinor,
        string? payeeName,
        string? storedPayeeName,
        TransactionNote note,
        Guid? categoryId,
        Guid? subcategoryId) =>
        AccountId == accountId
        && OccurredOn == occurredOn
        && AmountMinor == signedAmountMinor
        && string.Equals(payeeName, storedPayeeName, StringComparison.Ordinal)
        && string.Equals(Note, note.Value, StringComparison.Ordinal)
        && CategoryId == categoryId
        && SubcategoryId == subcategoryId;

    /// <summary>Applies an edit (a move included): sets the fields, the last editor, and adds one to the version.</summary>
    /// <exception cref="InvalidOperationException">The transaction is not live, or is not an ordinary one.</exception>
    public void Edit(
        Guid accountId,
        Currency currency,
        LocalDate occurredOn,
        TransactionDirection direction,
        long amountMinor,
        Guid payeeId,
        TransactionNote note,
        CategoryChoice choice,
        PersonId actor)
    {
        if (Kind != TransactionKind.Ordinary)
        {
            throw new InvalidOperationException("Only an ordinary transaction can be edited with a payee.");
        }

        if (!IsLive)
        {
            throw new InvalidOperationException("A deleted transaction cannot be edited.");
        }

        if (amountMinor is < 1 or > TransactionLimits.MaxAmountMinor)
        {
            throw new ArgumentException("The transaction amount is outside its bounds.", nameof(amountMinor));
        }

        if (!actor.IsInitialized)
        {
            throw new ArgumentException("The transaction actor is not initialized.", nameof(actor));
        }

        AccountId = accountId;
        Currency = currency;
        OccurredOn = occurredOn;
        AmountMinor = TransactionDirectionText.Signed(direction, amountMinor);
        PayeeId = payeeId;
        Note = note.Value;
        CategoryId = choice.StoredCategoryId;
        SubcategoryId = choice.StoredSubcategoryId;
        LastEditedBy = actor;
        Version++;
    }

    /// <summary>
    /// Applies an edit of a balance adjustment (a move included): sets the fields, the last editor, and adds one to the
    /// version. An adjustment has no payee and no note, so neither is touched.
    /// </summary>
    /// <exception cref="InvalidOperationException">The transaction is not live, or is not a balance adjustment.</exception>
    public void EditAdjustment(
        Guid accountId,
        Currency currency,
        LocalDate occurredOn,
        TransactionDirection direction,
        long amountMinor,
        PersonId actor)
    {
        if (Kind != TransactionKind.BalanceAdjustment)
        {
            throw new InvalidOperationException("Only a balance adjustment can be edited as an adjustment.");
        }

        if (!IsLive)
        {
            throw new InvalidOperationException("A deleted transaction cannot be edited.");
        }

        if (amountMinor is < 1 or > TransactionLimits.MaxAmountMinor)
        {
            throw new ArgumentException("The transaction amount is outside its bounds.", nameof(amountMinor));
        }

        if (!actor.IsInitialized)
        {
            throw new ArgumentException("The transaction actor is not initialized.", nameof(actor));
        }

        AccountId = accountId;
        Currency = currency;
        OccurredOn = occurredOn;
        AmountMinor = TransactionDirectionText.Signed(direction, amountMinor);
        LastEditedBy = actor;
        Version++;
    }

    /// <summary>Deletes the transaction and opens the undo window. Creator, editor and version are unchanged.</summary>
    public void MarkDeleted(Instant now)
    {
        DeletedAt = now;
        UndoUntil = now + TransactionLimits.UndoWindow;
        UndoExtensions = 0;
    }

    /// <summary>Restores a pending deletion; the deadline itself is too late. Creator, editor and version are unchanged.</summary>
    public UndoOutcome TryRestore(Instant now)
    {
        if (DeletedAt is null || UndoUntil is not { } until || now >= until)
        {
            return UndoOutcome.Expired;
        }

        DeletedAt = null;
        UndoUntil = null;
        UndoExtensions = 0;
        return UndoOutcome.Restored;
    }

    /// <summary>Adds one window step to the current deadline, at most <see cref="UndoExtensionLimit.MaxExtensions"/> times.</summary>
    public ExtendOutcome TryExtendUndo(Instant now, UndoExtensionLimit limit)
    {
        ArgumentNullException.ThrowIfNull(limit);

        if (DeletedAt is null || UndoUntil is not { } until || now >= until)
        {
            return ExtendOutcome.Expired;
        }

        if (UndoExtensions >= limit.MaxExtensions)
        {
            return ExtendOutcome.LimitReached;
        }

        UndoUntil = until + TransactionLimits.UndoWindow;
        UndoExtensions++;
        return ExtendOutcome.Extended;
    }

    // The parameter names deliberately match no property, so EF Core never picks this constructor.
    private LedgerTransaction(TenantId space, PersonId creator, TransactionKind recordedKind)
    {
        TenantId = space;
        CreatedBy = creator;
        Kind = recordedKind;
    }
}
