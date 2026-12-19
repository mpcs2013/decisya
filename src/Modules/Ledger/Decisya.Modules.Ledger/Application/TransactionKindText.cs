using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Application;

/// <summary>The wire text of a <see cref="TransactionKind"/> (issue #394, D9). An undefined value throws a fixed message.</summary>
internal static class TransactionKindText
{
    public static string ToWire(TransactionKind kind) => kind switch
    {
        TransactionKind.Ordinary => TransactionKinds.Ordinary,
        TransactionKind.BalanceAdjustment => TransactionKinds.BalanceAdjustment,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), "The transaction kind is not defined."),
    };
}
