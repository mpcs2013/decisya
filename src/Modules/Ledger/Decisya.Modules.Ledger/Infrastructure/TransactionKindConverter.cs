using Decisya.Modules.Ledger.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Decisya.Modules.Ledger.Infrastructure;

/// <summary>
/// Stores a <see cref="TransactionKind"/> as its stable text code through an explicit map, never the enum name (issue
/// #394, D1; the <c>AuditActionConverter</c> pattern): renaming a member can never change what is in the table. An
/// undefined value throws a fixed message.
/// </summary>
internal sealed class TransactionKindConverter : ValueConverter<TransactionKind, string>
{
    internal const string Ordinary = "ordinary";
    internal const string BalanceAdjustment = "balance_adjustment";

    public TransactionKindConverter()
        : base(kind => ToCode(kind), code => FromCode(code))
    {
    }

    internal static string ToCode(TransactionKind kind) => kind switch
    {
        TransactionKind.Ordinary => Ordinary,
        TransactionKind.BalanceAdjustment => BalanceAdjustment,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), "The transaction kind is not defined."),
    };

    internal static TransactionKind FromCode(string code) => code switch
    {
        Ordinary => TransactionKind.Ordinary,
        BalanceAdjustment => TransactionKind.BalanceAdjustment,
        _ => throw new InvalidOperationException("The stored transaction kind code is not recognised."),
    };
}
